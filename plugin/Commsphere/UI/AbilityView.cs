using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The Abilities page, laid out like the game's: one list in two columns, each on a purple bar with a small mark for
/// what kind it is and what it costs in the round badge. Pointing at one puts what it does in the HELP line.
/// </summary>
public sealed partial class MainWindow
{
    public const int MaxCharAbilities = 40;

    /// <summary>What the pointed-at ability does, for the HELP line on the next frame.</summary>
    private string abilityHelp = "";

    private void AbilitiesBody(float x0, float x1, float y, float bottom, Card card, PublicProfile prof)
    {
        var mine = Mine(card);
        var worn = MyChar(prof) && Ses.Current!.ActiveCard == card.Id;
        // in the game's order: Skill, Special, White Magic, Black Magic; then as they were added
        // unless they're written by hand, they come from the class; a blitzball technique is theirs either way
        var set = BattleStats.Set(card.Characteristics);
        var list = card.Characteristics.Abilities.Select((a, i) => (A: a, I: i)).Where(e => e.A.Name.Trim() != "" && (!set || e.A.Kind == 4))
            .Concat(BattleStats.Abilities(card.Characteristics).Select((a, i) => (A: a, I: -1 - i))).OrderBy(e => Order(e.A.Kind)).ToList();
        abilityHelp = "";
        if (list.Count == 0 && !mine)
        {
            using (Use(Menu)) Text(new Vector2(x0 + 14 * S, y + 6 * S), "No abilities.", Soft);
            return;
        }
        ImGui.SetCursorScreenPos(new Vector2(x0, y));
        if (ImGui.BeginChild("##ffxabil", new Vector2(x1 - x0 + 10 * S, Math.Max(60 * S, bottom - y))))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var o = ImGui.GetCursorScreenPos();
            var side = (x1 - x0) * 0.01f;
            var between = (x1 - x0) * 0.04f;
            var size = new Vector2((x1 - x0 - side * 2 - between) / 2, 36 * S);
            var pitch = 48 * S;
            var room = card.Characteristics.Abilities.Count(x => !set || x.Kind == 4) < MaxCharAbilities;
            var top = o.Y + 8 * S;
            var craft = worn && set;      // your own, set by your class: how they look is yours to change
            // what they do in a fight, then what they do with a ball
            foreach (var ball in new[] { false, true })
            {
                var part = list.Where(e => e.A.Kind == 4 == ball).ToList();
                var add = mine && room && (ball || !set);
                if (part.Count == 0 && !add) continue;
                if (ball)
                {
                    using (Use(Menu)) Text(new Vector2(o.X + side + 2 * S, top), "Blitzball", Gold);
                    DL.AddRectFilledMultiColor(new Vector2(o.X + side, top + 30 * S), new Vector2(x1 - side, top + 31.5f * S), U(Gold with { W = 0.8f }), U(Gold with { W = 0f }), U(Gold with { W = 0f }), U(Gold with { W = 0.8f }));
                    top += 42 * S;
                }
                Vector2 At(int i) => new(o.X + side + i % 2 * (size.X + between), top + i / 2 * pitch);
                for (var i = 0; i < part.Count; i++)
                {
                    var (a, idx) = part[i];
                    var p = At(i);
                    var (click, hov) = Hit($"##cab{idx}", p, size);
                    if (hov) abilityHelp = a.Text.Trim() != "" ? a.Text.Trim() : AbilityKinds[Math.Clamp(a.Kind, 0, AbilityKinds.Length - 1)];
                    StatBar(p, size, a.Name.Trim(), a.Cost.Trim(), hov && mine, Math.Clamp(a.Kind, 0, AbilityKinds.Length - 1));
                    if (click && mine && idx >= 0) QuickCharAbility(p, p + size, card, idx, worn);
                    else if (click && worn && HealPicks(a) is var heals) OpenQuick(p, p + size, a.Name.Trim(), null, null, [.. heals, .. SynthPick(a), new(heals.Count > 0 ? "Say it in chat" : $"Use {a.Name.Trim()}", () => RollCommand.UseAbility(a), Right: a.Rolls != "" ? $"rolls {a.Rolls}" : "")]);
                }
                if (add)
                {
                    var p = At(part.Count);
                    var (click, hov) = Hit($"##cabadd{ball}", p, size);
                    StatBar(p, size, ball ? "Add a blitzball technique" : "Add an ability", "+", hov, -1, 0.45f);
                    if (click) { if (ball) AddOf(p, p + size, card, 4); else QuickAddAbility(p, p + size, card); }
                }
                var extra = add ? 1 : 0;
                if (!ball && craft)
                {
                    var p = At(part.Count + extra++);
                    var (click, hov) = Hit("##cabsynth", p, size);
                    if (hov) abilityHelp = "Change the name, category, animation, VFX and hits of your abilities.";
                    StatBar(p, size, "Ability Synthesis", "\u203A", hov, -1, 0.45f);
                    if (click) OpenSynthesis();
                }
                top += (part.Count + extra + 1) / 2 * pitch + 8 * S;
            }
            ImGui.SetCursorScreenPos(new Vector2(o.X, top + 6 * S));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
    }

