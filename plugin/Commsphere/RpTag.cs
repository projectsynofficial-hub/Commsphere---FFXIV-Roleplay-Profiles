using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Commsphere;

/// <summary>
/// The game's own Role-playing online status (the RP tag). Commsphere's On Air follows it, like TRP3's IC/OOC.
/// </summary>
public static class RpTag
{
    // OnlineStatus sheet rows. 22 = Role-playing, 47 = Online. Anything else (AFK, Busy, Looking for Party...) is left alone.
    public const uint RolePlaying = 22;
    public const uint Online = 47;

    private static DateTime holdUntil = DateTime.MinValue;

    /// <summary>The local player's online status row, or 0 when not logged in.</summary>
    public static uint Current => Plugin.Ot.LocalPlayer?.OnlineStatus.RowId ?? 0;

    /// <summary>1 when the RP tag is on, 0 when plain Online, null for any other status.</summary>
    public static int? State => Current switch
    {
        RolePlaying => 1,
        Online => 0,
        _ => null,
    };

    /// <summary>True for a few seconds after we sent a command, while the game catches up.</summary>
    public static bool Settling => DateTime.UtcNow < holdUntil;

    public static string StatusName
    {
        get
        {
            var id = Current;
            if (id == 0) return "not logged in";
            try
            {
                var row = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.OnlineStatus>().GetRowOrDefault(id);
                var n = row?.Name.ExtractText();
                return string.IsNullOrEmpty(n) ? $"status {id}" : n;
            }
            catch
            {
                return $"status {id}";
            }
        }
    }

    /// <summary>Turns the RP tag on or off with the game's own /roleplaying command.</summary>
    public static void Set(bool on)
    {
        holdUntil = DateTime.UtcNow.AddSeconds(6);
        var text = on ? "/roleplaying on" : "/roleplaying off";
        _ = Plugin.Framework.RunOnFrameworkThread(() =>
        {
            try
            {
                if (!Send(text))
                    Plugin.Log.Warning("Commsphere: the game wasn't ready for " + text);
            }
            catch (Exception e)
            {
                Plugin.Log.Warning(e, "Commsphere: " + text + " failed");
            }
        });
    }

    internal static unsafe bool Send(string text)
    {
        var ui = UIModule.Instance();
        if (ui == null)
            return false;
        var cmd = Utf8String.FromString(text);
        if (cmd == null)
            return false;
        try
        {
            ui->ProcessChatBoxEntry(cmd, 0, false);
        }
        finally
        {
            cmd->Dtor(true);
        }
        return true;
    }
}
