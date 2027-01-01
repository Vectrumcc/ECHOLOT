using Echolot.Core.Maths;

namespace Echolot.Core.Ui;

/// <summary>A camera inside the cabin: puts points of the cabin into the picture. All in the axes of the ship, seen from the eyes of the pilot.</summary>
/// <param name="Width">Size of the window in px.</param>
/// <param name="Height">Size of the window in px.</param>
/// <param name="Fov">Field of view from top to bottom in degrees.</param>
/// <param name="Eye">Where it is.</param>
/// <param name="Turn">Where it looks, against the ship.</param>
public readonly record struct CabinCamera(double Width, double Height, double Fov, DVec3 Eye, DQuat Turn)
{
    /// <summary>The head at rest: it looks a little down at the desk.</summary>
    public static readonly DQuat Rest = DQuat.FromAxisAngle(DVec3.UnitX, -CabinView.Nod);

    /// <summary>Size in px of something as large as its distance.</summary>
    public double Scale => Height / 2 / Math.Tan(Fov * Math.PI / 360);

    public static CabinCamera At(in CabinView rest) => new(rest.Width, rest.Height, rest.Fov, rest.Eye, Rest);
}

/// <summary>
/// The glass above the dashboard: where its edges are in the picture of a camera. Points of ship/cockpit.glb; a test compares them with
/// the model.
/// </summary>
public sealed class Windscreen
{
    // Upper edge of the dashboard on the right-hand side, from the middle window to behind the seat; the left-hand side is its mirror image.
    private static readonly DVec3[] Right =
        [new(0.43994, -0.18001, -0.84928), new(0.76415, -0.19999, -0.69486), new(1.02, -0.21502, -0.25002), new(1.17644, -0.29999, 0.30763)];
    /// <summary>The receiver stands on the dashboard: upper edge of its box.</summary>
    private static readonly DVec3 BoxLeft = new(0.47961, -0.07545, -0.89641), BoxRight = new(0.62546, -0.07545, -0.8015);
    // The frames beside the middle window lean towards each other. Lower and upper end of their edges on the right-hand side: towards the middle window
    // and towards the one beside it.
    private static readonly DVec3 InnerLow = new(0.52358, -0.37309, -1.29451), InnerHigh = new(0.41634, 0.40298, -0.78256);
    private static readonly DVec3 OuterLow = new(0.63721, -0.36591, -1.24691), OuterHigh = new(0.52987, 0.41026, -0.73495);
    /// <summary>Right end of the upper edge of the middle window.</summary>
    private static readonly DVec3 Roof = new(0.38111, 0.42555, -0.75212);

    /// <summary>Everything that is compared with the model.</summary>
    public static IReadOnlyList<DVec3> Points => [.. Right, BoxLeft, BoxRight, InnerLow, InnerHigh, OuterLow, OuterHigh, Roof];

    private const double Near = 0.02;

    /// <summary>Pieces of the edge in the picture from left to right, the box of the receiver last.</summary>
    private readonly (double X0, double Y0, double X1, double Y1)[] _edges = new (double, double, double, double)[8];
    private int _count, _box;
    private CabinCamera _camera;
    private DQuat _back;

    /// <summary>Takes the picture of this camera; everything below refers to it.</summary>
    public void See(in CabinCamera camera)
    {
        if (camera == _camera) return;
        _camera = camera;
        _back = camera.Turn.Inverse();
        _count = 0;
        for (var side = -1; side <= 1; side += 2)
        {
            for (var i = 0; i + 1 < Right.Length; i++) Add(Mirrored(Right[i], side), Mirrored(Right[i + 1], side));
        }
        Add(Mirrored(Right[0], -1), Right[0]);
        _box = _count;
        Add(BoxLeft, BoxRight);
    }

    private static DVec3 Mirrored(in DVec3 p, int side) => new(p.X * side, p.Y, p.Z);

    private DVec3 Turned(in DVec3 p) => (p - _camera.Eye).Rotate(_back);

    private (double X, double Y) Flat(in DVec3 p)
    {
        var k = _camera.Scale / -p.Z;
        return (_camera.Width / 2 + p.X * k, _camera.Height / 2 - p.Y * k);
    }

    private void Add(in DVec3 from, in DVec3 to)
    {
        DVec3 a = Turned(from), b = Turned(to);
        if (a.Z > -Near && b.Z > -Near) return;
        // The part behind the camera is cut off.
        if (a.Z > -Near) a = b.Lerp(a, (b.Z + Near) / (b.Z - a.Z));
        else if (b.Z > -Near) b = a.Lerp(b, (a.Z + Near) / (a.Z - b.Z));
        var ((x0, y0), (x1, y1)) = (Flat(a), Flat(b));
        _edges[_count++] = x0 <= x1 ? (x0, y0, x1, y1) : (x1, y1, x0, y0);
    }

    /// <summary>
    /// Where the dashboard begins below this place, px from the upper edge of the picture; what is further down lies on it. Infinite where
    /// the camera does not see it.
    /// </summary>
    /// <param name="x">Px from the left edge of the picture.</param>
    /// <param name="box">With the receiver, which stands on it.</param>
    public double Dashboard(double x, bool box = true)
    {
        var y = double.PositiveInfinity;
        for (var i = 0; i < (box ? _count : _box); i++)
        {
            var (x0, y0, x1, y1) = _edges[i];
            if (x < x0 || x > x1) continue;
            y = Math.Min(y, x1 - x0 > 1e-9 ? y0 + (y1 - y0) * (x - x0) / (x1 - x0) : Math.Min(y0, y1));
        }
        return y;
    }

    /// <summary>The receiver on the dashboard: left and right end of its upper edge, and how high it reaches; null where the camera does not see it.</summary>
    public Area? Box
    {
        get
        {
            if (_box >= _count) return null;
            var (x0, y0, x1, y1) = _edges[_box];
            return new Area(x0, x1, Math.Min(y0, y1), Math.Max(y0, y1));
        }
    }

    /// <summary>The highest point of the dashboard between two places, without the receiver.</summary>
    public double Highest(double left, double right)
    {
        var y = Math.Min(Dashboard(left, false), Dashboard(right, false));
        for (var i = 0; i < _box; i++)
        {
            var (x0, y0, x1, y1) = _edges[i];
            if (x0 > left && x0 < right) y = Math.Min(y, y0);
            if (x1 > left && x1 < right) y = Math.Min(y, y1);
        }
        return y;
    }

    /// <summary>Edge of a frame beside the middle window at this height, px from the left.</summary>
    /// <param name="side">−1 = the left frame, 1 = the right one.</param>
    /// <param name="inner">Its edge towards the middle window, or that towards the window beside it.</param>
    /// <param name="y">Px from the upper edge of the picture.</param>
    public double Frame(int side, bool inner, double y)
    {
        var (lowX, lowY) = Flat(Turned(Mirrored(inner ? InnerLow : OuterLow, side)));
        var (highX, highY) = Flat(Turned(Mirrored(inner ? InnerHigh : OuterHigh, side)));
        return lowX + (highX - lowX) * (y - lowY) / (highY - lowY);
    }

    /// <summary>Upper edge of the middle window, px from the upper edge of the picture; negative if it is outside.</summary>
    public double Top => Turned(Roof) is { Z: < -Near } p ? Flat(p).Y : double.NegativeInfinity;

    /// <summary>Middle of the lower edge of the middle window, px from the left; NaN behind the camera.</summary>
    public double Middle
    {
        get
        {
            var p = Turned(new DVec3(0, Right[0].Y, Right[0].Z));
            return p.Z > -Near ? double.NaN : Flat(p).X;
        }
    }
}
