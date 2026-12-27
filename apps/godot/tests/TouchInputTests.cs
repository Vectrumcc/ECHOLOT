using Echolot.Core.Game;
using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>Touch as the third device beside keys and gamepad.</summary>
public class TouchInputTests
{
    private const double Dt = 0.02;

    private static GameInput Fresh()
    {
        var input = new GameInput();
        input.BeginFrame(Dt);
        return input;
    }

    private static void Next(GameInput input)
    {
        input.EndFrame();
        input.BeginFrame(Dt);
    }

    [Fact]
    public void Touch_HoldsAndPresses()
    {
        var input = Fresh();
        input.Touch.Hold("forward", 0.4);
        Assert.Equal(0.4, input.Held("forward"), 9);
        Assert.Equal(0.4, input.Axis("back", "forward"), 9);
        input.Touch.Hold("gear", 1);
        Assert.True(input.Pressed("gear"));
        Next(input);
        input.Touch.Hold("gear", 1);
        Assert.False(input.Pressed("gear"));
        Assert.Equal(1, input.Held("gear"));
        input.Touch.Hold("gear", 0);
        Assert.Equal(0, input.Held("gear"));
        // Down and up between two frames is still a press.
        input.Touch.Tap("lights");
        Assert.True(input.Pressed("lights"));
        Assert.Equal(0, input.Held("lights"));
        Next(input);
        Assert.False(input.Pressed("lights"));
    }

    [Fact]
    public void Touch_KeepsToTheRulesOfTheGame()
    {
        var input = Fresh();
        input.Touch.Hold("forward", 1);
        input.Mute.Add("forward");
        Assert.Equal(0, input.Held("forward"));
        Assert.Equal(1, input.Raw("forward"));
        input.Mute.Clear();

        input.Touch.Tap("interact");
        input.Take("interact");
        Assert.False(input.Pressed("interact"));

        // Behind an open menu nothing arrives, except for the pause itself.
        input.Enabled = false;
        Assert.Equal(0, input.Held("forward"));
        input.Touch.Tap("gear");
        input.Touch.Tap("pause");
        Assert.False(input.Pressed("gear"));
        Assert.True(input.Pressed("pause"));
        input.Touch.Move(0.2, 0.1);
        input.Touch.Turn(1, 1);
        input.BeginFrame(Dt);
        input.Touch.Zoom(2);
        Assert.Equal((0, 0), input.Look());
        Assert.Equal(0, input.Wheel);
        // A finger that still lies there when the menu opens must not steer once it closes.
        input.Touch.Hold("back", 1);
        input.Touch.FreeLook = true;
        input.Enabled = true;
        input.EndFrame();
        input.BeginFrame(Dt);
        Assert.Equal(0, input.Held("back"));
        Assert.Equal((0, 0), input.Look());
        Assert.False(input.RightMouse);

        var before = input.Touch.Releases;
        input.ReleaseAll();
        Assert.Equal(0, input.Held("forward"));
        Assert.False(input.RightMouse);
        // Whoever keeps the fingers forgets them, or the next movement of a finger would steer again.
        Assert.NotEqual(before, input.Touch.Releases);
    }

    [Fact]
    public void Touch_MovesTheView()
    {
        var input = Fresh();
        input.Sensitivity = 3; // that of the mouse
        input.Touch.Sensitivity = 2;
        input.Touch.Move(0.1, -0.05);
        var (x, y) = input.Look();
        Assert.Equal(0.2, x, 9);
        Assert.Equal(-0.1, y, 9);
        input.InvertY = true;
        Assert.Equal(0.1, input.Look().Y, 9);
        input.Still = true;
        Assert.Equal((0, 0), input.Look());
        input.Still = false;
        Next(input);
        Assert.Equal((0, 0), input.Look());

        // A resting finger goes on turning, at the rate of a gamepad.
        input.InvertY = false;
        input.Touch.Sensitivity = input.Sensitivity = 1;
        input.Touch.Turn(0.8, -0.5);
        var pad = Fresh();
        pad.Pad.Connected = true;
        (pad.Pad.Axes[2], pad.Pad.Axes[3]) = (0.8, -0.5);
        for (var i = 0; i < 3; i++)
        {
            Next(input);
            Next(pad);
            Assert.Equal(pad.Look().X, input.Look().X, 9);
            Assert.Equal(pad.Look().Y, input.Look().Y, 9);
        }
        input.ReleaseAll();
        Next(input);
        Assert.Equal((0, 0), input.Look());

        input.Touch.FreeLook = true;
        Assert.True(input.RightMouse);
        input.Touch.Zoom(-1.5);
        Assert.Equal(-1.5, input.Wheel, 9);
    }

