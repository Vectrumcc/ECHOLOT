using Echolot.Core.Maths;

namespace Echolot.Core.Ui;

/// <summary>
/// On a touchscreen the edge of the picture belongs to the thumbs and to the displays. A marker that lies outside of the picture stands at the free
/// place that is nearest to its direction, if need be further in; one inside the picture loses its label where something else is.
/// </summary>
public sealed partial class Markers
{
    /// <summary>Everything else on the screen, px from the middle of the picture. Null without a touchscreen.</summary>
    public List<Area>? Taken { get; set; }
    /// <summary>The part of the picture without camera hole and gesture bar, px from its middle.</summary>
    public Area Frame { get; set; }

    /// <summary>Where the labels in the picture stood in the last frame. Those at its edge keep away from them.</summary>
    private readonly List<Area> _labels = [];

    private void PutTouch(MarkerView v, double x, double y, double opacity, bool edge, bool inFront, bool mute)
    {
        double r = _rem, margin = r * 0.9;
        var f = new Area(Frame.Left + margin, Frame.Right - margin, Frame.Top + margin, Frame.Bottom - margin);
        var side = MarkerEdge.None;
        if (edge && (!inFront || x < f.Left || x > f.Right || y < f.Top || y > f.Bottom || Covered(new Area(x, x, y, y))))
        {
            v.Turn = Math.Atan2(y, x);
            var before = v.Edge != MarkerEdge.None && v.Opacity > 0;
            var (lastX, lastY) = (v.X - _width / 2, v.Y - _height / 2);
            side = Nearest(v, f, ref x, ref y);
            _put.Add(TouchLabel(v, side, x, y));
            if (before)
            {
                // It glides to its new place.
                x = lastX + (x - lastX) * 0.25;
                y = lastY + (y - lastY) * 0.25;
            }
        }
        // What stays where it is shines through a button only a little, also if it is only half below it.
        var point = r * 0.6;
        if (side == MarkerEdge.None && Covered(new Area(x - point, x + point, y - point, y + point))) opacity *= 0.25;
        v.Edge = side;
        v.X = x + _width / 2;
        v.Y = y + _height / 2;
        v.Quiet = mute || (side == MarkerEdge.None && !Readable(TouchLabel(v, side, x, y)));
        v.Opacity = MathX.Round(opacity * 20) / 20;
    }

    /// <summary>The label of a marker in the picture, where the other labels have pushed it.</summary>
    private Area Raised(MarkerView v)
    {
        var label = TouchLabel(v, v.Edge, v.X - _width / 2, v.Y - _height / 2);
        return label with { Top = label.Top - v.Up, Bottom = label.Bottom - v.Up };
    }

    /// <summary>
    /// When every marker has its place: what stands in the picture, for the next frame. A body in the sky steps back behind the names of the story.
    /// </summary>
    private void KeepLabels()
    {
        _labels.Clear();
        foreach (var v in _views)
        {
            if (v.Edge != MarkerEdge.None || v.Opacity <= 0 || v.Kind == "body") continue;
            if (!v.Quiet) _labels.Add(Raised(v));
            _labels.Add(Stem(v));
        }
        var story = _labels.Count;
        foreach (var v in _views)
        {
            if (v.Edge != MarkerEdge.None || v.Opacity <= 0 || v.Kind != "body") continue;
            var (ring, name) = (Stem(v), Raised(v));
            if (Behind(ring, story) || Behind(name, story))
            {
                v.Quiet = true;
                v.Opacity *= 0.25;
                continue;
            }
            _labels.Add(ring);
            if (!v.Quiet) _labels.Add(name);
        }
    }

    private bool Behind(in Area mine, int story)
    {
        for (var i = 0; i < story; i++) if (mine.Meets(_labels[i])) return true;
        return false;
    }

    /// <summary>The point of a marker in the picture with the line up to its label, or the ring around a body.</summary>
    private Area Stem(MarkerView v)
    {
        double x = v.X - _width / 2, y = v.Y - _height / 2, wide = v.Kind == "body" ? v.Radius : _rem * 0.5;
        return new Area(x - wide, x + wide, v.Kind == "body" ? y - wide : y - v.Up - 3.1 * _rem, y + wide);
    }

    private bool Labelled(in Area mine)
    {
        foreach (var other in _labels) if (mine.Meets(other)) return true;
        return false;
    }

    private bool Covered(in Area mine)
    {
        foreach (var other in Taken!) if (mine.Meets(other)) return true;
        return false;
    }