    private List<QuickPick> SynthPick(CharAbility a) => a.Action == 0 && a.Kind != 5 ? [] : [new("Ability Synthesis", () => OpenSynthesis(a.Action, a.Action == 0), Right: "name and looks")];

    /// <summary>The game's order, with the Overdrive before anything FFX hasn't got.</summary>
    private static int Order(int kind) => kind switch { 5 => 4, 4 => 5, _ => Math.Clamp(kind, 0, 3) };

    /// <summary>The mark for its kind: a blade, a ring, a light diamond, a dark diamond, a ball.</summary>
    private static void KindMark(Vector2 c, float r, int kind)
    {
        var light = U(0.93f, 0.95f, 1f, 1f);
        var dark = U(0.10f, 0.08f, 0.26f, 1f);
        void Tile(uint back, uint gem)
        {
            DL.AddRectFilled(c - new Vector2(r), c + new Vector2(r), back, 2 * S);
            DL.AddRect(c - new Vector2(r), c + new Vector2(r), light, 2 * S, ImDrawFlags.None, 1.2f * S);
            var g = r * 0.66f;
            DL.AddQuadFilled(c - new Vector2(0, g), c + new Vector2(g, 0), c + new Vector2(0, g), c - new Vector2(g, 0), gem);
        }
        switch (kind)
        {
            case 0:   // skill
                DL.AddLine(c + new Vector2(-r, r), c + new Vector2(r, -r), light, 2.6f * S);
                DL.AddLine(c + new Vector2(-r * 0.75f, -r * 0.05f), c + new Vector2(r * 0.05f, r * 0.75f), light, 2.2f * S);
                break;
            case 1:   // special
                DL.AddCircle(c, r, light, 20, 2f * S);
                DL.AddLine(c - new Vector2(0, r), c + new Vector2(0, r), light, 1.8f * S);
                DL.AddLine(c - new Vector2(r * 0.6f, 0), c + new Vector2(r * 0.6f, 0), light, 1.8f * S);
                break;
            case 2: Tile(light, dark); break;
            case 3: Tile(dark, light); break;
            case 5:   // overdrive
                for (var i = 0; i < 4; i++)
                {
                    var (s, k) = MathF.SinCos(i * MathF.PI / 2 - MathF.PI / 2);
                    var d = new Vector2(k, s);
                    var n = new Vector2(-s, k) * r * 0.30f;
                    DL.AddTriangleFilled(c + n, c - n, c + d * r * 1.25f, U(1f, 0.72f, 0.22f, 1f));
                }
                DL.AddCircleFilled(c, r * 0.32f, light, 12);
                break;
            default:  // blitzball
                DL.AddCircleFilled(c, r, U(0.45f, 0.85f, 1f, 1f), 20);
                DL.AddCircle(c, r, light, 20, 1.4f * S);
                DL.AddLine(c + new Vector2(-r * 0.8f, -r * 0.4f), c + new Vector2(r * 0.8f, r * 0.4f), U(0.1f, 0.25f, 0.6f, 1f), 1.8f * S);
                break;
        }
    }

    // ---------- changing them ----------

    private static readonly string[] AbilityKinds = ["Skill", "Special", "White Magic", "Black Magic", "Blitzball", "Overdrive"];

