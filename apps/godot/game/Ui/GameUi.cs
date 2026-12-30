using Echolot.Core;
using Echolot.Core.Audio;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Story;
using Echolot.Core.Ui;
using Echolot.Game.Render;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// The system "ui": port of src/ui/ui.ts. What is to be seen is decided in Core (UiState, Markers, Readouts); this layer
/// above the 3D picture draws it. Add it after all other systems, so that it sees their state of the same frame.
/// </summary>
/// <remarks>
/// GameCore calls Update and Late, nothing here runs by itself. The renderer applies PipelineState.Fade to the 3D
/// picture; the displays fade with it on their own, while subtitles, notes and titles stay readable in the dark.
/// </remarks>
public sealed partial class GameUi : CanvasLayer, IUi
{
    private const float HudFade = 0.45f;

    private readonly GameCore g;
    private readonly HudSources _sources;
    private readonly Control _hud = Plane(), _film = Plane(), _fingers = Plane(), _top = Plane();
    private readonly List<MenuScreen> _screens = [];
    private readonly List<Part> _parts = [];
    private readonly Menus _menus;
    /// <summary>How to get aboard a ship.</summary>
    internal Boarding Boarding => _menus.Boarding;
    private readonly MenuFlow _flow;
    private BootScreen? _boot;
    private Func<double> _loaded = () => 1;
    private bool _begun;
    private readonly Markers _markers;
    private readonly Readouts _readouts;
    private readonly HudPlaces _places;
    private readonly IceReadout _ice;

    private readonly GoalPart _goal = new();
    private readonly PromptsPart _prompts = new();
    private readonly WarningsPart _warnings = new();
    private readonly NotesPart _notes = new();
    private readonly SubtitlePart _subtitle = new();
    private readonly FirstStepPart _step = new();
    private readonly TitlePart _title = new();
    private readonly FilmBars _bars = new();
    private readonly VisorPart _visor = new();
    private readonly MarkersPart _markersPart;
    private readonly SpeedPart _speed;
    private readonly HorizonPart _horizon;
    private readonly AltitudePart _altitude;
    private readonly DivePart _dive;
    private readonly DiveRightPart _diveRight;
    private readonly SamplePart _sample;
    private readonly SightPart _sight;
    private readonly LockPart _lock;
    private readonly LandingPart _landing;
    private readonly SuitPart _suit;
    private readonly SuitRightPart _suitRight;
    private readonly HelmetParts _helmet;
    private readonly TripPart _trip;
    private readonly StripPart _line;
    private readonly ListenerPart _listener;
    private readonly TagsPart _tags = new();
    private readonly CrewStripPart _strip = new();
    private readonly CrewSidePart _side = new();
    private readonly CountPart _count = new();
    private readonly PromptsPart _filmPrompts = new();
    private readonly HeadLidPart _lid = new();
    private readonly PhraseWheelPart _wheel = new();
    private readonly PhraseLinePart _phrase = new();
    private readonly DownPart _down = new();
    // Only with a crew, from the first frame on: see BuildHead.
    private HeadDisplay? _head;
    private HeadPart? _headPart;
    private HeadKeysPart? _headKeys;
    private HeadWayPart? _headWay;
    private HullRollPart? _roll;
    private RepairVeilPart? _veil;
    private RepairPart? _repair;
    private readonly CoverPart _cover = new();
    private readonly TouchPart _touchQuiet, _touchClear;
    private readonly TouchStickPart _touchStick;
    private float _touchAlpha = 1;

    private Metrics _m;
    private float _hudAlpha;
    private double _real, _dt;
    private ulong _last;
    private int _padBefore;
    private ScreenShape _shape;
    private double _shapeAt;
    /// <summary>Size of the controls with which Plan was made.</summary>
    private readonly TouchText _hints = new();
    private double _planned;
    private bool _forCrew;

    public GameUi(GameCore game, HudSources? sources = null, MenuActions? actions = null)
    {
        g = game;
        _sources = sources ?? new HudSources();
        State = new UiState(g);
        Shape = size => TouchScreen.Read(g.Input, size);
        Touch = new TouchControls(g, State) { Feel = Feel };
        if (OS.HasFeature("mobile") && SystemKeyboard.Exists) Keyboard = new SystemKeyboard();
        _touchQuiet = new TouchPart(Touch, false);
        _touchClear = new TouchPart(Touch, true);
        _touchStick = new TouchStickPart(Touch);
        FirstSteps = new FirstSteps(g, State, Touch);
        _flow = new MenuFlow(g, State);
        _menus = new Menus(g, this, _flow, actions ?? new MenuActions());
        _markers = new Markers(g, _sources);
        _readouts = new Readouts(g, _sources);
        _places = new HudPlaces(g, _sources);
        _ice = new IceReadout(g);
        News = new CabinNews(g, State, _readouts, _ice, _places);
        g.PictureCamera = LeanIn = new CabinLean(g, _places);
        Glass = new CabinGlass(g, _places, LeanIn);
        _markersPart = new MarkersPart(_markers);
        _speed = new SpeedPart(_readouts);
        _horizon = new HorizonPart(_readouts);
        _altitude = new AltitudePart(_readouts);
        _dive = new DivePart(_readouts);
        _diveRight = new DiveRightPart(_readouts);
        _sample = new SamplePart(_ice);
        _sight = new SightPart(_ice);
        _lock = new LockPart(_ice);
        _landing = new LandingPart(_readouts);
        _suit = new SuitPart(_readouts);
        _suitRight = new SuitRightPart(_readouts);
        _helmet = new HelmetParts(g, _readouts, _markers);
        _places.HasHelmet = true;
        _trip = new TripPart(_readouts);
        _line = new StripPart(_readouts);
        _listener = new ListenerPart(_readouts);
        Layer = 10;
        Listen();
    }

