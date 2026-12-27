using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>How a long page follows a finger and runs on after it.</summary>
public class GlideTests
{
    private const double Frame = 1 / 60.0;

    /// <summary>Pulls a finger at a steady speed and returns how far the page went.</summary>
    private static double Pull(Glide glide, double perFrame, int frames)
    {
        var way = 0.0;
        for (var i = 0; i < frames; i++)
        {
            way += glide.Move(0, perFrame);
            glide.Tick(Frame);
        }
        return way;
    }

    [Fact]
    public void AFingerThatHardlyMoves_StillPresses()
    {
        var glide = new Glide { Slop = 20 };
        glide.Down();
        Assert.Equal(0, glide.Move(6, 9));
        Assert.Equal(0, glide.Move(-3, 8));
        Assert.False(glide.Dragging);
        Assert.False(glide.Aside);
        glide.Up();
        Assert.False(glide.Running);
        Assert.Equal(0, glide.Tick(Frame));
    }

    [Fact]
    public void BeyondTheSlop_ThePageFollows_WithoutAJump()
    {
        var glide = new Glide { Slop = 20 };
        glide.Down();
        Assert.Equal(0, glide.Move(0, 19));
        Assert.Equal(6, glide.Move(0, 7), 9); // 26 px in all, 20 of them used up
        Assert.True(glide.Dragging);
        Assert.Equal(11, glide.Move(4, 11), 9);
        Assert.Equal(-30, glide.Move(0, -30), 9); // and back without another slop
    }

    [Fact]
    public void ToTheSide_IsNotScrolling()
    {
        var glide = new Glide { Slop = 20 };
        glide.Down();
        glide.Move(25, 6);
        Assert.True(glide.Aside);
        Assert.Equal(0, glide.Move(0, 60));
        Assert.False(glide.Dragging);
    }

    [Fact]
    public void AFlick_RunsOn_AndComesToRest()
    {
        var glide = new Glide { Slop = 10 };
        glide.Down();
        Pull(glide, 20, 10); // 1200 px/s
        glide.Up();
        Assert.True(glide.Running);
        double way = 0, before = double.PositiveInfinity, time = 0;
        while (glide.Running && time < 10)
        {
            var step = glide.Tick(Frame);
            Assert.InRange(step, 0, before + 1e-9);
            before = step;
            way += step;
            time += Frame;
        }
        Assert.InRange(way, 200, 700);
        Assert.InRange(time, 0.6, 3);
    }

    [Fact]
    public void TheWay_DoesNotDependOnTheFrames()
    {
        static double Run(double dt)
        {
            var glide = new Glide { Slop = 10 };
            glide.Down();
            for (var t = 0.0; t < 0.3; t += dt)
            {
                glide.Move(0, 1200 * dt);
                glide.Tick(dt);
            }
            glide.Up();
            var way = 0.0;
            for (var i = 0; i < 1000; i++) way += glide.Tick(dt);
            return way;
        }
        Assert.InRange(Run(1 / 30.0) / Run(1 / 120.0), 0.9, 1.1);
    }

    [Fact]
    public void AFingerThatRestsBeforeItIsLifted_DoesNotThrow()
    {
        var glide = new Glide { Slop = 10 };
        glide.Down();
        Pull(glide, 20, 10);
        for (var i = 0; i < 12; i++) glide.Tick(Frame);
        glide.Up();
        Assert.False(glide.Running);
    }

    [Fact]
    public void ATouchStopsARunningPage_AndPressesNothing()
    {
        var glide = new Glide { Slop = 10 };
        glide.Down();
        Assert.False(glide.Caught);
        Pull(glide, 20, 10);
        glide.Up();
        glide.Tick(Frame);
        glide.Down();
        Assert.True(glide.Caught);
        Assert.False(glide.Running);
        glide.Up();
        glide.Down();
        Assert.False(glide.Caught);
    }

    [Fact]
    public void Stop_EndsEverything()
    {
        var glide = new Glide { Slop = 10 };
        glide.Down();
        Pull(glide, 20, 10);
        glide.Up();
        glide.Stop();
        Assert.False(glide.Running);
        Assert.Equal(0, glide.Tick(Frame));
    }
}
