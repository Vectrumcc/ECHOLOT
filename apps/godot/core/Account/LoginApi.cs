using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Echolot.Core.Account;

/// <summary>Why the login service did not do what was asked.</summary>
public enum Failure
{
    /// <summary>No connection, no answer in time, or one that is not from the service at all.</summary>
    NoAnswer,
    /// <summary>The session has ended.</summary>
    SignedOut,
    /// <summary>Another game has the turn.</summary>
    Gone,
    SlowDown,
    /// <summary>It understood the question and does not take it. Asking again changes nothing.</summary>
    Refused,
}

public sealed class LoginException(Failure why, int wait = 0) : Exception(why.ToString())
{
    public Failure Why => why;
    /// <summary>For <see cref="Failure.SlowDown"/>: ms until it may be asked again.</summary>
    public int Wait => wait;
}

/// <summary>A save as the service keeps it.</summary>
/// <param name="PlayedAt">ms since 1970.</param>
/// <param name="Data">JSON as text, so that nothing in it changes on the way. Null = the player has none any more.</param>
public sealed record ServerSave(Guid Version, long PlayedAt, string? Data);

/// <summary>The turn, and with it everything the service has. In the order of <see cref="SaveSlots.All"/>.</summary>
public sealed record Given(long Now, IReadOnlyList<ServerSave?> Saves);

/// <param name="Token">Key of the session: whoever has it is signed in.</param>
/// <param name="Account">Only names the folder of the saves.</param>
/// <param name="Email">Already masked by the service.</param>
public sealed record SignedIn(string Token, Guid Account, string Email);

/// <summary>
/// The interface of the login service (server/login/README.md), one method for each request. Runs on threads, never on the one of the game.
/// Every failure is a <see cref="LoginException"/>.
/// </summary>
public sealed class LoginApi : IDisposable
{
    /// <summary>The service everybody uses. Tests must not ask it.</summary>
    public const string BuiltIn = "https://echolot-login.vectrum.cc";

    private const int Most = 1 << 20;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _stop = new();

    /// <param name="handler">Another way to the service (tests).</param>
    public LoginApi(Uri address, HttpMessageHandler? handler = null)
    {
        if (address.Scheme != "https" && !(address.Scheme == "http" && address.IsLoopback)) throw new ArgumentException("the login service has to be reached over https", nameof(address));
        Address = address;
        handler ??= new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = !address.IsLoopback, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        _http = new HttpClient(handler) { BaseAddress = address, Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = Most };
    }

    public Uri Address { get; }

    /// <summary>Null = nobody is signed in.</summary>
    public string? Token { get; set; }

    /// <summary>How long one request may take, in ms.</summary>
    public int Patience { get; init; } = 6000;

    /// <summary>Gives up everything that is still under way.</summary>
    public void Dispose() => _stop.Cancel();

    public long Time(CancellationToken stop = default) => Number(Ask(HttpMethod.Get, "/api/time", signedIn: false, stop: stop), "now");

    public SignedIn Exchange(string code, string verifier, string redirect)
    {
        var o = Ask(HttpMethod.Post, "/api/token", Json(w =>
        {
            w.WriteString("client", "godot");
            w.WriteString("code", code);
            w.WriteString("verifier", verifier);
            w.WriteString("redirect_uri", redirect);
        }), signedIn: false);
        return SignedInFrom(Text(o, "token"), Text(o, "account"), Text(o, "email")) ?? throw new LoginException(Failure.NoAnswer);
    }

