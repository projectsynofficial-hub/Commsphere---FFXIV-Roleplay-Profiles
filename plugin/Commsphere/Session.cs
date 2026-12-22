using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace Commsphere;

/// <summary>Your account, your characters and cards, and the background calls that change them.</summary>
public sealed class Session
{
    private readonly Api api;
    private readonly Configuration config;

    public MeResponse? Me { get; private set; }
    public StartResponse? Pending { get; private set; }
    public bool Busy { get; private set; }
    public string Message { get; private set; } = "";
    public bool MessageIsError { get; private set; }

    public Session(Api api, Configuration config)
    {
        this.api = api;
        this.config = config;
    }

    public void Note(string message, bool error = false)
    {
        Message = message;
        MessageIsError = error;
        if (error) Sfx.Request(Sfx.Kind.Error);
    }

    public bool SignedIn => !string.IsNullOrEmpty(config.Token);

    /// <summary>Name and home world of the character you're logged in as.</summary>
    public static (string Name, string World)? LocalCharacter()
    {
        if (Plugin.Ot.LocalPlayer is not IPlayerCharacter me)
            return null;
        try
        {
            return (me.Name.TextValue, me.HomeWorld.Value.Name.ExtractText());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Your linked character that matches the one you're playing, if it's linked.</summary>
    public MyCharacter? Current
    {
        get
        {
            var local = LocalCharacter();
            if (Me == null || local == null)
                return null;
            return Me.Characters.FirstOrDefault(c =>
                c.Name.Equals(local.Value.Name, StringComparison.OrdinalIgnoreCase) &&
                c.World.Equals(local.Value.World, StringComparison.OrdinalIgnoreCase));
        }
    }

    public Card? CardById(string? id) => id == null ? null : Me?.Cards.FirstOrDefault(c => c.Id == id);

    private void Run(Func<Task> work, string? success = null, Func<Action?>? after = null)
    {
        if (Busy)
            return;
        Busy = true;
        Message = "Working...";
        MessageIsError = false;
        Task.Run(async () =>
        {
            try
            {
                await work();
                Message = success ?? "";
                MessageIsError = false;
                if (success != null) Sfx.Request(Sfx.Kind.Confirm);   // something got done: saved, posted, uploaded...
            }
            catch (ApiException e)
            {
                Message = e.Message;
                MessageIsError = true;
                Sfx.Request(Sfx.Kind.Error);
            }
            catch (Exception e)
            {
                Plugin.Log.Error(e, "Commsphere request failed");
                Message = "Something went wrong. Details are in /xllog.";
                MessageIsError = true;
                Sfx.Request(Sfx.Kind.Error);
            }
            finally
            {
                Busy = false;
            }
            // follow-ups run once Busy is clear, so they can start their own requests
            var next = after?.Invoke();
            if (next != null)
                await Plugin.Framework.RunOnFrameworkThread(next);
        });
    }

    public void Refresh() => Run(async () => Me = await api.Me(), "Up to date.");

    public void StartLink(string lodestone)
    {
        var local = LocalCharacter();
        if (local == null)
        {
            Message = "Log in to a character first.";
            MessageIsError = true;
            Sfx.Request(Sfx.Kind.Error);
            return;
        }
        Run(async () => Pending = await api.Start(local.Value.Name, local.Value.World, lodestone.Trim()),
            "Code ready. Put it in your Lodestone profile, then press Verify.");
    }

    public void Verify() => Run(async () =>
    {
        if (Pending == null)
            throw new ApiException("Get a code first.");
        var res = await api.Verify(Pending.LodestoneId);
        if (!string.IsNullOrEmpty(res.Token))
        {
            config.Token = res.Token;
            config.Save();
        }
        Me = res;
        Pending = null;
        Plugin.Cache.Forget();
    }, "Linked! You can remove the code from your Lodestone profile now.");

    public void SaveStatus(MyCharacter c, int ic, int pstatus, string currently, string ooc) => Run(async () =>
    {
        await api.UpdateCharacter(c.Id, new { ic, pstatus, currently, ooc });
        Me = await api.Me();
        Plugin.Cache.Forget();
    }, ic == 1 ? "In character." : "Out of character.");

    public void SetListed(MyCharacter c, bool listed) => Run(async () =>
    {
        await api.UpdateCharacter(c.Id, new { listed });
        Me = await api.Me();
    }, listed ? "Listed in the Directory." : "Hidden from the Directory.");

    public void Wear(MyCharacter c, string? cardId) => Run(async () =>
    {
        await api.UpdateCharacter(c.Id, new { activeCard = cardId ?? "" });
        Me = await api.Me();
        Plugin.Cache.Forget();
    }, cardId == null ? "No profile shown." : "This character now uses that profile.");

    public void NewCard(string label, Action<Card> created) => Run(async () =>
    {
        var card = await api.CreateCard(new Card { Label = label });
        Me = await api.Me();
        created(card);
    }, "Profile created.");

    public void SaveCard(Card card) => Run(async () =>
    {
        await api.SaveCard(card);
        Me = await api.Me();
        Plugin.Cache.Forget();
    }, "Saved.");

    public void DeleteCard(string id) => Run(async () =>
    {
        await api.DeleteCard(id);
        Me = await api.Me();
        Plugin.Cache.Forget();
    }, "Profile deleted.");

    public void DuplicateCard(Card card, Action<Card> created) => Run(async () =>
    {
        var copy = card.Clone();
        copy.Label = (card.Label + " copy").Trim();
        var made = await api.CreateCard(copy);
        Me = await api.Me();
        created(made);
    }, "Profile duplicated.");

    private const string ExportPrefix = "COMMSPHERE1:";

    /// <summary>A Sphere Card as a line of text you can paste to a friend or keep as a backup.</summary>
    public static string Export(Card card)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new { card.Label, card.Characteristics, card.About, card.Misc }, Json.Options);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize))
            gz.Write(json);
        return ExportPrefix + Convert.ToBase64String(ms.ToArray());
    }

    public void Import(string text, Action<Card> created)
    {
        Card parsed;
        try
        {
            text = text.Trim();
            if (!text.StartsWith(ExportPrefix))
                throw new FormatException();
            using var gz = new GZipStream(new MemoryStream(Convert.FromBase64String(text[ExportPrefix.Length..])), CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            gz.CopyTo(outMs);
            parsed = JsonSerializer.Deserialize<Card>(outMs.ToArray(), Json.Options) ?? throw new FormatException();
        }
        catch
        {
            Message = "That doesn't look like a Commsphere profile code.";
            MessageIsError = true;
            Sfx.Request(Sfx.Kind.Error);
            return;
        }

        Run(async () =>
        {
            parsed.Label = string.IsNullOrWhiteSpace(parsed.Label) ? "Imported profile" : parsed.Label;
            var made = await api.CreateCard(parsed);
            Me = await api.Me();
            created(made);
        }, "Profile imported.");
    }

    public void RefreshPortrait(MyCharacter c) => Run(async () =>
    {
        await api.RefreshPortrait(c.Id);
        Me = await api.Me();
        Plugin.Cache.Forget();
    }, "Portrait refreshed from the Lodestone.");

    public void Report(string name, string world, string? cardId, string reason, string? postId = null, string? teamId = null, long? pfId = null) => Run(async () =>
    {
        await api.Report(name, world, cardId, reason, postId, teamId, pfId);
    }, "Report sent. Thank you.");

    /// <summary>Runs a server call and hands its result back on the game's thread.</summary>
    public void Act<T>(Func<Api, Task<T>> call, Action<T>? done, string? success = null, int tries = 0)
    {
        if (Busy)
        {
            // another request is running: try again shortly instead of dropping this one
            if (tries < 20)
                _ = Task.Delay(300).ContinueWith(_ => Plugin.Framework.RunOnFrameworkThread(() => Act(call, done, success, tries + 1)));
            return;
        }
        var ok = false;
        T result = default!;
        Run(async () =>
        {
            result = await call(api);
            ok = true;
        }, success, () => ok && done != null ? () => done(result) : null);
    }

    /// <summary>Hide or show several of your characters in the Directory at once.</summary>
    public void SetListedAll(IEnumerable<MyCharacter> chars, bool listed) => Run(async () =>
    {
        foreach (var c in chars)
            await api.UpdateCharacter(c.Id, new { listed });
        Me = await api.Me();
    }, listed ? "Listed in the Directory." : "Hidden from the Directory.");

    public void SavePost(string? id, PostDraft d, Action<BoardPost> done) => Run(async () =>
    {
        var p = id == null ? await api.CreatePost(d) : await api.UpdatePost(id, d);
        await Plugin.Framework.RunOnFrameworkThread(() => done(p));
    }, id == null ? "Posted to the board." : "Post updated.");

    public void DeletePost(string id, Action done) => Run(async () =>
    {
        await api.DeletePost(id);
        await Plugin.Framework.RunOnFrameworkThread(done);
    }, "Post taken down.");

    public void BumpPost(string id, Action done) => Run(async () =>
    {
        await api.BumpPost(id);
        await Plugin.Framework.RunOnFrameworkThread(done);
    }, "Bumped to the top.");

    public void Unlink(MyCharacter c) => Run(async () =>
    {
        await api.RemoveCharacter(c.Id);
        Me = await api.Me();
        Plugin.Cache.Forget();
    }, "Character removed from Commsphere.");

    public void SignOut()
    {
        config.Token = "";
        config.Save();
        Me = null;
        Pending = null;
        Message = "Signed out on this PC. Link a character again to sign back in.";
        MessageIsError = false;
    }

    public void DeleteAccount() => Run(async () =>
    {
        await api.DeleteAccount();
        config.Token = "";
        config.Save();
        Me = null;
        Plugin.Cache.Forget();
    }, "Your Commsphere account and all its profiles are deleted.");
}

