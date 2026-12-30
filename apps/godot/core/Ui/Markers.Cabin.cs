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
        v.Floor = low - y;
        v.Edge = side;
        v.X = x + w / 2;
        v.Y = y + h / 2;
        v.Quiet = mute;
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
            if (v.Edge == MarkerEdge.None && v.Opacity > 0 && !v.Quiet && v.Kind != "gauge") v.Quiet = Stands(CabinLabel(v));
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

    /// <summary>Looks for the nearest free height for a marker at an edge. If there is none, only its arrow stays.</summary>
    private void Hold(MarkerView v)
    {
        double r = _rem, half = _height / 2, x = v.X - _width / 2, y0 = v.Y - half, y = y0;
        if (v.Edge is MarkerEdge.Bottom or MarkerEdge.Top)
        {
            // Its label is centred and stays in the picture.
            var label = TouchLabel(v, v.Edge, x, y0);
            var room = Math.Max(0, _width / 2 - (label.Right - label.Left) / 2 - 0.4 * r);
            x = Math.Clamp(x, -room, room);
        }
        double low = Math.Min(Dashboard(x) - r, half - 2.4 * r), high = 2.4 * r - half;
        if (v.Edge == MarkerEdge.Bottom) (y0, y) = (Math.Min(y0, low), Math.Min(y0, low));
        // From the lower edge they go up, from the upper one down, at the sides to where it is nearer.
        var found = false;
        for (var k = 0; k < 70 && !found; k++)
        {
            y = v.Edge switch
            {
                MarkerEdge.Bottom => y0 - k * 0.5 * r,
                MarkerEdge.Top => y0 + k * 0.5 * r,
                _ => y0 + (k % 2 == 1 ? -1 : 1) * ((k + 1) / 2) * 0.5 * r,
            };
            found = (k == 0 || (y >= high && y <= low)) && Free(TouchLabel(v, v.Edge, x, y));
        }
        if (!found) (y, v.Quiet) = (y0, true);
        else _put.Add(TouchLabel(v, v.Edge, x, y));
        (x, y) = (x + _width / 2, y + half);
        if (!double.IsNaN(v.HeldX)) (x, y) = (v.HeldX + (x - v.HeldX) * 0.25, v.HeldY + (y - v.HeldY) * 0.25);
        (v.X, v.Y) = (x, y);
    }
}