    private static readonly (string Name, string Cost, string Text)[][] AbilityIdeas =
    [
        [
            ("Quick Hit", "12", "A fast strike that leaves them ready to move again."), ("Power Break", "8", "A blow that saps the target's strength."),
            ("Armor Break", "12", "A blow that cracks the target's defenses."), ("Magic Break", "8", "A blow that dulls the target's magic."),
            ("Mental Break", "12", "A blow that leaves the target open to magic."), ("Dark Attack", "5", "A strike that blinds."),
            ("Silence Attack", "5", "A strike that takes the target's voice."), ("Sleep Attack", "5", "A strike that puts the target to sleep."),
            ("Delay Attack", "8", "A strike that slows the target down."), ("Mug", "10", "Hits, and lifts something while they're at it."),
        ],
        [
            ("Cheer", "", "Lifts everyone: they hit harder and hold up better."), ("Focus", "", "Sharpens everyone's magic, and their guard against it."),
            ("Aim", "", "Steadies everyone's aim."), ("Reflex", "", "Has everyone quicker on their feet."), ("Luck", "", "Turns everyone's luck around."),
            ("Pray", "", "Mends everyone a little."), ("Guard", "", "Steps in front of a friend."), ("Sentinel", "", "Takes the hits for everyone, braced."),
            ("Steal", "", "Takes something off the target."), ("Flee", "", "Gets everyone out of there."), ("Provoke", "4", "Makes the target come after them."),
            ("Threaten", "12", "Freezes the target with fear."), ("Lancet", "", "Draws strength out of the target."), ("Entrust", "8", "Gives their limit charge to a friend."),
        ],
        [
            ("Cure", "4", "Heals a little."), ("Cura", "10", "Heals a lot."), ("Curaga", "20", "Heals almost anything."), ("Esuna", "5", "Clears poison, sleep and the like."),
            ("Life", "18", "Brings someone back on their feet."), ("Haste", "8", "Speeds one person up."), ("Hastega", "30", "Speeds everyone up."), ("Slow", "12", "Slows the target down."),
            ("Protect", "12", "A barrier against blows."), ("Shell", "10", "A barrier against magic."), ("Reflect", "14", "Bounces spells back."), ("Regen", "40", "Heals bit by bit."),
            ("Dispel", "12", "Strips the target's magic away."), ("Scan", "1", "Reads the target."), ("Holy", "85", "Burns with holy light."),
        ],
        [
            ("Fire", "4", "Fire."), ("Blizzard", "4", "Ice."), ("Thunder", "4", "Lightning."), ("Water", "4", "Water."),
            ("Fira", "8", "Stronger fire."), ("Blizzara", "8", "Stronger ice."), ("Thundara", "8", "Stronger lightning."), ("Watera", "8", "Stronger water."),
            ("Firaga", "16", "The strongest fire."), ("Bio", "10", "Poisons the target."), ("Drain", "12", "Takes the target's life for their own."),
            ("Osmose", "", "Takes the target's magic for their own."), ("Flare", "54", "A burst no element can block."), ("Ultima", "90", "Everything they've got, at everyone."),
        ],
        [
            ("Power Shot", "", "A shot that goes through a block."), ("Curve Shot", "", "A shot that bends around the keeper."), ("Hard Tackle", "", "Knocks the ball loose."),
            ("Quick Pass", "", "Gone before anyone can close in."), ("Long Dive", "", "Gets a hand to anything near the goal."),
        ],
        [
            ("Swordplay", "", "A flurry of everything they know with a blade."), ("Bushido", "", "A swordmaster's secret art."), ("Fury", "", "One spell after another, as fast as they can cast."),
            ("Grand Summon", "", "Calls an ally in at full strength."), ("Slots", "", "Leaves it to luck, spectacularly."), ("Mix", "", "Two things that shouldn't go together, thrown."),
        ],
    ];

    /// <summary>First which kind, then the ones the game has (one click adds it) or their own.</summary>
    private void QuickAddAbility(Vector2 a, Vector2 b, Card card)
        => OpenQuick(a, b, "Add an ability", null, null, AbilityKinds.Select((k, i) => (k, i)).Where(x => x.i != 4).Select(x => new QuickPick(x.k, () => AddOf(a, b, card, x.i))).ToList());

    private void AddOf(Vector2 a, Vector2 b, Card card, int kind)
    {
        var have = card.Characteristics.Abilities.Select(x => x.Name.Trim().ToLowerInvariant()).ToHashSet();
        void Put(CharAbility ab) => EditCard(card, c => { if (c.Characteristics.Abilities.Count < MaxCharAbilities) c.Characteristics.Abilities.Add(ab.Copy()); });
        OpenQuick(a, b, AbilityKinds[kind], AbilityFields(new CharAbility()), f => { if (Read(f, kind) is { } ab) Put(ab); },
            AbilityIdeas[kind].Where(t => !have.Contains(t.Name.ToLowerInvariant()))
                .Select(t => new QuickPick(t.Name, () => Put(new CharAbility { Name = t.Name, Kind = kind, Cost = t.Cost, Text = t.Text }), Right: t.Cost != "" ? $"{t.Cost} MP" : "")).ToList());
    }

    private static List<QuickField> AbilityFields(CharAbility a) =>
    [
        new("Name", a.Name, 32), new("What it does", a.Text, 160), new("Cost", a.Cost, 6, "MP, or empty for free"), new("Rolls", a.Rolls, 30, "A stat or dice: Magic, 2d6+1"),
    ];

    private static CharAbility? Read(List<QuickField> f, int kind)
    {
        var v = f.Select(x => x.Value.Trim()).ToArray();
        return v[0] == "" ? null : new CharAbility { Name = v[0], Text = v[1], Cost = v[2], Rolls = v[3], Kind = kind };
    }

    private void QuickCharAbility(Vector2 a, Vector2 b, Card card, int i, bool worn)
    {
        var ab = card.Characteristics.Abilities[i];
        var picks = new List<QuickPick>();
        if (worn) picks.Add(new($"Use {ab.Name.Trim()}", () => RollCommand.UseAbility(ab), Right: ab.Rolls.Trim() != "" ? $"rolls {ab.Rolls.Trim()}" : ""));
        picks.Add(new("Remove", () => EditCard(card, c => { if (i < c.Characteristics.Abilities.Count) c.Characteristics.Abilities.RemoveAt(i); })));
        OpenQuick(a, b, AbilityKinds[Math.Clamp(ab.Kind, 0, AbilityKinds.Length - 1)], AbilityFields(ab), f =>
        {
            if (Read(f, ab.Kind) is { } now) EditCard(card, c => { if (i < c.Characteristics.Abilities.Count) c.Characteristics.Abilities[i] = now.Copy(); });
        }, picks);
    }
}
