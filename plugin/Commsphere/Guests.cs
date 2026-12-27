using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using ActionRow = Lumina.Excel.Sheets.Action;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Commsphere;

/// <summary>Who a class's summons bring, and what they do when they come. All of it is the game's own: its pets, their models and their attacks.</summary>
public static class Guests
{
    /// <summary>One of the game's pets: which it is, the attack it makes, and how big it's drawn if not at its own size.</summary>
    public sealed record Guest(uint Base, uint Attack, float Size = 0);

    private static readonly Dictionary<uint, Guest> all = new()
    {
        // Carbuncle, and in its three gems: Glittering Ruby, Topaz and Emerald
        [25798] = new(13498, 25845), [25802] = new(13499, 25843), [25803] = new(13500, 25844), [25804] = new(13501, 25845),
        // the egis, with Inferno, Earthen Fury and Aerial Blast, and the primals they grow into
        [25805] = new(13502, 25849), [25806] = new(13503, 25850), [25807] = new(13504, 25851),
        [25838] = new(13505, 25852, 0.5f), [25839] = new(13507, 25853, 0.66f), [25840] = new(13506, 25854, 0.66f),
        // Bahamut's Wyrmwave and Akh Morn
        [7427] = new(6982, 7428, 0.2f), [7429] = new(6982, 7449, 0.2f),
        // a scholar's faerie and Seraph, and a machinist's queen
        [17215] = new(1008, 802), [16545] = new(10487, 16551), [16501] = new(10490, 16504), [16502] = new(10490, 16503),
    };

    public static Guest? For(uint action) => all.GetValueOrDefault(action);

    /// <summary>The actions that call somebody up, which go in the Summon menu. Orders to whoever's already there aren't among them.</summary>
    public static bool Summons(uint action) => action is 25798 or 7427 or 25831 or 36992 or 17215 or 16545 || Gems.Gem(action) > 0;

    /// <summary>Who's called, without the "Summon" in front: the menu already says that.</summary>
    public static string NameOf(string move) => move.StartsWith("Summon ", StringComparison.OrdinalIgnoreCase) && move.Length > 8 ? move[7..] : move;
}

public static unsafe partial class CombatStage
{
    // ---------- whoever's been called up ----------

    // They're made here and only here: the game's own way of putting a character on this screen, which nobody else sees and the
    // server never hears of. Each goes as soon as it's done, and all of them when the battle ends.

    private sealed class Visitor(ushort slot, nint address, ulong id, Guests.Guest who)
    {
        public readonly ushort Slot = slot;
        public readonly nint Address = address;
        public readonly Guests.Guest Who = who;
        public readonly Actor Body = new(address, id);
        public Vector3 Spot;
        public float Seen, Want;            // how solid it is, and is going to be
        public bool Drawn, Asked, Busy, Going, Walks;
        public readonly DateTime Came = DateTime.UtcNow;
    }

    private static readonly List<Visitor> visitors = [];
    private static readonly Dictionary<Fighter, Visitor> company = [];      // the ones who stay
    private static bool noVisitors;

    private static Visitor? Invite(Guests.Guest who, Vector3 spot, float yaw)
    {
        if (noVisitors || Plugin.Cs.IsGPosing) return null;
        try
        {
            var com = ClientObjectManager.Instance();
            if (com == null) return null;
            var slot = com->CreateBattleCharacter();
            if (slot >= 0xFFFF) { Plugin.Log.Information("Commsphere battle: no room for anyone to be called up"); return null; }
            var c = com->GetObjectByIndex((ushort)slot);
            if (c == null) return null;
            var o = (GameObj*)c;
            c->CharacterSetup.SetupBNpc(who.Base);
            o->ObjectKind = ObjectKind.BattleNpc;
            o->SubKind = 2;                       // a pet
            o->TargetableStatus &= ~ObjectTargetableFlags.IsTargetable;
            o->RenderFlags = VisibilityFlags.Nameplate;
            if (who.Size > 0) o->Scale = who.Size;
            o->Position = spot;
            o->DefaultPosition = spot;
            o->Rotation = o->DefaultRotation = yaw;
            c->Mode = CharacterModes.Normal;
            c->Alpha = 0;
            var v = new Visitor((ushort)slot, (nint)c, o->GetGameObjectId().Id, who) { Spot = spot };
            visitors.Add(v);
            Plugin.Log.Information($"Commsphere battle: called up {who.Base}, model {c->ModelContainer.ModelCharaId}, as object {o->ObjectIndex}");
            return v;
        }
        catch (Exception e) { noVisitors = true; Plugin.Log.Warning(e, "Commsphere battle: nobody can be called up"); return null; }
    }

