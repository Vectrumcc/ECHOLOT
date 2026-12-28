using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// What a finger does on something to press: it lights up at once, acts when the finger is lifted on it, and lets go when the finger slides off or a page
/// begins to scroll. A mouse acts at once, as in the browser version.
/// </summary>
/// <remarks>Menus know only the first finger: the engine makes a mouse out of it.</remarks>
public sealed class Tap(Control on, Action press)
{
    /// <summary>What the finger is on.</summary>
    private static Tap? _held;
    private static bool _byFinger;

    private ScrollArea? _area;

    /// <summary>
    /// Fingers were used last: nothing is marked, because nobody chooses with keys, and nothing lights up under a mouse that is not there.
    /// </summary>
    public static bool ByFinger => _byFinger;

    /// <summary>Returns true when it has changed: then everything has to be drawn again.</summary>
    internal static bool Follow(bool byFinger)
    {
        if (_byFinger == byFinger) return false;
        _byFinger = byFinger;
        return true;
    }

    /// <summary>The engine has made this event out of a finger.</summary>
    public static bool Of(InputEvent e) => e.Device == InputEvent.DeviceIdEmulation;

    /// <summary>A finger is on it.</summary>
    public bool Down => _held == this;

    /// <summary>Deals with every event of the control. False = not one of a finger.</summary>
    public bool Take(InputEvent e)
    {
        if (!Of(e)) return false;
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }:
                on.AcceptEvent();
                LetGo();
                _area = ScrollArea.Around(on);
                _area?.FingerDown();
                // Whoever stops a running page wants nothing else.
                if (_area is { Caught: true }) break;
                _held = this;
                on.QueueRedraw();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } up:
                on.AcceptEvent();
                _area?.FingerUp();
                _area = null;
                var meant = Down && Holds(up.Position);
                if (Down) LetGo();
                if (meant) Press();
                break;
            case InputEventMouseMotion motion:
                on.AcceptEvent();
                _area?.FingerMove(motion.Relative);
                if (Down && (_area is { Dragging: true } || !Holds(motion.Position))) LetGo();
                break;
        }
        return true;
    }

    private void Press()
    {
        // Whoever presses something else has finished writing.
        var page = on is TextField ? null : Pane.Around(on);
        var field = page?.Field;
        press();
        if (field is not null && GodotObject.IsInstanceValid(page) && page!.Field == field) page.Leave();
    }

    private bool Holds(Vector2 at) => new Rect2(Vector2.Zero, on.Size).HasPoint(at);

    /// <summary>Whatever the finger is on is not meant any more.</summary>
    public static void LetGo()
    {
        var held = _held;
        _held = null;
        if (held is not null && GodotObject.IsInstanceValid(held.Control)) held.Control.QueueRedraw();
    }

    private Control Control => on;
}
