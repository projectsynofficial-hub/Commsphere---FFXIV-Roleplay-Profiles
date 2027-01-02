using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Asking another player to battle, and being asked. The first shows who's with them and how many you want on each side; the
/// second is Battle or Flee.
/// </summary>
public sealed class ChallengeWindow : Window
{
    private string name = "", world = "";
    private DuelLook? look;
    private int mine = 1, theirs = 1, posts = 1;
    private Duel.Stage was;
    private bool block;

    public ChallengeWindow() : base("###CommsphereChallenge", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings)
    {
        RespectCloseHotkey = false;
    }

    /// <summary>You picked Battle on somebody.</summary>
    public void Ask(string name, string world)
    {
        if (Duel.Now != Duel.Stage.None) { IsOpen = true; return; }
        (this.name, this.world, look) = (name, world, null);
        Duel.Note = "";
        IsOpen = true;
        Duel.Look(name, world, l =>
        {
            look = l;
            // everyone, unless you make it fewer
            mine = 1 + l.Ours.Count;
            theirs = 1 + l.Party.Count;
            posts = Math.Clamp(l.Posts, 0, 2);
        });
    }

    public override void PreOpenCheck()
    {
        // it opens by itself when someone asks you, and goes when the battle's on or it's been called off
        var now = Duel.Now;
        if (now == was) return;
        // a random battle takes your party with it, with nothing to answer
        if (Duel.State?.Wild == true || Duel.Quests(Duel.State)) { was = now; IsOpen = false; return; }
        if (now == Duel.Stage.Asking && Duel.State?.Party == true) IsOpen = true;
        if (now == Duel.Stage.Joining) IsOpen = true;
        if (now == Duel.Stage.None && was == Duel.Stage.Asking && Duel.Note == "") IsOpen = false;
        if (now == Duel.Stage.Asked) { block = false; IsOpen = true; }
        if (now == Duel.Stage.Fighting) IsOpen = false;
        if (now == Duel.Stage.None && was is Duel.Stage.Asked or Duel.Stage.Joined or Duel.Stage.Joining) IsOpen = false;
        was = now;
    }

    public override void PreDraw()
    {
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.Pos + vp.Size * new Vector2(0.5f, 0.38f), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.03f, 0.06f, 0.18f, 0.96f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.55f, 0.9f, 1f, 0.6f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
    }

