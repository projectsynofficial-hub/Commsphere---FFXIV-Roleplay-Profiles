using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Lumina.Excel.Sheets;
using GameObj = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Commsphere;

/// <summary>One creature or person put into the world by a quest, on this screen and no other.</summary>
public sealed class Puppet(ushort slot, nint address, ulong id, QuestFoe who)
{
    public readonly ushort Slot = slot;
    public readonly nint Address = address;
    public readonly ulong Id = id;
    public QuestFoe Who = who;
    public readonly (uint Base, bool Person) Looks = (who.Base, who.Person);
    public float Seen, Want = 1;
    public bool Drawn, Asked;
    public readonly DateTime Came = DateTime.UtcNow;
    public Fighter? As;
    public Vector3 At;
    public float Yaw;
    public nint Bones;
    public int Head = -1;
    public System.Action? Again;                // dresses it once more when it's ready, for what the game loaded in between
    public System.Action? Gone;          // once it's been taken away
    public float Fade = 0.5f;            // seconds to come and go
    public float Natural = 1;            // how big the game draws them; the maker's size is on top
}

/// <summary>
/// Makes them, the same way a summon is made: by this game's own means, and the server never hears of them. A creature comes with
/// its own looks; a person is dressed from what the game keeps about them, so they needn't be anywhere near.
/// </summary>
public static unsafe class Puppets
{
    private static bool broken;

