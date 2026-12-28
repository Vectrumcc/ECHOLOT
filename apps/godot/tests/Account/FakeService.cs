using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Echolot.Core.Account;

namespace Echolot.Tests.Account;

/// <summary>The login service as server/login/README.md describes it, in memory and with a clock that the test moves.</summary>
internal sealed class FakeService : HttpMessageHandler
{
    public static readonly Uri Address = new("https://login.test");

    internal sealed record Stored(Guid Version, long PlayedAt, string? Data, string By);

    internal sealed class Player(string email)
    {
        public Guid Id { get; } = Guid.NewGuid();
        public string Email { get; set; } = email;
        public Dictionary<string, Stored> Saves { get; private set; } = [];
        public List<(string Slot, Guid Version, string Data)> Earlier { get; } = [];
        public Guid? Turn { get; set; }
        public string? Holder { get; set; }
        public long SeenAt { get; set; }
        public Guid? Wanted { get; set; }
        public long WantedAt { get; set; }
        public HashSet<Guid> Beaten { get; } = [];

        /// <summary>As if the database were restored to an earlier state.</summary>
        public Dictionary<string, Stored> Backup() => new(Saves);
        public void Restore(Dictionary<string, Stored> backup) => Saves = new(backup);
    }

    private readonly Dictionary<string, Player> _sessions = [];
    private readonly Dictionary<string, (Player Who, string Challenge, string Redirect)> _codes = [];

    /// <summary>ms since 1970.</summary>
    public long Now { get; set; } = 1_800_000_000_000;
    /// <summary>Nobody answers.</summary>
    public bool Down { get; set; }
    /// <summary>The answers to these requests are lost, but what they ask for happens.</summary>
    public Func<HttpRequestMessage, bool> Swallow { get; set; } = _ => false;
    /// <summary>Answers with this instead.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage?> Instead { get; set; } = _ => null;
    public Func<string> Pass { get; set; } = () => "v1.pass";
    public List<string> Log { get; } = [];

    public int Count(string start) => Log.Count(l => l.StartsWith(start, StringComparison.Ordinal));