    /// <summary>What is being shown, for tests and for whoever wants to know.</summary>
    public UiState State { get; }
    /// <summary>Takes the mouse for the game (true) or gives it back. Set by the InputBridge.</summary>
    public Action<bool>? CaptureMouse { get; set; }
    /// <summary>True while the first stage opens with a black picture by itself; the menu then does not fade in.</summary>
    public Func<bool>? Opening { get => _flow.Opening; set => _flow.Opening = value; }

    string IGameSystem.Name => "ui";
    public bool MenuOpen => State.MenuOpen || Booting;

    public GameTask Init() => Thumbs.Load();

    private static Control Plane() => new() { MouseFilter = Control.MouseFilterEnum.Ignore };

    // ---------- Building ----------

    public override void _Ready()
    {
        AddChild(_hud);
        AddChild(_film);
        AddChild(_fingers);
        AddChild(_top);
        foreach (var p in (Part[])[_lid, _down, _tags, _visor, _markersPart, _sight, _lock, _sample, _warnings, _landing, _speed, _horizon, _altitude, _suit, _suitRight, _helmet.Left, _helmet.Right, _dive, _diveRight, _trip, _line, _listener, _goal, _prompts, _strip, _side, _phrase, _wheel, _step]) AddPart(_hud, p);
        foreach (var p in (Part[])[_bars, _title, _filmPrompts, _subtitle, _count]) AddPart(_film, p);
        foreach (var p in (Part[])[_touchStick, _touchQuiet, _touchClear]) AddPart(_fingers, p);
        AddPart(this, _notes); // above the pages: with a crew the news go on there
        AddPart(this, _cover);
        _hud.Visible = false;
        GetViewport().SizeChanged += Resize;
        Resize();
        _last = Time.GetTicksUsec();
    }

    private void AddPart(Node plane, Part part)
    {
        plane.AddChild(part);
        _parts.Add(part);
    }

    public override void _ExitTree() => GetViewport().SizeChanged -= Resize;

    private void Resize()
    {
        var size = GetViewport().GetVisibleRect().Size;
        _shape = Shape(size);
        _m = Metrics.Of(size, _shape);
        _planned = g.Settings.TouchSize;
        Plan = TouchPlan.Of(size.X, size.Y, _shape, g.Settings.TouchSize, g.Settings.LeftHanded);
        // The first two buttons of a crew stand above the stick.
        _forCrew = g.Crew is not null;
        if (_forCrew) Plan = Plan.ForCrew();
        _markers.Taken = _m.Touch ? [] : null;
        _readouts.InsideToo = _m.Touch;
        Part.Hints = _m.Touch ? _hints : null;
        Touch.Fit(Plan, _m.Touch ? TouchPart.Words(_m) : null);
        foreach (var part in _parts) part.Fit(_m, Plan);
        State.PageLength = _subtitle.PageLength;
        foreach (var screen in _screens) screen.Fit(_m);
        _boot?.Fit(_m);
    }

    /// <summary>What the touchscreen is like, for a size of the window; None = sizes as in the browser version. The test bench has its own.</summary>
    public Func<Vector2, ScreenShape> Shape { get; set; }

    /// <summary>Sizes and places of everything, for whoever draws beside this class.</summary>
    internal Metrics Metrics => _m;
    /// <summary>Which part of the touchscreen belongs to what; empty without one.</summary>
    internal TouchPlan Plan { get; private set; }

    /// <summary>The controls while playing by touch; the InputBridge tells them of the fingers.</summary>
    internal TouchControls Touch { get; }
    internal FirstSteps FirstSteps { get; }
    internal SubtitlePart Subtitles => _subtitle;
    /// <summary>Lower edge of what stands there about the goal, px.</summary>
    internal float GoalBottom => _goal.Bottom;

    /// <summary>What draws this control, for checks; null = nothing does.</summary>
    internal Part? DrawnBy(string name)
    {
        if (name == "stick") return _touchStick;
        foreach (var t in Touch.Shown)
        {
            if (t.Name != name) continue;
            return t.Spot == TouchSpot.Subtitle ? _subtitle : _touchClear.Draws(t) ? _touchClear : _touchQuiet;
        }
        return null;
    }

    /// <summary>A short vibration of the phone.</summary>
    private void Feel(TouchFeel what)
    {
        if (g.Settings.Vibration && OS.HasFeature("mobile")) Godot.Input.VibrateHandheld(what == TouchFeel.Done ? 30 : 12, what == TouchFeel.Done ? 0.6f : 0.35f);
    }

