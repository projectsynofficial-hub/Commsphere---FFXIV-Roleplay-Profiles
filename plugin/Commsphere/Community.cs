using System.Text;
using System.Text.Json;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;

namespace Commsphere;

// ---------- what the server sends ----------

public class SceneMember
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public bool Ic { get; set; }
    public string Display { get; set; } = "";
    public string Color { get; set; } = "";
}

public class SceneRoll
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public string Spec { get; set; } = "";
    public List<int> Rolls { get; set; } = new();
    public int Total { get; set; }
    public long Created { get; set; }
}

public class Scene
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Zone { get; set; } = "";
    public string Owner { get; set; } = "";
    public string OwnerWorld { get; set; } = "";
    public bool Open { get; set; }
    public List<SceneMember> Members { get; set; } = new();
    public List<SceneRoll> Rolls { get; set; } = new();
}

public class SceneHere
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Owner { get; set; } = "";
    public string OwnerWorld { get; set; } = "";
    public string Zone { get; set; } = "";
    public int Count { get; set; }
}

public class SceneState
{
    public Scene? Current { get; set; }
    public List<SceneHere> Here { get; set; } = new();
    public int BondRequests { get; set; }
}

public class TeamBank
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<StashSlot> Items { get; set; } = new();
}

public sealed partial class Api
{
    public Task<JsonElement> SetLfrp(long characterId, bool lfrp) => UpdateCharacter(characterId, new { lfrp });
    public Task<JsonElement> SetAuras(long characterId, List<Aura> auras) => UpdateCharacter(characterId, new { auras });

    public Task<Created> StartScene(long characterId, string title, RpMap.Place p, bool listed) =>
        Send<Created>(HttpMethod.Post, "/scenes", new { characterId, title, world = p.World, territory = p.Territory, ward = p.Ward, zone = p.Zone, listed });
    public Task<SceneState> Scenes(long characterId, RpMap.Place? p) =>
        Send<SceneState>(HttpMethod.Get, $"/scenes?characterId={characterId}&world={Uri.EscapeDataString(p?.World ?? "")}&territory={p?.Territory ?? 0}&ward={p?.Ward ?? 0}");
    public Task<JsonElement> SceneAction(string id, string what, long characterId, string spec = "", string label = "") =>
        Send<JsonElement>(HttpMethod.Post, $"/scenes/{id}/{what}", new { characterId, spec, label });

    public Task<JsonElement> Thank(long characterId, string toName, string toWorld, string text) =>
        Send<JsonElement>(HttpMethod.Post, "/kudos", new { characterId, toName, toWorld, text });
    public Task<ThanksList> MyThanks(long characterId) => Send<ThanksList>(HttpMethod.Get, $"/kudos?characterId={characterId}");
    public Task<JsonElement> ShowThanks(long id, bool shown) => Send<JsonElement>(HttpMethod.Put, $"/kudos/{id}", new { shown });
    public Task<JsonElement> DeleteThanks(long id) => Send<JsonElement>(HttpMethod.Delete, $"/kudos/{id}");

    public Task<TeamBank> Bank(string teamId) => Send<TeamBank>(HttpMethod.Get, $"/teams/{teamId}/bank");
    public Task<JsonElement> BankPut(string teamId, long inventoryId, int count) => Send<JsonElement>(HttpMethod.Post, $"/teams/{teamId}/bank/put", new { inventoryId, count });
    public Task<JsonElement> BankTake(string teamId, long characterId, long slot, int count) => Send<JsonElement>(HttpMethod.Post, $"/teams/{teamId}/bank/take", new { characterId, slot, count });

    public Task<JsonElement> PinEvent(string postId, RpMap.Place p) =>
        Send<JsonElement>(HttpMethod.Post, $"/board/{postId}/pin", new { territory = p.Territory, map = p.Map, ward = p.Ward, x = p.Pos.X, z = p.Pos.Z, zone = p.Zone });
    public Task<JsonElement> UnpinEvent(string postId) => Send<JsonElement>(HttpMethod.Delete, $"/board/{postId}/pin");

