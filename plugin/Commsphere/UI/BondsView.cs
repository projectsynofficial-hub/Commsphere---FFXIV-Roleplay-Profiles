using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Bonds: what two characters are to each other, on both profiles once both have said yes. Each side has its own
/// word for it. One can also be kept private: then it's only on this PC, and they aren't asked.
/// </summary>
public sealed partial class MainWindow
{
    private long bondSel = -1;
    private string bondText = "";
    private long bondTextFor = -1;
    private string bondAsk = "";
    private static readonly string[] BondIdeas = ["Friend", "Best friend", "Rival", "Partner", "Spouse", "Sibling", "Sworn sibling", "Parent", "Child", "Mentor", "Student", "Employer", "Captain", "Teammate", "Nemesis"];

    private void BondsPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        Panel(pMin, pMax);
        if (Ses.Current is not { } c) { NeedLink(pMin, "Bonds belong to the character you're playing."); return; }
        Story.EnsureBonds();
        ColumnHeader(lx, lw, top, "Name", null, "Status");
        RowLine(lx, lx + lw, top + 20 * S);
        var list = (Story.Bonds ?? []).OrderBy(b => b.Status == "open" && b.Incoming ? 0 : b.Status == "open" ? 1 : 2).ToList();
        // the ones you keep to yourself, after the shared ones
        foreach (var (k, p) in Cfg.PrivateBonds)
            if (list.All(b => Configuration.Key(b.Name, b.World) != k))
                list.Add(new Bond { Id = -2 - (uint)k.GetHashCode(), Name = p.Name, World = p.World, Display = p.Display != "" ? p.Display : p.Name, Label = p.Word, Status = "private" });
        var y = top + 26 * S;
        foreach (var b in list)
        {
            if (y + 40 * S > pMax.Y) break;
            var wait = b.Status == "open";
            if (ListRow($"##bond{b.Id}", lx, lw, y, bondSel == b.Id, b.Display, FromHex(b.Color, White), wait && b.Incoming ? null : b.Label, LightAqua,
                    b.Status == "private" ? "Private" : wait ? b.Incoming ? "Asking you" : "Waiting" : b.Shown ? "Shown" : "Hidden", wait ? b.Incoming ? Gold : Soft : b.Status != "private" && b.Shown ? Green : Soft))
                bondSel = b.Id;
            y += 40 * S;
        }
        var s = list.FirstOrDefault(b => b.Id == bondSel);
        if (s == null)
        {
            PanelText(pMin, "", (Story.Bonds == null ? "Loading...\n\n" : list.Count == 0 ? "No bonds yet.\n\n" : "") +
                "A bond says what someone is to your character: rival, sworn sibling, the captain who found them. It shows on both profiles once you've both agreed, and each of you picks your own word for it. You can also keep one to yourself.\n\nTo start one, open their profile and press Bond.");
            Hints(pMin, max, ("F", "Refresh", Story.LoadBonds));
            return;
        }
        if (bondTextFor != s.Id) { bondTextFor = s.Id; bondText = s.Label; }
        var x = pMin.X + 30 * S;
        var right = pMax.X - 30 * S;
        using (Use(Blitz.Title)) Text(new Vector2(x, pMin.Y + 20 * S), Fit(s.Display, right - x), FromHex(s.Color, White));
        using (Use(Small)) Text(new Vector2(x, pMin.Y + 58 * S), $"{s.Name} @ {s.World}", Soft);
        VioletLine(x - 4 * S, right, pMin.Y + 84 * S);
        var yy = pMin.Y + 104 * S;
        var asking = s.Status == "open" && s.Incoming;
        var first = s.Display.Split(' ')[0];
        if (s.Theirs != "")
        {
            using (Use(Small)) Text(new Vector2(x, yy), $"To {first}, you are their", Teal);
            using (Use(Menu)) Text(new Vector2(x, yy + 20 * S), s.Theirs, Gold);
            yy += 60 * S;
        }
        else if (s.Status == "open") { using (Use(Small)) Text(new Vector2(x, yy), "They haven't answered yet.", Soft); yy += 34 * S; }
        Options.PushFieldStyle();
        using (Use(Small)) Text(new Vector2(x, yy), $"To you, {first} is your", Teal);
        BondField("##bondlabel", ref bondText, new Vector2(x, yy + 20 * S), Math.Min(360 * S, right - x));
        yy += 70 * S;
        Options.PopFieldStyle();
        if (s.Status == "private") { using (Use(Small)) Text(new Vector2(x, yy), "Only you see this. They haven't been asked.", Soft); }
        else if (!asking && TickBox("##bondshow", "Show it on my profile", s.Shown, new Vector2(x, yy), 280 * S))
        {
            var on = !s.Shown;
            Ses.Act(api => api.SaveBond(s.Id, c.Id, s.Label, on, false), _ => { s.Shown = on; Plugin.Cache.Forget(); }, on ? "Shown on your profile." : "Hidden from your profile. Theirs is up to them.");
        }
        var text = bondText.Trim();
        void Changed() { Story.LoadBonds(); Plugin.Cache.Forget(); }
        var hints = new List<(string, string, Action)>();
        if (s.Status == "private")
        {
            if (text != "" && text != s.Label) hints.Add(("S", "Save", () => { Story.KeepPrivate(s.Name, s.World, s.Display, text); bondTextFor = -1; }));
            hints.Add(("K", "Ask them", () => { if (text != "") SendAsk(s.Name, s.World, s.Display, text); }));
            hints.Add(("D", "Remove", () => { Story.KeepPrivate(s.Name, s.World, s.Display, ""); bondSel = -1; }));
        }
        else if (asking)
        {
            hints.Add(("A", "Accept", () =>
            {
                if (text == "") { Ses.Note($"Say what {first} is to you first.", true); return; }
                Ses.Act(api => api.SaveBond(s.Id, c.Id, text, true, true), _ => Changed(), "It's on both your profiles now.");
            }));
            hints.Add(("N", "No thanks", () => Ses.Act(api => api.EndBond(s.Id, c.Id), _ => { bondSel = -1; Changed(); }, "Turned down. They aren't told.")));
        }
        else
        {
            if (text != "" && text != s.Label) hints.Add(("S", "Save", () => Ses.Act(api => api.SaveBond(s.Id, c.Id, text, s.Shown, false), _ => Changed(), "Saved.")));
            hints.Add(("D", s.Status == "open" ? "Take it back" : "End it", () => Confirm.Ask(s.Status == "open" ? "Take back the request?" : $"End the bond with {s.Display}?",
                s.Status == "open" ? "They won't see it any more." : "It comes off both profiles.", s.Status == "open" ? "Take it back" : "End it",
                () => Ses.Act(api => api.EndBond(s.Id, c.Id), _ => { bondSel = -1; Changed(); }, "Done."))));
        }
        hints.Add(("V", "Their profile", () => { ShowPlayer(s.Name, s.World); profileReturn = Page.Bonds; }));
        Hints(pMin, max, hints.ToArray());
    }

    /// <summary>A free text field with a list of common words beside it.</summary>
    private static void BondField(string id, ref string text, Vector2 at, float w)
    {
        ImGui.SetCursorScreenPos(at);
        ImGui.SetNextItemWidth(w - 40 * S);
        ImGui.InputTextWithHint(id, "Rival, sworn sister, old captain...", ref text, 40);
        ImGui.SetCursorScreenPos(at + new Vector2(w - 34 * S, 0));
        if (ImGui.ArrowButton(id + "more", ImGuiDir.Down)) ImGui.OpenPopup(id + "ideas");
        if (ImGui.BeginPopup(id + "ideas"))
        {
            foreach (var n in BondIdeas) if (ImGui.Selectable(n)) text = n;
            ImGui.EndPopup();
        }
    }

    /// <summary>The Bond row on someone's profile, as you see it. "" when they're nothing to you yet.</summary>
    private static string BondLine(PublicProfile prof)
    {
        if (Ses.Current == null) return "";
        var first = (prof.Card?.DisplayName(prof.Name) ?? prof.Name).Split(' ')[0];
        if (Story.BondWith(prof.Name, prof.World) is { } b)
            return b.Status != "open" ? $"{b.Label}  (you're their {b.Theirs})"
                : b.Incoming ? $"{first} is asking: you're their {b.Theirs}"
                : $"{b.Label}  (asked, no answer yet)";
        var mine = Story.BondWord(prof.Name, prof.World);
        return mine != "" ? $"{mine}  (private)" : "";
    }

    private void SendAsk(string name, string world, string display, string word)
    {
        if (Ses.Current is not { } c) return;
        Ses.Act(api => api.AskBond(c.Id, name, world, word), r =>
        {
            Ses.Note(r.Accepted ? "They'd asked you too, so it's on both your profiles now." : $"Asked. {display.Split(' ')[0]} has to say yes before others see it.");
            Story.KeepPrivate(name, world, display, "");   // it's between the two of you now
            Story.LoadBonds();
            if (r.Accepted) Plugin.Cache.Forget();
        });
    }

    /// <summary>What someone is to you, from their profile: ask, answer, change or end it, all in the one place.</summary>
    private void BondPopup(PublicProfile prof)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("bondpop"))
        {
            var name = prof.Card?.DisplayName(prof.Name) ?? prof.Name;
            var first = name.Split(' ')[0];
            var (n, w) = (prof.Name, prof.World);
            var bond = Story.BondWith(n, w);
            var word = Story.BondWord(n, w);
            if (ImGui.IsWindowAppearing()) bondAsk = word;
            Options.VioletTitle($"Bond with {name}");
            var asking = bond is { Status: "open", Incoming: true };
            ImGui.TextColored(asking ? Gold : Soft,
                asking ? $"{first} says you're their {bond!.Theirs}. What is {first} to you?"
                : bond?.Status == "open" ? $"You've asked. {first} hasn't answered yet, so only the two of you see it."
                : bond != null ? $"You're their {bond.Theirs}. It's on both your profiles."
                : $"What is {first} to you? It goes on both profiles once they say yes.");
            var p = ImGui.GetCursorScreenPos();
            BondField("##bondask", ref bondAsk, p, 380 * S);
            ImGui.SetCursorScreenPos(p + new Vector2(0, 38 * S));
            var text = bondAsk.Trim();
            void Changed() { Story.LoadBonds(); Plugin.Cache.Forget(); }
            if (Ses.Current is { } c)
            {
                if (bond == null)
                {
                    if (Options.Btn("Ask them") && text != "") { SendAsk(n, w, name, text); ImGui.CloseCurrentPopup(); }
                    ImGui.SameLine();
                    if (Options.Btn("Keep it private") && text != "") { Story.KeepPrivate(n, w, name, text); ImGui.CloseCurrentPopup(); }
                    if (word != "")
                    {
                        ImGui.SameLine();
                        if (Options.Btn("Remove")) { Story.KeepPrivate(n, w, name, ""); ImGui.CloseCurrentPopup(); }
                    }
                }
                else if (asking)
                {
                    if (Options.Btn("Accept") && text != "")
                    {
                        Ses.Act(api => api.SaveBond(bond.Id, c.Id, text, true, true), _ => { Story.KeepPrivate(n, w, name, ""); Changed(); }, "It's on both your profiles now.");
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.SameLine();
                    if (Options.Btn("No thanks")) { Ses.Act(api => api.EndBond(bond.Id, c.Id), _ => Changed(), "Turned down. They aren't told."); ImGui.CloseCurrentPopup(); }
                }
                else
                {
                    if (Options.Btn("Save") && text != "")
                    {
                        if (text != bond.Label) Ses.Act(api => api.SaveBond(bond.Id, c.Id, text, bond.Shown, false), _ => Changed(), "Saved.");
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.SameLine();
                    var open = bond.Status == "open";
                    if (Options.Btn(open ? "Take it back" : "End it"))
                    {
                        void End() => Ses.Act(api => api.EndBond(bond.Id, c.Id), _ => Changed(), "Done.");
                        if (open) End();
                        else Confirm.Ask($"End the bond with {name}?", "It comes off both profiles.", "End it", End);
                        ImGui.CloseCurrentPopup();
                    }
                }
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }
}
