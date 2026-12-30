using Echolot.Core.Maths;

namespace Echolot.Core.Ui;

/// <summary>
/// In the cockpit with integrated displays nothing flat stands in the corners, but the dashboard is there: a marker below its edge is held at that
/// edge. It follows the head, because markers do too. What does stand in the picture is measured by the Godot side, and markers keep clear
/// of it.
/// </summary>
public sealed partial class Markers
{
    /// <summary>The dashboard in the picture of now. Null = there is none, and the displays are flat.</summary>
    public Windscreen? Cabin { get; set; }
    /// <summary>With <see cref="Cabin"/>: everything else that stands in the picture, px from its middle.</summary>
    public List<Area> Standing { get; } = [];

    private readonly List<Area> _around = [];

    /// <summary>Where the dashboard begins below this place; both from the middle of the picture, in px.</summary>
    public double Dashboard(double x) => Cabin is { } cabin ? cabin.Dashboard(x + _width / 2) - _height / 2 : double.PositiveInfinity;

    /// <summary>Something of the interface stands here; from the middle of the picture, in px.</summary>
    public bool Stands(in Area mine)
    {
        foreach (var other in Standing) if (mine.Meets(other)) return true;
        return false;
    }

    /// <summary>Names of a crew, and everything else that a label must not cover.</summary>
    private List<Area> Around()
    {
        _around.Clear();
        _around.AddRange(Names);
        _around.AddRange(Standing);
        return _around;
    }

    /// <summary>In the picture a point that lies below a text shines through it, faintly enough that both can be read.</summary>
    private bool Behind(MarkerView v)
    {
        double x = v.X - _width / 2, y = v.Y - _height / 2, r = _rem * 0.4;
        return Stands(new Area(x - r, x + r, y - v.Up - 3 * _rem, y + r));
    }

    private void PutCabin(MarkerView v, double x, double y, double opacity, bool edge, bool inFront, bool mute)
    {
        double w = _width, h = _height, r = _rem, mx = r * 2.2, my = r * 2.4, toX = x, toY = y;
        // Where it was held in the last frame; from there it glides.
        (v.HeldX, v.HeldY) = v.Edge != MarkerEdge.None && v.Opacity > 0 ? (v.X, v.Y) : (double.NaN, double.NaN);
        var side = MarkerEdge.None;
        if (edge && (!inFront || Math.Abs(x) > w / 2 - mx || Math.Abs(y) > h / 2 - my))
        {
            var k = Math.Min((w / 2 - mx) / Math.Max(1e-6, Math.Abs(x)), (h / 2 - my) / Math.Max(1e-6, Math.Abs(y)));
            v.Turn = Math.Atan2(y, x);
            x *= k;
            y *= k;
            side = Math.Abs(x) >= w / 2 - mx - 2 ? x > 0 ? MarkerEdge.Right : MarkerEdge.Left : y > 0 ? MarkerEdge.Bottom : MarkerEdge.Top;
        }
        var low = Dashboard(x);
        // With the head far down the edge is so high that nothing can stand above it any more: then the edges of the picture hold a marker.
        if (edge && low < Highest(v)) low = double.PositiveInfinity;
        if (side == MarkerEdge.None && inFront)
        {
            // What is not held disappears behind the dashboard.
            if (!edge) opacity *= MathX.Saturate((low - y) / (0.5 * r));
            else if (y > low) side = MarkerEdge.Bottom;
        }
        if (side != MarkerEdge.None && y > low - r)
        {
            y = low - r;
            v.Turn = Math.Atan2(toY - y, toX - x);
            if (side == MarkerEdge.Top) side = MarkerEdge.Bottom;
        }
        (v.ToX, v.ToY) = (toX, toY);
        v.Veiled = false;
        v.Edge = side;
        v.X = x + w / 2;
        v.Y = y + h / 2;
        v.Quiet = mute;
        // It stands in front of bright ground or clouds there, and not at the edge of the picture.
        if (side != MarkerEdge.None && v.Target && opacity > 0) opacity = Math.Max(opacity, 0.8);
        v.Opacity = MathX.Round(opacity * 20) / 20;
    }