    /// <summary>The public web page for a character, for Discord, Carrd and friends.</summary>
    public string WebLink(string name, string world) =>
        $"{Base}/c/{Uri.EscapeDataString(name.Replace(' ', '-'))}@{Uri.EscapeDataString(world)}";
}

/// <summary>
/// Scenes: a group roleplaying together right now, party or not. Dice are the ordinary /roll in
/// chat; the Scene window keeps a list of what its members rolled. While you're in a scene Commsphere
/// can keep a log of what its members say (on this PC only), to read back or share afterwards.
/// </summary>
public static class Scenes
{
    public static SceneState State = new();
    public static string Note = "";
    private static volatile bool loading;
    private static DateTime next = DateTime.MinValue;
    private static long lastRoll;
    private static string lastScene = "";
    public static bool WindowOpen;

    public static Scene? Current => State.Current;

    /// <summary>Every 5 seconds while the Scene window is open, every 20 while you're in a scene, otherwise every minute.</summary>
    public static void Tick()
    {
        var c = Plugin.Session.Current;
        if (c == null || string.IsNullOrEmpty(Plugin.Config.Token)) return;
        var every = WindowOpen ? 5 : Current != null ? 20 : 60;
        if (DateTime.UtcNow < next) return;
        next = DateTime.UtcNow.AddSeconds(every);
        Refresh();
    }

    public static void Refresh()
    {
        var c = Plugin.Session.Current;
        if (c == null || loading) return;
        loading = true;
        var where = RpMap.Where();
        Task.Run(async () =>
        {
            try
            {
                var s = await Plugin.Api.Scenes(c.Id, where);
                await Plugin.Framework.RunOnFrameworkThread(() => Arrived(s));
            }
            catch (Exception e) { Note = e.Message; }
            finally { loading = false; }
        });
    }

    private static void Arrived(SceneState s)
    {
        var cur = s.Current;
        if (cur != null && cur.Id == lastScene)
        {
            // rolls from someone still on 1.0.0 (its dice went through the server): show them in chat
            foreach (var r in cur.Rolls.Where(r => r.Id > lastRoll))
                Plugin.Chat.Print(new XivChatEntry
                {
                    Type = XivChatType.Echo,
                    Message = new SeString(new List<Dalamud.Game.Text.SeStringHandling.Payload>
                    {
                        new Dalamud.Game.Text.SeStringHandling.Payloads.UIForegroundPayload(500),
                        new Dalamud.Game.Text.SeStringHandling.Payloads.TextPayload($"[{cur.Title}] {r.Name} rolled {(r.Label != "" ? r.Label + ": " : "")}{r.Spec} = {r.Total}  ({string.Join(" + ", r.Rolls)})"),
                        Dalamud.Game.Text.SeStringHandling.Payloads.UIForegroundPayload.UIForegroundOff,
                    }),
                });
        }
        if ((cur?.Id ?? "") != lastScene) ChatRolls.Clear();
        if (lastScene != "" && cur?.Id != lastScene) Story.SceneOver();
        Story.BondRequests(s.BondRequests);
        lastScene = cur?.Id ?? "";
        lastRoll = cur?.Rolls.Count > 0 ? cur.Rolls.Max(r => r.Id) : lastRoll;
        if (cur == null) lastRoll = 0;
        State = s;
        Note = "";
    }

    public static void Start(string title, bool listed)
    {
        if (Plugin.Session.Current is not { } c || RpMap.Where() is not { } p) { Plugin.Session.Note("Step into the world first.", true); return; }
        Plugin.Session.Act(api => api.StartScene(c.Id, title, p, listed), _ => { next = DateTime.MinValue; Refresh(); }, "Scene started. People nearby can join it from their Scene window.");
    }

