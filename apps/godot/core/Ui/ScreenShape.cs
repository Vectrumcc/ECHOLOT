namespace Echolot.Core.Ui;

/// <summary>Where the hole for the camera is, for the test bench.</summary>
public enum Cutout { None, Left, Right }

/// <summary>
/// What a touchscreen is like: how many pixels a dp has (1/160 inch), and which edges belong to the camera hole or to the gestures of the
/// system, in px. Nothing that can be read or touched lies there.
/// </summary>
/// <param name="Dp">0 = no touchscreen: all sizes follow the window, as in the browser version.</param>
public readonly record struct ScreenShape(double Dp, double Left, double Top, double Right, double Bottom)
{
    /// <summary>A swipe from the lower edge always belongs to the system, dp.</summary>
    public const double GestureBar = 24;
    /// <summary>A hole of the test bench, dp.</summary>
    public const double Hole = 40;

    public static ScreenShape None => default;

    public bool Touch => Dp > 0;

    /// <param name="dpi">What the system says; 0 or nonsense = guess from the size.</param>
    /// <param name="x">Upper left corner and size of the safe area in the window.</param>
    public static ScreenShape Of(double width, double height, double dpi, double x, double y, double w, double h)
    {
        var dp = dpi is >= 80 and <= 1000 ? dpi / 160 : Math.Max(1, Math.Min(width, height) / 400);
        // Too small to be true: a system that does not know its safe area.
        if (w < width / 2 || h < height / 2) (x, y, w, h) = (0, 0, width, height);
        double Side(double value) => Math.Clamp(value, 0, width / 6);
        return new ScreenShape(dp, Side(x), Side(y), Side(width - x - w), Math.Max(GestureBar * dp, Side(height - y - h)));
    }

    /// <summary>
    /// A computer with a touchscreen. Its system often says 96 dpi whatever the screen is, so the size of the window decides when that would make
    /// everything smaller than with the mouse.
    /// </summary>
    public static ScreenShape Computer(double width, double height, double dpi) =>
        Of(width, height, Math.Max(dpi, HudLayout.Rem(width, height) / 16 * 160), 0, 0, width, height) with { Bottom = 0 };

    /// <summary>A screen as in the plan of the mobile version, for tests.</summary>
    public static ScreenShape Bench(double width, double height, double dpi, Cutout hole)
    {
        double dp = dpi / 160, left = hole == Cutout.Left ? Hole * dp : 0, right = hole == Cutout.Right ? Hole * dp : 0;
        return Of(width, height, dpi, left, 0, width - left - right, height);
    }
}
