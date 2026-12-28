using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Dalamud.Utility;

namespace Commsphere;

/// <summary>
/// Linking with XIVAuth: the browser opens there, you pick your characters, and it comes straight back to the game, which waits
/// for it on this computer only. What comes back works once, and only together with a secret this game made and never sent out.
/// </summary>
public static class XivAuth
{
    private static CancellationTokenSource? waiting;
    private static bool asked;

    public static XivAuthInfo? Info { get; private set; }
    public static bool Offered => Info is { Id.Length: > 0, Redirect.Length: > 0 };
    public static bool Waiting => waiting != null;

    /// <summary>Asks the server once whether it offers this.</summary>
    public static void Look()
    {
        if (asked) return;
        asked = true;
        Task.Run(async () => { try { Info = await Plugin.Api.XivAuthInfo(); } catch { /* an older server: only the code, then */ } });
    }

    public static void Cancel() => waiting?.Cancel();

    private static string Web(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The page to open, for a state and a verifier.</summary>
    public static string Page(XivAuthInfo info, string state, string verifier) =>
        "https://xivauth.net/oauth/authorize?response_type=code&client_id=" + Uri.EscapeDataString(info.Id) + "&redirect_uri=" + Uri.EscapeDataString(info.Redirect) +
        "&scope=" + Uri.EscapeDataString("character:all") + "&state=" + state + "&code_challenge_method=S256&code_challenge=" + Web(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    /// <summary>Opens the browser and waits for it to come back. Calls done with the code and the verifier, or fail with why not.</summary>
    public static void Start(Action<string, string> done, Action<string> fail)
    {
        if (Waiting || Info is not { } info || !Offered) return;
        var stop = waiting = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var state = Web(RandomNumberGenerator.GetBytes(24));
        var verifier = Web(RandomNumberGenerator.GetBytes(48));
        Task.Run(async () =>
        {
            TcpListener? door = null;
            try
            {
                var back = new Uri(info.Redirect);
                door = new TcpListener(IPAddress.Loopback, back.Port);
                door.Start();
                Util.OpenLink(Page(info, state, verifier));
                var (code, error) = await Wait(door, back.AbsolutePath, state, stop.Token);
                if (code != "") done(code, verifier);
                else fail(error == "access_denied" ? "XIVAuth: you said no, so nothing was linked." : "XIVAuth didn't finish. Try again.");
            }
            catch (OperationCanceledException) { fail("Stopped waiting for XIVAuth."); }
            catch (SocketException) { fail("Something else on this computer is in XIVAuth's way. Use a Lodestone code, or restart and try again."); }
            catch (Exception e) { Plugin.Log.Error(e, "XIVAuth failed"); fail("XIVAuth didn't work. Use a Lodestone code."); }
            finally { door?.Stop(); waiting = null; stop.Dispose(); }
        });
    }

    /// <summary>Answers the browser until the right visit comes in. Anything without our state is turned away.</summary>
    public static async Task<(string Code, string Error)> Wait(TcpListener door, string path, string state, CancellationToken stop)
    {
        while (true)
        {
            using var c = await door.AcceptTcpClientAsync(stop);
            try
            {
                using var slow = CancellationTokenSource.CreateLinkedTokenSource(stop);
                slow.CancelAfter(5000);   // (browsers open spare connections and say nothing on them)
                await using var s = c.GetStream();
                var buf = new byte[8192]; var n = 0;
                while (n < buf.Length && !Encoding.ASCII.GetString(buf, 0, n).Contains("\r\n"))
                {
                    var got = await s.ReadAsync(buf.AsMemory(n), slow.Token);
                    if (got == 0) break;
                    n += got;
                }
                var line = Encoding.ASCII.GetString(buf, 0, n).Split("\r\n")[0].Split(' ');
                var at = line.Length > 1 ? line[1] : "";
                var q = at.IndexOf('?');
                var asks = new Dictionary<string, string>();
                foreach (var part in (q < 0 ? "" : at[(q + 1)..]).Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = part.IndexOf('=');
                    if (eq > 0) asks[part[..eq]] = Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
                }
                var ours = line[0] == "GET" && (q < 0 ? at : at[..q]) == path && asks.GetValueOrDefault("state") == state;
                var code = asks.GetValueOrDefault("code") ?? "";
                var says = !ours ? "Nothing here." : code != "" ? "Done. You can go back to the game." : "Nothing was linked. You can go back to the game.";
                var page = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Commsphere</title><body style=\"margin:0;height:100vh;display:grid;place-items:center;background:#06204a;color:#e8f6ff;font:22px sans-serif\">" + says);
                await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(ours ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {page.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n"), slow.Token);
                await s.WriteAsync(page, slow.Token);
                if (ours) return (code, asks.GetValueOrDefault("error") ?? "");
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
            catch (IOException) { }
        }
    }
}