    /// <summary>Turning a phone by 180° moves the camera hole but keeps the size of the window, so nobody reports it. A first touch on a laptop is the same.</summary>
    private void FollowShape(double real)
    {
        if (_m.Touch && _forCrew != (g.Crew is not null)) Resize();
        _shapeAt -= real;
        if (_shapeAt > 0 && _shape.Touch == (g.Input.OnTouch || g.Input.TouchDevice)) return;
        _shapeAt = 0.5;
        if (Shape(GetViewport().GetVisibleRect().Size) != _shape) Resize();
    }

    /// <summary>The language has changed: every display draws its words again.</summary>
    public void Relabel()
    {
        _readouts.Relabel();
        _hints.Forget();
        foreach (var part in _parts) part.Fit(_m, Plan);
        _boot?.Relabel();
    }

    /// <summary>A setting has changed: applies and stores all of them.</summary>
    public void ApplySettings()
    {
        g.Input.Sensitivity = g.Settings.Sensitivity;
        g.Input.InvertY = g.Settings.InvertY;
        g.Input.Touch.Sensitivity = g.Settings.TouchSensitivity;
        if (_shape.Touch && (_planned != g.Settings.TouchSize || Plan.LeftHanded != g.Settings.LeftHanded)) Resize();
        g.Settings.Store(g.Storage);
        // Size and quality of the picture follow by themselves; whoever makes the sound listens to this.
        g.Events.Emit("settings", g.Settings);
    }

    public bool FullScreen
    {
        get => GetWindow().Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen;
        set => GetWindow().Mode = value ? Window.ModeEnum.Fullscreen : Window.ModeEnum.Windowed;
    }

    private void Listen()
    {
        // The way back on foot, if nobody else shows the ship.
        var home = new MarkerDef(() => g.Mode == "eva" && g.Ship.Landed && !_markers.Has("ship") ? g.Get<IEva>("eva")?.HatchPos() ?? g.Ship.Pos : null, "Kormoran", "ship", 18);
        g.Events.On<ModeChange>("mode", m => Marker("ui:heim", m.To == "eva" ? home : null));
        g.Events.On<StoryStep>("story", s =>
        {
            if (s.Step != "free" || !_rolled) return;
            _rolled = false;
            _endAt = State.Clock + 4;
        });
        g.Events.On<bool>("autoland", on =>
        {
            if (on) Notify(Loc.L("Landeautomatik übernimmt", "Autoland taking over"));
            else _autolandEnded = State.Clock + 0.4;
        });
        g.Events.On<bool>("decouple", on => Notify(on
            ? Loc.L("Antriebsregelung gelöst. Das Schiff treibt.", "Drive control decoupled. The ship is drifting.")
            : Loc.L("Antriebsregelung aktiv", "Drive control active")));
    }

    private double _autolandEnded = double.PositiveInfinity, _endAt = double.PositiveInfinity;
    /// <summary>The credits have been shown; once the story is over the last page follows.</summary>
    private bool _rolled;

    // ---------- Loading screen ----------

    /// <summary>The loading screen is there and takes all input.</summary>
    public bool Booting => _boot is { Gone: false };
    /// <summary>For tests.</summary>
    public BootScreen? Boot => _boot;

    /// <summary>Shows the loading screen until <see cref="OpenMainMenu"/> has been called and the picture below is complete.</summary>
    /// <param name="loaded">How much of the picture is loaded, 0…1.</param>
    /// <param name="again">Starts the game afresh after a failure.</param>
    public void StartBoot(Func<double> loaded, Action again)
    {
        _loaded = loaded;
        _boot = new BootScreen(i => Callable.From(() => _menus.SetLanguage(i == 1 ? Lang.En : Lang.De, false)).CallDeferred(), again);
        _top.AddChild(_boot);
        _boot.Fit(_m);
    }

    /// <summary>System i of n is being prepared (GameCore.Init).</summary>
    public void Loading(int i, int n, string name) => _boot?.Progress.Stage(i, n, name);

    /// <summary>The game could not start.</summary>
    public void Fail(string message) => _boot?.Fail(message);

    private void TickBoot(float real)
    {
        if (_boot is not { } boot) return;
        var before = boot.Gone;
        boot.Tick(real, _begun, before ? 1 : _loaded());
        // Whoever is choosing a language stays there, or the next Enter would begin the game.
        if (boot.Gone && !before && boot.OnLanguage && TopScreen is Shell menu) menu.GoToExtra();
        if (!boot.Over) return;
        boot.QueueFree();
        _boot = null;
    }

    // ---------- Screens ----------

    public void Push(MenuScreen screen)
    {
        // Buttons that are still held do not count in the menu.
        if (_screens.Count == 0) _padBefore = -1;
        State.Push(screen);
        _screens.Add(screen);
        screen.CloseSelf = () => Pop(screen);
        _top.AddChild(screen);
        _boot?.MoveToFront();
        screen.Fit(_m);
        CaptureMouse?.Invoke(false);
    }

    public void Pop(MenuScreen screen, bool relock = true)
    {
        if (!_screens.Remove(screen)) return;
        State.Pop(screen);
        screen.QueueFree();
        if (relock && _screens.Count == 0 && State.Playing) CaptureMouse?.Invoke(true);
    }

