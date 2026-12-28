using System.Net;
using System.Net.Sockets;
using System.Text;
using Echolot.Core.Account;
using static Echolot.Tests.Account.AccountBench;

namespace Echolot.Tests.Account;

/// <summary>The way in: through the browser and back to a listener on this computer, and no other way.</summary>
public sealed class SignInTests : IDisposable
{
    private readonly AccountBench b = new();

    public void Dispose() => b.Dispose();

    private Computer AtTheBrowser()
    {
        var c = b.Computer();
        b.Run(100);
        Assert.Equal(Stand.SignedOut, c.Account.Stand);
        c.Do(Wish.SignIn);
        Assert.Equal(Stand.Browser, c.Account.Stand);
        return c;
    }

    private void Back(Computer c)
    {
        c.Wake();
        b.Run(1000);
    }

    [Fact]
    public async Task Signing_in_opens_the_game()
    {
        var c = AtTheBrowser();
        var (status, body) = await Visit(b.Service.Authorize(c.Account.Link, b.Jo));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("You can go back to the game", body);
        Assert.Contains("Du kannst zurück zum Spiel gehen", body);
        Assert.DoesNotContain("<script", body);
        Back(c);
        Assert.Equal((Stand.Playing, "j…@example.com", ""), (c.Account.Stand, c.Account.Email, c.Account.Link));
        c.Do(Wish.Close);
        c.Start();
        b.Run(1000);
        Assert.Equal(Stand.Playing, c.Account.Stand);
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(c.File(SessionFile.Name)));
    }

    [Fact]
    public void The_challenge_is_the_one_of_the_interface()
    {
        using var listener = new SignInListener(FakeService.Address, "en", () => { });
        var challenge = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", challenge);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", listener.Verifier);
        Assert.DoesNotContain(listener.Verifier, listener.Link);
    }

    [Fact]
    public async Task Whoever_gives_up_in_the_browser_is_back_at_the_first_page()
    {
        var c = AtTheBrowser();
        var (status, body) = await Visit(b.Service.Authorize(c.Account.Link, null));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("cancelled", body);
        Back(c);
        Assert.Equal((Stand.SignedOut, Hint.None), (c.Account.Stand, c.Account.Hint));
    }

    [Fact]
    public async Task Only_the_right_request_counts()
    {
        var c = AtTheBrowser();
        var right = b.Service.Authorize(c.Account.Link, b.Jo);
        var at = new Uri(right);
        var home = at.GetLeftPart(UriPartial.Authority);
        var state = right[(right.IndexOf("state=", StringComparison.Ordinal) + 6)..];
        string[] wrong =
        [
            home + "/", home + "/callback", home + "/favicon.ico", home + at.Query, $"{home}/callback?code=abc", $"{home}/callback?code=abc&state=", $"{home}/callback?code=abc&state={state[..^1]}",
            $"{home}/callback?code=abc&state={state}x", $"{home}/callback?state={state}", $"{home}/callback?code=&state={state}", $"{home}/callback?code=a%20b&state={state}",
            $"{home}/callback?code=a&code=b&state={state}", $"{home}/callback?error=other&state={state}", $"{home}/callback?code=a&error=access_denied&state={state}", $"{home}/callback/?code=a&state={state}", $"{home}/callback?code={new string('a', 300)}&state={state}",
        ];
        foreach (var address in wrong) Assert.Equal(HttpStatusCode.NotFound, (await Visit(address)).Status);
        foreach (var host in new[] { "evil.example", "localhost:" + at.Port, "127.0.0.1" }) Assert.Equal(HttpStatusCode.NotFound, (await Visit(right, r => r.Headers.Host = host)).Status);
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Head, HttpMethod.Options }) Assert.Equal(HttpStatusCode.NotFound, (await Visit(right, r => r.Method = method)).Status);
        using (var silent = new TcpClient())
        {
            await silent.ConnectAsync(IPAddress.Loopback, at.Port);
            await silent.GetStream().WriteAsync("nonsense\r\n\r\n"u8.ToArray());
            Back(c);
            Assert.Equal(Stand.Browser, c.Account.Stand);
            Assert.Equal(HttpStatusCode.OK, (await Visit(right)).Status);
        }
        await Assert.ThrowsAsync<HttpRequestException>(() => Visit(right));
        Back(c);
        Assert.Equal(Stand.Playing, c.Account.Stand);
    }

    [Fact]
    public async Task Cancel_and_ten_minutes_close_the_listener()
    {
        var c = AtTheBrowser();
        var first = b.Service.Authorize(c.Account.Link, b.Jo);
        c.Do(Wish.Cancel);
        Assert.Equal((Stand.SignedOut, Hint.None), (c.Account.Stand, c.Account.Hint));
        await Assert.ThrowsAsync<HttpRequestException>(() => Visit(first));
        c.Do(Wish.SignIn);
        var second = b.Service.Authorize(c.Account.Link, b.Jo);
        b.Run(599_000);
        Assert.Equal(Stand.Browser, c.Account.Stand);
        b.Run(2000);
        Assert.Equal((Stand.SignedOut, Hint.TooLate), (c.Account.Stand, c.Account.Hint));
        await Assert.ThrowsAsync<HttpRequestException>(() => Visit(second));
    }

    [Fact]
    public async Task A_code_that_does_not_belong_to_this_sign_in_is_worth_nothing()
    {
        var c = AtTheBrowser();
        var foreign = b.Service.Authorize(c.Account.Link, b.Jo);
        c.Do(Wish.Cancel);
        c.Do(Wish.SignIn);
        var own = b.Service.Authorize(c.Account.Link, b.Jo);
        var code = foreign[(foreign.IndexOf("code=", StringComparison.Ordinal) + 5)..foreign.IndexOf('&')];
        await Visit(own[..(own.IndexOf("code=", StringComparison.Ordinal) + 5)] + code + own[own.IndexOf('&')..]);
        Back(c);
        Assert.Equal((Stand.SignedOut, Hint.Failed), (c.Account.Stand, c.Account.Hint));
        Assert.False(File.Exists(c.File(SessionFile.Name)));
    }

    [Fact]
    public void The_first_start_needs_the_internet()
    {
        b.Service.Down = true;
        var c = b.Computer();
        b.Run(1000);
        Assert.Equal(Stand.NeedsInternet, c.Account.Stand);
        c.Do(Wish.PlayOffline);
        Assert.Equal(Stand.NeedsInternet, c.Account.Stand);
        b.Service.Down = false;
        c.Do(Wish.TryAgain);
        Assert.Equal(Stand.SignedOut, c.Account.Stand);
    }

    /// <summary>For every page before the game: no wish opens it as long as the service has not said yes.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_leads_past_the_first_page(bool down)
    {
        b.Service.Down = down;
        Wish[] all = [.. Enum.GetValues<Wish>().Where(w => w != Wish.Close)];
        foreach (var first in all)
        {
            foreach (var second in all)
            {
                using var c = b.Computer();
                b.Run(0);
                c.Do(first);
                c.Do(second);
                b.Run(100);
                Assert.False(c.I.MayPlay);
                c.Storage.Set(SaveSlots.Journey.Key, Save());
                Assert.Null(c.Journey);
                c.Crash();
            }
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"service\":\"https://login.test/\",\"token\":\"abc\",\"account\":\"../../x\",\"email\":\"a\"}")]
    [InlineData("{\"service\":\"https://login.test/\",\"token\":\"a\\r\\nb\",\"account\":\"6f1c1d5e-2c0f-4a36-9c43-0d6e1f0a7f11\",\"email\":\"a\"}")]
    [InlineData("{\"service\":\"https://other.test/\",\"token\":\"abc\",\"account\":\"6f1c1d5e-2c0f-4a36-9c43-0d6e1f0a7f11\",\"email\":\"a\"}")]
    [InlineData("{\"token\":\"a\",\"token\":\"b\"}")]
    public void A_damaged_session_counts_as_a_first_start(string text)
    {
        var c = b.Computer(false);
        Directory.CreateDirectory(c.Folder);
        File.WriteAllText(c.File(SessionFile.Name), text);
        b.Service.Down = true;
        c.Start();
        b.Run(1000);
        Assert.Equal(Stand.NeedsInternet, c.Account.Stand);
    }

    [Fact]
    public void A_session_the_service_does_not_know_opens_nothing()
    {
        var c = b.Computer(false);
        b.SignedIn(c, b.Jo);
        b.Service.EndSessions(b.Jo);
        c.Start();
        b.Run(1000);
        Assert.Equal((Stand.SignedOut, Hint.Ended), (c.Account.Stand, c.Account.Hint));
        Assert.False(File.Exists(c.File(SessionFile.Name)));
    }

    /// <summary>The network of a hotel, or a proxy, answers with something of its own.</summary>
    [Theory]
    [InlineData(200, "<html>Welcome to our hotel</html>")]
    [InlineData(200, "[]")]
    [InlineData(200, "{\"now\":\"soon\"}")]
    [InlineData(302, "")]
    [InlineData(404, "")]
    [InlineData(502, "")]
    public void An_answer_that_is_not_from_the_service_counts_as_no_answer(int status, string body)
    {
        b.Service.Instead = _ => new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        var fresh = b.Computer();
        var known = b.Computer(false);
        b.SignedIn(known, b.Jo);
        known.Start();
        b.Run(20_000);
        Assert.Equal(Stand.NeedsInternet, fresh.Account.Stand);
        Assert.Equal(Stand.Offline, known.Account.Stand);
    }

    [Fact]
    public async Task Passes_come_from_the_service_only_while_playing_online()
    {
        var c = b.Playing();
        Assert.Equal("v1.pass", await c.Account.Passes.Get(default));
        Assert.Equal(1, b.Service.Count("GET /api/pass"));
        var other = b.Computer();
        b.Run(100);
        Assert.Null(await other.Account.Passes.Get(default));
    }

    /// <summary>With its own thread and the real clock, as in the game.</summary>
    [Fact]
    public void The_thread_ends_when_the_account_is_closed()
    {
        var folder = Directory.CreateTempSubdirectory("echolot-account-").FullName;
        using var account = new PlayerAccount(new AccountOptions { Folder = folder, Service = FakeService.Address, Handler = b.Service });
        var thread = new Thread(account.Run);
        thread.Start();
        account.Do(Wish.Close);
        Assert.True(thread.Join(5000));
        Assert.Equal(Stand.Closed, account.Stand);
        Directory.Delete(folder, true);
    }

    [Theory]
    [InlineData("http://login.example")]
    [InlineData("ftp://127.0.0.1")]
    public void The_token_never_goes_out_unencrypted(string address) => Assert.Throws<ArgumentException>(() => new LoginApi(new Uri(address)));
}
