using Echolot.Core;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Ui;

namespace Echolot.Tests.Crew;

/// <summary>The controls of the touchscreen with a crew: seats, sensor heads, marks, calls and helping.</summary>
public class TouchCrewTests
{
    private const double Dp = 2;

    /// <summary>The parts of a crew's ship on the hardest screen (640 x 360 dp).</summary>
    private sealed class Bench
    {
        public readonly PartBench B;
        public readonly TouchControls T;
        public readonly UiState Ui;
        public GameInput Input => B.G.Input;

        public Bench(int me = 0, double alt = 9e5, bool left = false, bool dive = false)
        {
            B = new PartBench(3, me, body: dive ? "europa" : "moon", alt: alt, dive: dive);
            Ui = new UiState(B.G);
            T = new TouchControls(B.G, Ui);
            Input.TouchDevice = true;
            T.Fit(TouchPlan.Of(1280, 720, ScreenShape.Bench(1280, 720, 320, Cutout.Left), 1, left), null);
            B.G.SetMode("flight");
            Frame();
        }

        public void Frame(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Input.EndFrame();
                T.Update(1 / 60.0);
                Input.BeginFrame(1 / 60.0);
            }
        }

        public TouchTarget? Of(string name) => T.Shown.FirstOrDefault(t => t.Name == name);

        public (double X, double Y) Down(int finger, string name)
        {
            var zone = Of(name)!.Zone;
            Input.Touch.FingerDown(finger);
            T.Down(finger, zone.MiddleX, zone.MiddleY);
            return (zone.MiddleX, zone.MiddleY);
        }

        public void Up(int finger)
        {
            Input.Touch.FingerUp(finger);
            T.Up(finger);
        }

        public void Tap(string name)
        {
            Down(0, name);
            Up(0);
        }

