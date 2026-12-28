using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Story;
using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>The controls of the touchscreen: fingers, stick, view, and what is there in which situation.</summary>
public class TouchControlsTests
{
    private const double Dt = 1 / 60.0, Dp = 2;

    /// <summary>The hardest screen, 640 x 360 dp, unless a test wants another one.</summary>
    private sealed class Bench
    {
        public readonly GameCore G;
        public readonly UiState Ui;
        public readonly TouchControls T;
        public readonly Story Story = new();
        public GameInput Input => G.Input;
        public Flight Flight => G.Get<Flight>("flight")!;
        public Eva Eva => G.Get<Eva>("eva")!;

        public Bench(bool left = false, double size = 1, int width = 1280, int height = 720, int dpi = 320)
        {
            G = new GameCore(new MemoryStorage(), 1);
            G.Add(Story);
            G.Add(new Cruise(G));
            G.Add(new Guide(G));
            G.Add(new Flight(G));
            G.Add(new Eva(G));
            G.Add(new Interact(G));
            G.Add(new Scan(G));
            Ui = new UiState(G);
            T = new TouchControls(G, Ui);
            G.Input.TouchDevice = true;
            G.Settings.TouchSize = size;
            T.Fit(TouchPlan.Of(width, height, ScreenShape.Bench(width, height, dpi, Cutout.Left), size, left), null);
            G.SetRef("moon");
            G.Ship.Pos = new DVec3(0, 0, 1737400 + 50000);
            G.Ship.Alt = G.Ship.RadarAlt = 50000;
            G.SetMode("flight");
            Frame();
        }

        /// <summary>Only the controls, as in a frame of the game: the other systems stand still.</summary>
        public void Frame(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Input.EndFrame();
                T.Update(Dt);
                Input.BeginFrame(Dt);
            }
        }

        /// <summary>In the order of the game: the systems read, the controls come last, and then what was pressed is forgotten. Returns how often it was read.</summary>
        public int Pressed(string action, int frames)
        {
            var n = 0;
            for (var i = 0; i < frames; i++)
            {
                Input.BeginFrame(Dt);
                if (Input.Pressed(action)) n++;
                T.Update(Dt);
                Input.EndFrame();
            }
            return n;
        }

        public void Down(int finger, double x, double y)
        {
            Input.Touch.FingerDown(finger);
            T.Down(finger, x, y);
        }

        public void Up(int finger)
        {
            Input.Touch.FingerUp(finger);
            T.Up(finger);
        }

        public TouchTarget Target(string name) => T.Shown.Single(t => t.Name == name);
        public bool Shows(string name) => T.Shown.Any(t => t.Name == name);
        public void DownOn(int finger, string name) => Down(finger, Target(name).Zone.MiddleX, Target(name).Zone.MiddleY);

        public void Walk()
        {
            Eva.Active = true;
            G.Ship.Landed = true;
            G.SetMode("eva");
            Frame();
        }

        /// <summary>Under the ice, once the capsule can be steered.</summary>
        public void Swim()
        {
            var dive = G.Add(new Dive(G, () => GameTask.FromResult(Crew.PartBench.SmoothIce())));
            G.Warn = (what, e) => Assert.Fail($"{what}: {e}");
            dive.Init();
            // Beside the ship on Europa: from elsewhere the water would be put away again at once.
            G.SetRef("europa");
            G.Ship.Pos = new DVec3(0, 0, G.World.Ref.R + 5);
            G.Ship.Vel = DVec3.Zero;
            var begun = dive.Begin();
            G.Tasks.Run();
            for (var i = 0; i < 3000 && dive.Phase != DivePhase.Water; i++) G.Step(1 / 30.0);
            Assert.Null(begun.Error);
            Assert.Equal(("dive", DivePhase.Water), (G.Mode, dive.Phase));
            Frame();
        }

        public void Travel()
        {
            Assert.True(G.Get<Cruise>("cruise")!.Start(new TravelTarget("mars")));
            Frame();
        }

        public void Autoland()
        {
            (G.Terrain, G.SurfaceId) = (new Flat(), "moon");
            Assert.True(Flight.StartAuto(null));
            Frame();
        }

        public TouchTarget Word(string word) => T.Shown.Single(t => t.Word == word);

        /// <summary>From now on <see cref="Step"/> runs all systems, the controls last as in the game.</summary>
        public void Live() => G.Add(new Hands(T));

        public void Step(int n)
        {
            for (var i = 0; i < n; i++) G.Step(Dt);
        }

