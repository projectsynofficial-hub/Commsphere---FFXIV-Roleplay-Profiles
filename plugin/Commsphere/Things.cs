using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using Lumina.Excel.Sheets;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Commsphere;

/// <summary>Something to look at in the world: it's put down, turned and raised just as a character is.</summary>
public class QuestThing : QuestFoe
{
    public string Look { get; set; } = "glint";  // glint, none (it's there already), f/y a furnishing's model, e a piece of scenery
    public string Verb { get; set; } = "";       // what clicking it's called
    public string Act { get; set; } = "search";
    public int Seconds { get; set; } = 3;
    public string Text { get; set; } = "";       // what they find, a line at a time
    public bool Extra { get; set; }              // only there to be looked at: it doesn't count
}

/// <summary>
/// What a quest has lying about. They're made by this game's own means and on this screen only, like the enemies a quest brings,
/// and clicked the way the game's own are: walk up, click, and your character looks it over.
/// </summary>
public static unsafe class Things
{
    private const int Most = 16;
    private const float Reach = 5.5f;

    public static readonly (string Act, string Name, ushort Start, ushort Loop, ushort End)[] Acts =
    [
        ("search", "Search the ground", 181, 182, 183), ("touch", "Reach out", 172, 173, 174), ("look", "Look it over", 175, 176, 177), ("open", "Open a chest", 209, 0, 0), ("pick", "Pick it up", 5735, 0, 0), ("none", "Stand still", 0, 0, 0),
    ];

    private sealed record Part(string Path, bool Glow, Matrix4x4 At);
    private sealed class Placed
    {
        public required QuestThing Who;
        public string Mark = "";
        public readonly List<(nint At, bool Glow, Part Of)> Made = [];
        public int Ages;
        public DateTime Next;
        public bool Lit, Told;
    }

    private static readonly List<Placed> here = [];
    private static List<QuestThing> want = [];
    private static DateTime next, nextWant;

    // ---------- which ones ----------

    private static (StepGoal? Goal, string Mark, QuestThing Is) only = (null, "", new());
    /// <summary>A search with nothing put down has a glint where the place is.</summary>
    public static List<QuestThing> Of(QuestStep s)
    {
        if (s.Goal is not { Kind: "search", Territory: > 0 } g || s.Things.Any(t => !t.Extra)) return s.Things;
        var mark = $"{g.Territory}{g.X}{g.Y}{g.Z}{g.Seconds}";
        if (only.Goal != g || only.Mark != mark) only = (g, mark, new QuestThing { T = g.Territory, X = g.X, Y = g.Y, Z = g.Z, Seconds = g.Seconds });
        return [.. s.Things, only.Is];
    }
    /// <summary>Everything that counts, and how many of them it takes.</summary>
    public static (List<int> Which, int Need) Goal(QuestStep s)
    {
        var all = Of(s).Select((t, i) => (t, i)).Where(x => !x.t.Extra && x.t.T > 0).Select(x => x.i).ToList();
        return (all, s.Find > 0 ? Math.Min(s.Find, all.Count) : all.Count);
    }

    /// <summary>The nearest one still to be found, for the pointer.</summary>
    public static QuestThing? Aim(QuestProgress p, QuestStep s, Vector3 me)
    {
        if (s.Goal?.Kind != "search") return null;
        var of = Of(s);
        var found = Encounters.Found(p);
        return Goal(s).Which.Where(i => !found.Contains(i)).Select(i => of[i]).OrderBy(t => t.T == Plugin.Cs.TerritoryType ? Vector2.Distance(new(t.X, t.Z), new(me.X, me.Z)) : 99999).FirstOrDefault();
    }

