using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Echolot.Core.Crew.Net;

namespace Echolot.Core.Account;

/// <summary>
/// Waits on this computer until the browser comes back from signing in: http://127.0.0.1:port/callback?code=…&amp;state=…. It takes nothing but
/// that one request, answers all others with 404 and closes after the first right one.
/// </summary>
/// <remarks>Every program and every open web page on this computer can send something here. Without the state, which only the browser was told, it counts for nothing.</remarks>
internal sealed class SignInListener : IDisposable
{
    /// <summary>Connections at the same time, and how long each may take, in ms. Browsers open some that stay silent.</summary>
    private const int Most = 32, Patience = 10000;

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _free = new(Most, Most);
    private readonly Action _came;
    private readonly string _state = Word(), _host;
    private string? _code;
    private int _taken;
    private volatile bool _done;

    /// <param name="came">Somebody has come back; called on another thread.</param>
    /// <exception cref="SocketException">No port could be opened.</exception>
    public SignInListener(Uri service, string language, Action came)
    {
        _came = came;
        _listener.Start(Most);
        _host = _listener.LocalEndpoint.ToString()!;
        Redirect = $"http://{_host}/callback";
        var challenge = Text(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));
        Link = new Uri(service, $"/authorize?client=godot&redirect_uri={Uri.EscapeDataString(Redirect)}&state={_state}&code_challenge={challenge}&code_challenge_method=S256&lang={language}").AbsoluteUri;
        _ = Task.Run(Accept);
    }

    /// <summary>What the browser has to open.</summary>
    public string Link { get; }
    public string Redirect { get; }
    /// <summary>Shown only to the service, when the code is exchanged: a code that somebody else got hold of is worth nothing.</summary>
    public string Verifier { get; } = Word();

    /// <summary>The browser has been here.</summary>
    public bool Done => _done;
    /// <summary>Null = signing in was given up there.</summary>
    public string? Code => _done ? _code : null;

    private static string Word() => Text(RandomNumberGenerator.GetBytes(32));
    private static string Text(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Dispose();
    }

    private async Task Accept()
    {
        while (!_stop.IsCancellationRequested && !_done)
        {
            try
            {
                await _free.WaitAsync(_stop.Token);
                _ = Serve(await _listener.AcceptSocketAsync(_stop.Token));
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                if (_stop.IsCancellationRequested || _done) return;
                _free.Release();
                await Task.Delay(200);
            }
        }
    }

    /// <summary>One connection. Never throws.</summary>
    private async Task Serve(Socket socket)
    {
        try
        {
            using (socket)
            {
                // Not ended together with the listener: the page has to arrive before.
                using var limit = new CancellationTokenSource(Patience);
                if (await HttpRequest.Read(socket, limit.Token) is not { } request) return;
                var right = Right(request, out var code) && Interlocked.Exchange(ref _taken, 1) == 0;
                if (right)
                {
                    _code = code;
                    _done = true;
                    _listener.Stop();
                }
                try
                {
                    var answer = Encoding.UTF8.GetBytes(right ? Page(code is not null) : Reply("404 Not Found", ""));
                    for (var at = 0; at < answer.Length;) at += await socket.SendAsync(answer.AsMemory(at), SocketFlags.None, limit.Token);
                    socket.Shutdown(SocketShutdown.Send);
                }
                finally
                {
                    if (right) _came();
                }
            }
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The other side is gone, or says nothing.
        }
        finally
        {
            _free.Release();
        }
    }

    private bool Right(HttpRequest q, out string? code)
    {
        code = null;
        const string path = "/callback?";
        // The Host keeps out pages whose name points to this computer.
        if (q.Method != "GET" || q["Host"] != _host || !q.Path.StartsWith(path, StringComparison.Ordinal)) return false;
        var fields = new Dictionary<string, string>();
        foreach (var part in q.Path[path.Length..].Split('&'))
        {
            var i = part.IndexOf('=');
            if (i <= 0 || !fields.TryAdd(part[..i], part[(i + 1)..])) return false;
        }
        if (!CryptographicOperations.FixedTimeEquals(Encoding.Latin1.GetBytes(fields.GetValueOrDefault("state", "")), Encoding.Latin1.GetBytes(_state))) return false;
        if (fields.GetValueOrDefault("error") == "access_denied") return !fields.ContainsKey("code");
        code = fields.GetValueOrDefault("code");
        return code is { Length: > 0 and <= 200 } && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    }

    private static string Reply(string status, string body) =>
        $"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\n"
        + $"Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";

    /// <summary>In both languages: the browser may speak another one than the game.</summary>
    private static string Page(bool signedIn)
    {
        var (de, en) = signedIn ? ("Du bist angemeldet.", "You are signed in.") : ("Du hast die Anmeldung abgebrochen.", "You have cancelled signing in.");
        return Reply("200 OK", $$"""
            <!DOCTYPE html>
            <html lang="de"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>ECHOLOT</title><style>
            body{background:#050608;color:#ede6d6;font:1.1rem/1.5 "Barlow",sans-serif;margin:0;min-height:100vh;display:grid;place-content:center;padding:2rem;box-sizing:border-box}
            main{border-left:1px solid #ff7a33;padding-left:1.6rem}h1{font:500 1.7rem/1.2 "Barlow Condensed","Barlow",sans-serif;margin:0}p{margin:.3rem 0 1.6rem}section:last-child p{margin-bottom:0}
            </style></head><body><main>
            <section><h1>{{de}}</h1><p>Du kannst zurück zum Spiel gehen und diese Seite schließen.</p></section>
            <section lang="en"><h1>{{en}}</h1><p>You can go back to the game and close this page.</p></section>
            </main></body></html>
            """);
    }
}
