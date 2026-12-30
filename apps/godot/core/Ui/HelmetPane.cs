using Echolot.Core.Maths;

namespace Echolot.Core.Ui;

/// <summary>
/// Where the two instruments stand on the pane of the helmet, how the pane bends them, and how they move with its rim. Everything follows
/// the numbers of game/shaders/post/visor.glsl, which draws the helmet; HelmetTests compares them.
/// </summary>
/// <remarks>
/// The shader counts from the middle of the picture, 1 = half of its height, y upwards; this class takes and returns px of the window.
/// Everything is calculated once for a size of the window, only <see cref="Shift"/> is needed in every frame.
/// </remarks>
public sealed class HelmetPane
{
    /// <summary>Rim of the pane: an oval between ellipse and rectangle.</summary>
    private const double Round = 3.4, OvalX = 1.045, OvalMore = 0.03, OvalY = 1.12, Middle = 0.045;
    /// <summary>How far the rim travels when the head lags behind.</summary>
    private const double Follow = 1.6;
    /// <summary>The pane bulges, so that lines bend towards the rim and what stands further out is pressed together: slope of a line in the middle of an instrument.</summary>
    private const double Slope = 0.02;
    /// <summary>Towards the rim it bulges more and more, or the bend could hardly be seen over the width of an instrument.</summary>
    private const double More = 0.8;
    /// <summary>To the side it presses less together than in height: narrow, slanting letters would be hard to read.</summary>
    private const double Sideways = 0.35;
    /// <summary>Distance from the rim, in its own measure (−1 = middle of the pane).</summary>
    private const double Clear = -0.05;
    /// <summary>Size and lower edge in rem.</summary>
    private const double WideRem = 10.39, TallRem = 7.9, LowRem = 4.6;
    /// <summary>Of the three readings, in rem: upper edge of the first, and from one to the next.</summary>
    public const double RowsAt = 3.95, RowTall = 1.32;

    private readonly double _width, _height, _asp, _y0;
    private double _x0, _r2, _bulge, _scaleX, _scaleY;

    /// <param name="width">Size of the window in px.</param>
    /// <param name="height">Size of the window in px.</param>
    /// <param name="rem">The unit of all sizes in px.</param>
    public HelmetPane(double width, double height, double rem)
    {
        (_width, _height, _asp) = (width, height, width / height);
        (Wide, Tall) = (WideRem * rem, TallRem * rem);
        _y0 = 1 - 2 * (height - LowRem * rem - Tall / 2) / height - Middle;
        // As far out as the rim allows, but always beside the widest subtitle.
        double edge = 0.8 * rem, side = (width - HudLayout.SubtitleWidth(width, rem)) / 2 - Wide - 1.2 * rem;
        var left = edge;
        for (; left < side; left += 0.05 * rem)
        {
            Stand(left);
            if (Highest() < Clear) break;
        }
        Stand(Math.Max(edge, Math.Min(left, side)));
        Measure();
        (Out, In, Under) = (Math.Max(0, Left - 0.4 * rem), Math.Max(0, side + Wide + 0.6 * rem - Right), Math.Max(0, height - Bottom - 0.4 * rem));
    }

    /// <summary>Size of the contents before the pane bends them, px.</summary>
    public double Wide { get; }
    public double Tall { get; }
    /// <summary>What the left instrument covers at rest, px of the window. The right one is its mirror image.</summary>
    public double Left { get; private set; }
    public double Right { get; private set; }
    public double Top { get; private set; }
    public double Bottom { get; private set; }

    /// <summary>Room for swaying outwards, inwards and downwards, px.</summary>
    private double Out { get; }
    private double In { get; }
    private double Under { get; }

    private void Stand(double left)
    {
        _x0 = ((left + Wide / 2) / _width - 0.5) * 2 * _asp;
        _r2 = _x0 * _x0 + _y0 * _y0;
        _bulge = Slope / 2 / (Math.Abs(_x0 * _y0) + Slope * Sideways * _x0 * _x0);
        // Letters in the middle of the instrument keep their size.
        (_scaleX, _scaleY) = (1 / (1 - 2 * _bulge * Sideways * _x0 * _x0), 1 / (1 - 2 * _bulge * _y0 * _y0));
    }