    /// <summary>Goes round the picture from the direction of the marker to both sides, and then the same further in.</summary>
    private MarkerEdge Nearest(MarkerView v, in Area f, ref double x, ref double y)
    {
        double r = _rem, best = double.MaxValue, step = r * 0.6;
        double bestX = 0, bestY = 0, dx = x, dy = y;
        var side = MarkerEdge.None;
        for (var ring = 0; ring < 8; ring++)
        {
            // Labels are wide and low.
            var a = new Area(f.Left + ring * 5 * r, f.Right - ring * 5 * r, f.Top + ring * 2 * r, f.Bottom - ring * 2 * r);
            var cost = ring * 5 * r;
            if (cost >= best || a.Right - a.Left < 4 * r || a.Bottom - a.Top < 2 * r) break;
            double w = a.Right - a.Left, h = a.Bottom - a.Top, start = Along(a, dx, dy);
            for (var k = 0; cost + k / 2 * step < best && k / 2 * step < w + h; k++)
            {
                var at = start + (k % 2 == 0 ? 1 : -1) * (k + 1) / 2 * step;
                var (px, py, on) = Point(a, at);
                if (!Fits(TouchLabel(v, on, px, py))) continue;
                (best, bestX, bestY, side) = (cost + (k + 1) / 2 * step, px, py, on);
                break;
            }
        }
        if (side == MarkerEdge.None)
        {
            // Everything is full: where it would be without the others.
            (bestX, bestY, side) = Point(f, Along(f, dx, dy));
        }
        (x, y) = (bestX, bestY);
        return side;
    }

    private bool Fits(in Area mine) =>
        Readable(mine) && Free(mine) && !Labelled(mine);

    /// <summary>Completely in the picture, and nothing else is there: half a name says nothing.</summary>
    private bool Readable(in Area mine) =>
        mine.Left >= Frame.Left && mine.Right <= Frame.Right && mine.Top >= Frame.Top && mine.Bottom <= Frame.Bottom && !Covered(mine);

    /// <summary>Way round the rectangle, clockwise from its upper left corner, to where a ray from its middle in this direction leaves it.</summary>
    private static double Along(in Area a, double dx, double dy)
    {
        double w = a.Right - a.Left, h = a.Bottom - a.Top, mx = (a.Left + a.Right) / 2, my = (a.Top + a.Bottom) / 2;
        if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9) dy = 1;
        var k = Math.Min(w / 2 / Math.Max(1e-9, Math.Abs(dx)), h / 2 / Math.Max(1e-9, Math.Abs(dy)));
        double x = mx + dx * k - a.Left, y = my + dy * k - a.Top;
        if (y <= 1e-6) return x;
        if (x >= w - 1e-6) return w + y;
        return y >= h - 1e-6 ? w + h + (w - x) : 2 * w + h + (h - y);
    }

    private static (double X, double Y, MarkerEdge Side) Point(in Area a, double at)
    {
        double w = a.Right - a.Left, h = a.Bottom - a.Top, round = 2 * (w + h);
        at = (at % round + round) % round;
        if (at < w) return (a.Left + at, a.Top, MarkerEdge.Top);
        if (at < w + h) return (a.Right, a.Top + at - w, MarkerEdge.Right);
        return at < 2 * w + h ? (a.Right - (at - w - h), a.Bottom, MarkerEdge.Bottom) : (a.Left, a.Bottom - (at - 2 * w - h), MarkerEdge.Left);
    }

    /// <summary>Roughly what arrow or point and label cover.</summary>
    internal Area TouchLabel(MarkerView v, MarkerEdge side, double x, double y)
    {
        double r = _rem, w = r * (0.6 + Math.Max(Math.Max(3, v.Name.Length * 0.54), v.Distance.Text.Length * 0.56));
        var h = v.Distance.Text.Length > 0 ? 2.35 * r : 1.25 * r;
        return side switch
        {
            MarkerEdge.Right => new Area(x - w - 1.2 * r, x + 0.6 * r, y - 1.2 * r, y - 1.2 * r + h + 0.1 * r),
            MarkerEdge.Left => new Area(x - 0.6 * r, x + w + 1.2 * r, y - 1.2 * r, y - 1.2 * r + h + 0.1 * r),
            MarkerEdge.Top => new Area(x - w / 2, x + w / 2, y - 0.6 * r, y + r + h),
            MarkerEdge.Bottom => new Area(x - w / 2, x + w / 2, y - r - h, y + 0.6 * r),
            _ when v.Kind == "body" => new Area(x + v.Radius + 0.5 * r, x + v.Radius + 0.5 * r + w, y - 0.7 * r, y - 0.7 * r + h),
            _ => new Area(x - w / 2, x + w / 2, y - 3.1 * r - h, y - 3.1 * r),
        };
    }
}
