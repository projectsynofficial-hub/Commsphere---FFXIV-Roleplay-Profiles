using Dalamud.Game.Gui.NamePlate;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace Commsphere;

/// <summary>
/// Names over heads: Commsphere players' name plates show their profile name (in its colour) and their
/// short title in the title slot. Only what you see changes. Profiles load in the background; plates
/// are redrawn when new ones arrive (never more than every two seconds).
/// </summary>
public static class NamePlates
{
    /// <summary>
    /// Honorific (custom titles on name plates) asked through its plugin-to-plugin interface.
    /// If it isn't installed, every call quietly answers "no title".
    /// </summary>
    public static class Honorific
    {
        private static DateTime nextCheck = DateTime.MinValue;
        private static bool present;

        public static bool Present
        {
            get
            {
                if (DateTime.UtcNow < nextCheck) return present;
                nextCheck = DateTime.UtcNow.AddSeconds(30);   // installed or removed while playing
                try
                {
                    Plugin.Pi.GetIpcSubscriber<(uint, uint)>("Honorific.ApiVersion").InvokeFunc();
                    present = true;
                }
                catch
                {
                    present = false;
                }
                return present;
            }
        }

        /// <summary>True when Honorific shows a custom title for this character (object table index).</summary>
        public static bool HasTitle(ushort index)
        {
            if (!Present) return false;
            try
            {
                var json = Plugin.Pi.GetIpcSubscriber<int, string>("Honorific.GetCharacterTitle").InvokeFunc(index);
                return !string.IsNullOrWhiteSpace(json) && json.Trim() != "null";
            }
            catch
            {
                return false;
            }
        }
    }

    private static int seenVersion = -1;
    private static int settings;

    /// <summary>Call when a name-plate setting changes, so plates redraw.</summary>
    public static void Bump() => settings++;
    private static DateTime lastRedraw = DateTime.MinValue;

    public static void Init() => Plugin.Plates.OnNamePlateUpdate += OnUpdate;

    public static void Dispose()
    {
        Plugin.Plates.OnNamePlateUpdate -= OnUpdate;
        try { Plugin.Plates.RequestRedraw(); } catch { }   // put the game's own names back
    }

    /// <summary>Once a second from the framework: redraw when new profiles have come in or settings changed.</summary>
    public static void Tick()
    {
        var myPets = Plugin.Session.Me?.Pets.Sum(p => (int)(p.Updated % 100_000)) ?? 0;   // your pets saved or changed
        var v = Plugin.Cache.Version + settings * 100_000 + (Plugin.Session.Current?.Status.V ?? 0) * 7 + myPets * 13
            + (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60 % 10_000) * 1_000_003;   // once a minute, for conditions wearing off
        if (v == seenVersion || DateTime.UtcNow - lastRedraw < TimeSpan.FromSeconds(2))
            return;
        seenVersion = v;
        lastRedraw = DateTime.UtcNow;
        Plugin.Plates.RequestRedraw();
    }

    /// <summary>
    /// Who a minion or chocobo belongs to: the owner-ID field when it's set, else the object-table slot
    /// just before it (the game places a player's minion right after them).
    /// </summary>
    public static Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter? PetOwner(Dalamud.Game.ClientState.Objects.Types.IGameObject go)
    {
        if (go.OwnerId != 0 && go.OwnerId != 0xE0000000 &&
            Plugin.Ot.FirstOrDefault(o => o is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && o.EntityId == go.OwnerId)
                is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter byId)
            return byId;
        if (go.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Companion && go.ObjectIndex > 0)
            return Plugin.Ot[go.ObjectIndex - 1] as Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter;
        return null;
    }

    /// <summary>A minion's or chocobo's plate: its pet profile name (the owner line under it stays the game's).</summary>
    private static void PetPlate(INamePlateUpdateHandler h, Dalamud.Game.ClientState.Objects.Types.IGameObject go)
    {
        try
        {
            var isMinion = go.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Companion;
            var isChocobo = go.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc && go.SubKind == 3;
            if (!isMinion && !isChocobo)
                return;
            if (PetOwner(go) is not { } owner)
                return;

            IEnumerable<Pet> pets;
            var me = Plugin.Ot.LocalPlayer;
            if (me != null && me.GameObjectId == owner.GameObjectId)
            {
                var c = Plugin.Session.Current;
                if (c == null || !Plugin.Config.PlateSelf) return;
                pets = Plugin.Session.Me?.Pets.Where(p => p.CharacterId == c.Id) ?? [];
            }
            else
            {
                var name = owner.Name.TextValue;
                var world = owner.HomeWorld.Value.Name.ExtractText();
                if (Plugin.Config.Ignored.Contains(Configuration.Key(name, world))) return;
                var prof = Plugin.Cache.GetGentle(name, world);
                if (prof is not { Found: true }) return;
                if (Plugin.Config.PlateOnlyIc && prof.Status.Ic != 1) return;
                pets = prof.Pets.Where(p => !p.Hidden);
            }

            var minionId = owner.CurrentMinion?.RowId ?? 0;
            var pet = isChocobo
                ? pets.FirstOrDefault(p => p.Kind == "chocobo")
                : pets.FirstOrDefault(p => p.Kind == "minion" && p.GameId == minionId);
            if (pet == null || pet.Data.Name.Trim() == "")
                return;
            var key = ChatNames.ColourKey(pet.Data.Color);
            h.Name = key == 0
                ? new SeString(new List<Payload> { new TextPayload(pet.Data.Name.Trim()) })
                : new SeString(new List<Payload> { new UIForegroundPayload(key), new TextPayload(pet.Data.Name.Trim()), UIForegroundPayload.UIForegroundOff });
        }
        catch (Exception e)
        {
            Plugin.Log.Debug("Commsphere pet plate: " + e.Message);
        }
    }