    /// <summary>Null = no session could look like that. The account becomes the name of a folder and the token a header: both are checked.</summary>
    public static SignedIn? SignedInFrom(string? token, string? account, string? email) =>
        token is { Length: > 0 and < 200 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') && Guid.TryParseExact(account, "D", out var id) && email is { Length: < 300 }
            ? new SignedIn(token, id, email) : null;

    /// <summary>The masked e-mail and the time.</summary>
    public (string Email, long Now) Me()
    {
        var o = Ask(HttpMethod.Get, "/api/me");
        return (Text(o, "email"), Number(o, "now"));
    }

    public void SignOut() => Ask(HttpMethod.Post, "/api/sign-out");

    /// <summary>Null = another game still has the turn: ask again.</summary>
    public Given? Claim(Guid turn, CancellationToken stop = default)
    {
        var o = Ask(HttpMethod.Post, "/api/play", Json(w => w.WriteString("turn", turn)), stop: stop);
        if (o.TryGetProperty("wait", out var wait) && wait.ValueKind == JsonValueKind.True) return null;
        if (!o.TryGetProperty("saves", out var saves) || saves.ValueKind != JsonValueKind.Object) throw new LoginException(Failure.NoAnswer);
        return new Given(Number(o, "now"), [.. SaveSlots.All.Select(s => saves.TryGetProperty(s.Name, out var save) ? Save(save) : null)]);
    }

    /// <summary>"I am still here." Wanted = somebody else would like to play.</summary>
    public (bool Wanted, long Now) Ask(Guid turn)
    {
        var o = Ask(HttpMethod.Get, "/api/play/" + turn);
        return (o.TryGetProperty("wanted", out var wanted) && wanted.ValueKind == JsonValueKind.True, Number(o, "now"));
    }

    public void LetGo(Guid turn, CancellationToken stop = default) => Ask(HttpMethod.Delete, "/api/play/" + turn, stop: stop);

    /// <summary>Uploads a state.</summary>
    /// <param name="keep">Null, "new" or "aside": puts the state that is replaced under the earlier saves.</param>
    /// <returns>Whether it is stored; if not, what lies there instead of <paramref name="on"/>.</returns>
    public (bool Stored, ServerSave? Instead) Put(SaveSlot slot, Guid turn, Guid? on, ServerSave save, string? keep)
    {
        var o = Ask(HttpMethod.Put, "/api/saves/" + slot.Name, Json(w =>
        {
            w.WriteString("turn", turn);
            if (on is { } version) w.WriteString("base", version);
            else w.WriteNull("base");
            Write(w, save);
            if (keep is not null) w.WriteString("keep", keep);
        }), conflict: true);
        if (!o.TryGetProperty("error", out _)) return (true, null);
        return (false, o.TryGetProperty("save", out var other) ? Save(other) : null);
    }

    /// <summary>Puts a state that lost under the earlier saves.</summary>
    public void Earlier(SaveSlot slot, ServerSave save) => Ask(HttpMethod.Post, $"/api/saves/{slot.Name}/earlier", Json(w => Write(w, save)));

    /// <summary>A pass for the relay, and when it ends.</summary>
    public async Task<(string Text, long Ends)> Pass(CancellationToken stop)
    {
        var o = await Send(HttpMethod.Get, "/api/pass", null, true, false, stop);
        return (Text(o, "pass"), Number(o, "expires"));
    }

    private static void Write(Utf8JsonWriter w, ServerSave save)
    {
        w.WriteString("version", save.Version);
        w.WriteNumber("played_at", save.PlayedAt);
        w.WritePropertyName("data");
        if (save.Data is null) w.WriteNullValue();
        else w.WriteRawValue(save.Data);
    }

    private static byte[] Json(Action<Utf8JsonWriter> fields)
    {
        using var bytes = new MemoryStream();
        using (var w = new Utf8JsonWriter(bytes))
        {
            w.WriteStartObject();
            fields(w);
            w.WriteEndObject();
        }
        return bytes.ToArray();
    }

    /// <summary>The caller is a thread of its own that has nothing else to do.</summary>
    private JsonElement Ask(HttpMethod method, string path, byte[]? body = null, bool signedIn = true, bool conflict = false, CancellationToken stop = default) =>
        Send(method, path, body, signedIn, conflict, stop).GetAwaiter().GetResult();

    /// <returns>The object that came as an answer; an empty one for 204.</returns>
    private async Task<JsonElement> Send(HttpMethod method, string path, byte[]? body, bool signedIn, bool conflict, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, stop);
        limit.CancelAfter(Patience);
        using var request = new HttpRequestMessage(method, path);
        if (signedIn) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token ?? throw new LoginException(Failure.SignedOut));
        if (body is not null) request.Content = new ByteArrayContent(body) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } };
        try
        {
            using var answer = await _http.SendAsync(request, limit.Token).ConfigureAwait(false);
            if (answer.StatusCode == HttpStatusCode.NoContent) return Nothing;
            if (!answer.IsSuccessStatusCode && !(conflict && answer.StatusCode == HttpStatusCode.Conflict)) throw new LoginException(WhyNot(answer.StatusCode), Later(answer));
            var o = await answer.Content.ReadFromJsonAsync<JsonElement>(limit.Token).ConfigureAwait(false);
            // The network of a hotel, for example, answers everything with a page of its own.
            return o.ValueKind == JsonValueKind.Object ? o : throw new LoginException(Failure.NoAnswer);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new LoginException(Failure.NoAnswer);
        }
    }

    private static readonly JsonElement Nothing = JsonDocument.Parse("{}").RootElement;

    private static Failure WhyNot(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => Failure.SignedOut,
        HttpStatusCode.Gone => Failure.Gone,
        HttpStatusCode.TooManyRequests => Failure.SlowDown,
        HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.Conflict => Failure.Refused,
        // Also "not found": then it is not our service that answers there.
        _ => Failure.NoAnswer,
    };

    private static int Later(HttpResponseMessage answer) => (int)Math.Clamp(answer.Headers.RetryAfter?.Delta?.TotalMilliseconds ?? 5000, 1000, 60000);

    private static ServerSave? Save(JsonElement o)
    {
        if (o.ValueKind == JsonValueKind.Null) return null;
        if (o.ValueKind != JsonValueKind.Object || !Guid.TryParseExact(Text(o, "version"), "D", out var version) || !o.TryGetProperty("data", out var data)) throw new LoginException(Failure.NoAnswer);
        return new ServerSave(version, Number(o, "played_at"), data.ValueKind == JsonValueKind.Null ? null : data.GetRawText());
    }

    private static string Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new LoginException(Failure.NoAnswer);

    private static long Number(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : throw new LoginException(Failure.NoAnswer);
}
