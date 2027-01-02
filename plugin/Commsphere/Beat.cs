using System.Numerics;

namespace Commsphere;

/// <summary>
/// The one regular check-in with the server. It puts you on the RP Map (if you share), and brings back your scene, the
/// scenes around you and whether gifts or bonds are waiting. Every two minutes normally, sooner when you change zone,
/// every 20 seconds in a scene and every 5 with the Scene window open. This used to be three separate requests a minute.
/// </summary>
public static class Beat
{
    private static DateTime next = DateTime.MinValue, sent = DateTime.MinValue;
    private static string place = "";
    private static Vector3 spot;
    private static volatile bool busy;

    public static void Now() => next = DateTime.MinValue;

    private static long last;   // the character the last check-in was for

    /// <summary>Logged out: tells the server, so this character shows as offline right away.</summary>
    public static void Bye()
    {
        var id = last;
        (last, place, next) = (0, "", DateTime.MinValue);
        if (id == 0 || string.IsNullOrEmpty(Plugin.Config.Token)) return;
        Task.Run(async () =>
        {
            try { await Plugin.Api.Beat(new { characterId = id, off = true }); }
            catch (Exception e) { Plugin.Log.Debug("Commsphere: signing off failed: " + e.Message); }
        });
    }

    /// <summary>Once a second, on the game's thread.</summary>
    public static void Tick()
    {
        var c = Plugin.Session.Current;
        if (busy || c == null || string.IsNullOrEmpty(Plugin.Config.Token) || !Plugin.Cs.IsLoggedIn || RpMap.Where() is not { } w) return;
        var key = $"{w.World}|{w.Territory}|{w.Ward}|{w.Plot}|{c.Id}";
        var walked = Plugin.Config.MapShare && (DateTime.UtcNow - sent).TotalSeconds >= 30 && Vector3.Distance(w.Pos, spot) > 8f;
        if (key == place && DateTime.UtcNow < next && !walked) return;
        (place, spot, sent) = (key, w.Pos, DateTime.UtcNow);
        last = c.Id;
        next = DateTime.UtcNow.AddSeconds(Scenes.WindowOpen ? 5 : Scenes.Current != null ? 20 : 120);
        var share = Plugin.Config.MapShare;
        var instance = Parking.Instance;
        var where = $"{w.World}|{w.Territory}|{w.Ward}|{instance}";
        var got = Vitals.Mine.Granted;
        busy = true;
        Task.Run(async () =>
        {
            try
            {
                var r = await Plugin.Api.Beat(new
                {
                    characterId = c.Id, share, world = w.World, territory = w.Territory, map = w.Map, zone = w.Zone,
                    got, battles = BattleStats.Can, ward = w.Ward, plot = w.Plot, parked = Plugin.Config.SeeMounts, instance, x = w.Pos.X, z = w.Pos.Z,
                });
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    Scenes.Arrived(r);
                    Grants.Take(c.Id, r.Grants);
                    Duel.Waiting(r.BattleAsk);
                    Crew.Waiting(r.QuestInvites);
                    Roles.Waiting(r.RoleAsks);
                    Parking.Arrived(where, r.Parked);
                    Workshop.GiftsWaiting(c.Id, r.Gifts, r.LastGift);
                    RpMap.Shared(r.Shown ? c.Id : 0, w);
                });
            }
            catch (Exception e)
            {
                Scenes.Note = e.Message;
                RpMap.Failed(e.Message);
            }
            finally { busy = false; }
        });
    }
}
