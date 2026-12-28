namespace Echolot.Core.Ui;

/// <summary>The stick for the thumb that steers. It stands wherever the thumb comes down, so it begins in the middle.</summary>
public sealed class TouchStick
{
    /// <summary>Radius at normal size, dp; the part of it around the middle that does nothing; and the same while an autopilot steers, which a resting thumb must not stop.</summary>
    private const double Radius = 50, Dead = 0.15, DeadAuto = 0.45;
    /// <summary>Beside a clear direction the other one counts only from here on: straight ahead stays straight.</summary>
    private const double Straight = 0.14;
    /// <summary>So far beyond the rim the thumb asks for more: running, or holding the thrust. And so far back it lets go again.</summary>
    private const double Beyond = 1.45, Back = 1.1;

    private double _left, _right, _down;

    /// <summary>A thumb lies on it.</summary>
    public bool Down { get; private set; }
    /// <summary>Where the thumb came down, and where it is, px.</summary>
    public double X0 { get; private set; }
    public double Y0 { get; private set; }
    public double X { get; private set; }
    public double Y { get; private set; }
    /// <summary>Way of the thumb to the full deflection, px.</summary>
    public double R { get; private set; } = 1;
    /// <summary>The thumb is far beyond the rim, in any direction.</summary>
    public bool Far { get; private set; }

    /// <summary>−1…1 to the right and ahead, from the middle to the rim, without dead zones: for the picture.</summary>
    public (double X, double Y) Tilt { get; private set; }

    internal void Begin(double x, double y, in TouchPlan plan, double size)
    {
        (X0, Y0, X, Y) = (x, y, x, y);
        R = Radius * size * plan.Dp;
        // At the edge of the glass there is no room for the whole way.
        var least = 0.45 * R;
        _left = Math.Clamp(x - 6 * plan.Dp, least, R);
        _right = Math.Clamp(plan.Width - 6 * plan.Dp - x, least, R);
        _down = Math.Clamp(plan.Height - 6 * plan.Dp - y, least, R);
        Down = true;
        Far = false;
        Tilt = default;
    }

    internal void Move(double x, double y)
    {
        (X, Y) = (x, y);
        double dx = x - X0, dy = Y0 - y;
        var (tx, ty) = (dx / (dx < 0 ? _left : _right), dy / (dy < 0 ? _down : R));
        var way = Math.Sqrt(tx * tx + ty * ty);
        Far = way > (Far ? Back : Beyond);
        Tilt = way > 1 ? (tx / way, ty / way) : (tx, ty);
    }

    internal void End()
    {
        Down = false;
        Far = false;
        Tilt = default;
    }

    /// <summary>What reaches the game: to the right and ahead, −1…1.</summary>
    /// <param name="auto">An autopilot steers.</param>
    /// <param name="round">Every direction is as good as any other (walking), otherwise the axes are preferred (thrust).</param>
    public (double X, double Y) Value(bool auto, bool round)
    {
        var (x, y) = Tilt;
        var way = Math.Sqrt(x * x + y * y);
        var dead = auto ? DeadAuto : Dead;
        if (way <= dead) return default;
        var k = (way - dead) / (1 - dead) / way;
        (x, y) = (x * k, y * k);
        return round ? (x, y) : (Axis(x), Axis(y));
    }

    private static double Axis(double v) => Math.Abs(v) <= Straight ? 0 : Math.Sign(v) * (Math.Abs(v) - Straight) / (1 - Straight);
}