    public static Puppet? Make(QuestFoe f, Vector3 at, float yaw)
    {
        if (broken || Plugin.Cs.IsGPosing || Plugin.Ot.LocalPlayer is not { Address: not 0 } me) return null;
        try
        {
            ENpcBase person = default;
            if (f.Person ? !Plugin.Dm.GetExcelSheet<ENpcBase>().TryGetRow(f.Base, out person) : !Plugin.Dm.GetExcelSheet<BNpcBase>().TryGetRow(f.Base, out _)) { Plugin.Log.Warning($"Commsphere quest: there's nobody numbered {f.Base}"); return null; }
            var com = ClientObjectManager.Instance();
            if (com == null) return null;
            var slot = com->CreateBattleCharacter();
            if (slot >= 0xFFFF) { Plugin.Log.Information("Commsphere quest: no room for anyone else"); return null; }
            var c = com->GetObjectByIndex((ushort)slot);
            if (c == null) return null;
            var o = (GameObj*)c;
            var role = Roles.For(f.Role);          // a player who's said they'd be this one
            if (role != null) { c->CharacterSetup.SetupBNpc(Body, 0); c->NameId = 0; Roles.Dress(c, role.Look!); }
            else if (f.Person) { c->CharacterSetup.SetupBNpc(Body, 0); Dress(c, person); }
            else { c->CharacterSetup.SetupBNpc(f.Base, f.NameId); c->NameId = f.NameId; Hand(c, f.Base); }      // the name's what says which moves it has
            o->BaseId = f.Base;
            o->ObjectKind = ObjectKind.BattleNpc;
            o->SubKind = 2;                       // the game's own enemies are 5, and those get asked about
            o->TargetableStatus &= ~ObjectTargetableFlags.IsTargetable;
            o->RenderFlags = VisibilityFlags.Nameplate;
            o->Position = o->DefaultPosition = at;
            o->Rotation = o->DefaultRotation = yaw;
            c->Mode = CharacterModes.Normal;
            c->Alpha = 0;
            var gone = role != null ? Roles.Wear(c, role) : null;
            Plugin.Log.Information($"Commsphere quest: brought {f.Name}, {(role != null ? "a player's look" : f.Person ? "person" : "creature")} {f.Base}, model {c->ModelContainer.ModelCharaId}, weapon {c->DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Id}, as object {o->ObjectIndex}");
            return new Puppet((ushort)slot, (nint)c, o->GetGameObjectId().Id, f) { At = at, Yaw = yaw, Natural = o->Scale is > 0.05f and < 20 and var n ? n : 1, Gone = gone, Again = role != null ? () => Roles.Dress(c, role.Look!) : null };
        }
        catch (Exception e) { broken = true; Plugin.Log.Warning(e, "Commsphere quest: nobody can be brought in"); return null; }
    }

    /// <summary>What a creature that wears things carries, if it's come without.</summary>
    private static void Hand(Character* c, uint kind)
    {
        if (!Plugin.Dm.GetExcelSheet<BNpcBase>().TryGetRow(kind, out var b) || b.ModelChara.ValueNullable?.Type != 2 || b.NpcEquip.RowId == 0 || b.NpcEquip.ValueNullable is not { } e) return;
        void Give(DrawDataContainer.WeaponSlot slot, ulong m)
        {
            if (m is 0 or ulong.MaxValue || c->DrawData.Weapon(slot).ModelId.Id != 0) return;
            c->DrawData.LoadWeapon(slot, new WeaponModelId { Id = (ushort)m, Type = (ushort)(m >> 16), Variant = (ushort)(m >> 32) }, 0, 0, 0, 0, false);
        }
        Give(DrawDataContainer.WeaponSlot.MainHand, e.ModelMainHand);
        Give(DrawDataContainer.WeaponSlot.OffHand, e.ModelOffHand);
        c->DrawData.IsWeaponHidden = false;
    }

    /// <summary>A mount standing by itself, just where and just as big as it was. It's only ever something the game lists as a mount.</summary>
    public static Puppet? MakeMount(ParkedMount p, Vector3 at)
    {
        if (noMounts || Plugin.Cs.IsGPosing || Plugin.Ot.LocalPlayer is not { Address: not 0 }) return null;
        try
        {
            if (!Plugin.Dm.GetExcelSheet<Mount>().TryGetRow(p.Mount, out var row) || row.ModelChara.RowId == 0) return null;
            var com = ClientObjectManager.Instance();
            if (com == null) return null;
            var slot = com->CreateBattleCharacter();
            if (slot >= 0xFFFF) return null;
            var c = (Character*)com->GetObjectByIndex((ushort)slot);
            if (c == null) return null;
            var o = (GameObj*)c;
            void Dress()
            {
                c->ModelContainer.ModelCharaId = (int)row.ModelChara.RowId;
                uint[] own = [(uint)row.EquipHead, (uint)row.EquipBody, 0, (uint)row.EquipLeg, (uint)row.EquipFoot];
                for (var i = 0; i < 10; i++) c->DrawData.EquipmentModelIds[i].Value = i > 4 ? 0 : p.Mount == 1 && p.Gear.Length == 5 ? p.Gear[i] : own[i];
            }
            c->CharacterSetup.SetupBNpc(Creature, 0);
            c->NameId = 0;
            Dress();
            o->ObjectKind = ObjectKind.BattleNpc;
            o->SubKind = 2;
            o->TargetableStatus &= ~ObjectTargetableFlags.IsTargetable;
            o->RenderFlags = VisibilityFlags.Nameplate;
            o->Position = o->DefaultPosition = at;
            o->Rotation = o->DefaultRotation = p.Yaw;
            c->Mode = CharacterModes.Normal;
            c->Alpha = 0;
            var gone = MountLooks.Dress(c, p.Who, p.Mount);
            Plugin.Log.Information($"Commsphere: mount {p.Mount} left standing, model {row.ModelChara.RowId}, as object {o->ObjectIndex}");
            return new Puppet((ushort)slot, (nint)c, o->GetGameObjectId().Id, p.As!) { At = at, Yaw = p.Yaw, Natural = Math.Clamp(p.Size, 0.3f, 3), Fade = 0.2f, Again = Dress, Gone = gone };
        }
        catch (Exception e) { noMounts = true; Plugin.Log.Warning(e, "Commsphere: a mount can't be left standing"); return null; }
    }

    private static bool noMounts;
    private static uint creature;
    /// <summary>Some plain creature the game has, to start from: it's given the mount's looks before anyone sees it.</summary>
    private static uint Creature => creature != 0 ? creature : creature = Plugin.Dm.GetExcelSheet<BNpcBase>().FirstOrDefault(b => b.RowId > 0 && b.ModelChara.RowId > 0 && b.ModelChara.ValueNullable?.Type == 3 && b.NpcEquip.RowId == 0 && b.BNpcCustomize.RowId == 0).RowId;

    private static uint body;
    /// <summary>Some person the game has as a fighter, dressed. Anybody will do: it's only a whole working body to start from.</summary>
    private static uint Body => body != 0 ? body : body = Plugin.Dm.GetExcelSheet<BNpcBase>().FirstOrDefault(b => b.RowId > 0 && b.ModelChara.RowId == 0 && b.BNpcCustomize.RowId > 0 && b.NpcEquip.RowId > 0).RowId;

    /// <summary>
    /// Everything you can see of a person. They don't start as a copy of you: Penumbra and Glamourer remember who a copy was made
    /// from, and would go on to dress it as you.
    /// </summary>
    private static void Dress(Character* c, ENpcBase p)
    {
        c->NameId = 0;
        if (p.Scale > 0) ((GameObj*)c)->Scale = p.Scale;
        c->ModelContainer.ModelCharaId = (int)p.ModelChara.RowId;
        byte[] face =
        [
            (byte)p.Race.RowId, p.Gender, p.BodyType, p.Height, (byte)p.Tribe.RowId, p.Face, p.HairStyle, p.HairHighlight, p.SkinColor, p.EyeHeterochromia, p.HairColor, p.HairHighlightColor, p.FacialFeature,
            p.FacialFeatureColor, p.Eyebrows, p.EyeColor, p.EyeShape, p.Nose, p.Jaw, p.Mouth, p.LipColor, p.BustOrTone1, p.ExtraFeature1, p.ExtraFeature2OrBust, p.FacePaint, p.FacePaintColor,
        ];
        var to = (byte*)&c->DrawData.CustomizeData;
        for (var i = 0; i < face.Length; i++) to[i] = face[i];

        // what they wear is either their own or one of the game's sets
        var set = p.NpcEquip.RowId > 0 && p.ModelBody == 0 && p.ModelLegs == 0 && p.NpcEquip.ValueNullable is { } e ? e : default(NpcEquip?);
        void Wear(int slot, uint own, uint dye, uint dye2, uint? shared, uint sdye, uint sdye2)
        {
            var use = own is 0 or uint.MaxValue && shared is { } s ? (s, sdye, sdye2) : (own == uint.MaxValue ? 0 : own, dye, dye2);
            ref var m = ref c->DrawData.EquipmentModelIds[slot];
            (m.Id, m.Variant, m.Stain0, m.Stain1) = ((ushort)use.Item1, (byte)(use.Item1 >> 16), (byte)use.Item2, (byte)use.Item3);
        }
        Wear(0, p.ModelHead, p.DyeHead.RowId, p.Dye2Head.RowId, set?.ModelHead, set?.DyeHead.RowId ?? 0, set?.Dye2Head.RowId ?? 0);
        Wear(1, p.ModelBody, p.DyeBody.RowId, p.Dye2Body.RowId, set?.ModelBody, set?.DyeBody.RowId ?? 0, set?.Dye2Body.RowId ?? 0);
        Wear(2, p.ModelHands, p.DyeHands.RowId, p.Dye2Hands.RowId, set?.ModelHands, set?.DyeHands.RowId ?? 0, set?.Dye2Hands.RowId ?? 0);
        Wear(3, p.ModelLegs, p.DyeLegs.RowId, p.Dye2Legs.RowId, set?.ModelLegs, set?.DyeLegs.RowId ?? 0, set?.Dye2Legs.RowId ?? 0);
        Wear(4, p.ModelFeet, p.DyeFeet.RowId, p.Dye2Feet.RowId, set?.ModelFeet, set?.DyeFeet.RowId ?? 0, set?.Dye2Feet.RowId ?? 0);
        Wear(5, p.ModelEars, p.DyeEars.RowId, p.Dye2Ears.RowId, set?.ModelEars, set?.DyeEars.RowId ?? 0, set?.Dye2Ears.RowId ?? 0);
        Wear(6, p.ModelNeck, p.DyeNeck.RowId, p.Dye2Neck.RowId, set?.ModelNeck, set?.DyeNeck.RowId ?? 0, set?.Dye2Neck.RowId ?? 0);
        Wear(7, p.ModelWrists, p.DyeWrists.RowId, p.Dye2Wrists.RowId, set?.ModelWrists, set?.DyeWrists.RowId ?? 0, set?.Dye2Wrists.RowId ?? 0);
        Wear(8, p.ModelRightRing, p.DyeRightRing.RowId, p.Dye2RightRing.RowId, set?.ModelRightRing, set?.DyeRightRing.RowId ?? 0, set?.Dye2RightRing.RowId ?? 0);
        Wear(9, p.ModelLeftRing, p.DyeLeftRing.RowId, p.Dye2LeftRing.RowId, set?.ModelLeftRing, set?.DyeLeftRing.RowId ?? 0, set?.Dye2LeftRing.RowId ?? 0);
        c->DrawData.IsHatHidden = false;
        c->DrawData.IsWeaponHidden = false;
        c->DrawData.IsVisorToggled = p.Visor;
        c->DrawData.SetGlasses(0, 0);

        static WeaponModelId Held(ulong m, uint a, uint b) => new() { Id = (ushort)m, Type = (ushort)(m >> 16), Variant = (ushort)(m >> 32), Stain0 = (byte)a, Stain1 = (byte)b };
        var main = p.ModelMainHand is 0 or ulong.MaxValue && set is { } s1 ? Held(s1.ModelMainHand, s1.DyeMainHand.RowId, s1.Dye2MainHand.RowId) : Held(p.ModelMainHand, p.DyeMainHand.RowId, p.Dye2MainHand.RowId);
        var off = p.ModelOffHand is 0 or ulong.MaxValue && set is { } s2 ? Held(s2.ModelOffHand, s2.DyeOffHand.RowId, s2.Dye2OffHand.RowId) : Held(p.ModelOffHand, p.DyeOffHand.RowId, p.Dye2OffHand.RowId);
        c->DrawData.LoadWeapon(DrawDataContainer.WeaponSlot.MainHand, main, 0, 0, 0, 0, false);
        c->DrawData.LoadWeapon(DrawDataContainer.WeaponSlot.OffHand, off, 0, 0, 0, 0, false);
    }

    public static bool There(Puppet v)
    {
        var com = ClientObjectManager.Instance();
        return com != null && (nint)com->GetObjectByIndex(v.Slot) == v.Address;
    }

    public static void Send(Puppet v)
    {
        try { if (There(v)) { ((GameObj*)v.Address)->DisableDraw(); ClientObjectManager.Instance()->DeleteObjectByIndex(v.Slot, 0); } }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest: somebody wouldn't go"); }
        v.Gone?.Invoke();
        v.Gone = null;
    }

    /// <summary>Every frame, for each: brought in, sized, faded in or out. False once it's gone or never came.</summary>
    public static bool Tend(Puppet v, float dt)
    {
        if (!There(v)) return false;
        var o = (GameObj*)v.Address;
        var c = (Character*)v.Address;
        if (!v.Drawn)
        {
            if (o->IsReadyToDraw())
            {
                // whatever the game went on loading for the body they started from, this has the last word
                if (v.Who.Person && v.Again == null && Plugin.Dm.GetExcelSheet<ENpcBase>().TryGetRow(v.Looks.Base, out var p)) Dress(c, p);
                v.Again?.Invoke();
                o->EnableDraw();
                v.Drawn = true;
            }
            else if (!v.Asked && (DateTime.UtcNow - v.Came).TotalSeconds > 0.7) { v.Asked = true; o->SetReadyToDraw(); }
            else if ((DateTime.UtcNow - v.Came).TotalSeconds > 8) { Plugin.Log.Warning($"Commsphere quest: {v.Who.Name} ({v.Who.Base}) never loaded"); return false; }
            c->Alpha = 0;
            return true;
        }
var big = v.Natural * v.Who.Size;
        if (o->DrawObject != null && Math.Abs(o->Scale - big) > 0.01f) { o->Scale = big; o->DrawObject->Scale = new Vector3(big); }
        o->TargetableStatus &= ~ObjectTargetableFlags.IsTargetable;
        if (v.Seen != v.Want) { v.Seen = Math.Clamp(v.Seen + Math.Sign(v.Want - v.Seen) * dt / v.Fade, 0, 1); if (Math.Abs(v.Seen - v.Want) < 0.01f) v.Seen = v.Want; c->Alpha = v.Seen; }
        return true;
    }

    public static void Put(Puppet v, Vector3 at, float yaw)
    {
        if (Vector3.DistanceSquared(v.At, at) < 0.0001f && Math.Abs(v.Yaw - yaw) < 0.001f || !There(v)) return;
        (v.At, v.Yaw) = (at, yaw);
        var o = (GameObj*)v.Address;
        o->SetPosition(at.X, at.Y, at.Z);
        o->SetRotation(yaw);
    }

    /// <summary>
    /// How high the top of them is, off their own skeleton as it's posed right now. The game's own figure for somebody brought in
    /// like this isn't to be trusted. A creature with no head bone goes by its highest one.
    /// </summary>
    public static float Top(Puppet v)
    {
        if (!There(v)) return 2;
        var o = (GameObj*)v.Address;
        var usual = Math.Max(o->Height, v.Who.Person ? 1.7f : 1) * Math.Max(0.3f, v.Natural * v.Who.Size);
        if (!v.Drawn || o->DrawObject == null || o->DrawObject->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return usual;
        var sk = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)o->DrawObject)->Skeleton;
        if (sk == null || sk->PartialSkeletonCount == 0 || sk->PartialSkeletons == null) return usual;
        var pose = sk->PartialSkeletons[0].GetHavokPose(0);
        if (pose == null || pose->Skeleton == null || pose->ModelPose.Data == null || pose->Skeleton->Bones.Data == null) return usual;
        var n = Math.Min(pose->ModelPose.Length, pose->Skeleton->Bones.Length);
        if (n is <= 0 or > 2000) return usual;
        if (v.Bones != (nint)pose->Skeleton)
        {
            (v.Bones, v.Head) = ((nint)pose->Skeleton, -1);
            for (var i = 0; i < n && v.Head < 0; i++)
            {
                var b = (byte*)((ulong)pose->Skeleton->Bones.Data[i].Name.StringAndFlag & ~1UL);
                if (b != null && b[0] == 'j' && b[1] == '_' && b[2] == 'k' && b[3] == 'a' && b[4] == 'o' && b[5] == 0) v.Head = i;
            }
        }
        var tall = sk->Transform.Scale.Y;
        float top = 0;
        if (v.Head >= 0 && v.Head < n) top = (pose->ModelPose.Data[v.Head].Translation.Y + 0.24f) * tall;       // the bone's at the jaw
        else for (var i = 0; i < n; i++) top = Math.Max(top, pose->ModelPose.Data[i].Translation.Y * tall);
        return float.IsFinite(top) && top is > 0.1f and < 60 ? top : usual;
    }