    private static List<QuestThing> Wanted(Vector3 me)
    {
        var edit = Following.Test == null && !CombatStage.Busy ? UI.MainWindow.Editing : null;
        IEnumerable<QuestThing> all;
        if (edit != null) all = Of(edit);
        else if (Following.Now is { } p && Following.Step is { } s) { var f = Encounters.Found(p); all = Of(s).Where((_, i) => !f.Contains(i)); }
        else all = [];
        if (Stand.Hand is QuestThing h) all = all.Append(h).Distinct();
        return all.Where(t => t.T == Plugin.Cs.TerritoryType && Vector2.Distance(new(t.X, t.Z), new(me.X, me.Z)) < 80).OrderBy(t => Vector2.Distance(new(t.X, t.Z), new(me.X, me.Z))).Take(Most).ToList();
    }

    public static Vector3 Spot(QuestThing t, float near) => (t.Y != 0 ? new Vector3(t.X, t.Y, t.Z) : Puppets.Floor(new Vector3(t.X, 0, t.Z), near)) + new Vector3(0, t.Lift, 0);

    // ---------- every frame ----------

    public static void Frame()
    {
        if (!Plugin.Cs.IsLoggedIn || Plugin.Ot.LocalPlayer is not { } me || Plugin.Cond[ConditionFlag.BetweenAreas] || Plugin.Cond[ConditionFlag.BetweenAreas51] || Plugin.Cs.IsGPosing || CombatStage.Busy || Plugin.Cond[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Cond[ConditionFlag.WatchingCutscene])
        {
            Stop();
            if (here.Count > 0) Clear();
            nextWant = default;
            want = [];
            return;
        }
        Doing(me.Position);
        if (DateTime.UtcNow > nextWant || Stand.Hand is QuestThing) { nextWant = DateTime.UtcNow.AddMilliseconds(250); want = Wanted(me.Position); }
        foreach (var v in here.ToArray())
        {
            if (!want.Contains(v.Who) || v.Mark != Shape(v.Who)) { Remove(v); continue; }
            Put(v, me.Position.Y);
        }
        if (Trying && DateTime.UtcNow > tryEnds) Tried();
        if (off || DateTime.UtcNow < next || want.FirstOrDefault(t => here.All(v => v.Who != t)) is not { } w) return;
        next = DateTime.UtcNow.AddSeconds(0.15);
        var made = new Placed { Who = w, Mark = Shape(w) };
        here.Add(made);
        if (w.Look != "none") Make(made);
    }

    private static string Shape(QuestThing t) => t.Look;

    private static void Make(Placed v)
    {
        if (Parts(v.Who.Look) is not { Count: > 0 } parts) return;
        if (!proved && !Trying) Try();
        foreach (var part in parts)
            try
            {
                var o = part.Glow ? (DrawObject*)VfxObject.Create(part.Path, "Client.System.Scheduler.Instance.VfxObject") : (DrawObject*)BgObject.Create(part.Path, "Client.System.Scheduler.Instance.BgObject");
                if (o == null) continue;
                v.Made.Add(((nint)o, part.Glow, part));
            }
            catch (Exception e) { off = true; Plugin.Log.Warning(e, "Commsphere quest: objects can't be put in the world"); return; }
        v.Next = default;
        Plugin.Log.Information($"Commsphere quest: put down {v.Who.Look}: {string.Join(", ", parts.Select(p => p.Path))}");
    }

    private static void Put(Placed v, float near)
    {
        if (v.Made.Count == 0 || DateTime.UtcNow < v.Next) return;
        // it takes a moment for a model to be read in, and it's only then that it can be put in its place
        v.Next = DateTime.UtcNow.AddSeconds(Stand.Hand == v.Who || UI.MainWindow.Editing != null ? 0 : ++v.Ages < 40 ? 0.1 : 2);
        var t = v.Who;
        var world = Matrix4x4.CreateScale(t.Size) * Matrix4x4.CreateRotationY(t.Yaw) * Matrix4x4.CreateTranslation(Spot(t, near));
        foreach (var (at, glow, part) in v.Made)
        {
            if (!Matrix4x4.Decompose(part.At * world, out var size, out var turn, out var pos)) continue;
            var o = (DrawObject*)at;
            var moved = Vector3.DistanceSquared(o->Position, pos) > 0.00001f || Vector3.DistanceSquared(o->Scale, size) > 0.00001f || MathF.Abs(Quaternion.Dot(o->Rotation, turn)) < 0.99999f;
            if (!moved && v.Ages > 40 && !glow) continue;
            // an effect only starts once it's been told to run, and neither kind is drawn until the game's worked out whether it's in view
            if (glow && (!v.Lit || ((VfxObject*)o)->VfxResourceInstance == null && v.Ages % 10 == 0)) { ((VfxObject*)o)->SomeFlags &= 0xF7; ((VfxObject*)o)->Update(0); }
            (o->Position, o->Rotation, o->Scale) = (pos, turn, size);
            o->IsVisible = true;
            if (!glow && (((BgObject*)o)->ModelResourceHandle == null || !Ready((BgObject*)o))) continue;
            o->NotifyTransformChanged();
            if (!glow) o->UpdateTransforms(false);
            o->UpdateCulling();
        }
        v.Lit = true;
        if (!v.Told && v.Ages > 30)
        {
            v.Told = true;
            Plugin.Log.Information($"Commsphere quest: {t.Look} at {Spot(t, near):0.0}: {string.Join(", ", v.Made.Select(m => m.Glow ? $"effect {(((VfxObject*)m.At)->VfxResourceInstance != null ? "running" : "not running")}" : $"model {(((BgObject*)m.At)->ModelResourceHandle != null ? ((int)((BgObject*)m.At)->ModelResourceHandle->LoadState).ToString() : "missing")}"))}");
        }
    }

    private static bool Ready(BgObject* o) => (int)o->ModelResourceHandle->LoadState == 7;

    private static void Remove(Placed v)
    {
        here.Remove(v);
        foreach (var (at, _, _) in v.Made)
            try { var o = (DrawObject*)at; o->CleanupRender(); o->Dtor(1); } catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest: an object wouldn't go"); }
        v.Made.Clear();
    }

    public static void Clear() { foreach (var v in here.ToArray()) Remove(v); }

    public static void Dispose() { Stop(); Clear(); if (Trying) Tried(); }

    // ---------- the first time ----------

    // if making one ever takes the game down with it, it isn't tried again: there's a note while the first is being made, and
    // it's only still there next time if nobody lived to take it away
    private static bool off, proved, looked;
    private static DateTime tryEnds;
    private static bool Trying => tryEnds != default;
    private static string Note => Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "trying objects.txt");
    public static void Init()
    {
        if (looked) return;
        looked = true;
        try { if (File.Exists(Note)) { off = true; Plugin.Log.Warning("Commsphere quest: the game closed the last time an object was put in the world, so they're marked instead. Delete \"trying objects.txt\" to try again."); } } catch { }
    }
    private static void Try() { tryEnds = DateTime.UtcNow.AddSeconds(8); try { File.WriteAllText(Note, "An object's being put in the world for the first time."); } catch { } }
    private static void Tried() { (tryEnds, proved) = (default, true); try { File.Delete(Note); } catch { } }

