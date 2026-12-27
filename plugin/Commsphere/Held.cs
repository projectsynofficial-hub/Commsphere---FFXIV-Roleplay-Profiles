using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using GameCamera = FFXIVClientStructs.FFXIV.Client.Game.Camera;

namespace Commsphere;

/// <summary>
/// You stay where you are for as long as a battle lasts, as in FFX: no walking, however you do it (keys, both mouse buttons, a pad,
/// autorun), no jumping, and with the battle camera on, no turning it either. It's all let go the moment the battle's over.
/// </summary>
public static unsafe class Held
{
    /// <summary>You're in a battle of your own, rather than watching one.</summary>
    public static bool Still => CombatStage.Busy && CombatStage.Now != CombatStage.Phase.None;
    private static bool Fixed => Still && Plugin.Config.Combat.Camera;

    // what the game works your walking out from: how far left, how far ahead, and turning on the spot
    private delegate void WalkFn(void* self, float* left, float* ahead, float* turn, byte* back, byte* other, byte add);
    private static Hook<WalkFn>? walk;
    // and how much of your turning and zooming it passes on to the camera
    private delegate float ShareFn(GameCamera* cam);
    private static readonly Dictionary<nint, Hook<ShareFn>> shares = [];
    private static bool tried;

    private static void Ready()
    {
        if (tried) return;
        tried = true;
        try { walk = Plugin.Hooks.HookFromSignature<WalkFn>("E8 ?? ?? ?? ?? 80 7B 3E 00 48 8D 3D", Walk); walk.Enable(); }
        catch (Exception e) { walk = null; Plugin.Log.Warning(e, "Commsphere battle: only the movement keys can be held back"); }
        try
        {
            if (CameraManager.Instance() is var m && m != null && m->Camera != null)
                foreach (var i in new[] { 28, 30, 31 })        // how fast it zooms, and turns, across and up
                {
                    var at = (*(nint**)m->Camera)[i];
                    if (shares.ContainsKey(at)) continue;
                    Hook<ShareFn>? own = null;
                    own = Plugin.Hooks.HookFromAddress<ShareFn>(at, c => Fixed && c == CameraManager.Instance()->Camera ? 0 : own!.Original(c));
                    shares[at] = own;
                    own.Enable();
                }
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: the camera can't be held"); }
    }

    private static void Walk(void* self, float* left, float* ahead, float* turn, byte* back, byte* other, byte add)
    {
        walk!.Original(self, left, ahead, turn, back, other, add);
        if (!Still) return;
        *left = *ahead = *turn = 0;
        *back = 0;
    }

    private static readonly Dalamud.Game.ClientState.Keys.VirtualKey[] Keys =
        [Dalamud.Game.ClientState.Keys.VirtualKey.W, Dalamud.Game.ClientState.Keys.VirtualKey.A, Dalamud.Game.ClientState.Keys.VirtualKey.S, Dalamud.Game.ClientState.Keys.VirtualKey.D,
         Dalamud.Game.ClientState.Keys.VirtualKey.Q, Dalamud.Game.ClientState.Keys.VirtualKey.E];

    private static DateTime next;

    /// <summary>Every frame of a battle.</summary>
    public static void Tick()
    {
        Ready();
        Unstick();
        if (!Still) return;
        try
        {
            // no jumping, and without the first of those there's always the keys
            if (!BattleScreen.Typing)
            {
                Plugin.Keys[Dalamud.Game.ClientState.Keys.VirtualKey.SPACE] = false;
                if (walk == null) foreach (var k in Keys) Plugin.Keys[k] = false;
            }
            if (DateTime.UtcNow < next) return;
            next = DateTime.UtcNow.AddSeconds(0.5);
            // or you'd set off again the moment it's over
            if (InputManager.IsAutoRunning()) RpTag.Send("/automove off");
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle: holding still: " + e.Message); next = DateTime.UtcNow.AddSeconds(30); }
    }

    // ---------- a mouse that's let go without anybody noticing ----------

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    private static DateTime upSince = DateTime.MaxValue;

    /// <summary>
    /// When a window comes or goes between pressing a button and letting it go, whichever of the two heard the press may never hear
    /// the release. The game then keeps the pointer as if you were still turning the camera, and it's stuck. So if neither button
    /// is really down, both are told.
    /// </summary>
    private static void Unstick()
    {
        try
        {
            if (((GetAsyncKeyState(1) | GetAsyncKeyState(2) | GetAsyncKeyState(4)) & 0x8000) != 0) { upSince = DateTime.MaxValue; return; }
            var now = DateTime.UtcNow;
            if (upSince == DateTime.MaxValue) { upSince = now; return; }
            if ((now - upSince).TotalSeconds < 0.25) return;
            var io = ImGui.GetIO();
            for (var i = 0; i < 3; i++)
                if (ImGui.IsMouseDown((ImGuiMouseButton)i)) { io.AddMouseButtonEvent(i, false); Plugin.Log.Information($"Commsphere battle: mouse button {i} was let go without the windows hearing"); }
            var game = InputManager.Instance();
            if (game != null && game->MouseButtonHoldStateRaw != 0)
            {
                Plugin.Log.Information($"Commsphere battle: mouse ({game->MouseButtonHoldStateRaw}) was let go without the game hearing");
                game->MouseButtonHoldStateRaw = 0;
                game->MouseDragActive = false;
            }
            var input = UIInputData.Instance();
            if (input != null && input->CursorInputs.MouseButtonHeldFlags != 0) input->CursorInputs.MouseButtonHeldFlags = 0;
            upSince = now;
        }
        catch { upSince = DateTime.MaxValue; }
    }

    /// <summary>The battle's over.</summary>
    public static void Free() { upSince = DateTime.MaxValue; next = DateTime.MinValue; }

    public static void Dispose()
    {
        walk?.Dispose();
        walk = null;
        foreach (var h in shares.Values) h.Dispose();
        shares.Clear();
        tried = false;
    }
}