    private double Highest()
    {
        var d = -1.0;
        for (var i = 0; i <= 8; i++)
        {
            foreach (var (u, v) in ((double, double)[])[(i / 8.0, 0), (i / 8.0, 1), (0, i / 8.0)])
            {
                var (x, y) = At(false, u * Wide, v * Tall);
                d = Math.Max(d, Rim(x, y));
            }
        }
        return d;
    }

    private void Measure()
    {
        (Left, Right, Top, Bottom) = (double.MaxValue, 0, double.MaxValue, 0);
        for (var i = 0; i <= 8; i++)
        {
            foreach (var (u, v) in ((double, double)[])[(i / 8.0, 0), (i / 8.0, 1), (0, i / 8.0), (1, i / 8.0)])
            {
                var (x, y) = At(false, u * Wide, v * Tall);
                (Left, Right, Top, Bottom) = (Math.Min(Left, x), Math.Max(Right, x), Math.Min(Top, y), Math.Max(Bottom, y));
            }
        }
    }

    /// <summary>Distance from the rim at rest: below 0 = pane, above = rim, as d in the shader.</summary>
    public double Rim(double x, double y)
    {
        double kx = Math.Abs((x / _width - 0.5) * 2 * _asp) / (_asp * OvalX + OvalMore), ky = Math.Abs(1 - 2 * y / _height - Middle) / OvalY;
        return Math.Pow(Math.Pow(kx, Round) + Math.Pow(ky, Round), 1 / Round) - 1;
    }

    /// <summary>Where the pane shows a point of the contents at rest, px of the window.</summary>
    /// <param name="right">The right instrument.</param>
    /// <param name="u">From the left edge of the contents, px; may lie outside of them.</param>
    /// <param name="v">From their upper edge, px.</param>
    public (double X, double Y) At(bool right, double u, double v)
    {
        if (right) u = Wide - u;
        double x = _x0 + (u - Wide / 2) * 2 / _height * _scaleX, y = _y0 - (v - Tall / 2) * 2 / _height * _scaleY;
        var further = x * x + y * y - _r2;
        var pressed = _bulge * further * (1 + More * further);
        double px = (x * (1 - Sideways * pressed) / _asp + 1) / 2 * _width, py = (1 - y * (1 - pressed) - Middle) / 2 * _height;
        return (right ? _width - px : px, py);
    }

    /// <summary>The rim rises into the view when looking down, and sinks out of it when looking up (uLag.z of the shader).</summary>
    public static double Down(double pitch) => 0.5 * Math.Pow(Math.Max(0, (-pitch - 0.55) / 0.8), 1.3) - 0.16 * Math.Max(0, (pitch - 0.5) / 0.8);

    /// <summary>How far the shader moves the rim, px to the right and downwards.</summary>
    /// <param name="lagX">Eva.HeadLagX.</param>
    /// <param name="lagY">Eva.HeadLagY.</param>
    /// <param name="down">See <see cref="Down"/>.</param>
    public (double X, double Y) Sway(double lagX, double lagY, double down) => (Follow * lagX * _height / 2, (Follow * lagY - down) * _height / 2);

    /// <summary>
    /// How far an instrument moves with the rim, px. Small movements are those of the rim; the larger ones end softly before the instrument
    /// leaves the window or reaches something else.
    /// </summary>
    /// <param name="ceiling">So far up it may go, px from the top of the window.</param>
    public (double X, double Y) Shift(bool right, double lagX, double lagY, double down, double ceiling)
    {
        var (x, y) = Sway(lagX, lagY, Math.Max(0, down));
        var outwards = right ? x > 0 : x < 0;
        return (Soft(x, outwards ? Out : In), Soft(y, y > 0 ? Under : Math.Max(0, Top - ceiling)));
    }

    private static double Soft(double way, double room) => room <= 0 || way == 0 ? 0 : room * Math.Tanh(way / room);

    /// <summary>A place on the pane in the measure of the shader, for a height within the instruments (0 = upper, 1 = lower edge).</summary>
    internal (double X, double Y, double Asp, double Rim) Place(double part)
    {
        var (x, y) = At(false, Wide / 2, part * Tall);
        return ((x / _width - 0.5) * 2 * _asp, 1 - 2 * y / _height, _asp, Rim(x, y));
    }
}