    // ---------- the ground ----------

    private static float? Hit(Vector3 from, Vector3 way, float dist) => CombatStage.SolidAt(from, way, dist);

    /// <summary>On the ground there: by its own height if it has one, else the nearest floor to how high you are.</summary>
    public static Vector3 Floor(Vector3 at, float near)
    {
        var g = new Ground(Hit);
        if (at.Y != 0 && g.Height(at, 1.5f, 3) is { } own) return at with { Y = own };
        return at with { Y = g.Height(at with { Y = near }, 3, 12) ?? g.Height(at with { Y = near }, 40, 90) ?? (at.Y != 0 ? at.Y : near) };
    }

    /// <summary>Where each of them stands: wherever they've been put, or else side by side around the middle.</summary>
    public static List<(QuestFoe Who, Vector3 At, float Yaw)> Spots(IEnumerable<QuestFoe> foes, uint zone, Vector3 middle, float yaw, float near)
    {
        var list = new List<(QuestFoe, Vector3, float)>();
        var right = new Vector3(-MathF.Cos(yaw), 0, MathF.Sin(yaw));
        var back = -new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
        var i = 0;
        foreach (var f in foes)
        {
            if (f.T == zone) { list.Add((f, Floor(new(f.X, f.Y, f.Z), near) + new Vector3(0, f.Lift, 0), f.Yaw)); continue; }
            var side = (i + 1) / 2 * (i % 2 == 0 ? 1 : -1);
            i++;
            list.Add((f, Floor(middle + right * side * 2.6f * Math.Max(1, f.Size) + back * Math.Abs(side) * 1.2f, near) + new Vector3(0, f.Lift, 0), yaw));
        }
        return list;
    }
}