    // ---------- what they're made of ----------

    private static readonly Dictionary<string, List<Part>> shapes = [];
    private static List<Part>? Parts(string look)
    {
        if (shapes.TryGetValue(look, out var had)) return had;
        if (look == "glint" && Glint == null) { Catalogue(); return null; }
        var path = PathOf(look);
        var list = new List<Part>();
        try { if (path != "") Read(path, Matrix4x4.Identity, list, 0); } catch (Exception e) { Plugin.Log.Information($"Commsphere quest: {look} ({path}): {e.Message}"); }
        return shapes[look] = list;
    }

    private static string PathOf(string look)
    {
        if (look == "glint") return Glint ?? "";
        if (look.Length < 2 || !uint.TryParse(look[1..], out var n)) return "";
        return look[0] switch
        {
            'f' => $"bgcommon/hou/indoor/general/{n:D4}/asset/fun_b0_m{n:D4}.sgb",
            'y' => $"bgcommon/hou/outdoor/general/{n:D4}/asset/gar_b0_m{n:D4}.sgb",
            'e' => Plugin.Dm.GetExcelSheet<ExportedSG>().TryGetRow(n, out var r) ? r.SgbPath.ExtractText() : "",
            _ => "",
        };
    }

    private static void Read(string path, Matrix4x4 at, List<Part> list, int deep)
    {
        if (deep > 3 || list.Count >= 14 || Plugin.Dm.GetFile<SgbFile>(path) is not { } f) return;
        foreach (var g in f.LayerGroups)
            foreach (var l in g.Layers)
                foreach (var i in l.InstanceObjects)
                {
                    if (list.Count >= 14) return;
                    var (t, r, s) = (i.Transform.Translation, i.Transform.Rotation, i.Transform.Scale);
                    var m = Matrix4x4.CreateScale(s.X, s.Y, s.Z) * Matrix4x4.CreateRotationX(r.X) * Matrix4x4.CreateRotationY(r.Y) * Matrix4x4.CreateRotationZ(r.Z) * Matrix4x4.CreateTranslation(t.X, t.Y, t.Z) * at;
                    switch (i.Object)
                    {
                        case LayerCommon.BGInstanceObject b when b.AssetPath.EndsWith(".mdl") && Plugin.Dm.FileExists(b.AssetPath): list.Add(new(b.AssetPath, false, m)); break;
                        case LayerCommon.VFXInstanceObject v when v.AssetPath.EndsWith(".avfx") && Plugin.Dm.FileExists(v.AssetPath): list.Add(new(v.AssetPath, true, m)); break;
                        case LayerCommon.SharedGroupInstanceObject n when n.AssetPath.EndsWith(".sgb"): Read(n.AssetPath, m, list, deep + 1); break;
                    }
                }
    }

