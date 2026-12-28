using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// Several fingers at once while playing, with events as the engine sends them: steering, climbing and looking at the same time, a finger that slides off,
/// a button that disappears below it, a call that interrupts the game, the phone turned round, a gamepad plugged in. Whatever happens, nothing may stay
/// pressed. The rules themselves are tested without the engine in TouchControlsTests.
/// </summary>
public sealed class Ui_SeveralFingers : Check
{
    private UiBench _bench = null!;
    private Cutout _hole;
    private string _where = "";

    private GameCore G => _bench.Lab.Game;
    private GameInput In => G.Input;
    private TouchControls Controls => _bench.Ui.Touch;
    private float Dp => _bench.Ui.Metrics.Dp;

    protected override async Task Run()
    {
        var before = Loc.Lang;
        Loc.Lang = Lang.De;
        foreach (var (width, height, dpi) in UiBench.Phones)
        {
            _where = $"{width} × {height}";
            _hole = Cutout.Left;
            _bench = new UiBench(Root, width, height, size => ScreenShape.Bench(size.X, size.Y, dpi, _hole));
            Three();
            SlidesOff();
            Disappears();
            Interrupted();
            TurnedRound();
            Gamepad();
            InMenus();
            _bench.Close();
            await NextFrame();
        }
        Loc.Lang = before;
    }

    private void Good(bool condition, string text) => Expect(condition, $"{_where}: {text}");

    // ---------- Fingers ----------

    private void Fly()
    {
        _bench.Lab.Set("lone");
        _bench.Frames(3);
        Good(Controls.Playing && Controls.StickOn, "no stick while flying");
    }

    private Vector2 Middle(string name)
    {
        foreach (var t in Controls.Shown) if (t.Name == name) return new Vector2((float)t.Zone.MiddleX, (float)t.Zone.MiddleY);
        Good(false, $"no control {name}");
        return Vector2.Zero;
    }

    private Vector2 Rest => new((float)Controls.Plan.StickRest.MiddleX, (float)Controls.Plan.StickRest.MiddleY - 15 * Dp);
    /// <summary>A free part of the picture, beside its middle.</summary>
    private Vector2 Free => new(0.6f * _bench.Size.X, 0.36f * _bench.Size.Y);

    private void Down(int finger, Vector2 at)
    {
        _bench.Lab.Finger(finger, at);
        _bench.Frames(1);
    }

    private void Lift(params int[] fingers)
    {
        foreach (var finger in fingers) _bench.Lab.Lift(finger);
        _bench.Frames(1);
    }

    /// <summary>The first finger, which is a mouse for the engine as well, pushes the stick; the second climbs, the third turns the view.</summary>
    private void Grab()
    {
        Down(0, Rest);
        Down(0, Rest - new Vector2(0, 45 * Dp));
        Down(1, Middle("up"));
        Down(2, Free);
        Down(2, Free + new Vector2(60 * Dp, 0));
    }

    private bool Forward => In.Held("forward") > 0.3;
    private bool Climb => In.Held("up") > 0.5;
    /// <summary>What the next frame would turn the view by.</summary>
    private bool Turns
    {
        get
        {
            In.BeginFrame(1 / 30.0);
            var (x, y) = In.Look();
            In.EndFrame();
            return x != 0 || y != 0;
        }
    }
    private bool Nothing => !Forward && !Climb && !Turns && In.Held("back") + In.Held("left") + In.Held("right") + In.Held("interact") + In.Held("scan") == 0;

    // ---------- What can happen ----------

    private void Three()
    {
        Fly();
        Grab();
        Good(Forward && Climb && Turns, $"three fingers do not act at once: forward {Forward}, up {Climb}, view {Turns}");
        Lift(1);
        Good(Forward && !Climb && Turns, "lifting the second finger changes what the others do");
        Lift(0);
        Good(!Forward && !Climb && Turns, "lifting the first finger, which is also a mouse, changes what the others do");
        // The next one takes the stick again although another one is still down.
        Down(0, Rest);
        Down(0, Rest - new Vector2(0, 45 * Dp));
        Good(Forward && Turns, "the stick cannot be taken again while another finger is down");
        Lift(0, 2);
        Good(Nothing, "something stays pressed after all fingers are lifted");
        Good(In.Held("scan") == 0 && !In.Pressed("scan") && In.MouseDX == 0, "a finger counts as a mouse while playing");
    }

    private void SlidesOff()
    {
        Fly();
        _bench.Ui.State.Prompt("interact", "Klappe öffnen", new PromptOpts("F", 0.1));
        _bench.Frames(3);
        var at = Middle("prompt0");
        Down(0, Rest);
        Down(0, Rest - new Vector2(0, 45 * Dp));
        Down(1, at);
        Good(In.Held("interact") > 0.5, "a finger on a prompt does not hold its action");
        Down(1, at - new Vector2(0, 90 * Dp));
        Good(In.Held("interact") == 0 && Forward, "a finger that has slid off a prompt still holds it, or lets go of the stick");
        Down(1, at);
        Good(In.Held("interact") == 0, "a finger that comes back presses again");
        // Off the button for the pause: nothing opens.
        Down(2, Middle("pause"));
        Down(2, Free);
        Lift(0, 1, 2);
        Good(!_bench.Ui.MenuOpen && Nothing, "a finger that slid off the pause button opens the menu");
    }