    public void PopAll()
    {
        while (_screens.Count > 0) Pop(_screens[^1], false);
    }

    /// <summary>While a screen is open it gets every key, and the game none.</summary>
    public override void _Input(InputEvent e)
    {
        if (!MenuOpen || e is not InputEventKey key) return;
        GetViewport().SetInputAsHandled();
        var code = KeyCodes.Of(key);
        if (!key.Pressed)
        {
            if (_screens.Count > 0) _screens[^1].KeyUp(code);
            return;
        }
        if (!Booting && _screens.Count > 0 && !_flow.Leaving && _screens[^1].Write(key)) return;
        if (key.CtrlPressed || key.MetaPressed) return;
        // Only keys that lead through menus: letters may come from the keyboard on a touchscreen.
        if (code == "Tab" || code.StartsWith("Arrow", StringComparison.Ordinal)) g.Input.DeskUsed();
        // Held keys go on through lists and pages; the photo mode knows itself what is held.
        if (key.Echo && !code.StartsWith("Arrow", StringComparison.Ordinal) && !code.StartsWith("Page", StringComparison.Ordinal)) return;
        Send(code == "Tab" && key.ShiftPressed ? "Shift+Tab" : code);
    }

    public override void _Notification(int what)
    {
        if (what != NotificationWMWindowFocusOut) return;
        Tap.LetGo();
        if (_screens.Count > 0) _screens[^1].LetGo();
    }

    /// <summary>
    /// For the sounds of a button, of whatever lies in the interface (dom() in src/audio/director.ts); null without sound and as
    /// long as the game loads.
    /// </summary>
    public static Sound? SoundOf(Node node)
    {
        if (!node.IsInsideTree()) return null;
        for (var n = node; n is not null; n = n.GetParent()) if (n is GameUi ui) return ui.Booting ? null : ui.g.Get<Sound>("sound");
        return null;
    }

    private void Send(string code)
    {
        if (Booting)
        {
            _boot!.Key(code);
            return;
        }
        if (_screens.Count == 0 || _flow.Leaving) return;
        var top = _screens[^1];
        if (code == "Escape") SoundOf(this)?.UiBack();
        if (top.Key(code)) return;
        if (code == "Escape" && !top.Back()) Pop(top);
    }

    private double _repeatAt;

    /// <summary>Menus with the gamepad: d-pad or left stick, A, B.</summary>
    private void PadInMenu()
    {
        var pad = g.Input.Pad;
        if (!pad.Connected) return;
        var now = 0;
        if (pad.Buttons[12] > 0.5 || pad.Axes[1] < -0.6) now |= 1;
        if (pad.Buttons[13] > 0.5 || pad.Axes[1] > 0.6) now |= 2;
        if (pad.Buttons[14] > 0.5 || pad.Axes[0] < -0.6) now |= 4;
        if (pad.Buttons[15] > 0.5 || pad.Axes[0] > 0.6) now |= 8;
        if (pad.Buttons[0] > 0.5) now |= 16;
        if (pad.Buttons[1] > 0.5 || pad.Buttons[9] > 0.5) now |= 32;
        var fresh = now & ~_padBefore;
        _padBefore = now;
        var top = Booting || _screens.Count == 0 ? null : _screens[^1];
        if (top is { TakesStick: true })
        {
            fresh &= 48;
            top.Stick(Lean(pad.Axes[0], pad.Buttons[15] - pad.Buttons[14]), Lean(pad.Axes[1], pad.Buttons[13] - pad.Buttons[12]));
        }
        // A slider goes on while the button is held.
        var time = Time.GetTicksUsec() / 1e6;
        if ((fresh & 12) != 0) _repeatAt = time + 0.42;
        else if (top is { Repeats: true } && (now & 12) != 0 && time > _repeatAt)
        {
            fresh |= now & 12;
            _repeatAt = time + 0.07;
        }
        if ((fresh & 1) != 0) Send("ArrowUp");
        if ((fresh & 2) != 0) Send("ArrowDown");
        if ((fresh & 4) != 0) Send("ArrowLeft");
        if ((fresh & 8) != 0) Send("ArrowRight");
        if ((fresh & 16) != 0) Send("Enter");
        if ((fresh & 32) != 0) Send("Escape");
    }

    private static double Lean(double axis, double buttons) => Math.Abs(axis) > 0.15 ? axis : buttons;

    /// <summary>Main menu over the title picture. Call it once everything is loaded.</summary>
    public void OpenMainMenu()
    {
        _begun = true;
        _menus.MainMenu();
        _menus.Arrive();
    }

    /// <param name="page">"controls" or "settings": begins with this page.</param>
    public void OpenPause(string? page = null)
    {
        if (!MenuOpen) _menus.Pause(page);
    }

    /// <summary>The back gesture of a phone: like Esc, but in the main menu and in the lobby, where Esc leads nowhere, it asks whether to leave.</summary>
    public void GoBack()
    {
        if (Booting || _flow.Leaving) return;
        if (_screens.Count > 0)
        {
            if (!_menus.GoBack(_screens[^1])) Send("Escape");
        }
        else if (State.Playing)
        {
            OpenPause();
        }
    }

