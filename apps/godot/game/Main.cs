using Echolot.Core;
using Echolot.Core.Account;
using Echolot.Core.Game;
using Echolot.Core.Story;
using Echolot.Game.Entities;
using Echolot.Game.Entities.Crew;
using Echolot.Game.Entities.Gear;
using Echolot.Game.Entities.Scenery;
using Echolot.Game.Render;
using Echolot.Game.Render.Creatures;
using Echolot.Game.Render.Post;
using Godot;
using Surface = Echolot.Game.Render.Surface;
using CrewMemory = Echolot.Core.Crew.CrewMemory;

namespace Echolot.Game;

/// <summary>
/// The only node with logic of its own: builds the game and calls its step once per frame.
/// The only argument of a finished game stands after "--": --perf (frame times, see Perf). Builds for tests know more, see Main.Tests.cs.
/// </summary>
public partial class Main : Node
{
    /// <summary>Longest time to wait for the last answers of the GPU and for loading threads before quitting, in ms.</summary>
    private const ulong LongestWait = 900;

    /// <summary>So long quitting waits for the last upload, in ms. What is left over goes up with the next start.</summary>
    private const ulong LongestUpload = 3000;

    private static RenderHost? _host;
    private GameSession? _session;
    /// <summary>The ship one belongs to, for the way back aboard.</summary>
    private readonly CrewMemory _memory = new();
    /// <summary>Whoever plays here; stays the same on the way back to the main menu. Null = <see cref="Perf"/>, or a test.</summary>
    private PlayerAccount? _account;
    private bool _leaving, _quitting;
    private Action<string> OpenBrowser { get; set; } = static link => OS.ShellOpen(link);

    public override void _Ready()
    {
        GetTree().AutoAcceptQuit = false;
        var args = OS.GetCmdlineUserArgs();
        var taken = Array.IndexOf(args, "--perf") >= 0;
        if (taken) RunPerf(args);
        else TestSwitches(args, ref taken);
        if (!taken) SignIn(new AccountOptions { Folder = OS.GetUserDataDir(), Warn = Report });
    }

    /// <summary>Everything that starts something else than the game for its player. In a finished game this has no body.</summary>
    partial void TestSwitches(string[] args, ref bool taken);

    private void SignIn(AccountOptions options)
    {
        _account = new PlayerAccount(options);
        Assets.Thread("Account", ThreadPriority.Normal, _account.Run);
        Start(_account.Storage);
    }

    /// <summary>Called on the thread of the account.</summary>
    private static void Report(string what, Exception? error) => GD.PushWarning($"{what}: {error?.GetType().Name} {error?.Message}");