    /// <summary>The glint this game's own quests put on something to look at: it's whatever theirs use most that's nothing but light.</summary>
    private static string? Glint;

    // ---------- what there is to pick from ----------

    public sealed record Entry(string Name, string Look, string Group);
    private static volatile List<Entry>? all;
    private static bool reading;

    /// <summary>Everything with a name that can be stood somewhere. Read off to one side: null until then.</summary>
    public static List<Entry>? Catalogue()
    {
        if (all != null || reading) return all;
        reading = true;
        Task.Run(() =>
        {
            var list = new List<Entry>();
            try
            {
                foreach (var h in Plugin.Dm.GetExcelSheet<HousingFurniture>())
                    if (h.ModelKey > 0 && h.Item.ValueNullable?.Name.ExtractText() is { Length: > 0 } n) list.Add(new(n, $"f{h.ModelKey}", "Furnishings"));
                foreach (var h in Plugin.Dm.GetExcelSheet<HousingYardObject>())
                    if (h.ModelKey > 0 && h.Item.ValueNullable?.Name.ExtractText() is { Length: > 0 } n) list.Add(new(n, $"y{h.ModelKey}", "Outdoor furnishings"));
                var names = Plugin.Dm.GetExcelSheet<EObjName>();
                var used = new Dictionary<uint, int>();
                var solid = new Dictionary<uint, bool>();
                foreach (var o in Plugin.Dm.GetExcelSheet<EObj>())
                {
                    if (o.SgbPath.RowId == 0) continue;
                    used[o.SgbPath.RowId] = used.GetValueOrDefault(o.SgbPath.RowId) + 1;
                    // a lot of what quests have you look at is only a sparkle over something that's part of the scenery
                    if (!solid.TryGetValue(o.SgbPath.RowId, out var there))
                    {
                        var made = new List<Part>();
                        try { if (PathOf($"e{o.SgbPath.RowId}") is { Length: > 0 } sg) Read(sg, Matrix4x4.Identity, made, 0); } catch { }
                        solid[o.SgbPath.RowId] = there = made.Any(m => !m.Glow);
                    }
                    if (there && names.TryGetRow(o.RowId, out var nm) && nm.Singular.ExtractText() is { Length: > 1 } s) list.Add(new(char.ToUpper(s[0]) + s[1..], $"e{o.SgbPath.RowId}", "From quests"));
                }
                list = list.DistinctBy(e => (e.Name, e.Look)).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                foreach (var (id, _) in used.OrderByDescending(u => u.Value).Take(40))
                {
                    var parts = new List<Part>();
                    var path = PathOf($"e{id}");
                    try { if (path != "") Read(path, Matrix4x4.Identity, parts, 0); } catch { continue; }
                    if (parts.Count == 0 || parts.Any(p => !p.Glow)) continue;
                    Glint = path;
                    Plugin.Log.Information($"Commsphere quest: the glint is {path}, {parts[0].Path}");
                    break;
                }
            }
            catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest: the list of objects"); }
            Glint ??= "";
            all = list;
        });
        return null;
    }