    public void OpenPhoto()
    {
        if (!MenuOpen && g.Mode != "cruise") Push(new PhotoScreen(g, this));
    }

    /// <summary>The main menu fades out and a game begins.</summary>
    public bool Starting => _flow.Leaving;

    /// <summary>What lies on top, for tests.</summary>
    public MenuScreen? TopScreen => _screens.Count > 0 ? _screens[^1] : null;

    // ---------- IUi ----------

    public void Subtitle(string who, string text, double seconds) => State.Subtitle(who, text, seconds);
    public void Objective(string? text, string? hint = null) => State.Objective(text, hint);
    public void Prompt(string id, string? text, PromptOpts? opts = null) => State.Prompt(id, text, opts);
    public void SkipVotes(string? votes) => State.SkipVotes = votes;
    bool IUi.Talking => State.Talking;
    public void Marker(string id, MarkerDef? marker) => _markers.Set(id, marker);
    public void Notify(string text, string kind = "info") => State.Notify(text, kind);
    GameTask IUi.Title(string big, string? small, double seconds) => State.Title(big, small, seconds);
    public GameTask Fade(double to, double seconds, DVec3? color = null) => State.Fade(to, seconds, color);
    public void Letterbox(bool on) => State.Boxed = on;
    public void Hud(bool visible) => State.HudOn = visible;

    public GameTask<string> Choice(string question, IReadOnlyList<ChoiceOption> options)
    {
        var result = new GameTask<string>();
        ChoiceScreen screen = null!;
        screen = new ChoiceScreen(question, options, id =>
        {
            if (!_screens.Contains(screen)) return;
            Pop(screen);
            g.Events.Emit("choice", new IdEvent(id));
            result.Resolve(id);
        });
        Push(screen);
        return result;
    }

    public void Pick(string id)
    {
        foreach (var screen in _screens)
        {
            if (screen is not ChoiceScreen choice) continue;
            choice.Pick(id);
            return;
        }
    }

    public IEnumerable<MarkerDef> Markers => _markers.Defs;

    public void OpenMap()
    {
        if (!MenuOpen) Push(new MapScreen(g));
    }

    public void OpenLog(string? id = null)
    {
        if (MenuOpen || g.Get<Logbook>("log") is not { } log) return;
        var story = g.Get<StorySystem>("story");
        Push(new LogScreen(g, new LogPages(log, line => story?.Radio.Heard.Contains(line) == true, story?.Done == true, g.Crew, _m.Touch), id));
    }

    /// <summary>The rolling credits. Once the story stands at "free" the last page follows.</summary>
    public GameTask Credits()
    {
        _rolled = true;
        var result = new GameTask();
        RollScreen screen = null!;
        screen = new RollScreen(() =>
        {
            Pop(screen, false);
            result.Resolve();
        }, g.Crew);
        Push(screen);
        return result;
    }

    // ---------- Frame ----------

    public void Update(double dt)
    {
        var now = Time.GetTicksUsec();
        Step(dt, Stepped ? g.RealDt : Math.Min(0.1, (now - _last) / 1e6));
        _last = now;
    }

    /// <summary>Tests draw their frames faster or slower than they last.</summary>
    internal bool Stepped { get; set; }

    /// <summary>Update with a given real time, for tests.</summary>
    public void Step(double dt, double real)
    {
        _real = real;
        _dt = dt;
        FollowShape(real);
        if (Tap.Follow(g.Input.OnTouch)) Redraw(_top);
        State.Update(dt, real);
        if (State.Clock > _autolandEnded)
        {
            _autolandEnded = double.PositiveInfinity;
            // Not needed after touchdown.
            if (!g.Ship.Landed && g.Mode == "flight") Notify(Loc.L("Landeautomatik aus", "Autoland off"));
        }
        if (State.Clock > _endAt && !MenuOpen)
        {
            _endAt = double.PositiveInfinity;
            _menus.End();
        }
        Write();
        if (MenuOpen) PadInMenu();
        else if (State.Playing) Keys();
        _menus.Tick((float)real);
        _flow.Update(dt > 0 ? dt : real);
        for (var i = 0; i < _screens.Count; i++) _screens[i].Tick((float)real);
        TickBoot((float)real);
    }

    private Writing? _writing;

    /// <summary>The keyboard on the glass; tests set their own.</summary>
    internal IGlassKeyboard? Keyboard { set => _writing = value is null ? null : new Writing(value); }

    /// <summary>A line that a finger has chosen brings the keyboard on the glass, and stays visible above it.</summary>
    private void Write()
    {
        if (_writing is not { } writing) return;
        if (_screens.Count == 0)
        {
            writing.Follow(null);
            return;
        }
        var top = _screens[^1];
        if (writing.Follow(top.Field)) top.EndWriting();
        top.Cover(Mathf.Round(writing.Share * _m.Height));
    }

    /// <summary>Whether something is marked depends on the device.</summary>
    private static void Redraw(Node node)
    {
        if (node is CanvasItem item) item.QueueRedraw();
        foreach (var child in node.GetChildren()) Redraw(child);
    }

