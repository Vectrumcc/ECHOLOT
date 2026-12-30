using Echolot.Core.Maths;

namespace Echolot.Core.Ui;

/// <summary>
/// What somebody in the cabin has in front of them while the head is at rest: where the displays lie in the picture, and whether
/// they can be read there. All points are in the axes of the ship, seen from the eyes of the pilot.
/// </summary>
/// <param name="Width">Size of the window in px.</param>
/// <param name="Height">Size of the window in px.</param>
/// <param name="Fov">Field of view from top to bottom in degrees.</param>
/// <param name="Eye">Eyes of whoever looks; zero for the pilot.</param>
public readonly record struct CabinView(double Width, double Height, double Fov, DVec3 Eye)
{
    /// <summary>In the cockpit the head at rest looks down at the desk by this angle, rad (ShipView).</summary>
    public const double Nod = 0.09;

    /// <summary>So much of a display has to be in the picture.</summary>
    private const double Enough = 0.9;
    /// <summary>Lowest letters that can still be read, px.</summary>
    internal const double SmallestLetters = 6;
    /// <summary>Smallest letters that carry a message on displays 0 to 4 and on the receiver, in units of the page.</summary>
    private const double SmallText = 28, ReceiverText = 70;
    /// <summary>
    /// Displays that each seat of the cabin sees whole (CabinCrew.Seats): the pilot sits in front of the folding seats. Measured with the
    /// figure at the controls; more than a tenth hidden counts as not seen.
    /// </summary>
    private static readonly string[] Seen = ["012345", "25", "04", "5"];

    /// <summary>Which seat it is, 0 = the pilot's.</summary>
    public int Seat { get; init; }
    /// <summary>Lines of the 3D picture per line of the window: the displays are a part of it, and it can have fewer.</summary>
    public double Sharp { get; init; } = 1;

    // Upper left, upper right, lower right, lower left: the nodes screen_0 … screen_5 of ship/cockpit.glb.
    private static readonly DVec3[] All =
    [
        new(-0.392, -0.2468, -0.7509), new(-0.152, -0.2468, -0.7509), new(-0.152, -0.43099, -0.72501), new(-0.392, -0.43099, -0.72501),
        new(-0.12, -0.2468, -0.7509), new(0.12, -0.2468, -0.7509), new(0.12, -0.43099, -0.72501), new(-0.12, -0.43099, -0.72501),
        new(0.42869, -0.24075, -0.74391), new(0.65422, -0.24075, -0.66182), new(0.64589, -0.42515, -0.63894), new(0.42036, -0.42515, -0.72102),
        new(0.152, -0.2468, -0.7509), new(0.392, -0.2468, -0.7509), new(0.392, -0.43099, -0.72501), new(0.152, -0.43099, -0.72501),
        new(-0.65422, -0.24075, -0.66182), new(-0.42869, -0.24075, -0.74391), new(-0.42036, -0.42515, -0.72102), new(-0.64589, -0.42515, -0.63894),
        new(0.48268, -0.08945, -0.8938), new(0.58158, -0.08945, -0.82943), new(0.57863, -0.16325, -0.82489), new(0.47973, -0.16325, -0.88926),
    ];

    /// <summary>Corners of a display: upper left, upper right, lower right, lower left.</summary>
    public static ReadOnlySpan<DVec3> Corners(int display) => All.AsSpan(display * 4, 4);

    /// <summary>Place in the picture in px from the upper left corner; Z = depth in m, behind the eyes if it is not above 0.</summary>
    public DVec3 Project(in DVec3 point)
    {
        var p = point - Eye;
        double cos = Math.Cos(Nod), sin = Math.Sin(Nod);
        double up = p.Y * cos - p.Z * sin, depth = -(p.Y * sin + p.Z * cos);
        var k = Height / 2 / Math.Tan(Fov * Math.PI / 360) / Math.Max(1e-3, depth);
        return new DVec3(Width / 2 + p.X * k, Height / 2 - up * k, depth);
    }

    /// <summary>How much of a display is in the picture, 0…1.</summary>
    public double Share(int display)
    {
        Span<(double X, double Y)> a = stackalloc (double, double)[8], b = stackalloc (double, double)[8];
        var n = 0;
        foreach (var corner in Corners(display))
        {
            var p = Project(corner);
            if (p.Z < 0.05) return 0;
            a[n++] = (p.X, p.Y);
        }
        var whole = Area(a[..n]);
        n = Cut(a[..n], b, 1, 0, 0);
        n = Cut(b[..n], a, -1, 0, Width);
        n = Cut(a[..n], b, 0, 1, 0);
        n = Cut(b[..n], a, 0, -1, Height);
        return whole > 0 ? Area(a[..n]) / whole : 0;
    }

    /// <summary>Height of the smallest letters of a display, px of the 3D picture, if its page is so high in the window.</summary>
    internal double Letters(int display, double tall) => tall * Sharp / Game.CockpitPages.Size(display).Item2 * (display < 5 ? SmallText : ReceiverText);

    /// <summary>It is in the picture, nobody sits in front of it, and the letters on it are large enough.</summary>
    public bool Readable(int display)
    {
        if (!Seen[Seat].Contains((char)('0' + display)) || Share(display) < Enough) return false;
        var c = Corners(display);
        DVec3 a = Project(c[0]), b = Project(c[1]), d = Project(c[2]), e = Project(c[3]);
        return Letters(display, (Math.Abs(e.Y - a.Y) + Math.Abs(d.Y - b.Y)) / 2) >= SmallestLetters;
    }

    private static double Area(ReadOnlySpan<(double X, double Y)> p)
    {
        var sum = 0.0;
        for (var i = 0; i < p.Length; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Length]);
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) / 2;
    }

    /// <summary>Keeps the part of a shape where x·nx + y·ny + d is not negative; returns the number of its corners.</summary>
    private static int Cut(ReadOnlySpan<(double X, double Y)> shape, Span<(double X, double Y)> to, double nx, double ny, double d)
    {
        var n = 0;
        for (var i = 0; i < shape.Length; i++)
        {
            var (a, b) = (shape[i], shape[(i + 1) % shape.Length]);
            double da = a.X * nx + a.Y * ny + d, db = b.X * nx + b.Y * ny + d;
            if (da >= 0) to[n++] = a;
            if (da >= 0 == db >= 0) continue;
            var t = da / (da - db);
            to[n++] = (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }
        return n;
    }
}
