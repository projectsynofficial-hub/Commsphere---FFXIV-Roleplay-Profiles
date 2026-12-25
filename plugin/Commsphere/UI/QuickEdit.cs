using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The drop-down on your own profile: point at a row, click, and change it right there. A box to type in, a list
/// to pick from, or both. Also the equipping behind the Weapon and Armor rows.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class QuickField(string label, string value, int max, string hint = "")
    {
        public readonly string Label = label, Hint = hint;
        public readonly int Max = max;
        public string Value = value;
    }

    /// <summary>A line to pick. Do = null makes it a small heading between lines.</summary>
    private sealed record QuickPick(string Label, Action? Do, uint Icon = 0, Vector4? Colour = null, bool On = false, string Right = "");

    private sealed class Quick
    {
        public string Title = "";
        public Vector2 At;
        public float Top, W;
        public List<QuickField> Fields = [];
        public List<QuickPick> Picks = [];
        public Action<List<QuickField>>? Save;
    }

    private Quick? quick;
    private bool quickOpen;

    /// <summary>Opens the drop-down under this row (a and b are the row's corners).</summary>
    private void OpenQuick(Vector2 a, Vector2 b, string title, List<QuickField>? fields, Action<List<QuickField>>? save, List<QuickPick>? picks = null)
    {
        quick = new Quick
        {
            Title = title, At = new Vector2(a.X, b.Y + 4 * S), Top = a.Y, W = Math.Clamp(b.X - a.X, 300 * S, 520 * S),
            Fields = fields ?? [], Save = save, Picks = picks ?? [],
        };
        quickOpen = true;
        Sfx.Request(Sfx.Kind.Open);
    }

    private void QuickPopup()
    {
        if (quick == null) return;
        var q = quick;
        if (quickOpen) { ImGui.OpenPopup("##quickpop"); quickOpen = false; }
        var rowH = 32 * S;
        var shown = Math.Min(q.Picks.Count, 9);
        var tall = 44 * S + q.Fields.Count * 58 * S + (q.Fields.Count > 0 ? 42 * S : 0) + shown * rowH + 24 * S;
        var vp = ImGui.GetMainViewport();
        var y = q.At.Y + tall > vp.Pos.Y + vp.Size.Y ? Math.Max(vp.Pos.Y, q.Top - tall - 4 * S) : q.At.Y;   // no room below: above the row
        ImGui.SetNextWindowPos(new Vector2(Math.Min(q.At.X, vp.Pos.X + vp.Size.X - q.W - 30 * S), y));
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("##quickpop"))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            Options.VioletTitle(q.Title);
            var save = false;
            for (var i = 0; i < q.Fields.Count; i++)
            {
                var f = q.Fields[i];
                if (q.Fields.Count > 1 || f.Label != q.Title) using (Use(Small)) UText(Aqua, f.Label);
                ImGui.SetNextItemWidth(q.W);
                if (i == 0 && ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
                save |= ImGui.InputTextWithHint($"##qf{i}", f.Hint, ref f.Value, f.Max, ImGuiInputTextFlags.EnterReturnsTrue);
            }
            if (q.Fields.Count > 0)
            {
                save |= Options.Btn("Save");
                if (save) { ImGui.CloseCurrentPopup(); q.Save?.Invoke(q.Fields); }
            }
            if (q.Picks.Count > 0)
            {
                ImGui.Dummy(new Vector2(q.W, 2 * S));
                var scroll = q.Picks.Count > shown;
                if (!scroll || ImGui.BeginChild("##qlist", new Vector2(q.W, shown * rowH)))
                {
                    ImGui.SetWindowFontScale(Blitz.Fs);
                    var o = ImGui.GetCursorScreenPos();
                    for (var i = 0; i < q.Picks.Count; i++)
                    {
                        var a = o + new Vector2(0, i * rowH);
                        var b = a + new Vector2(q.W - (scroll ? 16 * S : 0), rowH - 2 * S);
                        if (PickLine($"##qp{i}", a, b, q.Picks[i]))
                        {
                            ImGui.CloseCurrentPopup();
                            q.Picks[i].Do!();   // may open the next drop-down
                            break;
                        }
                    }
                    ImGui.SetCursorScreenPos(o + new Vector2(0, q.Picks.Count * rowH));
                    ImGui.Dummy(new Vector2(1, 1));
                }
                if (scroll) ImGui.EndChild();
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    private static bool PickLine(string id, Vector2 a, Vector2 b, QuickPick p)
    {
        var h = b.Y - a.Y;
        if (p.Do == null)
        {
            using (Use(Small)) Text(new Vector2(a.X + 4 * S, a.Y + (h - Measure(p.Label).Y) / 2), p.Label, Aqua);
            DL.AddLine(new Vector2(a.X, b.Y - 2 * S), new Vector2(b.X, b.Y - 2 * S), U(BarEdge with { W = 0.4f }), 1f);
            return false;
        }
        var (clicked, hov) = Hit(id, a, b - a);
        if (hov) DL.AddRectFilledMultiColor(a, b, U(0.25f, 0.55f, 1f, 0.7f), U(0.25f, 0.55f, 1f, 0.1f), U(0.25f, 0.55f, 1f, 0.1f), U(0.25f, 0.55f, 1f, 0.7f));
        var x = a.X + 10 * S;
        if (p.Icon > 0) { GameIcon(p.Icon, new Vector2(x, a.Y + 3 * S), h - 6 * S); x += h + 4 * S; }
        var room = b.X - x - 10 * S;
        using (Use(Small))
            if (p.Right != "")
            {
                var r = Fit(p.Right, room * 0.6f);
                Text(new Vector2(b.X - 10 * S - Measure(r).X, a.Y + (h - Measure(r).Y) / 2), r, Soft);
                room -= Measure(r).X + 12 * S;
            }
        if (p.On) { Diamond(new Vector2(x + 5 * S, a.Y + h / 2), 5, Gold); x += 18 * S; room -= 18 * S; }
        using (Use(Menu))
        {
            var t = Fit(p.Label, room);
            Text(new Vector2(x, a.Y + (h - Measure(t).Y) / 2), t, hov ? White : p.Colour ?? (p.On ? Gold : White));
        }
        return clicked;
    }

    // ---------- whose page is this ----------

    /// <summary>One of your own profiles.</summary>
    private static bool Mine(Card card) => card.Id != "" && Ses.Me?.Cards.Any(c => c.Id == card.Id) == true;

    /// <summary>The character you're on: their bag is loaded, so they can be dressed from here.</summary>
    private static bool MyChar(PublicProfile prof) => Ses.Current is { } c && c.Name == prof.Name && c.World == prof.World;

    /// <summary>An outline and a click on a row that can be changed. Nothing at all on other people's pages.</summary>
    private static bool QuickRow(string id, Vector2 a, Vector2 b, bool can)
    {
        if (!can) return false;
        var (clicked, hov) = Hit(id, a, b - a);
        if (hov) DL.AddRect(a - new Vector2(2 * S), b + new Vector2(2 * S), U(Gold), 0, ImDrawFlags.None, 1.8f * S);
        return clicked;
    }

    /// <summary>
    /// Changes your profile and saves it. The page on screen changes at once, without fetching it again.
    /// What's sent is the profile as it stands when the request goes out, so two quick changes can't undo each other.
    /// </summary>
    private static void EditCard(Card shown, Action<Card> set)
    {
        if (Ses.Me is not { } me) return;
        var id = shown.Id;
        var i = me.Cards.FindIndex(c => c.Id == id);
        if (i < 0) return;
        var next = me.Cards[i].Clone();
        set(next);
        me.Cards[i] = next;
        set(shown);
        Ses.Act(api => api.SaveCard(Ses.Me?.Cards.FirstOrDefault(c => c.Id == id) ?? next), null, "Saved.");
    }

    private void QuickText(Vector2 a, Vector2 b, Card card, string title, string value, int max, string hint, Action<Card, string> set, string[]? ideas = null)
        => OpenQuick(a, b, title, [new QuickField(title, value, max, hint)], f => { var v = f[0].Value.Trim(); EditCard(card, c => set(c, v)); },
            ideas?.Select(t => new QuickPick(t, () => EditCard(card, c => set(c, t)), On: t == value.Trim())).ToList());

    private void QuickChoice(Vector2 a, Vector2 b, Card card, string title, int value, string[] names, Action<Card, int> set)
        => OpenQuick(a, b, title, null, null, names.Select((n, i) => new QuickPick(n, () => EditCard(card, c => set(c, i)), On: i == value)).ToList());

    private void QuickCurrently(Vector2 a, Vector2 b, Status shown)
    {
        if (Ses.Current is not { } c) return;
        void Send(string t)
        {
            shown.Currently = t;
            c.Status.Currently = t;
            Ses.Act(api => api.UpdateCharacter(c.Id, new { currently = t }), null, "Saved.");
        }
        OpenQuick(a, b, "Currently", [new QuickField("Currently", shown.Currently, 200, "Tending the bar at the Goblet...")], f => Send(f[0].Value.Trim()));
    }

    /// <summary>Overdrive's other half: what charges them up, like the Mode the game shows beside Overdrive.</summary>
    private static readonly (string Name, string What)[] Modes =
    [
        ("Stoic", "taking hits"), ("Warrior", "landing hits"), ("Comrade", "seeing friends get hurt"), ("Healer", "looking after others"),
        ("Victor", "winning"), ("Daredevil", "close calls"), ("Loner", "being on their own"), ("Coward", "running away"),
    ];

    private void QuickMode(Vector2 a, Vector2 b, Card card)
    {
        var now = card.Characteristics.Mode;
        OpenQuick(a, b, "Mode", [new QuickField("Mode", now, 32, "What charges them up")],
            f => { var v = f[0].Value.Trim(); EditCard(card, c => c.Characteristics.Mode = v); },
            Modes.Select(m => new QuickPick(m.Name, () => EditCard(card, c => c.Characteristics.Mode = m.Name), On: m.Name == now.Trim(), Right: m.What)).ToList());
    }

    /// <summary>Everything you have that heals outside a battle, for yourself or whoever you've targeted.</summary>
    private void QuickHeal(Vector2 a, Vector2 b, string? who, string world)
    {
        var picks = new List<QuickPick>();
        void Add(Move m, string right) => picks.Add(new(m.Name, () => { if (who == null) Vitals.Use(m, true, []); else Vitals.Use(m, false, [(who, world)]); }, Right: right));
        foreach (var m in UI.BattleSetupWindow.Healing()) if (who == null || !m.SelfOnly) Add(m, $"{m.Cost} MP");
        foreach (var s in BattleItems.All().Where(s => Vitals.Outside(s.Move))) Add(s.Move, $"{(s.Move.Hp > 0 ? s.Move.Hp + " HP" : "")}{(s.Move.Hp > 0 && s.Move.Mp > 0 ? ", " : "")}{(s.Move.Mp > 0 ? s.Move.Mp + " MP" : "")}  x{s.Count}");
        if (picks.Count == 0) picks.Add(new("Nothing you have heals.", null));
        OpenQuick(a, b, who == null ? Vitals.State() : $"Heal {Disguise.Of(who)}", null, null, picks);
    }

    /// <summary>Whoever else you have targeted, if it's a player.</summary>
    private static (string Name, string World)? Aimed() =>
        Plugin.Tm.Target is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter p && p.GameObjectId != Plugin.Ot.LocalPlayer?.GameObjectId ? (p.Name.TextValue, p.HomeWorld.Value.Name.ExtractText()) : null;

    /// <summary>What using a class action does to your battle HP, for its menu on your profile.</summary>
    private static List<QuickPick> HealPicks(CharAbility a)
    {
        var picks = new List<QuickPick>();
        if (a.Action == 0 || !Plugin.Config.Combat.On || UI.BattleSetupWindow.OwnMove(a.Action) is not { } m || !Vitals.Outside(m)) return picks;
        picks.Add(new(m.SelfOnly ? "Heal yourself" : m.Area ? "Heal yourself and your party" : "Heal yourself", () => Vitals.Use(m, true, m.Area ? Nearby() : []), Right: $"{m.Cost} MP"));
        if (!m.SelfOnly && !m.Area && Aimed() is { } t) picks.Add(new($"Heal {Disguise.Of(t.Name)}", () => Vitals.Use(m, false, [t]), Right: $"{m.Cost} MP"));
        return picks;
    }

    private static List<(string Name, string World)> Nearby() => Together().Skip(1).Where(m => Duel.Here(m.Name, m.World) != null).Select(m => (m.Name, m.World)).ToList();

    /// <summary>A potion of your own making, used on your battle HP or MP.</summary>
    private static void AddHeal(List<MenuItem> list, BagEntry e)
    {
        if (!Plugin.Config.Combat.On || BattleItems.All().FirstOrDefault(s => s.Entry == e) is not { } s || !Vitals.Outside(s.Move)) return;
        list.Add(new MenuItem("Use on your battle HP and MP", () => Vitals.Use(s.Move, true, [])));
        if (Aimed() is { } t) list.Add(new MenuItem($"Use on {Disguise.Of(t.Name)}", () => Vitals.Use(s.Move, false, [t])));
    }

    private void QuickNumbers(Vector2 a, Vector2 b, Card card, string name, string world)
    {
        var n = card.Characteristics;
        var heal = new List<QuickPick>();
        if (Plugin.Config.Combat.On && Ses.Current is { } me && me.Name == name && me.World == world && me.ActiveCard == card.Id)
        {
            heal.Add(new("Heal yourself", () => QuickHeal(a, b, null, ""), Right: Vitals.State()));
            if (Aimed() is { } t) heal.Add(new($"Heal {Disguise.Of(t.Name)}", () => QuickHeal(a, b, t.Name, t.World)));
        }
        // these come from the class or the game
        if (BattleStats.Set(n))
        {
            OpenQuick(a, b, "Character bar", [new("Level", n.Level, 8, "in-game"), new("Next", n.Next, 16, "in-game")],
                f => { var (lv, next) = (f[0].Value.Trim(), f[1].Value.Trim()); EditCard(card, c => { c.Characteristics.Level = lv; c.Characteristics.Next = next; }); }, heal);
            return;
        }
        OpenQuick(a, b, "Character bar",
            [new("Level", n.Level, 8, "in-game"), new("HP", n.Hp, 24, "in-game"), new("MP", n.Mp, 24, "in-game"), new("Next", n.Next, 16, "in-game")],
            f =>
            {
                var v = f.Select(x => x.Value.Trim()).ToArray();
                EditCard(card, c => { var k = c.Characteristics; (k.Level, k.Hp, k.Mp, k.Next) = (v[0], v[1], v[2], v[3]); });
            }, heal);
    }

    private void QuickStat(Vector2 a, Vector2 b, Card card, Stat st, bool worn)
    {
        var name = st.Name;
        void Set(Action<Stat> set) => EditCard(card, c =>
        {
            c.Characteristics.StartStats();
            if (c.Characteristics.Stats.FirstOrDefault(s => s.Name == name) is { } s) set(s);
        });
        var picks = new List<QuickPick>();
        if (worn) picks.Add(new($"Roll {name.Trim()}", () => RollCommand.Do(name), Right: st.Expr));
        if (BattleStats.Set(card.Characteristics) && BattleStats.Taken(name))
        {
            if (picks.Count > 0) OpenQuick(a, b, name.Trim(), null, null, picks);
            else Ses.Note("This one is set for you. Edit profile, Stats changes where it comes from.", false);
            return;
        }
        picks.Add(new("Switch off", () => Set(s => s.Off = true)));
        OpenQuick(a, b, name.Trim(),
            [new("Name", name, 30), new("Bonus", st.Bonus.ToString(), 5, "0"), new("Dice", st.Dice, 20, "1d20")],
            f =>
            {
                var (n, d) = (f[0].Value.Trim(), f[2].Value.Trim());
                var bonusOk = int.TryParse(f[1].Value.Trim().TrimStart('+') is "" ? "0" : f[1].Value.Trim().TrimStart('+'), out var bonus);
                if (BattleStats.Set(card.Characteristics) && BattleStats.Taken(n)) { Ses.Note($"\"{n}\" is already set for you. Give yours another name.", true); return; }
                if (!bonusOk) { Ses.Note("The bonus has to be a number, like 5 or -2.", true); return; }
                Set(s => { if (n != "") s.Name = n; s.Bonus = Math.Clamp(bonus, -99, 99); s.Dice = d; });
            }, picks);
    }

    // ---------- equipping ----------

    /// <summary>What someone has on, by slot. For the character you're on it comes straight from your own bag.</summary>
    private static Dictionary<string, BagEntry>? Worn(PublicProfile prof)
    {
        List<BagEntry>? from;
        if (MyChar(prof))
        {
            if (Workshop.Bag == null || Workshop.BagFor != Ses.Current!.Id) { Workshop.EnsureLoaded(); return null; }
            from = Workshop.Bag.Results;
        }
        else from = Workshop.Carried(prof.Name, prof.World)?.Results;
        return from?.Where(e => e.Slot != "").GroupBy(e => e.Slot).ToDictionary(g => g.Key, g => g.First());
    }

    /// <summary>Puts it on there. Whatever was in that slot goes back in the bag.</summary>
    private static void EquipTo(BagEntry e, string slot)
    {
        var bag = Workshop.Bag?.Results ?? [];
        var old = bag.FirstOrDefault(b => b.Slot == slot && b.Id != e.Id);
        if (old != null) old.Slot = "";
        e.Slot = slot;
        var (id, name) = (e.Id, e.Item.Name);
        Ses.Act(api => api.SetSlot(id, slot), _ => { Workshop.Load(); Workshop.ForgetCarried(); },
            old != null ? $"{name} equipped. {old.Item.Name} is back in your bag." : $"{name} equipped.");
    }

    private static void Unequip(BagEntry e)
    {
        e.Slot = "";
        var (id, name) = (e.Id, e.Item.Name);
        Ses.Act(api => api.SetSlot(id, ""), _ => { Workshop.Load(); Workshop.ForgetCarried(); }, $"{name} unequipped.");
    }

    /// <summary>Equipped: take it off. Not equipped: put it where it goes, or ask when the item doesn't say.</summary>
    private void EquipOrUnequip(BagEntry e)
    {
        if (e.Slot != "") { Unequip(e); return; }
        var slot = Workshop.WornAs(e.Item);
        if (slot == "ring" && Workshop.Bag is { } bag && bag.Results.Any(b => b.Slot == "ring") && bag.Results.All(b => b.Slot != "ring2")) slot = "ring2";
        if (slot != "") EquipTo(e, slot);
        else EquipWhere(e);
    }

    /// <summary>Every slot, with what's in it now.</summary>
    private static void EquipWhere(BagEntry e)
    {
        var bag = Workshop.Bag?.Results ?? [];
        Plugin.Menu.Open($"Equip {e.Item.Name}", Workshop.Slots.Select(sl =>
        {
            var old = bag.FirstOrDefault(b => b.Slot == sl.Key);
            return new MenuItem($"{SlotName(sl.Key)}{(old != null ? $"  (swaps {old.Item.Name})" : "")}", () => EquipTo(e, sl.Key));
        }).ToList(), ImGui.GetMousePos());
    }

    private static string SlotName(string key) => key == "ring2" ? "Ring 2" : Workshop.SlotLabel(key);

    /// <summary>The list that drops down from an equipment slot: what's in your bag that goes there.</summary>
    private void QuickEquip(Vector2 a, Vector2 b, string slot, string label)
    {
        var bag = (Workshop.Bag?.Results ?? []).Where(e => e.Item.Kind == "item").ToList();
        var fam = slot == "ring2" ? "ring" : slot;
        var on = bag.FirstOrDefault(e => e.Slot == slot);
        var fits = bag.Where(e => e.Slot == slot || Workshop.WornAs(e.Item) == fam).OrderByDescending(e => e.Slot == slot).ThenBy(e => e.Item.Name).ToList();
        var loose = bag.Where(e => e.Slot != slot && Workshop.WornAs(e.Item) == "").OrderBy(e => e.Item.Name).ToList();
        QuickPick Line(BagEntry e) => new(e.Item.Name, () => { if (e.Slot != slot) EquipTo(e, slot); }, e.Item.Icon, Workshop.QualityColour(e.Item.Quality), e.Slot == slot,
            e.Slot == slot ? "Equipped" : e.Slot != "" ? $"On: {SlotName(e.Slot)}" : e.Item.Data.Category);
        var picks = fits.Select(Line).ToList();
        if (on != null) picks.Insert(1, new("Take it off", () => Unequip(on)));
        if (fits.Count == 0) picks.Add(new($"Nothing in your bag for {label}", null));
        if (loose.Count > 0) { picks.Add(new("Other items", null)); picks.AddRange(loose.Select(Line)); }
        picks.Add(new("Make something", () => { Page = Page.Workshop; itemsTab = 3; if (!Workshop.MineLoaded) Workshop.LoadCreations(); }));
        OpenQuick(a, b, label, null, null, picks);
    }

    // ---------- abilities ----------

    public const int MaxAbilities = 4;

    /// <summary>Add or change one ability of something you made. Every copy of it changes with it.</summary>
    private void QuickAbility(Vector2 a, Vector2 b, BagEntry e, int i)
    {
        var now = i < e.Item.Data.Abilities.Count ? e.Item.Data.Abilities[i] : null;
        void Change(Action<List<ItemAbility>> set)
        {
            var copy = e.Item.Clone();
            set(copy.Data.Abilities);
            set(e.Item.Data.Abilities);
            Ses.Act(api => api.SaveItem(copy), _ => Workshop.Load(true), "Saved.");
        }
        OpenQuick(a, b, now == null ? "New ability" : now.Name,
            [new("Ability", now?.Name ?? "", 40, "Piercing, Strength +5%, First Strike..."), new("What it does", now?.Text ?? "", 160)],
            f =>
            {
                var (n, t) = (f[0].Value.Trim(), f[1].Value.Trim());
                if (n == "") return;
                Change(l => { var ab = new ItemAbility { Name = n, Text = t }; if (i < l.Count) l[i] = ab; else l.Add(ab); });
            },
            now == null ? null : [new("Remove", () => Change(l => { if (i < l.Count) l.RemoveAt(i); }))]);
    }
}