    private void Keys()
    {
        var input = g.Input;
        if (input.Pressed("pause")) OpenPause();
        else if (input.Pressed("map") && g.Mode != "dive" && g.Get<IStoryGoal>("story")?.Choosing != true) OpenMap();
        else if (input.Pressed("log")) OpenLog();
        else if (input.Pressed("photo")) OpenPhoto();
        else if (input.Pressed("help")) OpenPause("controls");
    }

    public void Late(double dt)
    {
        var real = (float)_real;
        State.Late();
        _places.Update(_m.Width, _m.Height, PictureSize.Share(g.Settings), _m.Touch, State.Boxed);
        StandOnGlass();
        if (_m.Touch) _hints.Set(g.Input.OnPad ? HintWay.Pad : HintWay.Touch, AtHead ? "head" : g.Mode, g.Settings.LeftHanded, Touch.AskedAction);
        var visible = State.HudShown;
        _hudAlpha = Mathf.Clamp(_hudAlpha + (visible ? real : -real) / HudFade, 0, 1);
        var alpha = visible ? _hudAlpha * (float)State.HudOpacity : _hudAlpha;
        if (_hud.Visible != alpha > 0) _hud.Visible = alpha > 0;
        if (_hud.Modulate.A != alpha) _hud.Modulate = new Color(1, 1, 1, alpha);
        _helmet.Prepare(_places.Integrated);
        if (visible) ShowHud(real);
        else ShowNothing(real);
        var crew = g.Crew?.Ui as CrewHud;
        ShowFilm(visible, real, crew);
        if (crew is not null)
        {
            _cover.Refresh(crew, real);
            if (!_m.Touch) MeasureCrew(visible);
        }
        MeasureCabin(visible);
        ShowTouch(real);
        foreach (var part in _parts) part.Tick(real);
        _wasCabin = _places.Cabin;
    }

    /// <summary>Seconds without a touch after which the controls fade back.</summary>
    private const double Calm = 3;

    private void ShowTouch(float real)
    {
        Touch.Spoken = _m.Touch ? _subtitle.Place : default;
        Touch.Update(_real);
        var on = Touch.Playing;
        // A fade of the picture takes them along; what a scene asks for stays readable like a subtitle.
        var seen = State.HudShown ? (float)State.HudOpacity : 1;
        var strength = (float)g.Settings.TouchStrength;
        _touchAlpha = Mathf.MoveToward(_touchAlpha, Touch.Idle > Calm && !Touch.DrawerOpen ? 0.8f * strength : 0.35f + 0.65f * strength, real / 0.6f);
        _touchStick.Rim = g.Mode switch { "eva" => "run", "flight" => "lock", _ => "" };
        _touchStick.Refresh(on, _touchAlpha * seen);
        _touchQuiet.Refresh(on, _touchAlpha * seen);
        _touchClear.Refresh(on, 1);
        FirstSteps.Update(real);
        _step.Refresh(FirstSteps, Touch.Spoken, Touch.ActionsAbove);
        if (!on) return;
        // Their buttons stand where the keys would be named.
        _prompts.On = _filmPrompts.On = false;
        if (_headKeys is not null) _headKeys.On = false;
    }

    /// <summary>Where every display stands, for checks and the test bench.</summary>
    internal HudPlaces Places => _places;
    /// <summary>What the integrated displays of the ship show.</summary>
    public CabinNews News { get; }
    /// <summary>Leaning in to the displays of the ship.</summary>
    internal CabinLean LeanIn { get; }
    /// <summary>It is drawn by the parts of this class, over the picture; otherwise a display of the ship or the helmet has it.</summary>
    private bool Shows(HudItem item) => !ReadLeaning(item) && (_places.Of(item) is HudPlace.Flat or HudPlace.Glass || (News.OnGlass(item) && !AtDisplays));
    /// <summary>What is over now leaves the picture softly, because the pilot looks on. After a cut, and with the classic displays, it is gone at once.</summary>
    private bool Softly => _places.Cabin && _wasCabin;
    private bool _wasCabin;
    private bool NotesStand => _notes.Any && Shows(HudItem.Notes);
    private bool TripStands => _readouts.Cruising && Shows(HudItem.Trip);

    /// <summary>Fight with a prospector.</summary>
    private bool Duel => g.Mode == "eva" && g.Get<Scan>("scan")?.Fight == true;
    private bool LandingAid => State.HudShown && _readouts.Landing && !AtHead;

    /// <summary>With a crew the way for others is measured: names, notes and Listener move, and markers step aside (rooms() in src/ui/markers.ts).</summary>
    private void MeasureCrew(bool hud)
    {
        float middleX = _m.Width / 2, middleY = _m.Height / 2;
        var any = (hud && _strip.On) || NotesStand;
        var left = Mathf.Min(hud && _strip.On ? _strip.Left : _m.Width, NotesStand ? _notes.Left : _m.Width);
        var bottom = NotesStand ? _notes.Bottom : _strip.Bottom;
        _markers.List = any ? (left - middleX, bottom - middleY) : null;
        var (ear, top, end) = _listener.Extent;
        _markers.Ear = _readouts.ListenerOn && Shows(HudItem.Listener) ? (ear - middleX, top - middleY, end - middleY) : null;
        var (high, half) = _prompts.Extent;
        var (right, highKeys, lowKeys) = _headKeys?.Extent ?? default;
        _markers.HeadKeys = _headKeys?.On == true ? (right - middleX, highKeys - middleY, lowKeys - middleY) : null;
        _markers.Asking = _prompts.On ? (half, high - middleY, _prompts.Position.Y - middleY) : null;
    }

