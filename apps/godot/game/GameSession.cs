using Echolot.Core;
using Echolot.Core.Audio;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Story;
using Echolot.Core.Ui;
using Echolot.Core.World;
using Echolot.Game.AudioOut;
using Echolot.Game.Entities;
using Echolot.Game.Entities.Lake;
using Echolot.Game.Render;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game;

/// <summary>
/// One run of the game with all systems, picture, interface and input. "To the main menu" drops the session and builds a
/// new one, as the browser version loads its page again: nothing of the old game can remain.
/// </summary>
public sealed partial class GameSession : Node
{
    /// <summary>Longest time a frame may simulate, so that a hitch does not throw the ship through the ground.</summary>
    private const double LongestStep = 0.1, ShortestStep = 0.0005;
    /// <summary>The bot plays with a fixed step, so that its runs can be compared.</summary>
    private const double BotStep = 1 / 30.0;

    private InputBridge? _bridge;
    private Sound _sound = null!;
    private bool _loaded, _silent;
    /// <summary>A phone shows something else; frames may still come for a moment, or none.</summary>
    private bool _away;
    /// <summary>It was put away while the main menu faded out: the pause comes as soon as there is a game.</summary>
    private bool _pauseLater;
    /// <summary>Behind a closed window: since when, how many frames in this span, and whether somebody else has taken over.</summary>
    private double _hiddenFor;
    private int _hiddenFrames;
    private bool _handedOver;

    public GameCore G { get; private set; } = null!;
    public StorySystem Story { get; private set; } = null!;
    public GameUi Ui { get; private set; } = null!;
    public RenderHost Host { get; private set; } = null!;
    /// <summary>Frames are stepped by somebody else (tests).</summary>
    public bool Manual { get; init; }
    public required IStorage Storage { get; init; }
    /// <summary>A phone or tablet: touch is the default. Tests say it themselves.</summary>
    public bool Phone { get; init; } = TouchScreen.Phone;
    /// <summary>The first start chooses the settings of a phone. Not on a computer that only plays one (--touch): they would stay.</summary>
    public bool NewPhone { get; init; } = OS.HasFeature("mobile");
    public uint Seed { get; init; } = (uint)System.Random.Shared.Next();
    /// <summary>The player wants to go back to the main menu, or out of the program.</summary>
    public required Action Leave { get; init; }
    public required Action Quit { get; init; }
    /// <summary>The ship this game belongs to; outlives the session.</summary>
    public CrewMemory Memory { get; init; } = new();
    /// <summary>The bot plays instead of a person; the result goes to BotDone.</summary>
    public BotOptions? Autoplay { get; init; }
    public Action<BotResult>? BotDone { get; init; }
    /// <summary>Folder for a picture of the bot's play every PictureEvery seconds of game time.</summary>
    public string? Pictures { get; init; }
    public double PictureEvery { get; init; } = 6;
    private double _nextPicture;
    /// <summary>Steps per frame while the bot plays.</summary>
    public int BotSpeed { get; init; } = 1;

    public override void _Ready()
    {
        Loc.Lang = Loc.Parse(Storage.Get(Settings.LangKey), OS.GetLocaleLanguage() == "de" ? Lang.De : Lang.En);
        Settings.FirstStart(Storage, NewPhone);
        G = new GameCore(Storage, Seed) { Warn = Report };
        G.Input.TouchDevice = Phone;
        Host = Main.BuildPicture(this, G);

        // The order of src/main.ts. Pictures belong to BuildPicture.
        G.Add(new Cruise(G));
        G.Add(new Guide(G)); // before everything that moves
        G.Add(new Flight(G));
        G.Add(new Eva(G));
        Main.AddPictureSystems(this, G, Host);
        var output = new MixerOutput(Seed, Report) { Name = "Output" };
        // Its own row of random numbers: the sound draws in every frame, and the story must not depend on that.
        _sound = G.Add(new Sound(G, output.Engine, new Rng(Seed ^ 0x5011e)));
        AddChild(output);
        AddDive(G, Host);
        var interact = G.Add(new Interact(G));
        G.Add(new Scan(G));
        var receiver = G.Add(new Receiver(G));
        G.Add(new Machines(G));
        G.Add(new Posts(G));
        G.Add(new IceFight(G));
        G.Add(new Jolts(G));
        G.Add(new Storm(G));
        G.Add(new Logbook(G));
        Story = G.Add(new StorySystem(G)); // the story comes last …
        Ui = G.Add(new GameUi(G, Sources(interact, receiver), Actions())); // … except for the interface
        if (G.Get<ShipView>("shipView") is { } ship) ship.Cockpit.News = Ui.News;
        Ui.Opening = () => Story is { Step: "m0", Stage.Id: "boot" };
        AddChild(Ui);
        if (Autoplay is null)
        {
            _bridge = new InputBridge(G, Ui);
            AddChild(_bridge);
            if (!Manual) Ui.StartBoot(() => Host.ReadyShare, Leave);
        }
        _ = Load();
    }