    [Fact]
    public void Touch_ShowsThatSomebodyIsThere()
    {
        var input = Fresh();
        Assert.False(input.Active);
        Assert.False(input.AnyPress);
        input.Touch.FingerDown();
        Assert.True(input.AnyPress);
        Assert.True(input.Active);
        Next(input);
        Assert.False(input.AnyPress);
        Assert.True(input.Active); // the thumb still lies there
        input.Touch.FingerUp();
        Next(input);
        Assert.False(input.Active);
        input.Touch.Hold("forward", 0.3);
        Assert.True(input.Active);
        input.Touch.Hold("forward", 0);
        Assert.False(input.Active);
        // Two thumbs, and one was already forgotten when it is lifted
        input.Touch.FingerDown(0);
        input.ReleaseAll();
        input.Touch.FingerDown(1);
        input.Touch.FingerUp(0);
        Next(input);
        Assert.Equal(1, input.Touch.Fingers);
        Assert.True(input.Active);
        input.ReleaseAll();
        Assert.False(input.Active);
    }

    [Fact]
    public void Touch_TheDeviceUsedLastCounts()
    {
        var input = Fresh();
        Assert.False(input.OnTouch);
        input.Touch.FingerDown();
        Assert.True(input.OnTouch);
        input.KeyDown("KeyW");
        Assert.False(input.OnTouch);
        input.Touch.FingerDown();
        Assert.True(input.OnTouch);
        input.DeskUsed();
        Assert.False(input.OnTouch);
        input.Touch.FingerDown();
        input.Pad.Connected = true;
        input.Pad.Buttons[0] = 1;
        Next(input);
        Assert.False(input.OnTouch);
        Assert.True(input.OnPad);
        input.Pad.Buttons[0] = 0;
        Next(input);
        input.Touch.FingerDown();
        Assert.True(input.OnTouch);
        Assert.False(input.OnPad);
    }

    [Fact]
    public void Touch_IsTheDefaultOnAPhone()
    {
        var input = new GameInput { TouchDevice = true };
        Assert.True(input.OnTouch);
        Assert.False(input.OnPad);
        Assert.False(input.WantsMouse);
        // Plugging in is enough: whoever does it wants to play with it.
        input.PadPlugged(true);
        Assert.False(input.OnTouch);
        Assert.True(input.OnPad);
        // There is no keyboard whose names could be shown instead, however long the gamepad rests.
        for (var i = 0; i < 1000; i++) Next(input);
        Assert.True(input.OnPad);
        Assert.False(input.WantsMouse);
        // A keyboard at a tablet has no mouse that could be captured.
        input.KeyDown("KeyW");
        Assert.False(input.OnTouch);
        Assert.False(input.WantsMouse);
        input.DeskUsed();
        Assert.False(input.WantsMouse);
        input.DeskUsed(mouse: true);
        Assert.True(input.WantsMouse);
        input.Touch.FingerDown();
        Assert.False(input.WantsMouse);
        input.PadPlugged(true);
        input.PadPlugged(false);
        Assert.True(input.OnTouch);
        Assert.False(input.OnPad);

        var desk = Fresh();
        Assert.True(desk.WantsMouse);
        desk.PadPlugged(true);
        Assert.False(desk.OnTouch);
        Assert.False(desk.OnPad);
        desk.Touch.FingerDown();
        desk.PadPlugged(false);
        Assert.True(desk.OnTouch);
        desk.PadPlugged(true);
        Assert.False(desk.OnTouch);
    }