    /// <summary>Upper edge of the Listener below the notes.</summary>
    private float? ListenerTop => g.Crew is null ? null : Mathf.Max(0.42f * _m.Height, NotesStand ? _notes.Bottom + 0.032f * _m.Height : 0);

    private float PromptBottom => Glass.On ? _m.Height - GlassTop : g.Crew is not null && State.Talking && Duel ? 11.6f * _m.Rem : g.Crew is not null && TripStands && State.Talking ? 17 * _m.Rem
        : (float)HudLayout.PromptBottom(_m.Height, _m.Rem, State.Boxed, LandingAid, State.Talking, Duel);

    private void ShowCrew(CrewHud crew)
    {
        _strip.Refresh(crew, _m.Touch && !_column.CrewShown);
        if (_m.Touch) _side.Refresh(crew, _goal.Bottom, AidNow is { } aid ? aid.Position.Y : (float)(Plan.LeftHanded ? Plan.Buttons.Y : Plan.Calls.Y) - _m.Gap);
        else _side.Refresh(crew, _goal.Bottom);
        if (g.Crew!.Tags is not Tags tags) return;
        tags.Screen = (_m.Width, _m.Height, _m.Rem);
        tags.Markers = _markers;
        _tags.Refresh(tags);
        ShowHead();
        if (g.Crew.Pings is Pings pings)
        {
            _wheel.Refresh(pings);
            _phrase.Glass = Glass.On;
            _phrase.Refresh(pings, _m.Touch ? (float)Plan.Actions.Y : _prompts.On ? _prompts.Extent.Top : _m.Height - PromptBottom, _m.Touch && _side.On ? _side.Extent.End.X : 0, _m.Touch && !Plan.LeftHanded ? (float)Plan.Buttons.X : _m.Width);
        }
        if (g.Crew.Help is Help help) _down.Refresh(help);
    }

    private void ShowHead()
    {
        if (g.Crew!.Heads is not Heads heads) return;
        if (_head is null) BuildHead(heads);
        _head!.Update(_dt, true, _m.Width / _m.Height);
        _lid.Refresh(_head);
        _headPart!.Refresh(_readouts.Cruising, !_m.Touch ? "" : _readouts.Cruising ? _readouts.Days.Text : HeadHeight());
        _headKeys!.Refresh(_readouts.Cruising);
        _headWay!.Refresh();
        _roll!.Refresh();
        _veil?.Refresh((float)_dt);
        _repair?.Refresh((float)_dt);
        if (_m.Touch) _headPart.Covered = _repair?.On == true && _repair.Extent.Intersects(_headPart.Extent);
    }

    private void BuildHead(Heads heads)
    {
        _head = new HeadDisplay(g, heads);
        AddPart(_hud, _headPart = new HeadPart(_head, () => g.Crew?.Members ?? []));
        _hud.MoveChild(_headPart, _lid.GetIndex() + 1);
        AddPart(_hud, _headKeys = new HeadKeysPart(_head));
        AddPart(_hud, _headWay = new HeadWayPart(_head));
        AddPart(_hud, _roll = new HullRollPart(_head));
        foreach (var part in (Part[])[_headPart, _headKeys, _headWay, _roll]) part.Fit(_m, Plan);
        if (g.Crew!.Repair is not Repair repair) return;
        AddPart(_hud, _veil = new RepairVeilPart(repair));
        _hud.MoveChild(_veil, 0);
        AddPart(_hud, _repair = new RepairPart(repair));
        _veil.Fit(_m, Plan);
        _repair.Fit(_m, Plan);
    }

    /// <summary>The picture comes from a sensor head: the instruments of the pilot are not in it, only the height (.headon).</summary>
    private bool AtHead => _head?.On == true;

    private void ShowHud(float real)
    {
        if (_m.Touch) MarkTaken();
        _markers.Update(_m.Width, _m.Height, _m.Rem, State.Talking);
        _readouts.Update();
        _ice.Update(g.Get<IIce>("ice") as IIceDisplay, _readouts.Outside, _m.Width, _m.Height, _m.Rem);
        News.Update(real, true, _m.Touch, AtDisplays && !Shows(HudItem.Notes));
        _markersPart.HideFlight = AtHead;
        _markersPart.Refresh(real);
        _sight.Refresh();
        _lock.Refresh();
        if (_m.Touch) _sample.Refresh(State.Talking, new Vector2(UnderMiddle(_sample.Extent.X), (float)Plan.Strip.Bottom + _m.Gap + _warnings.Extent.Y));
        else if (Shows(HudItem.Sample)) _sample.Refresh(State.Talking);
        else _sample.On = false;
        // On a touchscreen goal and instruments stand where the bars of a film are.
        if (Softly && (State.ObjectiveText is null || !Shows(HudItem.Objective))) _goal.Leave();
        _goal.Refresh((_m.Touch && State.Boxed) || !Shows(HudItem.Objective) ? null : State.ObjectiveText, Part.Say(State.ObjectiveHint), State.ObjectiveFresh);
        if (g.Crew?.Ui is CrewHud crew) ShowCrew(crew);
        _prompts.Refresh(State, PromptBottom, real);
        StandWarnings();
        if (Softly && (_readouts.Warnings.Count == 0 || !Shows(HudItem.Warnings))) _warnings.Leave();
        if (Shows(HudItem.Warnings)) _warnings.Refresh(_readouts, real);
        else _warnings.On = false;
        if (AtHead) _warnings.On = false;
        _landing.Refresh();
        if (AtHead) _landing.On = false;
        _visor.On = _readouts.Helmet;
        if (_m.Touch) ShowLine();
        else ShowInstruments();
        _listener.Refresh(Shows(HudItem.Listener) ? _sources.Listener : null, _m.Touch ? (float)(Plan.Side.Y + _column.EarTop) : ListenerTop, real);
        _helmet.Refresh(_places, _m, AboveHelmet, real);
    }