/// <summary>Other players' profiles, fetched on demand and kept for a couple of minutes.</summary>
public sealed class ProfileCache
{
    private sealed class Entry
    {
        public PublicProfile? Profile;
        public DateTime Fetched;
        public bool Loading;
    }

    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2);
    private readonly Api api;
    private readonly Dictionary<string, Entry> entries = new();
    private readonly object gate = new();

    public ProfileCache(Api api) => this.api = api;

    private static string Key(string name, string world) => $"{name}@{world}".ToLowerInvariant();

    /// <summary>Adds a player to Tuned In (kept only on this PC).</summary>
    private static void Remember(PublicProfile p)
    {
        var cfg = Plugin.Config;
        var key = Configuration.Key(p.Name, p.World);
        cfg.Directory[key] = new SeenPlayer
        {
            Name = p.Name, World = p.World,
            Display = p.Card?.DisplayName(p.Name) ?? p.Name,
            Title = p.Card?.Characteristics.FullTitle ?? "",
            LastSeen = DateTime.UtcNow,
        };

        var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, cfg.DirectoryKeepDays));
        foreach (var old in cfg.Directory.Where(kv => kv.Value.LastSeen < cutoff && !cfg.Notes.ContainsKey(kv.Key) && !cfg.Channels.ContainsKey(kv.Key)).Select(kv => kv.Key).ToList())
            cfg.Directory.Remove(old);
        cfg.Save();
    }

    public void Forget()
    {
        lock (gate)
            entries.Clear();
    }

    private readonly Queue<DateTime> gentle = new();

    /// <summary>Goes up whenever a profile arrives (name plates redraw on change).</summary>
    public int Version;

    /// <summary>
    /// For chat and name tags: what we have, fetching only people never looked up (or not for 15 minutes),
    /// at most 20 new lookups a minute, so a busy chat can't flood the server.
    /// </summary>
    public PublicProfile? GetGentle(string name, string world)
    {
        lock (gate)
        {
            if (entries.TryGetValue(Key(name, world), out var e) && (e.Loading || DateTime.UtcNow - e.Fetched < TimeSpan.FromMinutes(15)))
                return e.Profile;
            while (gentle.Count > 0 && DateTime.UtcNow - gentle.Peek() > TimeSpan.FromMinutes(1)) gentle.Dequeue();
            if (gentle.Count >= 20)
                return e?.Profile;
            gentle.Enqueue(DateTime.UtcNow);
        }
        return Get(name, world);
    }

    /// <summary>Returns what we have (may be null) and starts a fetch if it's missing or old.</summary>
    public PublicProfile? Get(string name, string world)
    {
        Entry entry;
        lock (gate)
        {
            if (!entries.TryGetValue(Key(name, world), out entry!))
            {
                entry = new Entry();
                entries[Key(name, world)] = entry;
            }

            if (entry.Loading || DateTime.UtcNow - entry.Fetched < Fresh)
                return entry.Profile;

            entry.Loading = true;
        }

        Task.Run(async () =>
        {
            try
            {
                var p = await api.Profile(name, world);
                lock (gate)
                    entry.Profile = p;
                if (p.Found) Interlocked.Increment(ref Version);
                if (p.Found)
                    _ = Plugin.Framework.RunOnFrameworkThread(() => Remember(p));
            }
            catch (Exception e)
            {
                Plugin.Log.Debug($"Commsphere: profile lookup for {name}@{world} failed: {e.Message}");
            }
            finally
            {
                lock (gate)
                {
                    entry.Fetched = DateTime.UtcNow;
                    entry.Loading = false;
                }
            }
        });

        return entry.Profile;
    }
}