        /// <summary>A free place where the thumb steers, and one where the other thumb looks.</summary>
        public (double X, double Y) Rest => (T.Plan.StickRest.MiddleX, T.Plan.StickRest.MiddleY);
        public (double X, double Y) Free => ((T.Plan.LeftHanded ? 0.42 : 0.58) * T.Plan.Width, 0.42 * T.Plan.Height);
    }

    private sealed class Hands(TouchControls controls) : IGameSystem
    {
        public string Name => "hands";
        public void Late(double dt) => controls.Update(Dt);
    }

    private sealed class Flat : ITerrain
    {
        public int Pending => 0;
        public int Drawn => 1;
        public bool NearReady => true;
        public double? SeaLevel => null;
        public double HeightAt(in DVec3 dir) => 0;
        public double Altitude(in DVec3 pos) => pos.Length - 1737400;
        public DVec3 NormalAt(in DVec3 pos, double eps) => pos.Normalized();
    }

    private sealed class Story : IStoryGoal
    {
        public string Name => "story";
        public Goal Goal { get; set; } = new() { Kind = "wait" };
        public Goal ActiveGoal => Goal;
        public bool Recovering => false;
        public bool Done => false;
        public bool Cine { get; set; }
        public bool Choosing => false;
    }

    // ---------- Stick ----------

    [Fact]
    public void Stick_StandsWhereTheThumbLandsAndIsAnalogue()
    {
        var b = new Bench();
        var (x, y) = b.Rest;
        foreach (var from in new[] { (x, y), (x + 70, y - 60) })
        {
            b.Down(0, from.Item1, from.Item2);
            b.Frame();
            Assert.Equal(0, b.Input.Held("forward"));
            b.T.Move(0, from.Item1, from.Item2 - 25 * Dp);
            b.Frame();
            Assert.InRange(b.Input.Held("forward"), 0.2, 0.6);
            Assert.Equal(0, b.Input.Held("left") + b.Input.Held("right") + b.Input.Held("back"));
            b.T.Move(0, from.Item1, from.Item2 - 55 * Dp);
            b.Frame();
            Assert.Equal(1, b.Input.Held("forward"), 6);
            b.T.Move(0, from.Item1 + 50 * Dp, from.Item2);
            b.Frame();
            Assert.Equal((0, 1), (b.Input.Held("forward"), Math.Round(b.Input.Held("right"), 6)));
            b.Up(0);
            b.Frame();
            Assert.Equal(0, b.Input.Held("right"));
            Assert.False(b.T.Stick.Down);
        }
    }

    /// <summary>A thumb that rests on the glass must neither stop the autopilot (0.3, Guide.Steering) nor lift the ship off (0.1 of climbing).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stick_RestingThumbDoesNothing(bool auto)
    {
        var b = new Bench();
        if (auto) b.Autoland();
        var (x, y) = b.Rest;
        b.Down(0, x, y);
        for (var a = 0.0; a < 6.3; a += 0.4)
        {
            var way = (auto ? 22 : 7) * Dp;
            b.T.Move(0, x + way * Math.Cos(a), y + way * Math.Sin(a));
            b.Frame();
            var sum = b.Input.Held("forward") + b.Input.Held("back") + b.Input.Held("left") + b.Input.Held("right") + b.Input.Held("up") + b.Input.Held("down") + b.Input.Held("brake");
            Assert.Equal(0, sum);
        }
        // A clear push takes over.
        b.T.Move(0, x, y - 48 * Dp);
        b.Frame();
        Assert.True(b.Input.Held("forward") > 0.3);
    }

    [Fact]
    public void Stick_HoldsTheThrustWhenPushedFarAndLetsGoAgain()
    {
        var b = new Bench();
        var (x, y) = b.Rest;
        b.Down(0, x, y);
        b.T.Move(0, x, y - 60 * Dp);
        b.Frame();
        Assert.False(b.T.Holding);
        b.T.Move(0, x, y - 80 * Dp);
        b.Frame();
        Assert.True(b.T.Holding);
        b.Up(0);
        b.Frame();
        Assert.Equal(1, b.T.HeldThrust);
        // Pulling takes some of it back, without flying backwards.
        b.Down(0, x, y);
        b.T.Move(0, x, y + 50 * Dp);
        b.Frame(20);
        Assert.InRange(b.T.HeldThrust, 0.5, 0.9);
        Assert.Equal(0, b.Input.Held("back"));
        b.Frame(80);
        Assert.Equal(0, b.T.HeldThrust);
        Assert.Equal(0, b.Input.Held("back"));
        b.Up(0);
        // Going back needs a pull of its own.
        b.Down(0, x, y);
        b.T.Move(0, x, y + 50 * Dp);
        b.Frame();
        Assert.True(b.Input.Held("back") > 0.5);
        b.Up(0);
        // A short touch ends it as well.
        b.Flight.HeldThrust = 0.7;
        b.Frame();
        b.Down(0, x, y);
        b.Frame(3);
        b.Up(0);
        Assert.Equal(0, b.T.HeldThrust);
    }

    [Fact]
    public void Stick_BeyondTheRimRunsOnFoot()
    {
        var b = new Bench();
        b.Walk();
        var (x, y) = b.Rest;
        b.Down(0, x, y);
        b.T.Move(0, x, y - 55 * Dp);
        b.Frame();
        Assert.Equal((1, 0), (Math.Round(b.Input.Held("forward"), 6), b.Input.Held("boost")));
        b.T.Move(0, x, y - 80 * Dp);
        b.Frame();
        Assert.Equal(1, b.Input.Held("boost"));
        b.T.Move(0, x, y - 65 * Dp);
        b.Frame();
        Assert.Equal(1, b.Input.Held("boost"));
        b.T.Move(0, x, y - 45 * Dp);
        b.Frame();
        Assert.Equal(0, b.Input.Held("boost"));
        b.T.Move(0, x, y - 80 * Dp);
        b.Frame();
        b.Up(0);
        Assert.Equal((0, 0), (b.Input.Held("boost"), b.Input.Held("forward")));
    }

    // ---------- View ----------

    [Fact]
    public void View_FollowsTheFingerOnFoot()
    {
        var b = new Bench();
        b.Walk();
        var (x, y) = b.Free;
        b.Down(0, x, y);
        b.T.Move(0, x + 30 * Dp, y - 10 * Dp);
        var (dx, dy) = b.Input.Look();
        Assert.True(dx > 0.1 && dy < -0.03, $"{dx} {dy}");
        b.Frame(3);
        // It rests: the view stands still.
        Assert.Equal((0, 0), b.Input.Look());
    }

    [Fact]
    public void View_KeepsTurningInTheShip()
    {
        var b = new Bench();
        var (x, y) = b.Free;
        b.Down(0, x, y);
        b.T.Move(0, x + 6 * Dp, y);
        b.Frame();
        Assert.Equal((0, 0), b.Input.Look());
        b.T.Move(0, x + 40 * Dp, y);
        b.Frame();
        var half = b.Input.Look().X;
        Assert.True(half > 0);
        b.Frame(5);
        Assert.Equal(half, b.Input.Look().X, 9);
        b.T.Move(0, x + 90 * Dp, y);
        b.Frame();
        Assert.True(b.Input.Look().X > 2 * half);
        b.Up(0);
        b.Frame();
        Assert.Equal((0, 0), b.Input.Look());
        Assert.False(b.Input.RightMouse);
    }

    [Fact]
    public void View_TwoFingersZoomOutsideAndLookAround()
    {
        var b = new Bench();
        b.Flight.Cam = "chase";
        b.Frame();
        var (x, y) = b.Free;
        b.Down(0, x, y);
        b.Down(1, x + 60 * Dp, y);
        b.T.Move(1, x + 120 * Dp, y);
        Assert.True(b.Input.Wheel < -2, $"apart is closer: {b.Input.Wheel}");
        b.Frame();
        Assert.True(b.Input.RightMouse);
        b.T.Move(1, x + 60 * Dp, y);
        Assert.True(b.Input.Wheel > 2);
        // One finger stays: it begins where it is.
        b.Up(1);
        b.Frame();
        Assert.False(b.Input.RightMouse);
        Assert.Equal((0, 0), b.Input.Look());
        // In the cockpit the wheel would hold the thrust, so there is no zoom.
        b.Up(0);
        b.Flight.Cam = "cockpit";
        b.Frame();
        b.Down(0, x, y);
        b.Down(1, x + 60 * Dp, y);
        b.T.Move(1, x + 120 * Dp, y);
        Assert.Equal(0, b.Input.Wheel);
    }

    /// <summary>On the ground and while an autopilot steers only the view turns.</summary>
    [Fact]
    public void View_IsFreeWhereNothingCanBeSteered()
    {
        var b = new Bench();
        b.G.Ship.Landed = true;
        b.Frame();
        Assert.False(b.T.StickOn);
        var (x, y) = b.Free;
        b.Down(0, x, y);
        b.Frame();
        Assert.True(b.Input.RightMouse);
        b.T.Move(0, x + 20 * Dp, y);
        Assert.True(b.Input.Look().X > 0.05);
        b.Up(0);
        b.Frame();
        Assert.False(b.Input.RightMouse);
    }

    // ---------- Several fingers ----------

    [Fact]
    public void Fingers_SteerAndScanAndClimbAtOnce()
    {
        var b = new Bench();
        b.G.Get<Scan>("scan")!.Fight = true;
        b.Frame();
        var (x, y) = b.Rest;
        b.Down(3, x, y);
        b.T.Move(3, x, y - 55 * Dp);
        b.DownOn(1, "scan");
        b.DownOn(2, "up");
        b.Frame();
        Assert.Equal((1, 1, 1), (Math.Round(b.Input.Held("forward"), 6), b.Input.Held("scan"), b.Input.Held("up")));
        // Lifting one leaves the others alone.
        b.Up(1);
        b.Frame();
        Assert.Equal((1, 0, 1), (Math.Round(b.Input.Held("forward"), 6), b.Input.Held("scan"), b.Input.Held("up")));
        b.Up(3);
        b.Frame();
        Assert.Equal((0, 1), (b.Input.Held("forward"), b.Input.Held("up")));
        b.Up(2);
        Assert.Equal(0, b.Input.Held("up"));
    }

    [Fact]
    public void Fingers_WalkAndJumpAndLook()
    {
        var b = new Bench();
        b.Walk();
        var (x, y) = b.Rest;
        b.Down(0, x, y);
        b.T.Move(0, x, y - 55 * Dp);
        b.DownOn(1, "up");
        Assert.True(b.Input.Pressed("up"));
        b.T.Move(1, b.Target("up").Zone.MiddleX - 60 * Dp, b.Target("up").Zone.MiddleY);
        Assert.True(b.Input.Look().X < 0, "the jumping thumb cannot look");
        b.Frame();
        Assert.Equal((1, 1), (Math.Round(b.Input.Held("forward"), 6), b.Input.Held("up")));
    }

    /// <summary>The thumb that scans also aims: it may slide off the button. With what is only held it is let go.</summary>
    [Fact]
    public void Fingers_SlidingOff()
    {
        var b = new Bench();
        b.G.Get<Scan>("scan")!.Fight = true;
        b.Ui.Prompt("interact", "Klappe öffnen", new PromptOpts("F", 0.1));
        b.Frame();
        b.DownOn(0, "scan");
        var z = b.Target("scan").Zone;
        b.T.Move(0, z.X - 70 * Dp, z.MiddleY);
        b.Frame();
        Assert.Equal(1, b.Input.Held("scan"));
        Assert.True(b.Input.Look().X < 0);
        b.Up(0);

        b.DownOn(0, "prompt0");
        Assert.Equal(1, b.Input.Held("interact"));
        z = b.Target("prompt0").Zone;
        b.T.Move(0, z.X - 8 * Dp, z.MiddleY);
        Assert.Equal(1, b.Input.Held("interact"));
        b.T.Move(0, z.X - 40 * Dp, z.MiddleY);
        Assert.Equal(0, b.Input.Held("interact"));
        // Coming back does not press again: it belongs to nothing until it is lifted.
        b.T.Move(0, z.MiddleX, z.MiddleY);
        b.Frame();
        Assert.Equal(0, b.Input.Held("interact"));
        Assert.Equal((0, 0), b.Input.Look());

        b.DownOn(1, "pause");
        Assert.False(b.Input.Pressed("pause"));
        b.T.Move(1, 300, 300);
        b.Up(1);
        Assert.False(b.Input.Pressed("pause"));
        b.DownOn(1, "pause");
        b.Up(1);
        Assert.True(b.Input.Pressed("pause"));
    }

    [Fact]
    public void Fingers_ButtonDisappears()
    {
        var b = new Bench();
        b.Ui.Prompt("interact", "Klappe öffnen", new PromptOpts("F", 0.1));
        b.Frame();
        b.DownOn(0, "prompt0");
        b.DownOn(1, "up");
        b.Frame();
        Assert.Equal((1, 1), (b.Input.Held("interact"), b.Input.Held("up")));
        b.Ui.Prompt("interact", null);
        b.Frame();
        Assert.Equal((0, 1), (b.Input.Held("interact"), b.Input.Held("up")));
        // Another one at the same place is not pressed by the finger that still lies there.
        b.Ui.Prompt("interact", "Einsteigen", new PromptOpts("F"));
        b.Frame(2);
        Assert.Equal(0, b.Input.Held("interact"));
        b.G.Ship.Landed = true;
        b.Frame();
        Assert.Equal(1, b.Input.Held("up"));
        b.Walk();
        b.G.SetMode("cinematic");
        b.Frame();
        Assert.Equal(0, b.Input.Held("up"));
    }

    [Fact]
    public void Fingers_AreForgottenWhenEverythingIsLetGo()
    {
        var b = new Bench();
        var (x, y) = b.Rest;
        b.Down(0, x, y);
        b.T.Move(0, x, y - 55 * Dp);
        b.DownOn(1, "up");
        b.Down(2, b.Free.X, b.Free.Y);
        b.T.Move(2, b.Free.X + 60 * Dp, b.Free.Y);
        b.Frame();
        b.Input.ReleaseAll();
        for (var i = 0; i < 3; i++)
        {
            b.T.Move(0, x, y - (40 + i) * Dp);
            b.T.Move(2, b.Free.X + (50 + i) * Dp, b.Free.Y);
            b.Frame();
            Assert.Equal((0, 0, false), (b.Input.Held("forward"), b.Input.Held("up"), b.T.Stick.Down));
            Assert.Equal((0, 0), b.Input.Look());
        }
        for (var i = 0; i < 3; i++) b.Up(i);
        b.Down(0, x, y);
        b.T.Move(0, x, y - 55 * Dp);
        b.Frame();
        Assert.Equal(1, b.Input.Held("forward"), 6);
    }

    /// <summary>The game stops being played without a menu, as while the picture of a crew is covered: nothing goes on by itself.</summary>
    [Fact]
    public void Fingers_AreForgottenWhenNobodyPlaysAnyMore()
    {
        var b = new Bench();
        var (x, y) = b.Rest;
        b.Down(0, x, y);
        b.T.Move(0, x, y - 55 * Dp);
        b.Down(1, b.Free.X, b.Free.Y);
        b.T.Move(1, b.Free.X + 60 * Dp, b.Free.Y);
        b.Frame();
        Assert.True(b.Input.Held("forward") > 0.9 && b.Input.Look().X > 0);
        b.G.SetMode("menu");
        b.Frame();
        Assert.Equal((0, false), (b.Input.Held("forward"), b.T.Stick.Down));
        Assert.Equal((0, 0), b.Input.Look());
        b.G.SetMode("flight");
        b.Frame(2);
        Assert.Equal(0, b.Input.Held("forward"));
    }

    [Fact]
    public void Fingers_AnotherDeviceHidesTheControls()
    {
        var b = new Bench();
        b.DownOn(0, "up");
        b.Down(1, b.Rest.X, b.Rest.Y);
        b.T.Move(1, b.Rest.X, b.Rest.Y - 55 * Dp);
        b.Down(2, b.Free.X, b.Free.Y);
        b.T.Move(2, b.Free.X + 60 * Dp, b.Free.Y);
        b.Frame();
        b.Input.KeyDown("KeyM");
        b.Input.KeyUp("KeyM");
        b.Frame();
        Assert.Empty(b.T.Shown);
        Assert.Equal((0, 0), (b.Input.Held("up"), b.Input.Held("forward")));
        Assert.Equal((0, 0), b.Input.Look());
        b.Up(0);
        b.Up(1);
        b.Up(2);
        // The first touch brings them back, but presses nothing nobody could see.
        b.Down(0, b.Free.X, b.Free.Y);
        b.Up(0);
        b.Frame();
        Assert.True(b.Shows("up"));
    }

    /// <summary>Buttons with words move up when another one goes. The finger keeps what it pressed, and lets go of exactly that.</summary>
    [Fact]
    public void Fingers_KeepTheirPromptWhenOthersGo()
    {
        var b = new Bench();
        b.Walk();
        b.Ui.Prompt("klappe", "Öffnen", new PromptOpts("F", 0.1));
        b.Ui.Prompt("mission", "LEER  Abheben");
        b.Frame();
        b.Down(0, b.Word("Öffnen").Zone.MiddleX, b.Word("Öffnen").Zone.MiddleY);
        b.Frame();
        Assert.Equal(1, b.Input.Held("interact"));
        b.Ui.Prompt("klappe", null);
        b.Frame();
        Assert.Equal((0, 0), (b.Input.Held("interact"), b.Input.Held("up")));
        Assert.False(b.Word("Abheben").Down);
        b.Up(0);

        b.Ui.Prompt("wind", "Böenfront in 3 s");
        b.Ui.Prompt("halten", "Halten", new PromptOpts("F", 0.1));
        b.Frame();
        b.Down(0, b.Word("Halten").Zone.MiddleX, b.Word("Halten").Zone.MiddleY);
        b.Ui.Prompt("wind", null);
        b.Ui.Prompt("mission", null);
        b.Frame();
        b.T.Move(0, b.Word("Halten").Zone.MiddleX + 2, b.Word("Halten").Zone.MiddleY);
        b.Frame(3);
        Assert.Equal(1, b.Input.Held("interact"));
        Assert.True(b.Word("Halten").Down);
        b.Up(0);
        Assert.Equal(0, b.Input.Held("interact"));
    }

    /// <summary>The drawer covers the buttons below the middle. A finger that holds one of them goes on holding, until it is lifted or the prompt goes.</summary>
    [Fact]
    public void Fingers_HoldOnBelowTheOpenDrawer()
    {
        foreach (var lifted in new[] { true, false })
        {
            var b = new Bench();
            b.Walk();
            b.Ui.Prompt("klappe", "Öffnen", new PromptOpts("F", 0.1));
            b.Frame();
            b.Down(0, b.Word("Öffnen").Zone.MiddleX, b.Word("Öffnen").Zone.MiddleY);
            b.Frame();
            b.DownOn(1, "more");
            b.Up(1);
            b.Frame(3);
            Assert.True(b.T.DrawerOpen);
            Assert.DoesNotContain(b.T.Shown, t => t.Word == "Öffnen");
            Assert.Equal(1, b.Input.Held("interact"));
            if (lifted) b.Up(0);
            else b.Ui.Prompt("klappe", null);
            b.Frame();
            Assert.Equal(0, b.Input.Held("interact"));
        }
        // Large controls leave no place for the scan in the corner: it stands below the middle as well.
        var large = new Bench(size: 1.3);
        large.Story.Goal = new Goal { Kind = "scan" };
        large.Frame();
        large.DownOn(0, "scan");
        large.Frame();
        Assert.Equal(TouchSpot.Action, large.Target("scan").Spot);
        large.DownOn(1, "more");
        large.Up(1);
        large.Frame(3);
        Assert.Equal(1, large.Input.Held("scan"));
        // Closed again it is where it was, still below the finger.
        large.DownOn(1, "more");
        large.Up(1);
        large.Frame();
        Assert.True(large.Target("scan").Down);
    }

    [Fact]
    public void Fingers_LetGoWhenTheStoryAsksForSomethingElse()
    {
        var b = new Bench();
        b.Story.Goal = new Goal { Kind = "key", Id = "interact" };
        b.Frame();
        b.Down(0, b.T.Find("interact")!.Value.Zone.MiddleX, b.T.Find("interact")!.Value.Zone.MiddleY);
        b.Frame();
        Assert.Equal(1, b.Input.Held("interact"));
        b.Story.Goal = new Goal { Kind = "key", Id = "horizon" };
        b.Frame();
        Assert.Equal((0, 0), (b.Input.Held("interact"), b.Input.Held("horizon")));
        b.Up(0);
        Assert.Equal(0, b.Input.Held("interact"));
    }

    /// <summary>Two fingers of one hand that come down together zoom, also across the middle where the stick begins.</summary>
    [Fact]
    public void Fingers_PinchAcrossTheMiddleDoesNotSteer()
    {
        foreach (var stickFirst in new[] { true, false })
        {
            var b = new Bench();
            b.Flight.Cam = "chase";
            b.Frame();
            double y = 0.45 * b.T.Plan.Height, middle = b.T.Plan.Width / 2;
            var (l, r) = stickFirst ? (0, 1) : (1, 0);
            if (stickFirst) b.Down(0, middle - 60 * Dp, y);
            else b.Down(0, middle + 60 * Dp, y);
            b.Frame(3);
            if (stickFirst) b.Down(1, middle + 60 * Dp, y);
            else b.Down(1, middle - 60 * Dp, y);
            b.T.Move(l, middle - 110 * Dp, y);
            b.T.Move(r, middle + 110 * Dp, y);
            Assert.True(b.Input.Wheel < -2, $"stick first {stickFirst}: {b.Input.Wheel}");
            b.Frame();
            Assert.False(b.T.Stick.Down);
            Assert.Equal(0, b.Input.Held("left") + b.Input.Held("right"));
        }
        // Two thumbs far apart steer and look.
        var two = new Bench();
        two.Flight.Cam = "chase";
        two.Frame();
        two.Down(0, two.Rest.X, two.Rest.Y);
        two.Down(1, two.Free.X + 60 * Dp, two.Free.Y);
        Assert.True(two.T.Stick.Down);
        // Also if the right one lands far inwards: the left one lies on the stick.
        foreach (var stickFirst in new[] { true, false })
        {
            var b = new Bench();
            b.Flight.Cam = "chase";
            b.Frame();
            var steer = stickFirst ? 0 : 1;
            if (stickFirst) b.Down(0, b.Rest.X + 20 * Dp, b.Rest.Y);
            b.Down(1 - steer, b.Rest.X + 250 * Dp, b.Rest.Y);
            if (!stickFirst) b.Down(1, b.Rest.X + 20 * Dp, b.Rest.Y);
            Assert.True(b.T.Stick.Down, $"stick first {stickFirst}");
        }
    }

    // ---------- Autopilots ----------

    /// <summary>The other thumb still pushes while an autopilot is switched on: it steers only after it has been back in the middle.</summary>
    [Fact]
    public void Autopilot_IsNotStoppedByTheThumbThatWasPushing()
    {
        var b = new Bench();
        b.Live();
        b.Flight.HeldThrust = 1;
        (b.G.Terrain, b.G.SurfaceId) = (new Flat(), "moon");
        b.G.Ship.Pos = new DVec3(0, 0, 1737400 + 900);
        b.Step(2);
        b.Down(0, b.Rest.X, b.Rest.Y);
        b.T.Move(0, b.Rest.X, b.Rest.Y - 50 * Dp);
        b.Step(3);
        Assert.True(b.Input.Held("forward") > 0.8);
        Assert.True(b.Shows("autoland"), string.Join(" ", b.T.Shown.Select(t => t.Name)));
        b.DownOn(1, "autoland");
        b.Up(1);
        b.Step(20);
        Assert.NotNull(b.Flight.Auto);
        Assert.Equal((0, 0), (b.Input.Held("forward"), b.Flight.HeldThrust));
        // Back in the middle, and then a clear push: whoever flies takes over.
        b.T.Move(0, b.Rest.X, b.Rest.Y);
        b.Step(2);
        Assert.NotNull(b.Flight.Auto);
        b.T.Move(0, b.Rest.X, b.Rest.Y - 50 * Dp);
        b.Step(3);
        Assert.Null(b.Flight.Auto);
        Assert.True(b.Input.Held("forward") > 0.8);
    }

    /// <summary>Full thrust alone means ahead, but an autopilot that begins or steers is not ended by it.</summary>
    [Fact]
    public void Autopilot_IsNotStoppedByFullThrust()
    {
        var b = new Bench();
        b.Live();
        (b.G.Terrain, b.G.SurfaceId) = (new Flat(), "moon");
        b.G.Ship.Pos = new DVec3(0, 0, 1737400 + 900);
        b.Step(2);
        b.DownOn(0, "boost");
        b.Step(3);
        Assert.Equal(1, b.Input.Held("forward"));
        b.DownOn(1, "autoland");
        b.Up(1);
        b.Step(20);
        Assert.NotNull(b.Flight.Auto);
        Assert.Equal(0, b.Input.Held("forward"));
        b.Up(0);
        b.Step(2);
        b.DownOn(0, "boost");
        b.Step(20);
        Assert.NotNull(b.Flight.Auto);
    }

    /// <summary>On the keyboard T takes the offer to land as well. On the glass that is the button of the autoland, a second one would do the same.</summary>
    [Fact]
    public void Autopilot_OffersTheLandingWithOneButton()
    {
        var b = new Bench();
        b.Live();
        Assert.Null(b.T.Find("cruise"));
        b.G.Ship.Pos = new DVec3(0, 0, 1737400 + 900);
        b.Story.Goal = new Goal { Kind = "land" };
        (b.G.Terrain, b.G.SurfaceId) = (new Flat(), "moon");
        b.Step(2);
        Assert.Equal("land", b.G.Get<Guide>("guide")!.Offer);
        Assert.False(b.Shows("cruise"));
        Assert.Equal("autoland", b.T.Find("cruise")?.Name);
        b.DownOn(0, "autoland");
        b.Up(0);
        b.Step(2);
        Assert.NotNull(b.Flight.Auto);
    }

    /// <summary>The button does nothing for the ship, so the thumb goes on steering.</summary>
    [Fact]
    public void Autopilot_ThatDoesNotStartLeavesTheStickAlone()
    {
        var b = new Bench();
        b.Down(0, b.Rest.X, b.Rest.Y);
        b.T.Move(0, b.Rest.X, b.Rest.Y - 50 * Dp);
        b.Frame();
        b.Ui.Prompt("reise", "Reiseflug", new PromptOpts("T"));
        b.Frame();
        b.DownOn(1, "prompt0");
        b.Up(1);
        b.Frame(60);
        Assert.True(b.Input.Held("forward") > 0.8);
    }

    // ---------- Situations ----------

    [Fact]
    public void Shown_OnlyWhatCanBeUsed()
    {
        var b = new Bench();
        foreach (var name in new[] { "up", "down", "boost", "brake", "more", "pause" }) Assert.True(b.Shows(name), name);
        foreach (var name in new[] { "scan", "gear", "skip", "mark", "phrase", "cruise" }) Assert.False(b.Shows(name), name);
        b.G.Ship.RadarAlt = 500;
        b.Frame();
        Assert.True(b.Shows("gear"));
        b.G.Ship.Landed = true;
        b.Frame();
        Assert.True(b.Shows("up"));
        foreach (var name in new[] { "down", "boost", "brake", "gear" }) Assert.False(b.Shows(name), name);
        b.Flight.Locked = true;
        b.Frame();
        Assert.False(b.Shows("up"));
        b.Walk();
        Assert.True(b.T.StickOn && b.Shows("up"));
        Assert.False(b.Shows("brake") || b.Shows("boost"));
        b.Eva.Locked = true;
        b.Frame();
        Assert.False(b.T.StickOn || b.Shows("up"));
        b.G.SetMode("menu");
        b.Frame();
        Assert.Empty(b.T.Shown);
    }

    [Fact]
    public void Shown_WhatTheStoryAsksFor()
    {
        var b = new Bench();
        var side = "rollLeft";
        b.Story.Goal = new Goal { Kind = "key", LiveId = () => side };
        b.Frame();
        Assert.Equal((false, false), (b.T.Find("rollLeft")!.Value.InDrawer, b.T.Find("rollRight")!.Value.InDrawer));
        foreach (var action in new[] { "lights", "receiver", "mark", "scan", "gear", "interact" })
        {
            b.Story.Goal = new Goal { Kind = "key", Id = action };
            b.Frame();
            var place = b.T.Find(action);
            Assert.True(place is { InDrawer: false, Enabled: true }, action);
        }
        b.Story.Goal = new Goal { Kind = "tap", Id = "interact" };
        b.Frame();
        var tap = b.T.Shown.Single(t => t.Action == "interact");
        Assert.True(tap.Hot);
        b.DownOn(0, tap.Name);
        Assert.True(b.Input.Pressed("interact"));
        // Also in a scene without displays.
        b.Up(0);
        b.Ui.Boxed = true;
        b.Ui.HudOn = false;
        b.Frame();
        Assert.NotNull(b.T.Find("interact"));
    }

    [Fact]
    public void Prompts_AreButtons()
    {
        var b = new Bench();
        b.Walk();
        b.Ui.Prompt("interact", "Klappe öffnen", new PromptOpts("F", 0.45));
        b.Ui.Prompt("mission", "LEER  Abheben");
        b.Ui.Prompt("wait", "Böenfront in 7 s", new PromptOpts(null, 0.3));
        b.Frame();
        var open = b.T.Shown.Single(t => t.Word == "Klappe öffnen");
        Assert.Equal(("interact", 0.45, TouchKind.Stay), (open.Action, open.Progress, open.Kind));
        Assert.Equal("up", b.T.Shown.Single(t => t.Word == "Abheben").Action);
        Assert.Equal(TouchKind.Text, b.T.Shown.Single(t => t.Word == "Böenfront in 7 s").Kind);
        Assert.True(open.Zone.W >= 48 * Dp && open.Zone.H >= 48 * Dp);
    }

    /// <summary>"Jump!" is the button under the thumb and stands only there: in the middle it would cover what one jumps over.</summary>
    [Fact]
    public void Prompts_HotOnesAreTheButtonUnderTheThumb()
    {
        var b = new Bench();
        b.Walk();
        Assert.False(b.Target("up").Hot);
        b.Ui.Prompt("machine", "Springen!", new PromptOpts("LEER") { Hot = true });
        b.Ui.Prompt("mission", "LEER  Abheben");
        b.Frame();
        Assert.True(b.Target("up").Hot);
        Assert.False(b.Word("Abheben").Hot);
        Assert.DoesNotContain(b.T.Shown, t => t.Word == "Springen!");
        b.Ui.Prompt("machine", null);
        b.Frame();
        Assert.False(b.Target("up").Hot);
    }

    /// <summary>The hint for the beam and its button are one and the same thing.</summary>
    [Fact]
    public void Prompts_TheBeamHasOneButton()
    {
        var b = new Bench();
        b.Ui.Prompt("messen", "Messen: Mond", new PromptOpts("R", 0.6));
        b.Frame();
        var scan = Assert.Single(b.T.Shown, t => t.Action == "scan");
        Assert.Equal(("scan", "Messen: Mond", 0.6), (scan.Name, scan.Word, scan.Progress));
        Assert.DoesNotContain(b.T.Shown, t => t.Word == "Messen: Mond" && t != scan);
    }

    private static Bench Talking()
    {
        var b = new Bench();
        b.Ui.Subtitle("lot", "Kurs liegt an.", 9);
        b.Ui.Late();
        b.Frame();
        return b;
    }

    /// <summary>A tap counts when the finger is lifted; the conversation is skipped only by holding for a while, which can be seen.</summary>
    [Fact]
    public void Subtitle_TapIsNextAndHoldingGoesOn()
    {
        var b = Talking();
        b.DownOn(0, "skip");
        b.Frame(6);
        Assert.False(b.Input.Pressed("skip") || b.Input.Held("skip") > 0, "it skips as soon as a finger comes down");
        b.Up(0);
        Assert.True(b.Input.Pressed("skip"));
        Assert.Equal(0, b.Input.Held("skip"));
        b.Frame(2);
        b.DownOn(0, "skip");
        b.Frame(10);
        Assert.InRange(b.Target("skip").Progress!.Value, 0.1, 0.4);
        b.Frame(20);
        Assert.Equal(1, b.Input.Held("skip"));
        b.Up(0);
        b.Input.EndFrame();
        Assert.Equal(0, b.Input.Held("skip"));
        Assert.False(b.Input.Pressed("skip"), "lifting after holding is one more press");
    }

    /// <summary>Whoever lets go before the conversation is skipped still wanted something: the next line. After that lifting does nothing more.</summary>
    [Theory]
    [InlineData(6, 1)]
    [InlineData(30, 1)]
    [InlineData(44, 1)]
    [InlineData(60, 0)]
    public void Subtitle_LettingGoTooEarlyIsATap(int frames, int presses)
    {
        var b = Talking();
        b.Pressed("skip", 2);
        b.DownOn(0, "skip");
        Assert.Equal(0, b.Pressed("skip", frames));
        b.Up(0);
        Assert.Equal(presses, b.Pressed("skip", 4));
        Assert.Equal(0, b.Input.Held("skip"));
    }

    /// <summary>A thumb that lands a little too far inwards still steers, and the other one still looks.</summary>
    [Fact]
    public void Subtitle_SlidingIsStickOrView()
    {
        var b = Talking();
        var zone = b.T.Plan.Subtitle;
        b.Down(0, zone.X + 6 * Dp, zone.MiddleY);
        b.T.Move(0, zone.X + 6 * Dp, zone.MiddleY - 50 * Dp);
        b.Frame(40);
        Assert.True(b.Input.Held("forward") > 0.8);
        Assert.Equal(0, b.Input.Held("skip"));
        b.Down(1, zone.Right - 6 * Dp, zone.MiddleY);
        for (var way = 4; way <= 52; way += 4) b.T.Move(1, zone.Right + (way - 6) * Dp, zone.MiddleY);
        b.Frame();
        Assert.True(b.Input.Look().X > 0);
        b.Up(0);
        b.Up(1);
        Assert.False(b.Input.Pressed("skip"));
    }

    /// <summary>Only the text itself can be touched, not the whole band of the plan.</summary>
    [Fact]
    public void Subtitle_IsAsWideAsItsText()
    {
        var b = Talking();
        var plan = b.T.Plan.Subtitle;
        b.T.Spoken = new Zone(plan.MiddleX - 60 * Dp, plan.Bottom - 40 * Dp, 120 * Dp, 40 * Dp);
        b.Frame();
        var zone = b.Target("skip").Zone;
        Assert.True(zone.W < 130 * Dp && zone.H >= 48 * Dp && plan.Holds(zone), $"{zone}");
    }

    [Fact]
    public void Drawer_IsOneTapAway()
    {
        var b = new Bench();
        foreach (var action in new[] { "photo", "view", "lights", "horizon", "decouple", "rollLeft", "rollRight" })
        {
            var place = b.T.Find(action);
            Assert.True(place is { InDrawer: true, Name: "more" }, action);
        }
        b.DownOn(0, "more");
        b.Up(0);
        b.Frame();
        Assert.True(b.T.DrawerOpen);
        b.DownOn(0, "drawer:rollLeft");
        b.Frame();
        Assert.Equal(1, b.Input.Held("rollLeft"));
        Assert.True(b.T.DrawerOpen);
        b.Up(0);
        b.DownOn(0, "drawer:lights");
        Assert.True(b.Input.Pressed("lights"));
        b.Up(0);
        b.Frame();
        Assert.False(b.T.DrawerOpen);
        // Beside it: closed, and nothing else.
        b.DownOn(0, "more");
        b.Up(0);
        b.Frame();
        b.Down(0, 0.9 * b.T.Plan.Width, 0.5 * b.T.Plan.Height);
        b.Frame();
        Assert.False(b.T.DrawerOpen);
        Assert.False(b.T.View.On);
        // Looking around stays on until it is switched off.
        b.Up(0);
        b.DownOn(0, "more");
        b.Up(0);
        b.Frame();
        b.DownOn(0, "drawer:look");
        b.Up(0);
        b.Frame(3);
        Assert.True(b.Input.RightMouse);
        // While it is on, a button says so and ends it.
        Assert.True(b.Target("look").Lit);
        b.DownOn(0, "look");
        b.Up(0);
        b.Frame();
        Assert.False(b.Input.RightMouse || b.Shows("look"));
    }

    // ---------- Places ----------

    /// <summary>On every screen, for both hands and all sizes: inside, large enough, 8 dp apart, and never over each other.</summary>
    [Fact]
    public void Places_AreLargeEnoughAndApart()
    {
        foreach (var (w, h, dpi) in new[] { (2400, 1080, 420), (1280, 720, 320), (1600, 720, 280), (3120, 1440, 560), (2560, 1600, 320), (2048, 1536, 264) })
        foreach (var left in new[] { false, true })
        foreach (var size in new[] { Settings.SmallestTouch, 1, Settings.LargestTouch })
        foreach (var what in new[] { "space", "ground", "landed", "foot", "dive", "cruise", "drawer", "talk" })
        {
            var b = new Bench(left, size, w, h, dpi);
            var where = $"{w}x{h}@{dpi} lefthanded {left} size {size} {what}";
            if (what is "ground" or "talk")
            {
                b.G.Ship.RadarAlt = 300;
                b.Autoland();
            }
            if (what == "landed") b.G.Ship.Landed = true;
            if (what == "foot") b.Walk();
            if (what == "dive") b.Swim();
            if (what == "cruise") b.Travel();
            if (what is "ground" or "foot" or "dive" or "talk") b.G.Get<Scan>("scan")!.Fight = true;
            if (what is "landed" or "foot" or "talk") b.Ui.Prompt("interact", "Von LOT zurückholen lassen", new PromptOpts("F", 0.3));
            if (what == "talk")
            {
                b.Ui.Subtitle("lot", "Kurs liegt an.", 9);
                b.Ui.Late();
            }
            b.Frame();
            if (what == "drawer")
            {
                b.DownOn(0, "more");
                b.Up(0);
                b.Frame();
            }
            if (what == "dive") Assert.All(new[] { "up", "down", "boost", "brake", "rollRight", "scan" }, name => Assert.True(b.Shows(name), $"{where}: no {name}"));
            if (what == "cruise") Assert.True(b.Shows("cruise"), $"{where}: no way to end the cruise");
            Apart(b.T, dpi / 160.0, where);
        }
    }

    internal static void Apart(TouchControls t, double dp, string where)
    {
        for (var i = 0; i < t.Shown.Count; i++)
        {
            var a = t.Shown[i];
            Assert.True(t.Plan.Safe.Holds(a.Zone), $"{where}: {a.Name} {a.Zone} is not inside {t.Plan.Safe}");
            if (a.Kind == TouchKind.Text) continue;
            Assert.True(a.Zone.W >= 48 * dp - 0.5 && a.Zone.H >= 48 * dp - 0.5, $"{where}: {a.Name} is {a.Zone.W / dp:F1} x {a.Zone.H / dp:F1} dp");
            var room = new Zone(a.Zone.X - 8 * dp + 1, a.Zone.Y - 8 * dp + 1, a.Zone.W + 16 * dp - 2, a.Zone.H + 16 * dp - 2);
            for (var k = 0; k < i; k++) Assert.False(t.Shown[k].Kind != TouchKind.Text && room.Meets(t.Shown[k].Zone), $"{where}: {a.Name} {a.Zone} is too close to {t.Shown[k].Name} {t.Shown[k].Zone}");
        }
    }

    [Fact]
    public void Frames_AllocateNothing()
    {
        var b = new Bench();
        b.G.Ship.RadarAlt = 300;
        b.G.Get<Scan>("scan")!.Fight = true;
        b.Ui.Prompt("interact", "Klappe öffnen", new PromptOpts("F", 0.45));
        b.Down(0, b.Rest.X, b.Rest.Y);
        b.DownOn(1, "up");
        b.Frame(200);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 200; i++)
        {
            b.T.Move(0, b.Rest.X, b.Rest.Y - i);
            b.Frame();
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