    public static void Act(string what, string id, string spec = "", string label = "")
    {
        if (Plugin.Session.Current is not { } c) return;
        var msg = what switch { "join" => "You joined the scene.", "leave" => "You left the scene.", "end" => "Scene ended.", _ => null };
        Plugin.Session.Act(api => api.SceneAction(id, what, c.Id, spec, label), _ => { next = DateTime.MinValue; Refresh(); }, msg);
    }

    // ---------- rolls: /roll lines in chat from people in the scene ----------

    public record ChatRoll(string Name, Dice.Roll Roll, long At);

    public static readonly List<ChatRoll> ChatRolls = new();

    /// <summary>Called for every chat line, before names are swapped for RP names.</summary>
    public static void OnRoll(XivChatType type, string sender, string text)
    {
        var cur = Current;
        if (cur == null || type == XivChatType.TellOutgoing || !LogTypes.Contains(type) || !text.Contains("[Roll]")) return;
        if (Dice.Parse(text) is not { } r) return;
        var member = cur.Members.FirstOrDefault(m => sender.Contains(m.Name));
        if (member == null) return;
        ChatRolls.Add(new ChatRoll(member.Display != "" ? member.Display : member.Name, r, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        if (ChatRolls.Count > 60) ChatRolls.RemoveAt(0);
        // your own go to the server as well, so the scene's memory can recall the best ones
        if (member.Name == Plugin.Ot.LocalPlayer?.Name.TextValue && Plugin.Session.Current is { } c)
            Story.Quietly(() => Plugin.Api.SceneRolled(cur.Id, c.Id, r));
    }

    // ---------- the scene log (this PC only) ----------

    private static readonly XivChatType[] LogTypes =
    [
        XivChatType.Say, XivChatType.Shout, XivChatType.Yell, XivChatType.CustomEmote, XivChatType.StandardEmote,
        XivChatType.Party, XivChatType.CrossParty, XivChatType.Alliance, XivChatType.TellIncoming, XivChatType.TellOutgoing,
    ];

    public static string LogFolder => Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "Scene logs");
    private static string? logFile;
    private static string logFor = "";

    /// <summary>Called for every chat line: keeps the ones scene members said, while you're logging.</summary>
    public static void OnChat(XivChatType type, string sender, string text)
    {
        var cur = Current;
        if (cur == null || !Plugin.Config.SceneLog || !LogTypes.Contains(type)) return;
        var me = Plugin.Ot.LocalPlayer?.Name.TextValue ?? "";
        var who = sender.Trim();
        // the sender text can carry a world icon or party number; match on the member names it contains
        var member = cur.Members.FirstOrDefault(m => who.Contains(m.Name)) ?? (who.Contains(me) || who == "" && type == XivChatType.TellOutgoing ? cur.Members.FirstOrDefault(m => m.Name == me) : null);
        if (member == null) return;
        try
        {
            if (logFor != cur.Id || logFile == null)
            {
                Directory.CreateDirectory(LogFolder);
                var safe = new string(cur.Title.Select(ch => char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-' ? ch : '_').ToArray()).Trim();
                logFile = Path.Combine(LogFolder, $"{DateTime.Now:yyyy-MM-dd HH.mm} {safe}.txt");
                logFor = cur.Id;
                File.AppendAllText(logFile, $"Scene: {cur.Title}  ({cur.Zone})\nStarted logging {DateTime.Now:f}\n\n", Encoding.UTF8);
            }
            var name = member.Display != "" ? member.Display : member.Name;
            var line = type is XivChatType.CustomEmote or XivChatType.StandardEmote ? $"{name} {text}" : $"{name}: {text}";
            File.AppendAllText(logFile, $"[{DateTime.Now:HH:mm}] {line}\n", Encoding.UTF8);
        }
        catch (Exception e)
        {
            Plugin.Log.Debug("Commsphere scene log: " + e.Message);
        }
    }
}