/// <summary>
/// Everybody a step has standing about. While you're making a quest it's all of them, its enemies too, right where you've put them;
/// while you're playing one it's the people in it.
/// </summary>
public static class Stand
{
    private const int Most = 14;
    private static readonly List<Puppet> here = [];
    public static IReadOnlyList<Puppet> Here => here;

    /// <summary>The one being put down in the world, following the mouse.</summary>
    public static QuestFoe? Hand { get; private set; }
    private static (uint T, float X, float Y, float Z, float Yaw, float Lift) was;
    private static System.Action? then;
    private static bool down, moved, turned, facing;          // facing: they look at you until you turn them yourself
    private static Vector2 from;

    public static void PutDown(QuestFoe f, System.Action done)
    {
        (Hand, then, was) = (f, done, (f.T, f.X, f.Y, f.Z, f.Yaw, f.Lift));
        facing = f.T == 0;
        (down, moved, Set) = (true, true, false);         // the click that got here doesn't count
        Plugin.Main.IsOpen = false;
    }

    /// <summary>They've been put down, and it's only which way they face and how high they are that's left.</summary>
    public static bool Set { get; private set; }
    public static void Turn(float by) { if (Hand is { } f) { facing = false; f.Yaw = Round(f.Yaw + by); } }
    public static void Raise(float by) { if (Hand is { } f) f.Lift = Math.Clamp(f.Lift + by, -10, 50); }
    public static void FaceMe() { if (Hand is { } f && Plugin.Ot.LocalPlayer is { } me) f.Yaw = Round(MathF.Atan2(me.Position.X - f.X, me.Position.Z - f.Z)); }
    public static void Ground() { if (Hand is { } f) f.Lift = 0; }
    /// <summary>Picked up again, to go somewhere else.</summary>
    public static void Again() => (Set, down, moved) = (false, true, true);