    public string Session(Player who)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)) + "abc";
        _sessions[token] = who;
        return token;
    }

    public void EndSessions(Player who)
    {
        foreach (var token in _sessions.Where(s => s.Value == who).Select(s => s.Key).ToList()) _sessions.Remove(token);
        who.Turn = null;
    }

    public bool Knows(Player who) => _sessions.ContainsValue(who);

    /// <summary>What the pages of the service do: the player has signed in and the browser is sent back.</summary>
    /// <returns>Where to.</returns>
    public string Authorize(string link, Player? who)
    {
        var uri = new Uri(link);
        Require(uri.AbsolutePath, "^/authorize$");
        var q = uri.Query[1..].Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        Require(q["client"], "^godot$");
        Require(q["code_challenge_method"], "^S256$");
        Require(q["lang"], "^(de|en)$");
        Require(q["code_challenge"], "^[A-Za-z0-9_-]{43}$");
        Require(q["state"], "^[A-Za-z0-9_-]{16,200}$");
        Require(q["redirect_uri"], "^http://127\\.0\\.0\\.1:[0-9]{4,5}/callback$");
        if (who is null) return $"{q["redirect_uri"]}?error=access_denied&state={q["state"]}";
        var code = "code" + new string('x', 38) + _codes.Count % 10;
        _codes[code] = (who, q["code_challenge"], q["redirect_uri"]);
        return $"{q["redirect_uri"]}?code={code}&state={q["state"]}";
    }

    /// <summary>Not an assertion of xUnit: the check AccountWay of the game uses this file as well.</summary>
    private static void Require(string value, string pattern)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(value, pattern)) throw new InvalidOperationException($"\"{value}\" instead of {pattern}");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(stop);
        lock (_sessions)
        {
            if (Down) throw new HttpRequestException("down");
            Log.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            if (Instead(request) is { } other) return other;
            var answer = Answer(request.Method.Method, request.RequestUri.AbsolutePath, body is null ? null : JsonNode.Parse(body)!.AsObject(), request.Headers.Authorization?.Parameter);
            return Swallow(request) ? throw new HttpRequestException("lost") : answer;
        }
    }

    private static HttpResponseMessage Say(HttpStatusCode status, JsonObject? o = null) => new(status) { Content = o is null ? null : JsonContent.Create(o) };
    private static HttpResponseMessage No(HttpStatusCode status, string word) => Say(status, new JsonObject { ["error"] = word });

    private static JsonObject? Json(Stored? s) =>
        s is null ? null : new JsonObject { ["version"] = s.Version.ToString(), ["played_at"] = s.PlayedAt, ["data"] = s.Data is null ? null : JsonNode.Parse(s.Data), ["by"] = s.By };

    private HttpResponseMessage Answer(string method, string path, JsonObject? body, string? token)
    {
        if (path == "/api/time") return Say(HttpStatusCode.OK, new JsonObject { ["now"] = Now });
        if (path == "/api/token")
        {
            var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes((string)body!["verifier"]!))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            if (!_codes.Remove((string)body["code"]!, out var c) || c.Challenge != challenge || c.Redirect != (string)body["redirect_uri"]! || (string)body["client"]! != "godot") return No(HttpStatusCode.BadRequest, "bad_request");
            return Say(HttpStatusCode.OK, new JsonObject { ["token"] = Session(c.Who), ["account"] = c.Who.Id.ToString(), ["email"] = c.Who.Email });
        }
        if (token is null || !_sessions.TryGetValue(token, out var p)) return No(HttpStatusCode.Unauthorized, "signed_out");
        var parts = path.Split('/');
        switch (method, parts[2])
        {
            case ("GET", "me"):
                return Say(HttpStatusCode.OK, new JsonObject { ["account"] = p.Id.ToString(), ["email"] = p.Email, ["now"] = Now });
            case ("POST", "sign-out"):
                _sessions.Remove(token);
                if (p.Holder == token) p.Turn = null;
                return Say(HttpStatusCode.NoContent);
            case ("GET", "pass"):
                return Say(HttpStatusCode.OK, new JsonObject { ["pass"] = Pass(), ["expires"] = Now + 86_400_000 });
            case ("POST", "play"):
                return Claim(p, token, Guid.Parse((string)body!["turn"]!));
            case ("GET", "play"):
                if (p.Turn != Guid.Parse(parts[3])) return No(HttpStatusCode.Gone, "gone");
                p.SeenAt = Now;
                return Say(HttpStatusCode.OK, new JsonObject { ["wanted"] = p.Wanted is not null, ["now"] = Now });
            case ("DELETE", "play"):
                if (p.Turn == Guid.Parse(parts[3])) p.Turn = null;
                return Say(HttpStatusCode.NoContent);
            case ("PUT", "saves"):
                return Put(p, parts[3], body!);
            case ("POST", "saves"):
                Require(parts[3], "^(journey|crew)$");
                Aside(p, parts[3], Guid.Parse((string)body!["version"]!), body["data"]!.AsObject().ToJsonString());
                return Say(HttpStatusCode.NoContent);
            default:
                return No(HttpStatusCode.NotFound, "not_found");
        }
    }

    private HttpResponseMessage Claim(Player p, string token, Guid turn)
    {
        if (p.Beaten.Remove(turn)) return No(HttpStatusCode.Gone, "gone");
        if (p.Turn is not null && p.Turn != turn)
        {
            if (p.Wanted != turn)
            {
                if (p.Wanted is { } beaten) p.Beaten.Add(beaten);
                (p.Wanted, p.WantedAt) = (turn, Now);
            }
            if (Now - p.SeenAt < 10_000 && Now - p.WantedAt < 8_000) return Say(HttpStatusCode.Accepted, new JsonObject { ["wait"] = true });
        }
        else if (p.Turn is null && p.Wanted is { } waiting && waiting != turn)
        {
            p.Beaten.Add(waiting);
        }
        (p.Turn, p.Holder, p.SeenAt, p.Wanted) = (turn, token, Now, null);
        var saves = new JsonObject();
        foreach (var slot in SaveSlots.All) saves[slot.Name] = Json(p.Saves.GetValueOrDefault(slot.Name));
        return Say(HttpStatusCode.OK, new JsonObject { ["now"] = Now, ["saves"] = saves });
    }

    private HttpResponseMessage Put(Player p, string slot, JsonObject o)
    {
        var there = p.Saves.GetValueOrDefault(slot);
        var next = new Stored(Guid.Parse((string)o["version"]!), Math.Min(Now, (long)o["played_at"]!), o["data"]?.ToJsonString(), "godot");
        if (next.Data?.Length > 65536) return No(HttpStatusCode.RequestEntityTooLarge, "too_large");
        if (p.Turn != Guid.Parse((string)o["turn"]!))
        {
            if (next.Data is not null && slot != "crews") Aside(p, slot, next.Version, next.Data);
            return No(HttpStatusCode.Gone, "gone");
        }
        if (there?.Version != next.Version)
        {
            var on = o["base"] is { } b ? Guid.Parse((string)b!) : (Guid?)null;
            if (there?.Version != on) return Say(HttpStatusCode.Conflict, new JsonObject { ["error"] = "conflict", ["save"] = Json(there) });
            if (o["keep"] is not null && there?.Data is { } old) Aside(p, slot, there.Version, old);
            p.Saves[slot] = next;
        }
        return Say(HttpStatusCode.OK, new JsonObject { ["version"] = next.Version.ToString() });
    }

    private static void Aside(Player p, string slot, Guid version, string data)
    {
        if (!p.Earlier.Exists(e => e.Slot == slot && e.Version == version)) p.Earlier.Add((slot, version, data));
    }
}