    // ---------- looking at one ----------

    private static QuestThing? doing;
    private static DateTime began;
    private static Vector3 stood;
    private static ushort end;
    public static QuestThing? Doing_ => doing;
    public static double Done => doing is { Seconds: > 0 } d ? Math.Clamp((DateTime.UtcNow - began).TotalSeconds / d.Seconds, 0, 1) : 0;
    public static string Says { get; private set; } = "";
    private static DateTime saysTill;

    /// <summary>What there is to click right now, and where it is.</summary>
    public static IEnumerable<(QuestThing Who, Vector3 At, float Far)> Near()
    {
        if (Plugin.Ot.LocalPlayer is not { } me || Following.Now == null || UI.MainWindow.Editing != null && Following.Test == null || Stand.Hand != null || CombatStage.Busy || Cast.Engaged || Plugin.Talk.IsOpen) return [];
        return want.Where(t => t != doing).Select(t => (t, Spot(t, me.Position.Y))).Select(x => (x.t, x.Item2, Vector3.Distance(x.Item2, me.Position))).Where(x => x.Item3 < 22);
    }
    /// <summary>There's nothing of the game's to see there, so it's drawn.</summary>
    public static bool Bare(QuestThing t) => t.Look is "none" or "glint" || Parts(t.Look) is { } parts && parts.All(p => p.Glow) || here.FirstOrDefault(v => v.Who == t) is not { Made.Count: > 0 };

    private static void Tell(string s) { Says = s; saysTill = DateTime.UtcNow.AddSeconds(2.5); Sfx.Request(Sfx.Kind.Error); }

    public static void Click(QuestThing t)
    {
        if (Plugin.Ot.LocalPlayer is not { } me || doing != null || Following.Now is not { } p) return;
        var at = Spot(t, me.Position.Y);
        if (Plugin.Cond[ConditionFlag.Mounted] || Plugin.Cond[ConditionFlag.InFlight]) { Tell("Get off your mount first."); return; }
        if (Vector2.Distance(new(at.X, at.Z), new(me.Position.X, me.Position.Z)) > Reach + (t.Size > 1.5f ? t.Size : 0)) { Tell("You're too far away."); return; }
        if (!t.Extra && Encounters.Holds(p)) { Tell("There are enemies about."); Encounters.Rouse(); return; }
        if (Plugin.Cond[ConditionFlag.InCombat] || Plugin.Cond[ConditionFlag.Occupied] || Plugin.Cond[ConditionFlag.Casting] || Plugin.Cond[ConditionFlag.Jumping]) return;
        (doing, began, stood) = (t, DateTime.UtcNow, me.Position);
        var c = (Character*)me.Address;
        if (Vector2.Distance(new(at.X, at.Z), new(me.Position.X, me.Position.Z)) > 0.4f) ((GameObj*)c)->SetRotation(MathF.Atan2(at.X - me.Position.X, at.Z - me.Position.Z));
        var a = Acts.FirstOrDefault(a => a.Act == t.Act);
        end = a.End;
        act = a.Start > 0 ? a : default;
        (played, held, drew) = (false, false, c->IsWeaponDrawn);
        if (drew) RpTag.Send("/battlemode off");      // they can't kneel and search with a weapon out
        Sfx.Request(Sfx.Kind.Confirm);
    }