    /// <summary>
    /// When every marker has its place: those that are held stand one beside the other, clear of the texts, goals first; in the picture a label that would
    /// lie on something is left out.
    /// </summary>
    private void SettleCabin()
    {
        foreach (var v in _views)
        {
            if (v.Edge != MarkerEdge.None || v.Opacity <= 0 || v.Kind == "gauge") continue;
            v.Veiled = v.Kind != "body" && !v.Below && Behind(v);
            if (!v.Quiet) v.Quiet = Stands(CabinLabel(v));
        }
        _put.Clear();
        _put.AddRange(Around());
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var v in _views)
            {
                if (v.Edge == MarkerEdge.None || v.Opacity <= 0 || (pass == 0) != (v.Kind is "goal" or "target")) continue;
                Hold(v);
            }
        }
    }

    private Area CabinLabel(MarkerView v)
    {
        double x = v.X - _width / 2, y = v.Y - _height / 2;
        if (!v.Below) return TouchLabel(v, v.Edge, x, y - v.Up);
        var above = TouchLabel(v, v.Edge, x, y);
        double h = above.Bottom - above.Top, top = y + 3.1 * _rem + v.Up;
        return above with { Top = top, Bottom = top + h };
    }

    /// <summary>
    /// Looks for the nearest free place for a marker at an edge: above the dashboard rather beside the texts than over them, because there it still points
    /// at what it means. If there is none, only its arrow stays.
    /// </summary>
    private void Hold(MarkerView v)
    {
        double r = _rem, half = _height / 2, x = v.X - _width / 2, y = v.Y - half, best = double.MaxValue;
        var along = v.Edge is MarkerEdge.Bottom or MarkerEdge.Top;
        if (along) Inside(v, ref x);
        double x0 = x, y0 = y = Math.Min(y, Low(v, x));
        for (var k = 0; k < 70 && k * 0.5 < best; k++)
        {
            // From the lower edge they go up, from the upper one down, at the sides to where it is nearer.
            var up = v.Edge switch { MarkerEdge.Bottom => -k, MarkerEdge.Top => k, _ => (k % 2 == 1 ? -1 : 1) * ((k + 1) / 2) };
            var at = y0 + up * 0.5 * r;
            if (k > 0 && (at < 2.4 * r - half || at > Low(v, x0))) continue;
            if (!Free(TouchLabel(v, v.Edge, x0, at))) continue;
            (best, x, y) = (k * 0.5, x0, at);
            break;
        }
        for (var k = 1; along && k < 80 && Sideways * ((k + 1) / 2) < best; k++)
        {
            var at = x0 + (k % 2 == 1 == x0 >= 0 ? 1 : -1) * ((k + 1) / 2) * r;
            var inside = at;
            Inside(v, ref inside);
            var height = v.Edge == MarkerEdge.Bottom ? Low(v, at) : y0;
            var far = Sideways * ((k + 1) / 2) + Math.Abs(height - y0) / r;
            if (far >= best || inside != at || !Free(TouchLabel(v, v.Edge, at, height))) continue;
            (best, x, y) = (far, at, height);
        }
        if (best == double.MaxValue) v.Quiet = true;
        else _put.Add(TouchLabel(v, v.Edge, x, y));
        if (v.Edge == MarkerEdge.Bottom) v.Turn = Math.Atan2(v.ToY - y, v.ToX - x);
        (x, y) = (x + _width / 2, y + half);
        if (!double.IsNaN(v.HeldX)) (x, y) = (v.HeldX + (x - v.HeldX) * 0.25, v.HeldY + (y - v.HeldY) * 0.25);
        (v.X, v.Y) = (x, y);
    }

    /// <summary>A line on which a marker with its name and distance just fits into the picture, px from its middle.</summary>
    private double Highest(MarkerView v)
    {
        var label = TouchLabel(v, MarkerEdge.Bottom, 0, 0);
        return Math.Max(2.4 * _rem, 0.4 * _rem - label.Top) + 1.8 * _rem - _height / 2;
    }

    /// <summary>One step to the side counts as so much of one upwards.</summary>
    private const double Sideways = 0.4;

    /// <summary>The lowest place for a marker that is held there: its label must not lie on the dashboard or on the receiver either.</summary>
    private double Low(MarkerView v, double x)
    {
        var label = TouchLabel(v, v.Edge, x, 0);
        var under = Math.Min(Dashboard(label.Left), Dashboard(label.Right)) - label.Bottom + (v.Edge == MarkerEdge.Bottom ? 1.6 * _rem : 0);
        var low = Math.Min(Dashboard(x) - _rem, under - 0.2 * _rem);
        var picture = _height / 2 - 2.4 * _rem;
        return low < Highest(v) - _rem ? picture : Math.Min(low, picture);
    }

    /// <summary>A centred label stays in the picture.</summary>
    private void Inside(MarkerView v, ref double x)
    {
        var label = TouchLabel(v, v.Edge, x, 0);
        var room = Math.Max(0, _width / 2 - (label.Right - label.Left) / 2 - 0.4 * _rem);
        x = Math.Clamp(x, -room, room);
    }
}