    private static string? Option(string[] args, string name, int offset = 1)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + offset < args.Length ? args[i + offset] : null;
    }

    public override void _Notification(int what)
    {
        if (what != NotificationWMCloseRequest) return;
        SaveAndQuit();
    }

    private async void SaveAndQuit()
    {
        if (_leaving || _quitting) return;
        _leaving = true;
        try
        {
            _session?.Save();
        }
        catch (Exception e)
        {
            GD.PushError("saving: " + e);
        }
        try
        {
            _session?.Goodbye();
        }
        catch (Exception e)
        {
            GD.PushError("leaving the crew: " + e);
        }
        var closed = CloseAccount();
        // Not "await": no game is running any more that would go through the queue of its tasks.
        while (!closed.IsDone) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Quit(0);
    }

    /// <summary>The last state goes up, if that does not take long.</summary>
    private async GameTask CloseAccount()
    {
        if (_account is not { } account) return;
        _session?.Stop();
        account.Do(Wish.Close);
        var start = Time.GetTicksMsec();
        while (account.Stand != Stand.Closed && Time.GetTicksMsec() - start < LongestUpload) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        account.Dispose();
    }

    /// <summary>The only way out: lets the GPU finish first.</summary>
    private async void Quit(int code)
    {
        if (_quitting) return;
        _quitting = true;
        LastResort.Arm(code);
        try
        {
            Assets.Stopping = true;
            _account?.Dispose();
            _session?.Stop(); // no further step may touch what is freed below
            var start = Time.GetTicksMsec();
            if (_host is { } host)
            {
                host.Post.Measured.Stopped = true;
                while (!(host.Post.Measured.Idle && Assets.AllEnded) && Time.GetTicksMsec() - start < LongestWait) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                host.Close();
            }
            Gpu.Shutdown();
        }
        catch (Exception e)
        {
            GD.PushError("quitting: " + e); // the window has to close anyway
        }
        LastResort.Leave(code);
        GetTree().Quit(code);
    }

    /// <summary>The whole picture of a game. New parts are added here; they run in this order.</summary>
    internal static RenderHost BuildPicture(Node parent, GameCore g)
    {
        var host = new RenderHost { Name = "World" };
        parent.AddChild(host);
        host.Setup(g);
        host.Add(new AirChoice(g));
        var shadows = new SunShadows(g, host);
        host.Add(shadows);
        var surface = new Surface(g, host, shadows);
        host.Add(surface);
        host.Add(g.Add(new Rocks(g, host, surface, shadows)));
        var stars = new StarSky(g);
        host.Add(stars);
        host.Post.AddStage(-10, stars);
        var clouds = g.Add(new Clouds(g, Tiles.ForProcessor, () => host.Seconds));
        var cloudStage = new CloudStage(g, host, clouds);
        host.Add(cloudStage);
        host.Post.AddStage(CloudStage.Order, cloudStage);
        host.Add(new AirVeil(host));
        host.Add(new SunView(g, host));
        var bodies = new FarBodies(g, host);
        bodies.SetView("earth", new EarthView(g, host));
        g.Add(new GasSystem(g, host, bodies));
        AddWeather(g, host);
        host.Add(bodies);
        host.Add(host.Sky = new EnvSky(g, host.Environment));
        _host = host;
        return host;
    }

    /// <summary>Plumes, the gust front of Titan, particles, lightning and ice.</summary>
    private static void AddWeather(GameCore g, RenderHost host)
    {
        var plumes = g.Add(new Plumes(g));
        host.Post.AddStage(PlumeStage.Order, new PlumeStage(g, plumes));
        var squall = new SquallStage(g);
        host.Add(squall);
        host.Post.AddStage(SquallStage.Order, squall);
        var flurry = new FlurryView(host, plumes.Flurry, Plumes.FlurryCount);
        host.Add(flurry);
        host.Add(new FlurryView(host, g.Get<Clouds>("clouds")!.Flurry, Clouds.FlurryCount));
        var bolt = new BoltView(g, host);
        host.Add(bolt);
        var ice = new IceView(g, host);
        host.Add(ice);
        g.Add(new WeatherWarmUp(host, "weatherWarmUp", () => [flurry.Sample(), bolt.Sample(), .. ice.Samples()]));
    }

    /// <summary>Systems that belong to the picture (ship, figure, rocks, places), in the order of src/main.ts.</summary>
    internal static void AddPictureSystems(Node parent, GameCore g, RenderHost host)
    {
        g.Add(new GroundWarmUp(g, host));
        g.Add(new BodyWarmUp(host));
        var pose = g.Add(new AstronautPose(g));
        var prints = g.Add(new Footprints(g));
        host.Add(g.Add(new Sites(g, host)));
        var cloudLife = new CloudLifeView(g, host);
        g.Add(cloudLife.Life);
        host.Add(cloudLife);
        g.Add(new CreatureWarmUp(cloudLife));
        var ship = g.Add(new ShipView(g, host));
        host.Add(ship);
        var astronaut = new Astronaut(g, host, pose);
        host.Add(astronaut);
        host.Add(new FootprintsView(g, host, prints));
        var things = new Things(g, host, astronaut, pose);
        host.Add(things);
        var sparks = g.Add(new MachineSparks(g));
        var machines = new MachineSparksView(host, sparks, astronaut);
        host.Add(machines);
        var prospectors = new ProspectorsView(g, host, sparks);
        host.Add(prospectors);
        g.Add(new GearWarmUp(host, things, prospectors));
        g.Add(new WeatherWarmUp(host, "machineWarmUp", machines.Samples));
        host.Add(new FriendsView(g, host, astronaut, things, ship));
        host.Add(new LightRingsView(g, host));
        host.Post.AddStage(FriendLampStage.Order, new FriendLampStage(g));
        host.Post.AddStage(VisorStage.Order, new VisorStage(g));
        host.Add(new LabelsView(g));
    }

    private void Start(IStorage storage)
    {
        _session = new GameSession
        {
            Name = "Session",
            Storage = storage,
            Leave = () => Callable.From(Restart).CallDeferred(),
            Quit = SaveAndQuit,
            Memory = _memory,
            Account = _account,
            Passes = _account?.Passes,
            OpenBrowser = OpenBrowser,
        };
        AddChild(_session);
    }

    private async void RunPerf(string[] args)
    {
        _session = new GameSession { Name = "Session", Storage = new MemoryStorage(), Seed = 12345, Leave = () => { }, Quit = () => { }, Manual = true, Autoplay = new BotOptions { Fresh = false } };
        AddChild(_session);
        var code = 1;
        try
        {
            while (!_session.Loaded)
            {
                _session.G.Step(1e-9);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            await new Perf(_session, args).Run();
            code = 0;
        }
        catch (Exception e)
        {
            GD.Print("FAILED ", e);
        }
        Quit(code);
    }

    /// <summary>Back to the main menu: a new session. The old one has saved itself.</summary>
    private void Restart()
    {
        var old = _session!;
        RemoveChild(old);
        old.QueueFree();
        Start(old.Storage);
    }
}