    /// <summary>Lower edge of everything that stands above the instruments in the helmet, on both sides.</summary>
    private float AboveHelmet
    {
        get
        {
            var bottom = Mathf.Max(_goal.Bottom, NotesStand ? _notes.Bottom : 0);
            if (_side.On) bottom = Mathf.Max(bottom, _side.Extent.End.Y);
            if (_strip.On) bottom = Mathf.Max(bottom, _strip.Bottom);
            return _listener.On ? Mathf.Max(bottom, _listener.Extent.Bottom) : bottom;
        }
    }

    /// <summary>In a scene the displays of the ship go on, although nothing lies over the picture.</summary>
    private void ShowNothing(float real)
    {
        if (News.Integrated)
        {
            _readouts.Update();
            _ice.Update(g.Get<IIce>("ice") as IIceDisplay, _readouts.Outside, _m.Width, _m.Height, _m.Rem);
        }
        News.Update(real, false, _m.Touch);
    }

    /// <summary>The instruments in the lower corners, as in the browser version.</summary>
    private void ShowInstruments()
    {
        _speed.Refresh(_readouts.Outside && !AtHead, _readouts.FlightVersion);
        _horizon.Refresh(_readouts.Outside);
        _altitude.Refresh(_readouts.Outside, _readouts.FlightVersion);
        _suit.Refresh(_readouts.OnFoot && Shows(HudItem.Suit), _readouts.SuitVersion);
        _suitRight.Refresh(_readouts.OnFoot && Shows(HudItem.SuitRight), _readouts.SuitVersion);
        _dive.Refresh(_readouts.Diving, _readouts.DiveVersion);
        _diveRight.Refresh(_readouts.Diving, _readouts.DiveVersion);
        _trip.Refresh(Shows(HudItem.Trip));
    }

    private void ShowFilm(bool hud, float real, CrewHud? crew)
    {
        // What belongs to a scene stays visible while the displays are off.
        _filmPrompts.Refresh(State, hud ? 0 : State.Boxed ? Mathf.Max(0.3f * _m.Height, 0.12f * _m.Height + 8.2f * _m.Rem) : PromptBottom, real, filmOnly: true);
        if (hud) _filmPrompts.On = false;
        if (crew is not null)
        {
            _count.Refresh(crew);
            if (!_m.Touch) _notes.Down = Glass.Cabin && Glass.Notes.Right < _strip.Left && _places.Of(HudItem.Notes) == HudPlace.Display ? 0 : (hud && _strip.On ? _strip.Tall : 0) + 0.5f * _m.Rem;
            _subtitle.Crewed = true;
        }
        if (_film.Visible == State.Covered) _film.Visible = !State.Covered;
        // Whole sentences on black stand alone, and in the credits there are only names.
        var notes = crew is null ? !State.Covered : !(State.TitleShown && State.TitleIsSentence) && TopScreen is not (RollScreen or PhotoScreen);
        // An open drawer would lie below them, with the button that closes it.
        notes &= Touch.Panel.W <= 0 && Shows(HudItem.Notes);
        var leaning = AtDisplays && !Shows(HudItem.Notes);
        if (leaning) _notes.Leave();
        else if (_notes.Visible != notes) _notes.Visible = notes;
        // What had given way to warnings comes back in a scene, where there are none.
        if (!hud && !_m.Touch) _notes.Room = int.MaxValue;
        // On an open page there is room at the lower right.
        _notes.Low = crew is not null && State.MenuOpen;
        _bars.Refresh(State.Boxed, real);
        _title.Refresh(State, (float)HudLayout.TitleBottom(_m.Height, State.Talking), real);
        if (!leaning) _notes.Refresh(State, _places.Of(HudItem.Notes) != HudPlace.Display);
        if (_m.Touch) ShowColumn(hud, crew);
        _subtitle.Refresh(State, Glass.On ? _m.Height - (float)Glass.Bottom : _m.Touch ? State.Boxed ? 0.105f * _m.Height : 0 : AtHead && _readouts.Landing ? 4.2f * _m.Rem : (float)HudLayout.SubtitleBottom(_m.Height, _m.Rem, State.Boxed, hud && TripStands, LandingAid));
    }
}
