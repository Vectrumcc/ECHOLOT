using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Echolot.Core.Crew;
using Echolot.Core.Crew.Net;

namespace Echolot.Tests.Crew;

/// <summary>The pass of the login service: what a relay with a secret lets in, and how the game comes by one.</summary>
public abstract class PassBench : LinkBench
{
    protected const string Secret = "test-secret-only-for-the-tests-0123456789";
    /// <summary>The test value of server/login/README.md. It ends at <see cref="KnownEnds"/>, in the year 2033.</summary>
    protected const string Known = "v1.2000000000.AAECAwQFBgcICQoLDA0ODw.NrnS2WeVnwTBt_4dHQjLLXaHrHFOJmJVBFzesSbyz7g";
    protected const long KnownEnds = 2000000000;

    protected static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>What the login service does, written a second time after its readme.</summary>
    protected static string Seal(string front, string secret = Secret) =>
        front + "." + Text(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes("echolot-pass." + front)));

    protected static string Pass(long ends, string secret = Secret) => Seal($"v1.{ends}.{Text(RandomNumberGenerator.GetBytes(16))}", secret);

    private static string Text(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    protected Relay Guarded(int port = 0, string? secret = Secret)
    {
        if (port == 0) port = FreePort();
        var options = RelayOptions.Server(new(IPAddress.Loopback, port), new Uri($"http://127.0.0.1:{port}"), []) with { EmptyJoinsPerMinute = 0 };
        return Keep(Relay.Start(options with { PassSecret = secret is null ? null : Encoding.UTF8.GetBytes(secret) }));
    }

    protected static string AddressOf(Relay r) => $"ws://{r.Endpoints[0]}/__crew";

    protected static INet Net(Relay r, Passes? passes) => Nets.OpenNet(new Online(AddressOf(r)), passes);
}

public sealed class PassTests : PassBench
{
    [Fact]
    public void The_test_value_of_the_login_service_is_valid_until_it_ends()
    {
        var secret = Encoding.UTF8.GetBytes(Secret);
        Assert.Equal(Known, Seal("v1.2000000000.AAECAwQFBgcICQoLDA0ODw"));
        Assert.True(RelayPass.Holds(Known, secret, 0));
        Assert.True(RelayPass.Holds(Known, secret, KnownEnds - 1));
        Assert.False(RelayPass.Holds(Known, secret, KnownEnds));
        Assert.False(RelayPass.Holds(Known, Encoding.UTF8.GetBytes(Secret + "x"), 0));
        Assert.False(RelayPass.Holds(null, secret, 0));
    }

    /// <summary>One character less, more or different, anywhere: no longer a pass.</summary>
    [Fact]
    public void Nothing_in_a_pass_can_be_changed()
    {
        var secret = Encoding.UTF8.GetBytes(Secret);
        for (var i = 0; i < Known.Length; i++)
        {
            Assert.False(RelayPass.Holds(Known.Remove(i, 1), secret, 0), $"without character {i}");
            foreach (var c in "A1.-=\n") Assert.False(RelayPass.Holds(Known.Insert(i, c.ToString()), secret, 0), $"character {(int)c} added at {i}");
            // The last character of the seal carries two bits that mean nothing: another one there would be the same number.
            foreach (var c in "ABg019hi_.= ") if (c != Known[i]) Assert.False(RelayPass.Holds(Known[..i] + c + Known[(i + 1)..], secret, 0), $"{c} at {i}");
        }
        Assert.False(RelayPass.Holds(Known + "\n", secret, 0));
        Assert.False(RelayPass.Holds(Known + ".", secret, 0));
    }

    /// <summary>Sealed with the right secret, but not in the one form a pass has.</summary>
    [Theory]
    [InlineData("v2.2000000000.AAECAwQFBgcICQoLDA0ODw")]
    [InlineData("v1.02000000000.AAECAwQFBgcICQoLDA0ODw")]
    [InlineData("v1.+2000000000.AAECAwQFBgcICQoLDA0ODw")]
    [InlineData("v1.-2000000000.AAECAwQFBgcICQoLDA0ODw")]
    [InlineData("v1.99999999999999999999.AAECAwQFBgcICQoLDA0ODw")]
    [InlineData("v1.٢٠٠٠٠٠٠٠٠٠.AAECAwQFBgcICQoLDA0ODw")]
    [InlineData("v1..AAECAwQFBgcICQoLDA0ODw")]
    [InlineData("v1.2000000000.")]
    [InlineData("v1.2000000000.AAECAwQFBgcICQoLDA0ODw==")]
    [InlineData("v1.2000000000.AAECAwQFBgcICQoLDA0ODw.x")]
    [InlineData("v1.2000000000")]
    [InlineData("")]
    public void Only_the_one_form_counts(string front) => Assert.False(RelayPass.Holds(Seal(front), Encoding.UTF8.GetBytes(Secret), 0));