    public static void Done(bool keep)
    {
        if (Hand is not { } f) return;
        if (!keep) (f.T, f.X, f.Y, f.Z, f.Yaw, f.Lift) = was;
        (Hand, Set) = (null, false);
        Sfx.Request(keep ? Sfx.Kind.Confirm : Sfx.Kind.Back);
        if (keep) f.Lift = MathF.Round(f.Lift, 2);
        if (keep) then?.Invoke();
        then = null;
        Plugin.Main.IsOpen = true;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    private static float Round(float a) => MathF.Round(MathF.IEEERemainder(a, MathF.Tau), 3);

    /// <summary>The mouse stays the game's, so you can still look around: only a click that doesn't drag puts them down.</summary>
    private static void Carry(Vector3 me)
    {
        var f = Hand!;
        var m = Dalamud.Bindings.ImGui.ImGui.GetMousePos();
        if (Plugin.Main.IsOpen) { Done(false); return; }          // opened again some other way
        if (Set) return;                                           // they're down: the buttons beside them do the rest
        var (left, right) = ((GetAsyncKeyState(1) & 0x8000) != 0, (GetAsyncKeyState(2) & 0x8000) != 0);
        if (left || right)
        {
            if (!down) (down, moved, from, turned) = (true, Dalamud.Bindings.ImGui.ImGui.GetIO().WantCaptureMouse, m, right);
            else if (Vector2.Distance(m, from) > 5) moved = true;
            return;
        }
        if (down)
        {
            down = false;
            if (!moved) { if (turned || f.T != Plugin.Cs.TerritoryType) Done(false); else { Set = true; Sfx.Request(Sfx.Kind.Confirm); } return; }
        }
        if (Plugin.Gui.ScreenToWorld(m, out var at, 200))
        {
            (f.T, f.X, f.Y, f.Z) = (Plugin.Cs.TerritoryType, MathF.Round(at.X, 2), MathF.Round(at.Y, 2), MathF.Round(at.Z, 2));
            if (facing) f.Yaw = Round(MathF.Atan2(me.X - at.X, me.Z - at.Z));
        }
    }

    public static void Clear()
    {
        foreach (var v in here) Puppets.Send(v);
        here.Clear();
    }

    /// <summary>Every frame.</summary>
    public static void Frame()
    {
        if (!Plugin.Cs.IsLoggedIn || Plugin.Ot.LocalPlayer is not { } me || Plugin.Cond[ConditionFlag.BetweenAreas] || Plugin.Cs.IsGPosing || Plugin.Cond[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Cond[ConditionFlag.WatchingCutscene])
        {
            if (Hand != null) Done(false);
            if (here.Count > 0) Clear();
            return;
        }
        if (Hand != null) Carry(me.Position);
        var want = Wanted(me.Position);
        var dt = Math.Min(0.1f, (float)Plugin.Framework.UpdateDelta.TotalSeconds);
        foreach (var v in here.ToArray())
        {
            var i = want.FindIndex(w => ReferenceEquals(w.Who, v.Who) && v.Looks == (w.Who.Base, w.Who.Person));
            v.Want = i >= 0 ? 1 : 0;
            if (i >= 0) { Puppets.Put(v, want[i].At, want[i].Yaw); want.RemoveAt(i); }
            if (Puppets.Tend(v, dt) && (i >= 0 || v.Drawn && v.Seen > 0)) continue;
            Puppets.Send(v);
            here.Remove(v);
        }
        // one at a time, so a crowd doesn't arrive in the same frame
        if (want.Count > 0 && here.Count < Most && DateTime.UtcNow > next)
        {
            var w = want[0];
            next = DateTime.UtcNow.AddSeconds(0.12);
            if (Puppets.Make(w.Who, w.At, w.Yaw) is { } v) here.Add(v); else next = DateTime.UtcNow.AddSeconds(3);
        }
    }

    private static DateTime next, nextLook;

    /// <summary>A test's just ended: whoever was in it doesn't come straight back because the Quest Maker's open. They do once you change something or open it again.</summary>
    public static void Hush() => (hush, hushed) = (true, "");
    private static bool hush;
    private static string hushed = "";
    private static (QuestStep? Step, string Mark, Vector3 From, List<(QuestFoe Who, Vector3 At, float Yaw)> Is) looked = (null, "", default, []);

    private static List<(QuestFoe Who, Vector3 At, float Yaw)> Wanted(Vector3 me)
    {
        var edit = Following.Test == null && !CombatStage.Busy ? UI.MainWindow.Editing : null;
        var s = edit ?? Following.Step;
        if (Following.Test == null && !CombatStage.Busy && edit == null) hush = false;
        if (s == null) return [];
        var zone = Plugin.Cs.TerritoryType;
        // finding the floor under each of them isn't worth doing again until something's moved
        var all = edit != null ? s.People.Concat(s.Fight?.Foes ?? []).Concat(s.Spots.SelectMany(o => o.Foes)) : s.People;
        var mark = $"{zone}{edit != null}{s.Goal?.Kind}{s.Goal?.Territory}{s.Goal?.X}{s.Goal?.Z}" + string.Concat(all.Select(f => $"|{f.Base}{f.T}{f.X}{f.Y}{f.Z}{f.Yaw}{f.Size}{f.Lift}")) + string.Concat(s.Spots.Select(o => $"/{o.X}{o.Z}"));
        if (hush && edit != null)
        {
            var is_ = $"{s.GetHashCode()}{mark}";
            if (hushed == "") hushed = is_;
            if (hushed == is_) return [];
            hush = false;
        }
        if (looked.Step == s && looked.Mark == mark && (DateTime.UtcNow < nextLook || Vector3.Distance(me, looked.From) < 8)) return [.. looked.Is];
        nextLook = DateTime.UtcNow.AddSeconds(1.5);
        var list = Puppets.Spots(s.People.Where(f => f.T == zone), zone, default, 0, me.Y);
        if (edit != null)
        {
            if (s.Goal is { Kind: "battle" } g && s.Fight is { } fight)
                list.AddRange(g.Territory == zone ? Puppets.Spots(fight.Foes, zone, Puppets.Floor(new(g.X, g.Y, g.Z), me.Y), MathF.Atan2(me.X - g.X, me.Z - g.Z), me.Y) : Puppets.Spots(fight.Foes.Where(f => f.T == zone), zone, default, 0, me.Y));
            foreach (var o in s.Spots.Where(o => o.T == zone && o.Kind == "ambush")) list.AddRange(Puppets.Spots(o.Foes, zone, Puppets.Floor(new(o.X, 0, o.Z), me.Y), MathF.Atan2(me.X - o.X, me.Z - o.Z), me.Y));
        }
        list = list.Where(w => w.Who is not QuestThing && Vector3.Distance(w.At, me) < 90).OrderBy(w => Vector3.Distance(w.At, me)).Take(Most).ToList();
        looked = (s, mark, me, list);
        return [.. list];
    }
}