    /// <summary>The dive below the ice of Europa with its picture.</summary>
    internal static Dive AddDive(GameCore g, RenderHost host)
    {
        var dive = new Dive(g, LoadIce);
        var scene = new DiveScene(g, host, dive);
        dive.Scene = scene;
        host.Add(scene);
        return g.Add(dive);
    }

    /// <summary>Heights of the ice above the lake of Europa, calculated beside the game.</summary>
    internal static GameTask<IceUnderside> LoadIce() => Assets.Run(() =>
    {
        using GlbFile a = new(Assets.Bytes("props/ice_ceiling_a.glb")), b = new(Assets.Bytes("props/ice_ceiling_b.glb"));
        return new IceUnderside(a, b);
    });

    private async GameTask Load()
    {
        try
        {
            await G.Init(Ui.Loading);
        }
        catch (Exception e) when (Ui.Booting)
        {
            GD.PushError($"start: {e}");
            Ui.Fail(e.Message);
            return;
        }
        catch (Exception e) when (BotDone is not null)
        {
            BotDone(new BotResult($"FAIL while loading: {e}", 0, [], []));
            return;
        }
        _loaded = true;
        if (Autoplay is not null) G.Events.On<StoryStep>("story", e => GD.Print($"{G.Time,8:0.0}  {e.Step}/{e.Stage}"));
        if (Autoplay?.From is not null) G.SetMode("flight"); // a jump into the story starts from a running game
        if (BotDone is not null && Autoplay is not null) BotDone(await new Bot(G, Story).Run(Autoplay));
        else if (!Manual) Ui.OpenMainMenu();
    }

    /// <summary>The game goes on without what has failed, but the bot counts it.</summary>
    private void Report(string text, Exception? error)
    {
        if (error is not null) Failures.Add($"{text}: {error.GetType().Name} {error.Message}");
        GD.PushWarning($"{text}: {error}");
    }

    public List<string> Failures { get; } = [];

    /// <summary>All systems have loaded.</summary>
    public bool Loaded => _loaded;

    private HudSources Sources(Interact interact, Receiver receiver) => new()
    {
        Nav = () => Story.Nav,
        Using = () => interact.Current?.Pos(),
        Listener = new ListenerSource
        {
            Shown = () => receiver.Shown,
            Level = () => receiver.Level,
            Wave = receiver.Wave,
            Bearing = () => (receiver.Source ?? receiver.Ambient) is { Omni: false } source ? source.Pos() : null,
            HasSource = () => receiver.Source is not null,
        },
        Placing = () => G.Get<IPosts>("posts")?.Placing,
        Sending = () => G.Get<Posts>("posts")?.Sending,
        // Displays that do not have the news count as dark, and everything stands over the picture.
        Power = () => G.Get<ShipView>("shipView")?.Cockpit is { Ready: true, Screens.Shown: not null } cockpit ? cockpit.Power : 0,
    };

    private MenuActions Actions() => new()
    {
        Saved = () => Story.HasSave() is { } s ? new SaveSummary(s.Title, s.Date, s.Done) : null,
        NewGame = () =>
        {
            Story.NewGame();
            return GameTask.Completed;
        },
        Continue = () => Story.ContinueGame(),
        FreeFlight = () =>
        {
            Story.NewGame();
            _ = Story.Go("free");
            Story.Cue("cockpit_boot");
            return GameTask.Completed;
        },
        Autosave = Save,
        LeaveGame = Leave,
        Memory = Memory,
        Quit = Quit,
    };

    /// <summary>Saves a running game; does nothing in the main menu.</summary>
    public void Save()
    {
        if (Story.Running || Story.Done) Story.Autosave();
    }