    [Fact]
    public async Task A_relay_with_a_secret_lets_in_only_who_has_a_pass()
    {
        var r = Guarded();
        var at = r.Endpoints[0];
        async Task<int> Try(string? pass) => (await Dial(at, new() { ["X-Echolot-Pass"] = pass })).Status;
        var good = Pass(Now + 3600);
        Assert.Equal(101, await Try(good));
        Assert.Equal(101, await Try(good));
        Assert.Equal(401, await Try(null));
        Assert.Equal(401, await Try(""));
        Assert.Equal(401, await Try("nonsense"));
        Assert.Equal(401, await Try(good[..^5]));
        Assert.Equal(401, await Try(good.Replace("v1.", "v1.9")));
        Assert.Equal(401, await Try(Pass(Now - 1)));
        Assert.Equal(401, await Try(Pass(Now + 3600, "another-secret-only-for-the-tests-0123456789")));
        // The same header twice is a trick, not a request.
        Assert.Equal("", await RawPeer.Ask(at, $"GET /__crew HTTP/1.1\r\nHost: {at}\r\nX-Echolot-Pass: {good}\r\nX-Echolot-Pass: {good}\r\n\r\n"));
        // A strange page is told nothing about passes, and the health check needs none.
        Assert.Equal(403, (await Dial(at, new() { ["Origin"] = "http://evil.example" })).Status);
        Assert.EndsWith("ok\n", await RawPeer.Ask(at, $"GET /healthz HTTP/1.1\r\nHost: {at}\r\n\r\n"));
        await RawPeer.Until(() => r.Connections == 2, "nobody else is counted");
    }

    [Fact]
    public async Task Without_a_secret_and_at_home_nobody_needs_a_pass()
    {
        foreach (var r in new[] { Guarded(secret: null), AtHome() })
        {
            Assert.Equal(101, (await Dial(r.Endpoints[0])).Status);
            Assert.Equal(101, (await Dial(r.Endpoints[0], new() { ["X-Echolot-Pass"] = "nonsense" })).Status);
        }
    }

    // ---------- How the game comes by one ----------

    /// <summary>Stands in for the login service: hands out what the test wants and counts.</summary>
    private sealed class Office
    {
        public Func<string?> Next = () => Pass(Now + 86400);
        public long Ends = (Now + 86400) * 1000;
        public int Asked;

        public Passes Passes(Func<long>? now = null) => new(async stop =>
        {
            Interlocked.Increment(ref Asked);
            await Task.Delay(20, stop);
            return Next() is { } text ? (text, Ends) : throw new HttpRequestException("no answer");
        }, now);
    }