    private static void Conditions(List<Payload> parts, List<Aura> auras)
    {
        foreach (var a in auras)
        {
            var k = ChatNames.ColourKey(a.Color != "" ? a.Color : "5FE0C8");
            if (parts.Count > 0) parts.Add(new TextPayload(a == auras[0] ? " \u25C6 " : ", "));
            if (k != 0) parts.Add(new UIForegroundPayload(k));
            parts.Add(new TextPayload(a.Name));
            if (k != 0) parts.Add(UIForegroundPayload.UIForegroundOff);
        }
    }

    private static void OnUpdate(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        Dress(handlers);
        if (!Disguise.On) return;
        foreach (var h in handlers)
            try
            {
                if (h.PlayerCharacter is { } pc && (pc.GameObjectId == Plugin.Ot.LocalPlayer?.GameObjectId || Plugin.Config.Combat.HideEveryone))
                {
                    if (pc.GameObjectId != Plugin.Ot.LocalPlayer?.GameObjectId) Everyone.Add(pc.Name.TextValue, pc.HomeWorld.ValueNullable?.Name.ExtractText());
                    // the title and free company would give you away as easily
                    h.Name = new SeString(new List<Payload> { new TextPayload(Disguise.Of(pc.Name.TextValue) is var hid && hid == pc.Name.TextValue ? "Player" : hid) });
                    h.Title = new SeString(new List<Payload>());
                    h.DisplayTitle = false;
                    h.FreeCompanyTag = new SeString(new List<Payload>());
                }
                else
                {
                    SeString name = h.Name, title = h.Title;
                    if (Disguise.Of(name) is var n && !ReferenceEquals(n, name)) h.Name = n;
                    if (Disguise.Of(title) is var t && !ReferenceEquals(t, title)) h.Title = t;      // "Your Name's minion"
                }
            }
            catch (Exception e) { Plugin.Log.Debug("Commsphere plates: " + e.Message); }
    }

    private static void Dress(IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        var cfg = Plugin.Config;
        if (!cfg.PlateNames && !cfg.PlateTitles)
            return;
        foreach (var h in handlers)
        {
            if (cfg.PlateNames && h.PlayerCharacter == null && h.GameObject is { } go)
            {
                PetPlate(h, go);
                continue;
            }
            if (h.NamePlateKind != NamePlateKind.PlayerCharacter || h.PlayerCharacter is not { } pc)
                continue;
            try
            {
                var name = pc.Name.TextValue;
                var world = pc.HomeWorld.Value.Name.ExtractText();
                Card? card;
                int ic;
                var lfrp = false;
                List<Aura> auras;
                var me = Plugin.Ot.LocalPlayer;
                if (me != null && me.GameObjectId == pc.GameObjectId)
                {
                    if (!cfg.PlateSelf) continue;
                    var c = Plugin.Session.Current;
                    card = c == null ? null : Plugin.Session.CardById(c.ActiveCard);
                    ic = c?.Status.Ic ?? 0;
                    lfrp = c?.Status.Lfrp ?? false;
                    auras = c?.Status.Auras ?? [];
                }
                else
                {
                    if (cfg.Ignored.Contains(Configuration.Key(name, world))) continue;
                    var p = Plugin.Cache.GetGentle(name, world);
                    if (p is not { Found: true }) continue;
                    card = p.Card;
                    ic = p.Status.Ic;
                    lfrp = p.Status.Lfrp;
                    auras = p.Status.Auras;
                }
                if (card == null || (cfg.PlateOnlyIc && ic != 1))
                    continue;

                var ch = card.Characteristics;
                if (cfg.PlateNames)
                {
                    var rp = card.DisplayName(name);
                    var key = ChatNames.ColourKey(ch.NameColor);
                    h.Name = key == 0
                        ? new SeString(new List<Payload> { new TextPayload(rp) })
                        : new SeString(new List<Payload> { new UIForegroundPayload(key), new TextPayload(rp), UIForegroundPayload.UIForegroundOff });
                }
                // Honorific: when it has a custom title for this player, that title stays (unless you chose ours)
                var ours = cfg.PlateTitles && !(cfg.PlateHonorificFirst && Honorific.HasTitle(pc.ObjectIndex));
                auras = cfg.PlateConditions ? auras.Where(a => a.Live).Take(3).ToList() : [];
                if (ours && (ch.Title.Trim() != "" || (lfrp && cfg.PlateLfrp) || auras.Count > 0))
                {
                    // looking for RP: a green "Looking for RP" after the title (or as the title)
                    var parts = new List<Payload>();
                    if (ch.Title.Trim() != "") parts.Add(new TextPayload(ch.Title.Trim()));
                    if (lfrp && cfg.PlateLfrp)
                    {
                        var g = ChatNames.ColourKey("7FE07A");
                        if (parts.Count > 0) parts.Add(new TextPayload(" \u25C6 "));
                        if (g != 0) parts.Add(new UIForegroundPayload(g));
                        parts.Add(new TextPayload("Looking for RP"));
                        if (g != 0) parts.Add(UIForegroundPayload.UIForegroundOff);
                    }
                    // conditions after that, each in its own colour (teal unless they picked one)
                    Conditions(parts, auras);
                    h.Title = new SeString(parts);
                    h.DisplayTitle = true;
                    h.IsPrefixTitle = true;   // above the name, like the game's own prefix titles
                }
                else if (auras.Count > 0)   // the title line is Honorific's (or off): after the name, then
                {
                    var parts = h.Name.Payloads.ToList();
                    Conditions(parts, auras);
                    h.Name = new SeString(parts);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.Debug("Commsphere plates: " + e.Message);
            }
        }
    }
}
