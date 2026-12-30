using System.Globalization;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// The symbols of the touch controls, drawn with thin lines like everything else here. One for every action of <see cref="Core.Game.GameInput.Bindings"/>,
/// and some that belong to no action. Which one stands for an action on foot or in the capsule says <see cref="Core.Ui.TouchNames.Symbol"/>.
/// </summary>
public static class TouchGlyphs
{
    /// <summary>
    /// Paths on a field from −10 to 10, y down. M x y: begin, L x y: line to, Z: back to the beginning, O x y r: circle, D x y r: dot,
    /// A x y rx ry a b: part of an ellipse from a to b degrees, clockwise, 0 = right.
    /// </summary>
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["forward"] = "M-8 4 L0 -4 L8 4",
        ["back"] = "M-8 -4 L0 4 L8 -4",
        ["left"] = "M4 -8 L-4 0 L4 8",
        ["right"] = "M-4 -8 L4 0 L-4 8",
        ["up"] = "M0 9 L0 -9 M-7 -2 L0 -9 L7 -2",
        ["down"] = "M0 -9 L0 9 M-7 2 L0 9 L7 2",
        ["jump"] = "M-8 9 L8 9 M0 5 L0 -9 M-6 -3 L0 -9 L6 -3",
        ["rollLeft"] = "A0 1 8 8 -165 45 M-9.5 -6 L-7.7 -1 L-2.8 -2.9 M-5 4.5 L5 4.5 M0 4.5 L0 1",
        ["rollRight"] = "A0 1 8 8 135 345 M9.5 -6 L7.7 -1 L2.8 -2.9 M-5 4.5 L5 4.5 M0 4.5 L0 1",
        ["ping"] = "D-7 0 1.8 A-7 0 6 6 -50 50 A-7 0 11 11 -50 50 A-7 0 16 16 -34 34",
        ["boost"] = "M-7 -1 L0 -8 L7 -1 M-7 8 L0 1 L7 8",
        ["run"] = "M-8 -7 L-1 0 L-8 7 M1 -7 L8 0 L1 7",
        ["brake"] = "M-8 0 L8 0 M-6 -9 L0 -4 L6 -9 M-6 9 L0 4 L6 9",
        ["interact"] = "O0 0 8 D0 0 3",
        ["scan"] = "M-8 -4 L-8 -8 L-4 -8 M4 -8 L8 -8 L8 -4 M8 4 L8 8 L4 8 M-4 8 L-8 8 L-8 4 D0 0 1.8",
        ["gear"] = "M-9 -8 L9 -8 M0 -8 L0 7 M-7 -8 L0 0 M-5 8 L5 8 L3 6 L-3 6 Z",
        ["lights"] = "A-3 0 6 7 90 270 M-3 -7 L-3 7 M1 0 L9 0 M1 -5 L8 -8 M1 5 L8 8",
        ["view"] = "A0 7 11.5 13 -143 -37 A0 -7 11.5 13 37 143 O0 0 3",
        ["map"] = "D0 0 1.8 O0 0 5 O0 0 9 D6.4 -6.4 1.8",
        ["log"] = "M0 -5 L-9 -8 L-9 5 L0 8 L9 5 L9 -8 L0 -5 L0 8",
        ["autoland"] = "M-9 5 L-9 8 L9 8 L9 5 M0 -9 L0 -6 M0 -4 L0 3 M-5 -2 L0 3 L5 -2",
        ["cruise"] = "D-7.5 7 1.8 O6 -5 3.5 A6 7 13.5 12 -172 -112",
        ["horizon"] = "O0 0 8.5 M-8.5 0 L-3 0 L0 3 L3 0 L8.5 0",
        ["receiver"] = "M-9 0 L-6 0 L-3.5 -7 L-0.5 8 L2 -4 L4 2 L5.5 0 L9 0",
        ["photo"] = "M-9 -5 L-5 -5 L-3 -8 L3 -8 L5 -5 L9 -5 L9 7 L-9 7 Z O0 1 3.5",
        ["visor"] = "O0 0 8.5 M-6.5 -5.4 L-6.5 1 L-3.5 4 L3.5 4 L6.5 1 L6.5 -5.4 M-3 1 L2 -4",
        ["pause"] = "M-3.5 -8 L-3.5 8 M3.5 -8 L3.5 8",
        ["decouple"] = "M-1 -9 L4 6 L-1 3 L-6 6 Z M6 -4 L7 -4 M8.5 -4 L9.5 -4 M7 1 L8 1 M9 1 L10 1",
        ["help"] = "A0 -4 5 5 -180 60 M2.5 0.3 L0 2 L0 4.5 D0 8.3 1.3",
        ["skip"] = "M-7 -7 L1 0 L-7 7 M6 -7 L6 7",
        ["seat1"] = "O0 -5.5 3 M0 -2.5 L0 5 M-8 8.5 L-6 5 L6 5 L8 8.5 Z",
        ["seat2"] = "M-9 4 L-4 0 L6 0 L9 3 L6 6 L-6 6 Z M1 0 L1 -4 O1 -6 2",
        ["seat3"] = "M-9 -4 L-4 -7 L6 -7 L9 -4 L6 -1 L-6 -1 Z M0 -1 L0 3 O0 5 2",
        ["seat4"] = "M-9 1 L-5 -3 L3 -3 L4 0 L3 3 L-6 3 Z O7.5 0 2",
        ["mark"] = "M-5 9 L-5 -9 L8 -5 L-5 -0.5",
        ["phrase"] = "M-9 -8 L9 -8 L9 4 L0 4 L-5 8.5 L-5 4 L-9 4 Z M-5 -2 L5 -2",
        ["group"] = "O5 -5 3 A5 8 4.5 7 180 360 M-9 1 L-2 1 M-5 -2.5 L-1.5 1 L-5 4.5",
        ["lean"] = "O-4 -6 2.8 M-9 8 L-4 0 L2 4 M5 -4 L9 -4 L9 6 L5 6 Z",
        // ---------- Without an action of their own ----------
        ["more"] = "D-7 0 1.9 D0 0 1.9 D7 0 1.9",
        ["close"] = "M-7 -7 L7 7 M7 -7 L-7 7",
        ["look"] = "O0 0 3 M-4 -7 L0 -10 L4 -7 M-4 7 L0 10 L4 7 M-7 -4 L-10 0 L-7 4 M7 -4 L10 0 L7 4",
        ["stick"] = "O0 0 9 O0 0 3.4",
        ["lock"] = "M-6 -1 L6 -1 L6 8 L-6 8 Z A0 -1 4 7 180 360",
        ["power"] = "M3 -9 L-5 1 L0 1 L-3 9 L5 -1 L0 -1 Z",
        ["nearer"] = "O-1.5 -1.5 6.5 M3.2 3.2 L9 9 M-4.5 -1.5 L1.5 -1.5 M-1.5 -4.5 L-1.5 1.5",
        ["farther"] = "O-1.5 -1.5 6.5 M3.2 3.2 L9 9 M-4.5 -1.5 L1.5 -1.5",
    };

    /// <summary>A line through these points, or with a radius a dot at the only one.</summary>
    private readonly record struct Stroke(Vector2[] Points, float Dot);

    private static readonly Dictionary<string, Stroke[]> Strokes = Paths.ToDictionary(p => p.Key, p => Read(p.Value));
    private static readonly Vector2[] Placed = new Vector2[128];

    public static IReadOnlyCollection<string> Names => Paths.Keys;
    internal static string PathOf(string name) => Paths[name];

    /// <summary>Draws the symbol. Only called from _Draw.</summary>
    /// <param name="action">Name of the action, or another one of <see cref="Names"/>.</param>
    /// <param name="size">Side of the field it fills, px: about 0.45 of a button, the height of a line in a hint.</param>
    /// <param name="line">Width of its lines, px.</param>
    public static void Draw(CanvasItem on, string action, Vector2 middle, float size, Color color, float line)
    {
        var scale = size / 20;
        foreach (var stroke in Strokes[action])
        {
            if (stroke.Dot > 0)
            {
                on.DrawCircle(middle + stroke.Points[0] * scale, Mathf.Max(stroke.Dot * scale, 0.7f * line), color, true, -1, true);
                continue;
            }
            for (var i = 0; i < stroke.Points.Length; i++) Placed[i] = middle + stroke.Points[i] * scale;
            on.DrawPolyline(Placed.AsSpan(0, stroke.Points.Length), color, line, true);
        }
    }

    /// <summary>What the symbol fills of its field.</summary>
    internal static Rect2 Extent(string name)
    {
        Rect2? box = null;
        foreach (var stroke in Strokes[name])
        {
            foreach (var p in stroke.Points)
            {
                var part = new Rect2(p, Vector2.Zero).Grow(stroke.Dot);
                box = box?.Merge(part) ?? part;
            }
        }
        return box!.Value;
    }

    // ---------- Reading the paths ----------

    private static Stroke[] Read(string path)
    {
        var strokes = new List<Stroke>();
        var points = new List<Vector2>();
        var words = path.Split(' ');
        var at = 0;
        while (at < words.Length)
        {
            var kind = words[at][0];
            words[at] = words[at][1..];
            switch (kind)
            {
                case 'M':
                    End();
                    points.Add(Point());
                    break;
                case 'L':
                    points.Add(Point());
                    break;
                case 'Z':
                    // Past the first corner, so that it is closed there as well.
                    points.Add(points[0]);
                    points.Add(points[0].Lerp(points[1], 0.05f));
                    at++;
                    break;
                case 'O':
                {
                    End();
                    var middle = Point();
                    var radius = Number();
                    Arc(middle, new Vector2(radius, radius), 0, 370);
                    break;
                }
                case 'A':
                {
                    End();
                    var middle = Point();
                    var radius = Point();
                    var from = Number();
                    Arc(middle, radius, from, Number());
                    break;
                }
                case 'D':
                {
                    End();
                    var middle = Point();
                    strokes.Add(new Stroke([middle], Number()));
                    break;
                }
                default: throw new FormatException($"unknown stroke {kind} in {path}");
            }
        }
        End();
        return [.. strokes];

        float Number() => float.Parse(words[at++], CultureInfo.InvariantCulture);
        Vector2 Point() => new(Number(), Number());

        void Arc(Vector2 middle, Vector2 radius, float from, float to)
        {
            var steps = Mathf.CeilToInt(Mathf.Abs(to - from) / 10);
            for (var i = 0; i <= steps; i++)
            {
                var angle = Mathf.DegToRad(Mathf.Lerp(from, to, i / (float)steps));
                points.Add(middle + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
            }
        }

        void End()
        {
            if (points.Count > 0) strokes.Add(new Stroke([.. points], 0));
            points.Clear();
        }
    }
}