    private static bool Here(Visitor v)
    {
        var com = ClientObjectManager.Instance();
        return com != null && (nint)com->GetObjectByIndex(v.Slot) == v.Address;
    }

    private static void Send(Visitor v)
    {
        visitors.Remove(v);
        foreach (var f in company.Where(x => x.Value == v).Select(x => x.Key).ToList()) company.Remove(f);
        try { if (Here(v)) { ((GameObj*)v.Address)->DisableDraw(); ClientObjectManager.Instance()->DeleteObjectByIndex(v.Slot, 0); } }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: somebody called up wouldn't go"); }
    }

    private static void Dismiss()
    {
        foreach (var v in visitors.ToArray()) Send(v);
        company.Clear();
        foreach (var id in tucked) if (Find(id) is { } o && o.Address != 0) ((GameObj*)o.Address)->RenderFlags &= ~VisibilityFlags.Model;
        tucked.Clear();
    }

    private static readonly HashSet<ulong> tucked = [];       // the game's own pets, out of sight while there's one here

    /// <summary>At somebody's side, a little back from them.</summary>
    private static Vector3 Side(Actor me, float wide, float ahead = -0.3f)
    {
        var line = lineTo.LengthSquared() > 0.5f ? Fight?.All.FirstOrDefault(f => Of(f) == me)?.Ours == false ? -lineTo : lineTo : new Vector3(MathF.Sin(me.Yaw), 0, MathF.Cos(me.Yaw));
        var right = new Vector3(-line.Z, 0, line.X);
        var ground = new Ground(Solid);
        var out_ = me.Wide + wide + 0.5f;
        foreach (var way in new[] { right * out_ + line * ahead, -right * out_ + line * ahead, line * (out_ + 0.4f), -line * out_ })
            if (ground.Walk(me.Home, me.Home + way) is { } p) return p;
        return me.Home + right * 0.6f;
    }

    /// <summary>Every frame: brought in, faded in and out, kept beside whoever they're with, and seen off.</summary>
    private static void Attend()
    {
        if (Fight == null) return;
        if (Plugin.Cs.IsGPosing) { if (visitors.Count > 0) Dismiss(); return; }
        // whoever should have somebody by them, however it came about: joining late counts too
        if (opened && Now is not Phase.Glass)
            foreach (var f in Fight.All)
            {
                if (Acting?.By == f) continue;            // it's being seen to
                var with = f.Pet != 0 && f.Up && !f.Benched && !f.Gone;
                if (!with) { if (company.TryGetValue(f, out var left) && !left.Going) { left.Going = true; left.Want = 0; } continue; }
                if (company.ContainsKey(f) || noVisitors || Guests.For(f.Pet) is not { } who || Of(f) is not { } a) continue;
                if (Invite(who, Side(a, 0.6f), a.Yaw) is { } v) { v.Want = 1; company[f] = v; }
            }
        if (visitors.Count == 0) return;
        var dt = Math.Min(0.1f, (float)Plugin.Framework.UpdateDelta.TotalSeconds);
        foreach (var v in visitors.ToArray())
        {
            if (!Here(v)) { visitors.Remove(v); foreach (var f in company.Where(x => x.Value == v).Select(x => x.Key).ToList()) company.Remove(f); continue; }
            var o = (GameObj*)v.Address;
            var c = (Character*)v.Address;
            if (!v.Drawn)
            {
                if (o->IsReadyToDraw()) { o->EnableDraw(); v.Drawn = true; }
                else if (!v.Asked && (DateTime.UtcNow - v.Came).TotalSeconds > 0.7) { v.Asked = true; o->SetReadyToDraw(); }
                else if ((DateTime.UtcNow - v.Came).TotalSeconds > 8) { Send(v); continue; }
                c->Alpha = 0;
                continue;
            }
            if (v.Who.Size > 0 && o->DrawObject != null) o->DrawObject->Scale = new Vector3(v.Who.Size);
            o->TargetableStatus &= ~ObjectTargetableFlags.IsTargetable;
            v.Seen = Math.Clamp(v.Seen + Math.Sign(v.Want - v.Seen) * dt / 0.3f, 0, 1);
            c->Alpha = v.Seen;
            if (v.Going && v.Seen <= 0.01f) { Send(v); continue; }
            if (!v.Busy && company.FirstOrDefault(x => x.Value == v).Key is { } friend && Of(friend) is { } by) Keep(v, by, dt);
            v.Body.Check(); v.Body.Hold(); v.Body.Lead();
        }
        // theirs from the game itself would be standing there as well
        foreach (var f in company.Keys)
            if (f.Player && Find(f.ObjectId) is { } p)
                foreach (var x in Plugin.Ot)
                    if (x.OwnerId == p.EntityId && x.SubKind == 2 && x.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc && x.Address != 0 && visitors.All(v => v.Address != x.Address))
                    {
                        tucked.Add(x.GameObjectId);
                        ((GameObj*)x.Address)->RenderFlags |= VisibilityFlags.Model;
                    }
    }

