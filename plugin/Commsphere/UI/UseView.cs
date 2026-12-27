using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

public sealed partial class MainWindow
{
    // ---------- using something on your party ----------

    /// <summary>What's about to be used, the thing in your bag if it's one, and the page it was picked on.</summary>
    private sealed record Using(Move Move, BagEntry? Entry, string Where);
    private Using? use;

    private void OpenUse(Move m, BagEntry? e, string where)
    {
        if (Vitals.WhyNot(m) is { Length: > 0 } why) { Sfx.Request(Sfx.Kind.Error); Ses.Note(why); return; }
        use = new Using(m, e, where);
        Sfx.Request(Sfx.Kind.Open);
    }

    private void OpenMedicine(BagEntry e, string where)
    {
        if (BattleItems.Behind(e) is not { } s) return;
        if (!Vitals.Outside(s.Move)) { Sfx.Request(Sfx.Kind.Error); Ses.Note("For use in battle, on somebody who's down."); return; }
        OpenUse(s.Move, e, where);
    }

    private void CloseUse() { use = null; Sfx.Request(Sfx.Kind.Back); }

    /// <summary>
    /// Who to use it on, as in FFX: what it is and how many are left along the top, then your party, each on their own bar with their
    /// HP and MP. It stays up, so you can go on using it, until there's none left or you go back. Gives what the help line should say.
    /// </summary>
    private string UsePage(float x0, float x1, float y, float bottom)
    {
        var (m, entry, _) = use!;
        var left = m.Kind == MoveKind.Item ? BattleItems.Have().FirstOrDefault(s => s.Move.Name == m.Name)?.Count ?? 0 : -1;
        // a right click anywhere goes back, as it does in a battle
        if (left == 0 || ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { if (left != 0) CloseUse(); else use = null; return ""; }
        var help = m.Does.Replace(" Your next turn comes sooner.", "").Replace(" Your next turn comes later.", "");

        var top = new Vector2(x0 + (x1 - x0) * 0.22f, y);
        var end = new Vector2(x1 - (x1 - x0) * 0.22f, y + 46 * S);
        if (left > 0) ItemRow(top, end, entry?.Item ?? new WsItem { Name = m.Name }, left, false);
        else
        {
            FadeBar(top, end, new Vector4(0.28f, 0.48f, 0.90f, 0.46f));
            FadeBar(top, new Vector2(end.X, top.Y + 1.4f * S), new Vector4(0.85f, 0.94f, 1f, 0.85f));
            FadeBar(top with { Y = end.Y - 2 * S }, end, new Vector4(0.01f, 0.03f, 0.12f, 0.9f));
            using (Use(Menu))
            {
                Marks.Draw(Marks.Of(m), new Vector2(top.X + 64 * S, y + 22 * S), 12 * S);
                Text(new Vector2(top.X + 90 * S, y + (46 * S - Measure(m.Name).Y) / 2), m.Name, White);
                var cost = $"{m.Cost} MP";
                Text(new Vector2(end.X - 60 * S - Measure(cost).X, y + (46 * S - Measure(cost).Y) / 2), cost, Aqua);
            }
        }
        y += 66 * S;

        var who = Together();
        if (Aimed() is { } t && who.All(p => p.Name != t.Name || p.World != t.World) && Duel.Here(t.Name, t.World) is { } o) who.Add(new Member(t.Name, t.World, "", 0, o));
        if (m.SelfOnly) who = who.Take(1).ToList();
        var ready = who.Select((p, i) => (P: p, Me: i == 0, Prof: i == 0 ? MyProfile() : Plugin.Cache.Get(p.Name, p.World))).Select(p => (p.P, p.Me, p.Prof,
            Why: p.Me ? "" : p.P.Off ? "Offline" : p.Prof == null ? "Loading" : p.Prof is not { Found: true, Card: not null } ? "Not on Commsphere" : Duel.Here(p.P.Name, p.P.World) == null ? "Too far away" : "")).ToList();
        var pitch = Math.Min(64 * S, (bottom - y) / Math.Max(1, ready.Count));
        var spots = ready.Select((_, i) => new Vector2(x0 + 44 * S, y + i * pitch)).ToList();
        var size = new Vector2(x1 - x0 - 44 * S, 50 * S);
        var over = ready.FindIndex(p => p.Why == "" && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(spots[ready.IndexOf(p)], spots[ready.IndexOf(p)] + size));
        for (var i = 0; i < ready.Count; i++)
        {
            var (p, me, prof, why) = ready[i];
            var at = spots[i];
            // one for everybody has them all pointed at
            var lit = over == i || m.Area && over >= 0 && why == "";
            if (why != "")
            {
                FadeBar(at, at + size, new Vector4(0.10f, 0.16f, 0.32f, 0.7f));
                using (Use(Menu))
                {
                    Text(at + new Vector2(38 * S, (size.Y - Measure(p.Name).Y) / 2), p.Name, Soft);
                    Text(new Vector2(at.X + size.X - 60 * S - Measure(why).X, at.Y + (size.Y - Measure(why).Y) / 2), why, Soft);
                }
                continue;
            }
            NameBar(at.X, at.X + size.X, at.Y, prof?.Card, prof?.Status, p.Name, p.World, true);
            var (clicked, _) = Hit($"##use{i}", at, size);
            if (lit)
            {
                DL.AddRect(at - new Vector2(2 * S), at + size + new Vector2(2 * S), U(Gold with { W = Pulse }), 0, ImDrawFlags.None, 2 * S);
                Cursor(new Vector2(x0 + 4 * S, at.Y + size.Y / 2));
            }
            if (!clicked) continue;
            if (Vitals.WhyNot(m) is { Length: > 0 } no) { Sfx.Request(Sfx.Kind.Error); Ses.Note(no); continue; }
            Sfx.Request(Sfx.Kind.Confirm);
            var others = ready.Where(x => !x.Me && x.Why == "").Select(x => (x.P.Name, x.P.World)).ToList();
            Vitals.Use(m, m.Area || me, m.Area ? others : me ? [] : [(p.Name, p.World)]);
        }
        return help;
    }

    /// <summary>A bar that's solid in the middle and fades away towards both ends.</summary>
    private static void FadeBar(Vector2 a, Vector2 b, Vector4 c)
    {
        var (l, r) = (a.X + (b.X - a.X) * 0.14f, b.X - (b.X - a.X) * 0.12f);
        uint on = U(c), off = U(c with { W = 0 });
        DL.AddRectFilledMultiColor(a, new Vector2(l, b.Y), off, on, on, off);
        DL.AddRectFilled(new Vector2(l, a.Y), new Vector2(r, b.Y), on);
        DL.AddRectFilledMultiColor(new Vector2(r, a.Y), b, on, off, off, on);
    }

    /// <summary>How many, in a black disc with a silver rim.</summary>
    private static void CountBall(Vector2 c, float r, string n)
    {
        DL.AddCircleFilled(c, r, U(0.62f, 0.68f, 0.78f, 1f), 32);
        DL.AddCircleFilled(c, r - 1.6f * S, U(0.03f, 0.03f, 0.05f, 1f), 32);
        DL.AddCircle(c, r - 4 * S, U(1, 1, 1, 0.16f), 32, 1f);
        using (Use(n.Length > 2 ? Small : Num)) Text(c - Measure(n) / 2, n, White);
    }
}