    [Fact]
    public async Task A_pass_is_kept_until_an_hour_before_its_end()
    {
        long now = 0;
        var office = new Office { Ends = 24 * 3600_000 };
        var passes = office.Passes(() => now);
        // Several who ask at once get the same one.
        var first = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => passes.Get(default)));
        Assert.Single(first.Distinct());
        Assert.NotNull(first[0]);
        now = 23 * 3600_000 - 1;
        Assert.Equal(first[0], await passes.Get(default));
        Assert.Equal(1, office.Asked);
        now++;
        Assert.NotEqual(first[0], await passes.Get(default));
        Assert.Equal(2, office.Asked);
    }

    [Fact]
    public async Task A_pass_in_its_last_hour_counts_as_long_as_there_is_no_better_one()
    {
        long now = 0;
        var office = new Office { Ends = 24 * 3600_000 };
        var passes = office.Passes(() => now);
        var first = await passes.Get(default);
        now = 24 * 3600_000 - 60_000;
        office.Next = () => null;
        Assert.Equal(first, await passes.Get(default));
        office.Next = () => "two words";
        Assert.Equal(first, await passes.Get(default));
        now = 24 * 3600_000;
        Assert.Null(await passes.Get(default));
        Assert.Equal(4, office.Asked);
    }

    /// <summary>The service answers, but later than a connection can wait. It is asked only once, and whoever tries again has the pass.</summary>
    [Fact]
    public async Task An_answer_that_comes_too_late_is_not_lost()
    {
        var answer = new TaskCompletionSource<(string, long)>();
        var asked = 0;
        var passes = new Passes(_ =>
        {
            Interlocked.Increment(ref asked);
            return answer.Task;
        });
        for (var i = 0; i < 2; i++)
        {
            using var limit = new CancellationTokenSource(50);
            Assert.Null(await passes.Get(limit.Token).WaitAsync(TimeSpan.FromSeconds(5)));
        }
        answer.SetResult((Known, KnownEnds * 1000));
        Assert.Equal(Known, await passes.Get(default));
        Assert.Equal(Known, await passes.Get(default));
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task A_refused_pass_is_forgotten_but_not_the_one_after_it()
    {
        var office = new Office();
        var passes = office.Passes();
        var a = await passes.Get(default);
        passes.Refused(a!);
        var b = await passes.Get(default);
        Assert.NotEqual(a, b);
        // Another connection hears of the refusal of the old one only now.
        passes.Refused(a!);
        Assert.Equal(b, await passes.Get(default));
        Assert.Equal(2, office.Asked);
    }

    [Fact]
    public async Task Without_an_answer_there_is_none_and_the_next_one_asks_again()
    {
        var office = new Office { Next = () => null };
        var passes = office.Passes();
        Assert.Null(await passes.Get(default));
        // Nothing that would make two headers out of one.
        office.Next = () => "x\r\nHost: evil.example";
        Assert.Null(await passes.Get(default));
        office.Next = () => Known;
        Assert.Equal(Known, await passes.Get(default));
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        passes.Refused(Known);
        Assert.Null(await passes.Get(stopped.Token));
        Assert.Equal(3, office.Asked);
    }

    [Fact]
    public void The_game_shows_its_pass()
    {
        var office = new Office();
        var r = Guarded();
        var passes = office.Passes();
        ILink a = Join(Net(r, passes), "AB3CD"), b = Join(Net(r, passes), "AB3CD");
        a.Set(new JsonObject { ["x"] = 1 });
        Until(() => Others(b) is [{ } p] && p.Data.ContainsKey("x"), "state");
        Assert.Equal(1, office.Asked);
    }

    [Fact]
    public void Without_a_pass_the_game_says_so_at_once()
    {
        var r = Guarded();
        var from = Clock.ElapsedMilliseconds;
        Assert.Equal(JoinFail.NoPass, Fails(Net(r, null), "AB3CD"));
        var none = new Office { Next = () => null };
        Assert.Equal(JoinFail.NoPass, Fails(Net(r, none.Passes()), "AB3CD"));
        Assert.Equal(1, none.Asked);
        Assert.True(Clock.ElapsedMilliseconds - from < 5000, $"{Clock.ElapsedMilliseconds - from} ms");
        // An open relay takes everybody, whatever the login service says.
        Join(Net(Guarded(secret: null), none.Passes()), "AB3CD");
    }

    [Fact]
    public void A_refused_pass_is_fetched_anew_exactly_once()
    {
        var r = Guarded();
        var office = new Office();
        var passes = office.Passes();
        var n = 0;
        office.Next = () => ++n == 1 ? Pass(Now + 86400, "the-secret-the-relay-had-before-0123456789") : Pass(Now + 86400);
        Join(Net(r, passes), "AB3CD");
        Assert.Equal(2, office.Asked);

        var wrong = new Office { Next = () => Pass(Now + 86400, "the-secret-of-some-other-relay-0123456789") };
        Assert.Equal(JoinFail.NoPass, Fails(Net(r, wrong.Passes()), "AB3CD"));
        Assert.Equal(2, wrong.Asked);
    }

    /// <summary>A login service that takes the call and says nothing must not keep anybody from an open relay.</summary>
    [Fact]
    public void A_silent_login_service_does_not_stop_the_game()
    {
        var silent = new Passes(async stop =>
        {
            await Task.Delay(Timeout.Infinite, stop);
            return default;
        });
        Join(Net(Guarded(secret: null), silent), "AB3CD");
        Assert.Equal(JoinFail.NoPass, Fails(Net(Guarded(), silent), "AB3CD", 9500));
    }

    /// <summary>The line breaks, and the relay comes back: with the pass from before, or, if it has another secret by then, with a new one.</summary>
    /// <remarks>Three times for two players: at least one of them has to replace a refused pass more than once.</remarks>
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    public void A_lost_connection_comes_back_with_the_pass(int times, bool another)
    {
        var port = FreePort();
        var office = new Office();
        var passes = office.Passes();
        var relay = Guarded(port);
        ILink a = Join(Net(relay, passes), "AB3CD"), b = Join(Net(relay, passes), "AB3CD");
        string[] ids = [a.Me, b.Me];
        var ended = 0;
        a.OnEnd(_ => ended++);
        b.OnEnd(_ => ended++);
        var n = 0;
        for (var time = 1; time <= times; time++)
        {
            relay.Dispose();
            var secret = another ? $"the-secret-the-relay-has-later-{time}-0123456789" : Secret;
            office.Next = () => Pass(Now + 86400, secret);
            Play(300);
            relay = Guarded(port, secret);
            long fromA = LinkBench.Turn(a), fromB = LinkBench.Turn(b);
            Until(() => LinkBench.Turn(a) > fromA + 5 && LinkBench.Turn(b) > fromB + 5, "back", 12000, () =>
            {
                n++;
                a.Set(new JsonObject { ["n"] = n });
                b.Set(new JsonObject { ["n"] = n });
            });
        }
        Assert.Equal((ids[0], ids[1]), (a.Me, b.Me));
        Assert.Equal(0, ended);
        Assert.Equal(another ? 1 + times : 1, office.Asked);
    }

    [Fact]
    public void At_home_no_pass_is_fetched()
    {
        var office = new Office();
        var passes = office.Passes();
        var net = Nets.OpenNet(new Home(), passes);
        Join(net, "AB3CD");
        net.Close();
        var at = AtHome().Endpoints[0];
        Join(Nets.OpenNet(new Home(new HomeAddress(at.Address, at.Port)), passes), "AB3CD");
        // Even a relay that asks for one is not shown any.
        at = Guarded().Endpoints[0];
        Assert.Equal(JoinFail.NoPass, Fails(Nets.OpenNet(new Home(new HomeAddress(at.Address, at.Port)), passes), "AB3CD"));
        Assert.Equal(0, office.Asked);
    }

    [Theory]
    [InlineData("wss://relay.example", true)]
    [InlineData("ws://127.0.0.1:4280", true)]
    [InlineData("ws://localhost:4280", true)]
    [InlineData("ws://192.168.1.20:4280", false)]
    [InlineData("ws://10.0.0.5:4280", false)]
    [InlineData("ws://100.64.0.5:4280", false)]
    [InlineData("ws://203.0.113.5:4280", false)]
    [InlineData("ws://relay.example", false)]
    public void A_pass_is_only_shown_where_nobody_can_read_along(string address, bool shown)
    {
        Assert.Equal(shown, Nets.MayShowPass(new Uri(address)));
        var net = (RelayNet)Nets.OpenNet(new Online(address), new Office().Passes());
        Assert.Equal(shown, net.Shown is not null);
        net.Close();
    }

    /// <summary>The relay has another secret now, and the login service does not know it yet: the game goes on trying, but asks for no more passes.</summary>
    [Fact]
    public async Task Coming_back_to_a_relay_with_a_strange_secret_asks_only_once_more()
    {
        var port = FreePort();
        var office = new Office();
        var relay = Guarded(port);
        Join(Net(relay, office.Passes()), "AB3CD");
        relay.Dispose();
        using var strange = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
        strange.Start();
        for (var i = 0; i < 6; i++)
        {
            using var caller = await strange.AcceptSocketAsync().WaitAsync(TimeSpan.FromSeconds(15));
            var said = "";
            var buffer = new byte[4096];
            while (!said.Contains("\r\n\r\n", StringComparison.Ordinal)) said += Encoding.ASCII.GetString(buffer, 0, await caller.ReceiveAsync(buffer));
            Assert.Contains("X-Echolot-Pass: v1.", said);
            await caller.SendAsync("HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
        }
        Assert.Equal(2, office.Asked);
    }

    /// <summary>The secret of the relay as somebody typed it into a form.</summary>
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" \n", null)]
    [InlineData(Secret, Secret)]
    [InlineData(" " + Secret + "\r\n", Secret)]
    public void The_secret_is_read_as_the_login_service_reads_it(string? setting, string? secret) =>
        Assert.Equal(secret, RelayOptions.SecretOf(setting) is { } bytes ? Encoding.UTF8.GetString(bytes) : null);

    [Fact]
    public void A_short_secret_is_none_at_all()
    {
        Assert.Throws<ArgumentException>(() => RelayOptions.SecretOf("too short"));
        Assert.Throws<ArgumentException>(() => RelayOptions.SecretOf(new string('x', 31) + "\n"));
    }

    [Fact]
    public void The_player_reads_why()
    {
        foreach (var stop in Enum.GetValues<Stop>()) Assert.NotEqual("", Stops.Text(stop).Say);
    }
}