    /// <summary>Stays beside them, and trots after them if they walk off.</summary>
    private static void Keep(Visitor v, Actor by, float dt)
    {
        var to = Side(by, v.Body.Wide);
        var gap = to - v.Spot;
        gap.Y = 0;
        var far = gap.Length();
        if (!v.Walks && far < 1.2f) return;
        if (far < 0.15f || far > 25)
        {
            Stand(v, to);
            v.Body.Unpose();
            v.Walks = false;
            if (Fight != null && Fight.All.FirstOrDefault(f => Of(f) == by) is { } f && Fight.Side(!f.Ours).Where(x => x.Up).Select(Of).FirstOrDefault(a => a != null) is { } foe) v.Body.Face(foe.Home);
            return;
        }
        if (!v.Walks) { v.Walks = true; v.Body.Pose(v.Body.Gait); }
        v.Body.Face(to);
        var next = v.Spot + gap / far * Math.Min(far, 6.5f * dt);
        Stand(v, next with { Y = new Ground(Solid).Height(next, 1.4f, 3) ?? to.Y });
    }

    private static void Stand(Visitor v, Vector3 at)
    {
        v.Spot = at;
        ((GameObj*)v.Address)->SetPosition(at.X, at.Y, at.Z);
    }

    /// <summary>
    /// A summon, played out: they call, it comes in beside them, goes for whoever it's for with its own attack, and the blows land
    /// as it says they do. A gem goes again and Carbuncle's back; Carbuncle itself, or a faerie, stays.
    /// </summary>
    private static void Call(Blow b, Actor me, Actor it, Guests.Guest who, ushort cast, ushort go)
    {
        var m = b.Move;
        var stays = Gems.Stays(m.Base);
        var with = company.GetValueOrDefault(b.By);
        var kind = m.Friendly || b.To == b.By;
        var toward = kind ? me.Yaw : Line(me.Home, it.Home);
        var big = who.Size > 0 || m.Weight == 2;
        double t = 0.05;
        // the same one again only has to be sent
        var again = stays && with is { Going: false };
        var v = again ? with : Invite(who, Side(me, big ? 2.2f : 0.6f, big ? -0.6f : 0.2f), toward);
        CameraCast(me, it, true, big);
        if (cast != 0) On(t, () => me.Play(cast, it));
        t += cast != 0 ? (big ? 1.5 : 1.0) : 0.3;
        On(t, () => { me.Play(go, it); if (b.Outcome == Outcome.Critical) Flash = DateTime.UtcNow.AddSeconds(0.35); });
        t += 0.55;
        if (v == null)
        {
            // it can't be shown, but it still counts
            StrikeAll(b, Animation(m, b.By).Hit, [0.45f], t);
            On(t + 1.6, Done);
            return;
        }
        v.Busy = true;
        // only one of them out at a time
        On(t, () => { if (!stays && with != null) with.Want = 0; v.Want = 1; if (!again) CameraGuest(v, toward); });
        var ready = t + (again ? 0.15 : 0.7);
        var begun = false;
        // it can take a moment to load, and nothing happens until it's there
        When(ready, 4, () => v.Drawn && v.Seen > 0.6f, () => { if (!begun) { begun = true; Strike(); } });

        void Strike()
        {
            var n = Clock;
            if (!Here(v) || !v.Drawn) { StrikeAll(b, Struck, [0.2f], n); On(n + 1.4, Done); return; }
            var pet = v.Body;
            var (_, act, hit) = Animation(new Move("", MoveKind.Skill) { Action = who.Attack }, b.By);
            Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(who.Attack, out var row);
            var file = AnimationFile.For(act, pet.Index, 0, pet.Beast);
            var at = file is { Hits.Length: > 0 } ? new StrikeTiming { At = file.Hits }.Take(m.Hits) : [0.6f];
            var gap = it.Home - pet.Home;
            var far = new Vector2(gap.X, gap.Z).Length();
            var stop = kind ? 0 : Math.Max(0, far - it.Radius - pet.Wide - Math.Max(0.6f, Math.Min((float)row.Range, 25) - 2));
            var there = stop < 0.3f ? Vector3.Zero : gap with { Y = 0 } * (stop / far);
            if (!kind) pet.Face(it.Home);
            var run = there == Vector3.Zero ? 0 : Math.Clamp(stop / 14, 0.25, 0.9);
            if (run > 0)
            {
                CameraRush(pet, it, true, there);
                On(n, () => pet.Pose(pet.Gait));
                During(n, n + run, k => pet.Move(there * k));
                On(n + run + 0.01, () => { pet.Move(there); pet.Unpose(); });
                n += run + 0.03;
            }
            On(n, () => { pet.Play(act, kind ? me : it); if (b.Also.Count > 0) CameraAll(); else if (!kind && run <= 0) CameraRelease(pet, it); });
            StrikeAll(b, hit, at, n);
            n += Math.Max(at[^1] + 0.8, Math.Min(file?.Length ?? 1.6, 4.5));
            On(n, () =>
            {
                if (stays)
                {
                    v.Busy = false;
                    if (run > 0) { pet.Face(pet.Home); pet.Pose(pet.Gait); }
                    company[b.By] = v;
                    return;
                }
                // gone the way it came, and Carbuncle's back
                (v.Want, v.Going) = (0, true);
                if (with != null) with.Want = 1;
            });
            if (stays && run > 0)
            {
                During(n + 0.02, n + 0.02 + run, k => pet.Move(there * (1 - k)));
                On(n + run + 0.05, () => { pet.Move(Vector3.Zero); pet.Unpose(); if (!kind) pet.Face(it.Home); });
                n += run;
            }
            On(n + 0.35, Done);
        }

        void Done() => On(Clock + (b.Every.Any(x => x.Down) ? 1.6 : 0.1), () =>
        {
            Ready(b.By);
            foreach (var x in b.Every) Ready(x.To);
            EndMove();
        });
    }

    /// <summary>As it arrives: up at it from in front, or taking in the size of it.</summary>
    private static void CameraGuest(Visitor v, float toward)
    {
        if (!camSaved || taken) return;
        float q = Side(), tall = Math.Max(0.9f, v.Body.Tall);
        Vector3 At() => v.Body.Home + v.Body.Shift + new Vector3(0, tall * 0.55f, 0);
        Cut([], new Shot("arrives", At, toward + q * 0.55f, 0.02f, 1.6f + tall * 1.5f, q * 0.06f), new Shot("arrives side", At, toward + q * 1.1f, -0.12f, 2f + tall * 1.6f, 0, 0, -0.1f));
    }
}