        /// <summary>What was called out since the last question.</summary>
        public int[] Calls()
        {
            var calls = B.Crew.Sent.Where(e => e.Kind == EventKind.Phrase).Select(e => (int)e.V[0]).ToArray();
            B.Crew.Sent.Clear();
            return calls;
        }
    }

    /// <summary>A crew agrees on every line, nobody skips a whole conversation: however long the finger rests, lifting it is one vote, and no line fills up.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(30)]
    [InlineData(90)]
    public void Subtitle_EveryTouchIsOneVote(int frames)
    {
        var b = new Bench();
        b.Ui.Subtitle("lot", "Kurs liegt an.", 9);
        b.Ui.Late();
        b.Frame();
        int Votes(int n)
        {
            var votes = 0;
            for (var i = 0; i < n; i++)
            {
                b.Input.BeginFrame(1 / 60.0);
                if (b.Input.Pressed("skip")) votes++;
                b.T.Update(1 / 60.0);
                b.Input.EndFrame();
            }
            return votes;
        }
        Votes(2);
        b.Down(0, "skip");
        Assert.Equal(0, Votes(frames));
        Assert.Null(b.Of("skip")!.Progress);
        b.Up(0);
        Assert.Equal(1, Votes(4));
    }

    [Fact]
    public void Calls_BySlidingOrByTapping()
    {
        var b = new Bench();
        b.Down(0, "phrase");
        b.Frame();
        Assert.True(b.T.CallsOpen);
        var call = b.Of("call3")!.Zone;
        b.T.Move(0, call.MiddleX, call.MiddleY);
        Assert.True(b.Of("call3")!.Down);
        Assert.Empty(b.Calls());
        b.Up(0);
        Assert.Equal([3], b.Calls());
        b.Frame();
        Assert.False(b.T.CallsOpen);
        Assert.Null(b.Of("call3"));
        // The wheel of the desktop never opens.
        Assert.Equal(0, b.Input.Held("phrase"));
    }

    /// <summary>The bots of ReachTests dive in a ball of their own, for which there are no controls; so the real capsule with a crew is looked at here.</summary>
    [Fact]
    public void Capsule_SteersAndCallsWithACrew()
    {
        foreach (var me in new[] { 0, 1 })
        {
            var b = new Bench(me, dive: true);
            b.B.GoDown();
            b.Frame();
            Assert.Equal("dive", b.B.G.Mode);
            foreach (var action in new[] { "forward", "back", "left", "right", "up", "down", "boost", "brake", "aim" })
            {
                Assert.True(b.T.Find(action) is { Enabled: true, InDrawer: false, Kind: TouchKind.Hold or TouchKind.Stay }, $"{me}: {action} cannot be held");
            }
            foreach (var action in new[] { "mark", "phrase" }) Assert.True(b.T.Find(action) is { Enabled: true, InDrawer: false }, $"{me}: no {action}");
            TouchControlsTests.Apart(b.T, Dp, "crew under the ice");
            // And they do it: climbing while steering, then a mark and a call.
            b.Down(1, "up");
            b.Input.Touch.FingerDown(0);
            b.T.Down(0, b.T.Plan.StickRest.MiddleX, b.T.Plan.StickRest.MiddleY);
            b.T.Move(0, b.T.Plan.StickRest.MiddleX, b.T.Plan.StickRest.MiddleY - 45 * Dp);
            b.Frame();
            Assert.True(b.Input.Held("up") == 1 && b.Input.Held("forward") > 0.3, $"{me}: up {b.Input.Held("up")}, forward {b.Input.Held("forward")}");
            b.Up(0);
            b.Up(1);
            b.Frame();
            Assert.Equal(0, b.Input.Held("up") + b.Input.Held("forward"));
            b.Down(0, "mark");
            Assert.True(b.Input.Pressed("mark"));
            b.Up(0);
            b.Frame();
            b.Tap("phrase");
            b.Frame();
            b.Tap("call3");
            Assert.Equal([3], b.Calls());
        }
    }

    [Fact]
    public void Calls_StayOpenAfterATapAndCloseBesideThem()
    {
        var b = new Bench();
        b.Tap("phrase");
        b.Frame(30);
        Assert.True(b.T.CallsOpen);
        b.Tap("call6");
        Assert.Equal([6], b.Calls());
        b.Frame();
        Assert.False(b.T.CallsOpen);
        // Sliding to nowhere calls nothing.
        b.Down(0, "phrase");
        b.Frame();
        b.T.Move(0, 0.85 * b.T.Plan.Width, 0.2 * b.T.Plan.Height);
        b.Up(0);
        b.Frame();
        Assert.False(b.T.CallsOpen);
        // Forgotten: closed after a while.
        b.Tap("phrase");
        b.Frame(7 * 60);
        Assert.False(b.T.CallsOpen);
        Assert.Empty(b.Calls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Calls_AreLargeEnoughForBothHands(bool left)
    {
        var b = new Bench(left: left);
        TouchControlsTests.Apart(b.T, Dp, "crew");
        b.Tap("phrase");
        b.Frame();
        Assert.Equal(8, b.T.Shown.Count(t => t.Spot == TouchSpot.Call));
        TouchControlsTests.Apart(b.T, Dp, "calls");
    }

    [Fact]
    public void Mark_IsOneTap()
    {
        var b = new Bench();
        b.Down(0, "mark");
        Assert.True(b.Input.Pressed("mark"));
        b.Up(0);
    }

    [Fact]
    public void Seats_AreInTheDrawer()
    {
        var b = new Bench();
        foreach (var seat in new[] { "seat1", "seat2", "seat3", "seat4" }) Assert.True(b.T.Find(seat) is { InDrawer: true }, seat);
        b.Tap("more");
        b.Frame();
        TouchControlsTests.Apart(b.T, Dp, "drawer of a crew");
        Assert.True(b.Of("drawer:seat1")!.Lit);
        b.Down(0, "drawer:seat3");
        Assert.True(b.Input.Pressed("seat3"));
    }

    /// <summary>The fullest drawer there is: who flies a crew's ship.</summary>
    [Fact]
    public void Drawer_FitsOnEveryScreen()
    {
        foreach (var (w, h, dpi) in new[] { (2400, 1080, 420), (1280, 720, 320), (1600, 720, 280), (3120, 1440, 560), (2560, 1600, 320), (2048, 1536, 264) })
        foreach (var left in new[] { false, true })
        foreach (var hole in new[] { Cutout.Left, Cutout.Right })
        foreach (var size in new[] { Settings.SmallestTouch, 1, Settings.LargestTouch })
        {
            var b = new Bench();
            b.T.Fit(TouchPlan.Of(w, h, ScreenShape.Bench(w, h, dpi, hole), size, left), null);
            b.Frame();
            b.Tap("more");
            b.Frame();
            Assert.True(b.T.Shown.Count(t => t.Spot == TouchSpot.Drawer) >= 14);
            TouchControlsTests.Apart(b.T, dpi / 160.0, $"{w}x{h}@{dpi} hole {hole} lefthanded {left} size {size}");
            b.Tap("more");
            b.Frame();
            b.Tap("phrase");
            b.Frame();
            TouchControlsTests.Apart(b.T, dpi / 160.0, $"calls {w}x{h}@{dpi} hole {hole} lefthanded {left} size {size}");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Head_HasZoomRollAndPower(bool left)
    {
        var b = new Bench(me: 1, left: left);
        Assert.False(b.T.StickOn);
        Assert.Null(b.Of("brake"));
        b.B.Heads.Go(Head.Belly);
        for (var i = 0; i < 60; i++) b.B.Step();
        Assert.True(b.B.Heads.On);
        b.Frame();
        foreach (var name in new[] { "rollLeft", "rollRight", "back", "forward", "up" }) Assert.NotNull(b.Of(name));
        TouchControlsTests.Apart(b.T, Dp, "head");
        b.Down(0, "forward");
        b.Frame(3);
        Assert.Equal(1, b.Input.Held("forward"));
        b.Up(0);
        b.Down(0, "up");
        b.Frame(3);
        Assert.Equal(1, b.Input.Held("up"));
        b.Up(0);
        // The view follows the finger, and two of them zoom.
        var x = 0.5 * b.T.Plan.Width;
        b.Input.Touch.FingerDown(0);
        b.T.Down(0, x, 200);
        b.T.Move(0, x + 60, 200);
        Assert.True(b.Input.Look().X > 0);
        b.Input.Touch.FingerDown(1);
        b.T.Down(1, x + 200, 200);
        b.T.Move(1, x + 320, 200);
        Assert.True(b.Input.Wheel < 0);
    }

    /// <summary>Who flies holds the button to roll, at a head it is one tap: changing seats in between must not leave it held.</summary>
    [Fact]
    public void Seats_ChangingThemLetsGoOfRolling()
    {
        var b = new Bench();
        b.B.G.SetMode("cruise");
        b.Frame();
        b.Down(0, "rollLeft");
        b.Frame();
        Assert.Equal(1, b.Input.Held("rollLeft"));
        b.B.Crew.GiveSeat(1);
        b.B.G.SetMode("flight");
        b.B.Heads.Go(Head.Belly);
        for (var i = 0; i < 60; i++) b.B.Step();
        b.Frame();
        Assert.True(b.B.Heads.On && b.Of("rollLeft") is { Kind: TouchKind.Tap });
        Assert.Equal(0, b.Input.Held("rollLeft"));
        b.Up(0);
        Assert.Equal(0, b.Input.Held("rollLeft"));
    }

    [Fact]
    public void Down_OnlyWaitingAndGivingUp()
    {
        var b = new Bench();
        b.B.Eva.Active = true;
        b.B.G.SetMode("eva");
        b.B.Crew.My.Station = Station.Down;
        b.Ui.Prompt("hilfe", "Aufgeben", new PromptOpts("F", 0));
        b.Frame();
        Assert.False(b.T.StickOn);
        foreach (var name in new[] { "up", "mark", "phrase" }) Assert.Null(b.Of(name));
        Assert.Equal("interact", b.Of("prompt0")!.Action);
    }

    [Fact]
    public void Quiet_NobodyIsCalled()
    {
        var b = new Bench();
        b.B.Crew.Quiet = true;
        b.Frame();
        Assert.Null(b.Of("mark"));
        Assert.Null(b.Of("phrase"));
    }

    /// <summary>An offer of the crew has its own key; the button presses exactly that one.</summary>
    [Theory]
    [InlineData("F", "interact")]
    [InlineData("1", "seat1")]
    [InlineData("T", "cruise")]
    [InlineData("I", "group")]
    [InlineData("Enter", "skip")]
    public void Offers_AreButtons(string key, string action)
    {
        var b = new Bench();
        b.Ui.Prompt("crew:ask", "Ans Steuer", new PromptOpts(key, 0));
        b.Frame();
        Assert.Equal(action, b.Of("prompt0")!.Action);
        b.Down(0, "prompt0");
        Assert.Equal(1, b.Input.Held(action));
    }
}