    private static void Stop()
    {
        if (doing == null) return;
        doing = null;
        if (Plugin.Ot.LocalPlayer is { Address: not 0 } me)
        {
            var c = (Character*)me.Address;
            if (held)
            {
                c->Timeline.BaseOverride = oldBase;
                if (c->Mode == CharacterModes.AnimLock) { c->Mode = oldMode; c->ModeParam = oldParam; }
            }
            if (played) c->Timeline.TimelineSequencer.PlayTimeline(end > 0 && Vector3.Distance(me.Position, stood) < 0.3f ? end : (ushort)3);
        }
        (end, act, played, held) = (0, default, false, false);
    }

    private static (string Act, string Name, ushort Start, ushort Loop, ushort End) act;
    private static bool played, held, drew;
    private static DateTime playedAt;
    private static CharacterModes oldMode;
    private static byte oldParam;
    private static ushort oldBase;

    /// <summary>
    /// Down they go, and there they stay until it's done. Played by itself the game has them standing again a moment later, so
    /// the pose is held the way an emote's is.
    /// </summary>
    private static void Pose(double since)
    {
        if (act.Start == 0 || Plugin.Ot.LocalPlayer is not { Address: not 0 } me) return;
        var c = (Character*)me.Address;
        var s = &c->Timeline.TimelineSequencer;
        if (!played)
        {
            if (drew && (c->IsWeaponDrawn && since < 2 || since < 0.9)) return;
            (played, playedAt) = (true, DateTime.UtcNow);
            began = playedAt;                    // the time it takes starts with this, not with putting a weapon away
            if (!held && c->Mode == CharacterModes.Normal)
            {
                (held, oldMode, oldParam, oldBase) = (true, c->Mode, c->ModeParam, c->Timeline.BaseOverride);
                c->Mode = CharacterModes.AnimLock;
                c->ModeParam = 0;
            }
            s->PlayTimeline(act.Start);
            return;
        }
        if (act.Loop == 0 || !held || c->Timeline.BaseOverride == act.Loop) return;
        var still = s->GetSlotTimeline(0) == act.Start || s->GetSlotTimeline(1) == act.Start;
        var up = (DateTime.UtcNow - playedAt).TotalSeconds;
        var len = AnimationFile.For(act.Start, me.ObjectIndex)?.Length is > 0.2f and var l ? l : 0.8f;
        if (up < 0.2 || still && up < len - 0.05) return;
        c->Timeline.BaseOverride = act.Loop;
        s->PlayTimeline(act.Loop);
    }

    private static void Doing(Vector3 me)
    {
        if (Says != "" && DateTime.UtcNow > saysTill) Says = "";
        if (doing is not { } t) return;
        if (Following.Now is not { } p || Following.Step is not { } s || Of(s).IndexOf(t) is not (>= 0 and var i)) { Stop(); return; }
        if (Vector3.Distance(me, stood) > 0.3f || Plugin.Cond[ConditionFlag.Mounted]) { Stop(); return; }
        Pose((DateTime.UtcNow - began).TotalSeconds);
        if (act.Start > 0 && !played) return;
        if ((DateTime.UtcNow - began).TotalSeconds < Math.Max(0.4, t.Seconds)) return;
        Stop();
        foreach (var line in t.Text.Split('\n')) Subtitles.Say("", Workshop.Fill(line), t.Name);
        var found = Encounters.Found(p);
        if (t.Extra) return;                      // it can be looked at as often as they like
        if (!found.Contains(i)) found.Add(i);
        nextWant = default;
        var (which, need) = Goal(s);
        var n = which.Count(found.Contains);
        if (s.Goal?.Kind == "search" && n >= need) { Workshop.Advance(p, p.Step + 1); return; }
        if (!p.Test) Plugin.Config.Save();
        Sfx.Request(Sfx.Kind.Confirm);
        if (s.Goal?.Kind == "search") Subtitles.Say("", $"{n} of {need} found.", "");
    }
}
