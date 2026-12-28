using System.Diagnostics;
using System.Net.Http;
using Echolot.Core;
using Echolot.Core.Account;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Echolot.Tests.Account;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// The whole way with the real program: signing in, playing, another computer, signing out, no connection, quitting with an open upload.
/// Works with --headless, and in real time: a minute and a half.
/// </summary>
/// <remarks>
/// Without more arguments the service of the unit tests answers. "--login address --browser program" plays against a real one: the program
/// is called with the link that the game opens, and has to sign in there. See tools/account.mjs.
/// </remarks>
public sealed class AccountWay : Check
{
    /// <summary>Between the game and the service: can fail in several ways.</summary>
    private sealed class Line(HttpMessageHandler service) : DelegatingHandler(service)
    {
        public volatile bool Down, Hangs;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            if (Hangs) await Task.Delay(Timeout.Infinite, stop);
            return Down ? throw new HttpRequestException("down") : await base.SendAsync(request, stop);
        }
    }

    private readonly List<string> _opened = [], _warnings = [];
    private readonly List<string> _folders = [];
    private readonly FakeService _fake = new();
    private readonly FakeService.Player _jo = new("j…@example.com");
    private string? _service, _browser;

    private Main Program => (Main)Root;
    private GameUi Ui => Program.Session.Ui;
    private Shell? Menu => Ui.TopScreen as Shell;

    protected override async Task Run()
    {
        var args = OS.GetCmdlineUserArgs();
        (_service, _browser) = (Value(args, "--login"), Value(args, "--browser"));
        var language = Loc.Lang;
        if (DisplayServer.GetName() == "headless") Root.GetWindow().Size = new Vector2I(1280, 720);
        try
        {
            await Play();
        }
        finally
        {
            Loc.Lang = language;
            foreach (var folder in _folders) Directory.Delete(folder, true);
        }
        if (_warnings.Count > 0) GD.Print("info ", string.Join("\ninfo ", _warnings));
    }

    private static string? Value(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private async Task Play()
    {
        var here = Folder();
        var line = New();

        // The first start: nothing but the sign-in, and no way past it.
        var account = Program.Begin(Options(here, line), Browse);
        await Page(Wish.SignIn, "the first page");
        await Tap(Key.Escape, Key.M, Key.J, Key.P, Key.F1, Key.Key1);
        Expect(Program.Session.G.Mode == "menu" && Has(Wish.SignIn), "a key leads past the first page");
        Expect(_opened.Count == 0, "the browser opens unasked");
        await Tap(Key.Enter);
        await Page(Wish.Cancel, "the page while signing in");
        await Choose(Wish.Cancel);
        await Page(Wish.SignIn, "the first page after cancelling");
        await Tap(Key.Enter);
        await Until(() => _opened.Count == 2, "the browser does not open");
        await Visit(_opened[^1]);
        await Entry("new", "the main menu after signing in");
        Expect(!Has("continue"), "there is a journey already");
        Expect(Menu!.Foot[0].Contains(account.Email) && account.Email.Contains('…'), $"the menu does not say who is signed in: {Menu.Foot[0]}");

        // Play. The state goes up by itself.
        await Choose("new");
        await Until(() => Program.Session.Story.Running && !Ui.MenuOpen, "the journey does not begin");
        await Until(() => Program.Session.Story.HasSave() is not null, "nothing is saved");
        await Until(() => !Open(here), "the state is not uploaded");

        // The game is started a second time on this computer: a page of its own, and nothing is touched.
        var twice = new PlayerAccount(Options(here, New()));
        new Thread(twice.Run) { IsBackground = true }.Start();
        await Until(() => twice.Stand == Stand.AlreadyRunning, "a second game on this computer is let in");
        twice.Do(Wish.Close);
        await Until(() => twice.Stand == Stand.Closed, "the second game does not close");
        twice.Dispose();
        Expect(account.Stand == Stand.Playing, $"the second game disturbs the first: {account.Stand}");

        // Another computer: the game here saves once more, and then has to stop.
        var uploaded = Text(here);
        await NextFrame(60);
        var away = Folder();
        var other = new PlayerAccount(Options(away, New()));
        new Thread(other.Run) { IsBackground = true }.Start();
        await Until(() => other.Stand == Stand.SignedOut, "the other computer does not start");
        other.Do(Wish.SignIn);
        await Until(() => other.Stand == Stand.Browser, "the other computer cannot sign in");
        await Visit(other.Link);
        await Until(() => other.Stand == Stand.Playing, "the other computer does not get its turn");
        await Page(Wish.ContinueHere, "the page about the other computer");
        Expect(Program.Session.G.Mode == "menu" && !Program.Session.Story.Running, "the game goes on behind the page");
        var newest = other.Storage.Get(SaveSlots.Journey.Key);
        Expect(newest is not null && newest == Text(here), "the other computer does not have the newest state");
        Expect(newest != uploaded, "the game does not save before it stops");
        await Tap(Key.Enter);
        await Entry("continue", "the main menu after coming back");
        Expect(other.Stand is Stand.Yielding or Stand.Elsewhere, $"both play: {other.Stand}");
        other.Dispose();

        // Quitting while the service does not answer: three seconds, not more, and nothing is lost.
        await Tap(Key.Enter);
        await Until(() => Program.Session.Story.Running && !Ui.MenuOpen, "the journey does not go on");
        line.Hangs = true;
        var before = Text(here);
        await NextFrame(90);
        var clock = Stopwatch.StartNew();
        await End();
        Expect(Text(here) != before, "the last state is not saved here");
        Expect(clock.Elapsed.TotalSeconds is > 1 and < 3.6, $"quitting takes {clock.Elapsed.TotalSeconds:0.0} s");
        Expect(Open(here), "what has not been uploaded is not marked");
        await Assets();

        // Without a connection: a warning first, then the same journey.
        line = New();
        line.Down = true;
        account = Program.Begin(Options(here, line), Browse);
        await Page(Wish.PlayOffline, "the warning");
        Expect(!Has("new") && !Has("continue"), "the game can be played before the warning is read");
        await Tap(Key.Enter);
        await Entry("continue", "the main menu without a connection");
        line.Down = false;
        await NextFrame(60);
        Expect(account.Stand == Stand.PlayingOffline, "the game goes online in the middle");
        clock.Restart();
        await End();
        Expect(clock.Elapsed.TotalSeconds < 3.6, $"quitting offline takes {clock.Elapsed.TotalSeconds:0.0} s");
        await Assets();

        // The next start uploads the rest. Signing out takes everything from this computer.
        account = Program.Begin(Options(here, New()), Browse);
        await Entry("continue", "the main menu after a start with a connection");
        await Until(() => !Open(here), "the rest is not uploaded", 20);
        await Choose("signout");
        await Tap(Key.Enter);
        await Page(Wish.SignIn, "the page after signing out");
        Expect(Text(here) is null && account.Email.Length == 0 && !File.Exists(Path.Combine(here, "echolot.account.v1.json")), "something of the account stays on this computer");
        clock.Restart();
        await End();
        Expect(clock.Elapsed.TotalSeconds < 1, $"quitting without an account takes {clock.Elapsed.TotalSeconds:0.0} s");
        await Assets();
    }

    private async Task End()
    {
        var ended = Program.End();
        // Without a session nobody goes through the queue of the game's tasks.
        while (!ended.IsDone) await NextFrame();
        if (ended.Error is { } e) throw e;
    }

    /// <summary>The next session begins only when the threads of the last one are done.</summary>
    private async Task Assets()
    {
        await Until(() => Render.Assets.Idle, "something is still loading");
        await NextFrame(5);
    }

    private string Folder()
    {
        _folders.Add(Directory.CreateTempSubdirectory("echolot-account").FullName);
        return _folders[^1];
    }

    private Line New() => new(_service is null ? _fake : new SocketsHttpHandler { UseCookies = false, UseProxy = false });

    private AccountOptions Options(string folder, Line line) => new()
    {
        Folder = folder, Handler = line, Service = _service is null ? FakeService.Address : new Uri(_service),
        Warn = (what, e) =>
        {
            lock (_warnings) _warnings.Add($"{what}: {e?.Message}");
        },
    };

    private void Browse(string link) => _opened.Add(link);

    /// <summary>What the player does in the browser.</summary>
    private async Task Visit(string link)
    {
        if (_browser is null)
        {
            using var http = new System.Net.Http.HttpClient();
            await http.GetAsync(_fake.Authorize(link, _jo));
            return;
        }
        using var browser = Process.Start(new ProcessStartInfo(_browser, [link]))!;
        await browser.WaitForExitAsync();
        Expect(browser.ExitCode == 0, $"the browser ends with {browser.ExitCode}");
    }

    private static string SaveFolder(string folder) => Path.Combine(folder, "accounts");

    private static string? Text(string folder)
    {
        var file = Directory.Exists(SaveFolder(folder)) ? Directory.GetFiles(SaveFolder(folder), SaveSlots.Journey.Key + ".json", SearchOption.AllDirectories).SingleOrDefault() : null;
        return file is null ? null : File.ReadAllText(file);
    }

    /// <summary>Is there a state that the service does not have yet?</summary>
    private static bool Open(string folder)
    {
        var saves = new LocalSaves(Directory.GetDirectories(SaveFolder(folder)).Single());
        saves.Load();
        return saves.AnythingOpen;
    }

    private bool Has(string id) => Menu?.Items.Any(i => i.Id == id) == true;
    private bool Has(Wish wish) => Has(wish.ToString());

    private Task Page(Wish entry, string what) => Entry(entry.ToString(), what);

    private Task Entry(string id, string what) => Until(() => !Ui.Booting && Has(id), $"{what} does not come");

    private Task Choose(Wish wish) => Choose(wish.ToString());

    /// <summary>With the arrows and Enter.</summary>
    private async Task Choose(string id)
    {
        for (var i = 0; i < 12 && Menu?.CurrentId != id; i++) await Tap(Key.Down);
        await Tap(Key.Enter);
    }

    private async Task Tap(params Key[] keys)
    {
        foreach (var key in keys)
        {
            foreach (var down in (bool[])[true, false])
            {
                Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = down });
                await NextFrame(2);
            }
        }
    }

    private async Task Until(Func<bool> done, string what, double seconds = 60)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"{what} ({Program.Session.G.Mode}, {string.Join(' ', Menu?.Items.Select(i => i.Id) ?? [])}, {string.Join(" | ", _warnings)})");
            _fake.Now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await NextFrame();
        }
    }
}
