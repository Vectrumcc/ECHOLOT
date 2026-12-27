using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>A hand at the test bench: taps, slides and flicks with the events of a touchscreen.</summary>
internal sealed class Hand(UiBench bench)
{
    /// <summary>Taps the middle of something, as far as it can be seen.</summary>
    public void Tap(Control on)
    {
        Down(on);
        Lift();
    }

    public void Tap(Vector2 at, int finger = 0)
    {
        bench.Lab.Finger(finger, at);
        bench.Frames(1);
        Lift(finger);
    }

    public void Down(Control on, int finger = 0)
    {
        bench.Lab.Finger(finger, Middle(on));
        bench.Frames(1);
    }

    public void Lift(int finger = 0)
    {
        bench.Lab.Lift(finger);
        bench.Frames(1);
    }

    /// <summary>Moves a finger that is down in steps of one frame, 1/60 s each.</summary>
    public void Slide(Vector2 from, Vector2 to, int steps = 12, int finger = 0)
    {
        for (var i = 1; i <= steps; i++)
        {
            bench.Lab.Finger(finger, from.Lerp(to, i / (float)steps));
            bench.Frames(1, 1 / 60.0);
        }
    }

    /// <summary>From one place to another, and lifted there.</summary>
    /// <param name="rest">Frames the finger stays there before it is lifted: then nothing runs on.</param>
    public void Drag(Vector2 from, Vector2 to, int steps = 12, int rest = 12)
    {
        bench.Lab.Finger(0, from);
        bench.Frames(1, 1 / 60.0);
        Slide(from, to, steps);
        bench.Frames(rest, 1 / 60.0);
        bench.Lab.Lift(0);
        bench.Frames(1, 1 / 60.0);
    }

    /// <summary>The middle of the part of something that can be seen.</summary>
    public static Vector2 Middle(Control on) => Seen(on).GetCenter();

    public static Rect2 Seen(Control on)
    {
        var rect = on.GetGlobalRect();
        for (Node? node = on.GetParent(); node is not null; node = node.GetParent()) if (node is ScrollArea area) rect = rect.Intersection(area.GetGlobalRect());
        return rect;
    }

    /// <summary>Scrolls with the finger until something can be seen completely.</summary>
    public void Reach(Control on)
    {
        if (UiBench.AreaOf(on) is not { } area) return;
        var place = area.GetGlobalRect();
        for (var i = 0; i < 40; i++)
        {
            var rect = on.GetGlobalRect();
            // The lower end runs out softly.
            float over = place.Position.Y - rect.Position.Y, under = rect.End.Y - (place.End.Y - area.Soft);
            if (over <= 1 && under <= 1) return;
            var step = Mathf.Clamp(over > 1 ? over + 40 : -under - 40, -0.6f * place.Size.Y, 0.6f * place.Size.Y);
            // Beside the controls there is always room at the left edge.
            var from = new Vector2(place.Position.X + 0.5f * place.Size.X, place.GetCenter().Y - step / 2);
            Drag(from, from + new Vector2(0, step + Mathf.Sign(step) * 8 * bench.Ui.Metrics.Dp), 6);
        }
    }

    /// <summary>Everything of a kind that is part of the page now and can be seen.</summary>
    public static List<T> All<T>(Node root) where T : class
    {
        var all = new List<T>();
        Collect(root, all);
        return all;
    }

    private static void Collect<T>(Node node, List<T> into) where T : class
    {
        if (node.IsQueuedForDeletion() || node is CanvasItem { Visible: false }) return;
        if (node is T found) into.Add(found);
        foreach (var child in node.GetChildren()) Collect(child, into);
    }
}