    [Fact]
    public void Touch_AllocatesNothing()
    {
        var input = new GameInput { TouchDevice = true };
        void Frames()
        {
            for (var i = 0; i < 200; i++)
            {
                input.BeginFrame(Dt);
                input.Touch.FingerDown();
                input.Touch.Hold("forward", i % 2);
                input.Touch.Tap("gear");
                input.Touch.Turn(0.5, 0.5);
                input.Touch.Move(0.01, 0);
                _ = input.Held("forward") + input.Look().X + (input.Pressed("gear") ? 1 : 0) + (input.Active ? 1 : 0);
                input.Touch.FingerUp();
                input.EndFrame();
            }
        }
        Frames();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Frames();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Touch_KnowsEveryAction()
    {
        var input = Fresh();
        foreach (var action in GameInput.Bindings.Keys)
        {
            input.Touch.Hold(action, 1);
            Assert.Equal(1, input.Held(action));
            Assert.True(input.Pressed(action));
        }
        Assert.ThrowsAny<Exception>(() => input.Touch.Hold("forwrad", 1));
    }

    // ---------- Sizes ----------

    /// <summary>The devices of the plan: pixels and dpi.</summary>
    public static readonly TheoryData<int, int, int> Devices = new()
    {
        { 2400, 1080, 420 }, { 1280, 720, 320 }, { 1600, 720, 280 }, { 3120, 1440, 560 }, { 2560, 1600, 320 }, { 2048, 1536, 264 },
    };

    [Theory]
    [MemberData(nameof(Devices))]
    public void Sizes_FollowTheHand(int width, int height, int dpi)
    {
        var dp = dpi / 160.0;
        var rem = HudLayout.TouchRem(width, height, dp);
        Assert.InRange(rem / dp, 12.5, 18);
        // The hardest case still has 27 lines of 1 rem.
        Assert.True(height / rem >= 27, $"{height / rem}");
        foreach (var left in new[] { true, false })
        {
            var shape = ScreenShape.Bench(width, height, dpi, left ? Cutout.Left : Cutout.Right);
            Assert.Equal(dp, shape.Dp, 9);
            Assert.Equal(40 * dp, left ? shape.Left : shape.Right, 9);
            Assert.Equal(0, left ? shape.Right : shape.Left, 9);
            Assert.Equal(24 * dp, shape.Bottom, 9);
            Assert.Equal(0, shape.Top, 9);
        }
    }

    [Fact]
    public void Sizes_OfTheRealScreen()
    {
        // The hole on the left; the bar at the bottom is hidden, but a swipe there still belongs to the system.
        var shape = ScreenShape.Of(2400, 1080, 420, 105, 0, 2295, 1080);
        Assert.Equal((105, 0, 0, 63), (shape.Left, shape.Top, shape.Right, shape.Bottom));
        // Turned round
        shape = ScreenShape.Of(2400, 1080, 420, 0, 0, 2295, 1080);
        Assert.Equal((0, 0, 105, 63), (shape.Left, shape.Top, shape.Right, shape.Bottom));
        // A system that reports nothing, or nonsense
        foreach (var (w, h) in new[] { (0, 0), (-5, -5), (10, 10) })
        {
            shape = ScreenShape.Of(2400, 1080, 0, 0, 0, w, h);
            Assert.Equal((0, 0, 0), (shape.Left, shape.Top, shape.Right));
            Assert.InRange(shape.Dp, 1, 4);
        }
        // Not a phone
        Assert.False(ScreenShape.None.Touch);
        Assert.True(shape.Touch);
    }

    /// <summary>A finger on the screen of a laptop, whose system says 96 dpi whatever it is: nothing becomes smaller.</summary>
    [Theory]
    [InlineData(1366, 768, 96)]
    [InlineData(1920, 1080, 96)]
    [InlineData(1920, 1080, 144)]
    [InlineData(2560, 1440, 96)]
    [InlineData(3840, 2160, 192)]
    public void Sizes_OnAComputerNeverShrink(int width, int height, int dpi)
    {
        var shape = ScreenShape.Computer(width, height, dpi);
        Assert.True(HudLayout.TouchRem(width, height, shape.Dp) >= HudLayout.Rem(width, height));
        Assert.Equal((0, 0, 0, 0), (shape.Left, shape.Top, shape.Right, shape.Bottom));
    }

    [Fact]
    public void Sizes_NoTextIsTooSmall()
    {
        var shape = ScreenShape.Bench(1280, 720, 320, Cutout.None);
        var rem = HudLayout.TouchRem(1280, 720, shape.Dp);
        Assert.Equal(24, HudLayout.FontSize(0.5, rem, shape.Dp)); // 12 dp
        Assert.True(HudLayout.FontSize(1.32, rem, shape.Dp) >= 15 * shape.Dp);
        // What is said and what can be done right now is larger than the rest.
        Assert.Equal(30, HudLayout.FontSize(1.08, rem, shape.Dp, HudLayout.SmallestSpeech));
        // Without touch as before
        Assert.Equal(17, HudLayout.FontSize(1.08, 16, 0, HudLayout.SmallestSpeech));
        Assert.Equal(8, HudLayout.FontSize(0.5, 16, 0));
        Assert.Equal(1, HudLayout.FontSize(0.01, 16, 0));
    }
}