    public override void PostDraw() { ImGui.PopStyleVar(2); ImGui.PopStyleColor(2); }

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        Fs = 1;
        Options.PushFieldStyle();
        ImGui.Dummy(new Vector2(460 * S, 1));
        switch (Duel.Now)
        {
            case Duel.Stage.Asked: Asked(Duel.State!); break;
            case Duel.Stage.Joining: Joining(Duel.State!); break;
            case Duel.Stage.Asking or Duel.Stage.Joined: Waiting(Duel.State!); break;
            default: Asking(); break;
        }
        ImGui.Dummy(new Vector2(1, 4 * S));
        Options.PopFieldStyle();
        ClearFs();
    }

    private static void Title(string s) { using (Use(Menu)) ImGui.TextColored(Gold, s); ImGui.Dummy(new Vector2(1, 2 * S)); }

    private static bool Button(string label, float w, bool danger = false)
    {
        var p = ImGui.GetCursorScreenPos();
        var hit = Options.Plate(label, p, w * S, danger);
        ImGui.SetCursorScreenPos(p + new Vector2((w + 12) * S, 0));
        return hit;
    }

    private static void EndButtons() { ImGui.Dummy(new Vector2(1, 36 * S)); }

    private void Asking()
    {
        Title($"Battle {name}?");
        if (Duel.Note != "")
        {
            ImGui.TextColored(Orange, Duel.Note);
            if (Button("Close", 130)) { Duel.Note = ""; IsOpen = false; }
            EndButtons();
            return;
        }
        if (look == null) { ImGui.TextColored(Soft, "Looking..."); if (Button("Cancel", 130)) IsOpen = false; EndButtons(); return; }
        if (!look.Can)
        {
            ImGui.TextColored(White, Disguise.Of($"{name} {look.Why}"));
            if (Button("Close", 130)) IsOpen = false;
            EndButtons();
            return;
        }

        ImGui.TextColored(Aqua, "With them");
        if (look.Party.Count == 0) ImGui.TextColored(Soft, look.Size > 1 ? $"A party of {look.Size}, but nobody else here can battle." : "Nobody. They're on their own.");
        else
        {
            foreach (var p in look.Party) ImGui.TextColored(White, "   " + Disguise.Of(p.Display));
            ImGui.TextColored(Soft, $"{look.Party.Count + 1} of their party of {look.Size} can battle here.");
        }
        ImGui.Dummy(new Vector2(1, 4 * S));
        ImGui.TextColored(Aqua, "With you");
        if (look.Ours.Count == 0) ImGui.TextColored(Soft, "Nobody who can battle here.");
        foreach (var p in look.Ours) ImGui.TextColored(White, "   " + Disguise.Of(p.Display));
        ImGui.Dummy(new Vector2(1, 6 * S));
        // a leader's party goes where they do; anybody else can say how many of them to ask. Their side is all of them
        if (Wander.Leads) mine = 1 + look.Ours.Count;
        else if (look.Ours.Count > 0) Count("On your side, up to", ref mine, 1 + look.Ours.Count);
        mine = Math.Clamp(mine, 1, 1 + look.Ours.Count);
        theirs = 1 + look.Party.Count;

        // how they like it comes first: it's what they'll be asked to say yes to
        ImGui.Dummy(new Vector2(1, 4 * S));
        var likes = Math.Clamp(look.Posts, 0, 2);
        var own = Plugin.Config.Combat.PostVs;
        ImGui.TextColored(Aqua, "Posting");
        ImGui.TextColored(Soft, "   They like");
        ImGui.SameLine(130 * S);
        ImGui.TextColored(Gold, CombatConfig.Posting[likes]);
        if (own != likes) { ImGui.TextColored(Soft, "   You like"); ImGui.SameLine(130 * S); ImGui.TextColored(White, CombatConfig.Posting[own]); }
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Soft, "   This battle");
        ImGui.SameLine(130 * S);
        ImGui.SetNextItemWidth(200 * S);
        Options.Dropdown("##posts", "Posting", ref posts, CombatConfig.Posting, 200 * S);

        ImGui.Dummy(new Vector2(1, 6 * S));
        if (Button(mine == 1 && theirs == 1 ? "Battle" : $"Battle, {mine} on {theirs}", 190)) { if (CombatStage.CloseEnough(Duel.Here(name, world))) { Sfx.Request(Sfx.Kind.Confirm); Duel.Ask(name, world, mine, theirs, posts); } }
        if (Button("Cancel", 130)) { Sfx.Request(Sfx.Kind.Back); IsOpen = false; }
        EndButtons();
    }

    private static void Count(string label, ref int n, int most)
    {
        ImGui.PushID(label);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(White, label);
        ImGui.SameLine(210 * S);
        if (Options.SmallBtn(" - ") && n > 1) n--;
        ImGui.SameLine();
        ImGui.TextColored(Gold, n.ToString());
        ImGui.SameLine();
        if (Options.SmallBtn(" + ") && n < most) n++;
        ImGui.PopID();
    }

    private static void Sides(DuelState s)
    {
        if (s.Party)
        {
            ImGui.TextColored(Aqua, "Against");
            foreach (var n in s.Npcs.Where(n => n.Side != 0)) ImGui.TextColored(White, "   " + n.Name + (n.Boss ? "  (boss)" : ""));
            ImGui.Dummy(new Vector2(1, 4 * S));
            ImGui.TextColored(Aqua, "Your party");
            foreach (var p in s.People)
            {
                ImGui.TextColored(p.State == "out" ? Soft : White, "   " + Disguise.Of(p.Display));
                ImGui.SameLine(300 * S);
                var (word, col) = p.State switch { "in" => ("In", Gold), "out" => ("Sitting out", Orange), _ => ("Deciding", Soft) };
                ImGui.TextColored(col, word);
            }
            if (s.People.Count(p => p.State != "out") > Fight.Front) ImGui.TextColored(Soft, "Three fight at a time. The others wait to be switched in.");
            return;
        }
        var you = s.People.FirstOrDefault(p => p.You)?.Side ?? 0;
        foreach (var side in new[] { you, 1 - you })
        {
            ImGui.TextColored(Aqua, side == you ? "Your side" : "Other side");
            foreach (var p in s.People.Where(p => p.Side == side))
            {
                ImGui.TextColored(p.State == "out" ? Soft : White, "   " + Disguise.Of(p.Display));
                ImGui.SameLine(300 * S);
                var (word, col) = p.State switch { "in" => ("Battle", Gold), "out" => ("Fled", Orange), _ => ("Deciding", Soft) };
                ImGui.TextColored(col, word);
            }
        }
    }

    private static void Timer()
    {
        var p = ImGui.GetCursorScreenPos() + new Vector2(0, 6 * S);
        var w = ImGui.GetContentRegionAvail().X;
        DL.AddRectFilled(p, p + new Vector2(w, 5 * S), U(0.05f, 0.05f, 0.10f, 0.9f));
        DL.AddRectFilled(p, p + new Vector2(w * (float)Math.Clamp(Duel.Left / 45, 0, 1), 5 * S), U(Gold));
        ImGui.Dummy(new Vector2(1, 18 * S));
    }

    private void Joining(DuelState s)
    {
        var you = s.People.FirstOrDefault(p => p.You);
        Title(Disguise.Of(you?.State == "knock" ? $"Asking {s.People.FirstOrDefault(p => p.Id == you.Via)?.Display} to let you in" : "On your way in"));
        if (Button("Never mind", 150, true)) { Sfx.Request(Sfx.Kind.Back); Duel.Leave(); IsOpen = false; }
        EndButtons();
    }

    private void Waiting(DuelState s)
    {
        Title(Duel.Now == Duel.Stage.Asking ? s.Party ? "Waiting for your party" : $"Waiting for {s.People.FirstOrDefault(p => p.Lead && p.Side == 1)?.Display}" : "Getting ready");
        Sides(s);
        Timer();
        if (s.Party && Duel.Now == Duel.Stage.Asking && Button("Start now", 150)) { Sfx.Request(Sfx.Kind.Confirm); Duel.StartNow(); }
        if (Button(Duel.Now == Duel.Stage.Asking ? "Call it off" : "Flee", 150, true)) { Sfx.Request(Sfx.Kind.Back); Duel.Leave(); IsOpen = false; }
        EndButtons();
    }

    private void Asked(DuelState s)
    {
        var who = s.People.FirstOrDefault(p => p.Lead && p.Side == 0);
        var you = s.People.FirstOrDefault(p => p.You);
        Title(s.Party ? $"{who?.Display} is starting a battle. Are you in?" : you?.Side == 0 ? $"{who?.Display} wants you in a battle!" : $"{who?.Display} wants to battle!");
        if (s.Party || s.People.Count > 2) Sides(s);
        else ImGui.TextColored(Soft, who == null ? "" : Disguise.Of($"{who.Name}, {who.World}"));
        if (s.Posts >= 0) { ImGui.Dummy(new Vector2(1, 2 * S)); ImGui.TextColored(s.Posts == 2 ? Gold : White, CombatConfig.Posting[Math.Clamp(s.Posts, 0, 2)]); }
        Timer();
        if (Button(s.Party ? "I'm in" : "Battle", 190)) { Sfx.Request(Sfx.Kind.Confirm); Duel.Answer(true, false); return; }
        if (Button(s.Party ? "Sit out" : "Flee", 150, true)) { Sfx.Request(Sfx.Kind.Back); Duel.Answer(false, block); IsOpen = false; return; }
        EndButtons();
        if (s.Party) return;
        ImGui.Checkbox($"Block further battle requests from {who?.Name}", ref block);
        if (block) ImGui.TextColored(Soft, "Goes with Flee. You can unblock them in Settings, Battles.");
    }
}