    private void Disappears()
    {
        Fly();
        _bench.Ui.State.Prompt("interact", "Klappe öffnen", new PromptOpts("F", 0.1));
        _bench.Frames(3);
        Down(0, Middle("prompt0"));
        Down(1, Middle("up"));
        Good(In.Held("interact") > 0.5 && Climb, "two buttons cannot be held at once");
        _bench.Ui.State.Prompt("interact", null);
        _bench.Frames(2);
        Good(In.Held("interact") == 0 && Climb, "a button that has gone still holds its action, or takes the other one with it");
        _bench.Ui.State.Prompt("interact", "Einsteigen", new PromptOpts("F"));
        _bench.Frames(2);
        Good(In.Held("interact") == 0, "a finger that was there before presses a new button");
        Lift(0, 1);
        Good(Nothing, "something stays pressed after a button has disappeared");
    }

    /// <summary>A call: the window loses the focus with three fingers on the glass, and nobody tells when they are lifted.</summary>
    private void Interrupted()
    {
        Fly();
        Grab();
        Good(Forward && Climb && Turns, "three fingers do not act at once before the call");
        var up = Middle("up");
        ((Node)_bench.Lab).PropagateNotification((int)Node.NotificationWMWindowFocusOut);
        _bench.Frames(1);
        Good(Nothing && _bench.Ui.MenuOpen, "a call does not let go of everything and open the pause");
        ((Node)_bench.Lab).PropagateNotification((int)Node.NotificationWMWindowFocusIn);
        _bench.Frames(2);
        Good(_bench.Ui.MenuOpen, "after the call the game goes on by itself");
        // The fingers that were never lifted move on over the glass.
        Down(0, Rest - new Vector2(0, 50 * Dp));
        Down(1, up + new Vector2(2, 2));
        Good(Nothing, "old fingers steer behind the menu");
        Lift(0, 1, 2);
        _bench.Ui.Pop(_bench.Ui.TopScreen!);
        _bench.Frames(3);
        Good(Nothing && !_bench.Ui.MenuOpen, "after the call something is still pressed");
        Grab();
        Good(Forward && Climb && Turns, "after the call the fingers do not work any more");
        Lift(0, 1, 2);
    }

    private void TurnedRound()
    {
        Fly();
        Grab();
        var left = Controls.Plan.Safe;
        _hole = Cutout.Right;
        _bench.Frames(40);
        var right = Controls.Plan.Safe;
        Good(right.X < left.X && right.Right < left.Right, $"turning the phone round does not move the controls: {left}, {right}");
        Good(Nothing, "turning the phone round leaves something pressed");
        foreach (var t in Controls.Shown)
        {
            if (t.Kind == TouchKind.Text) continue;
            Good(t.Zone.X >= right.X - 1 && t.Zone.Right <= right.Right + 1, $"after turning the phone round {t.Name} lies outside of the safe area");
        }
        Lift(0, 1, 2);
        Grab();
        Good(Forward && Climb && Turns, "after turning the phone round the fingers do not work any more");
        Lift(0, 1, 2);
        Good(Nothing, "something stays pressed after turning the phone round");
        _hole = Cutout.Left;
        _bench.Frames(40);
    }

    /// <summary>The engine cannot be given a gamepad that does not exist, so this begins where InputBridge has noticed it.</summary>
    private void Gamepad()
    {
        Fly();
        Grab();
        In.Pad.Connected = true;
        In.PadPlugged(true);
        _bench.Frames(3);
        Good(!Controls.Playing && Controls.Shown.Count == 0, "with a gamepad the touch controls are still there");
        Good(Nothing, "plugging in a gamepad leaves something pressed");
        In.Pad.Axes[1] = -1;
        _bench.Frames(1);
        Good(Forward, "the gamepad does not steer");
        In.Pad.Axes[1] = 0;
        Lift(0, 1, 2);
        _bench.Frames(1);
        Good(Nothing && !_bench.Ui.MenuOpen, "lifting the old fingers does something");
        // The first touch brings them back and does nothing else.
        Down(0, Free);
        Lift(0);
        _bench.Frames(3);
        Good(Controls.Playing && Controls.Shown.Count > 0, "a touch does not bring the controls back while a gamepad is plugged in");
        In.Pad.Connected = false;
        In.PadPlugged(false);
        _bench.Frames(3);
        Grab();
        Good(Forward && Climb && Turns, "without the gamepad the fingers do not work any more");
        Lift(0, 1, 2);
    }

    /// <summary>In menus the first finger acts; more of them press nothing.</summary>
    private void InMenus()
    {
        _bench.Lab.Set("pause");
        _bench.Frames(20);
        var menu = (Shell)_bench.Ui.TopScreen!;
        var entry = menu.EntryOf("settings");
        Down(0, new Vector2(Free.X, 0.95f * _bench.Size.Y));
        Down(1, Hand.Middle(entry));
        Lift(1);
        Good(menu.Open is null && _bench.Ui.TopScreen == menu, "a second finger presses in a menu");
        Lift(0);
        Down(0, Hand.Middle(entry));
        Lift(0);
        Good(menu.Open is not null, "after two fingers a menu does not take one any more");
    }
}