    /// <summary>Nobody can see the window: it is minimised. Tests ask something else.</summary>
    public Func<bool> Unseen { get; init; } = static () => DisplayServer.GetName() != "headless" && !DisplayServer.WindowCanDraw();

    public override void _Process(double delta)
    {
        if (!Manual) Frame(delta);
    }

    /// <summary>
    /// One frame of a game that runs by itself. While nobody can see the window the game stands still and the sound fades out, as
    /// a browser does with a hidden page (visibilitychange in src/audio/director.ts). With a crew the game goes on, and so does the radio.
    /// </summary>
    public void Frame(double delta)
    {
        var unseen = _loaded && !Ui.Booting && Autoplay is null && (_away || Unseen());
        if (G.Crew is { } crew) Behind(crew, unseen, delta);
        var hidden = unseen && G.Crew is null;
        var silent = hidden || _away;
        if (_pauseLater && !_away && !Ui.Starting)
        {
            // The game had not begun when the app left the screen.
            _pauseLater = false;
            if (Ui.State.Playing) Ui.OpenPause();
        }
        if (silent != _silent)
        {
            _silent = silent;
            if (silent) _sound.Engine.Suspend();
            else _sound.Engine.Resume();
        }
        if (!hidden) Step(delta);
        else _sound.Engine.Tick(delta); // until the fade is over
    }

    /// <summary>
    /// If the system gives a hidden game hardly any time, somebody else has to lead and fly: fewer than five frames per second over six
    /// seconds, as in keepRunning() of src/crew/net/transport.ts.
    /// </summary>
    private void Behind(ICrew crew, bool unseen, double delta)
    {
        const double slow = 6;
        (crew as CrewSystem)?.SetHidden(unseen);
        if (!unseen)
        {
            _hiddenFor = _hiddenFrames = 0;
            _handedOver = false;
            return;
        }
        _hiddenFor += delta;
        _hiddenFrames++;
        if (_hiddenFor < slow) return;
        if (!_handedOver && _hiddenFrames < slow * 5)
        {
            _handedOver = true;
            crew.HandOver();
        }
        _hiddenFor = _hiddenFrames = 0;
    }

    // ---------- Android ----------

    public override void _Notification(int what)
    {
        if (G is null) return;
        if (what == NotificationApplicationPaused) PutAway();
        else if (what == NotificationApplicationResumed) _away = false; // the next frame does the rest
        else if (what == NotificationWMGoBackRequest) Ui.GoBack();
    }

    /// <summary>
    /// The app leaves the screen. Android may give it no further frame and may end it at any time, so everything happens here: the game
    /// is saved, silent and paused, nothing is held any more, and with a crew somebody else leads.
    /// </summary>
    private void PutAway()
    {
        if (_away) return;
        _away = _silent = true;
        _sound.Engine.Halt();
        G.Input.ReleaseAll();
        if (!_loaded || Autoplay is not null) return;
        try
        {
            Save();
        }
        catch (Exception e)
        {
            Report("saving", e);
        }
        try
        {
            (G.Crew as CrewSystem)?.StepAside();
        }
        catch (Exception e)
        {
            Report("handing over the ship", e);
        }
        // While the main menu fades out, a pause would stop the game before it has begun.
        _pauseLater = Ui.Starting;
        if (Ui.State.Playing && !_pauseLater) Ui.OpenPause();
    }

    /// <summary>The window closes: the others are told at once.</summary>
    public void Goodbye()
    {
        (G.Crew as CrewSystem)?.Gone();
        Memory.Close(forGood: true, wait: 500);
    }

    public override void _ExitTree() => _sound.Dispose();

    /// <summary>The program ends: nothing moves any more, the last picture stays.</summary>
    public void Stop() => ProcessMode = ProcessModeEnum.Disabled;

    public void Step(double delta)
    {
        _bridge?.Poll();
        if (Autoplay is null || !_loaded) G.Step(Math.Clamp(delta, ShortestStep, LongestStep));
        else for (var i = 0; i < BotSpeed; i++) G.Step(BotStep);
        if (Pictures is null || !_loaded || G.Time < _nextPicture) return;
        _nextPicture = G.Time + PictureEvery;
        // The picture of the frame before: names carry the time and the stage.
        GetViewport().GetTexture().GetImage().SaveWebp($"{Pictures}/{(int)G.Time:0000}_{Story.Step}_{Story.Stage?.Id}_{G.Mode}.webp", true, 0.85f);
    }
}
