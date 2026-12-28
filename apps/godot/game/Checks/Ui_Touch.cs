using Echolot.Core.Game;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>What everything about touch stands on: a finger is a finger and no mouse, sizes follow the dpi, and the last device used decides.</summary>
public sealed class Ui_Touch : Check
{
    protected override async Task Run()
    {
        foreach (var (width, height, dpi) in UiBench.Phones)
        {
            var bench = UiBench.Phone(Root, width, height, dpi, Cutout.Left);
            Sizes(bench, dpi);
            bench.Close();
        }
        var phone = UiBench.Phone(Root, 2400, 1080, 420, Cutout.Right);
        NoMouse(phone);
        Devices(phone);
        Playing(phone);
        phone.Close();
        TurnedRound();
        Computer();
        Symbols();
        await NextFrame();
    }

    private void Sizes(UiBench bench, int dpi)
    {
        bench.Lab.Set("hud");
        bench.Frames(2);
        var m = bench.Ui.Metrics;
        Expect(m.Touch && m.Rem >= 12.5f * m.Dp && m.Font(0.1f) >= 12 * m.Dp, $"{bench.Size} at {dpi} dpi: 1 rem is {m.Rem / m.Dp} dp");
        Expect(m.Safe.Position.X == Mathf.Round(40 * m.Dp) && Mathf.IsEqualApprox(m.Safe.End.Y, m.Height - 24 * m.Dp) && m.Safe.End.X == m.Width, $"safe area {m.Safe}");
    }

    /// <summary>The first finger is also a mouse for the engine. The game must not hear of it.</summary>
    private void NoMouse(UiBench bench)
    {
        bench.Lab.Set("lone");
        bench.Ui.State.NeverAskForMouse = false;
        var input = bench.Lab.Game.Input;
        var middle = bench.Size / 2;
        // Without a display nothing can capture the mouse; as if it had been before the first touch.
        input.SetLocked(true);
        Expect(input.OnTouch, "on a phone touch is not the default from the first frame");
        bench.Lab.Finger(0, middle);
        Expect(!input.Pressed("scan") && input.Held("scan") == 0, "a finger scans like the left mouse button");
        bench.Lab.Finger(0, middle + new Vector2(80, 0));
        Expect(input.MouseDX == 0, "a finger moves the view like a mouse");
        Expect(input.Touch.Fingers == 1 && input.Active, "nobody notices the finger");
        bench.Lab.Lift(0);
        Expect(input.Locked, "a finger lets go of a mouse that is captured");
        input.SetLocked(false);
        bench.Frames(150);
        Expect(!bench.Ui.State.Prompts.Any(p => p.Id == "ui:maus"), "a click into the picture is asked for");
        bench.Ui.OpenPause();
        bench.Ui.Pop(bench.Ui.TopScreen!);
        Expect(!bench.Lab.MouseWanted && input.OnTouch, "closing a menu captures the mouse");
    }

    /// <summary>Events of the engine reach the controls, and every way in which a finger can end lets go of what it held.</summary>
    private void Playing(UiBench bench)
    {
        var lab = bench.Lab;
        lab.Set("aid");
        bench.Frames(3);
        var input = lab.Game.Input;
        var touch = bench.Ui.Touch;
        var dp = bench.Ui.Metrics.Dp;
        var rest = touch.Plan.StickRest;
        var thumb = new Vector2((float)rest.MiddleX, (float)rest.MiddleY);
        Vector2 On(string name)
        {
            foreach (var t in touch.Shown) if (t.Name == name) return new Vector2((float)t.Zone.MiddleX, (float)t.Zone.MiddleY);
            Expect(false, $"there is no button {name}");
            return default;
        }
        void Push()
        {
            lab.Finger(0, thumb);
            lab.Finger(0, thumb - new Vector2(0, 55 * dp));
            lab.Finger(1, On("up"));
            bench.Frames(2);
            Expect(input.Held("forward") > 0.9 && input.Held("up") == 1, $"two thumbs: forward {input.Held("forward")}, up {input.Held("up")}");
        }
        void Free(string why)
        {
            bench.Frames(2);
            Expect(input.Held("forward") == 0 && input.Held("up") == 0, $"{why}: forward {input.Held("forward")}, up {input.Held("up")} go on");
            lab.Lift(0);
            lab.Lift(1);
            bench.Frames(1);
        }
        Push();
        lab.Lift(0);
        lab.Lift(1);
        Free("lifted");
        Push();
        input.ReleaseAll();
        Free("the window has lost the focus");
        Push();
        bench.Ui.OpenPause();
        Free("the pause is open");
        bench.Ui.Pop(bench.Ui.TopScreen!);
        bench.Frames(2);
        // A gesture of the system takes the finger away: that is no tap.
        lab.Finger(0, On("pause"));
        lab.Send(new InputEventScreenTouch { Index = 0, Position = On("pause"), Pressed = false, Canceled = true });
        bench.Frames(2);
        Expect(!bench.Ui.MenuOpen, "a gesture of the system presses pause");
        lab.Lift(0);
        lab.Finger(0, On("pause"));
        lab.Lift(0);
        bench.Frames(2);
        Expect(bench.Ui.MenuOpen, "the button does not open the pause");
        bench.Ui.Pop(bench.Ui.TopScreen!);
        // A gamepad is plugged in: its hints instead of the buttons; the next finger brings them back.
        bench.Frames(2);
        input.PadPlugged(true);
        input.Pad.Connected = true;
        input.Pad.Axes[0] = 1;
        bench.Frames(2);
        Expect(input.OnPad && touch.Shown.Count == 0, "buttons for fingers stay while a gamepad is used");
        input.Pad.Axes[0] = 0;
        input.Pad.Connected = false;
        input.PadPlugged(false);
        lab.Finger(0, bench.Size / 2);
        lab.Lift(0);
        bench.Frames(3);
        Expect(input.OnTouch && touch.Shown.Count > 4, "a touch does not bring the buttons back");
    }

    /// <summary>Every action has a symbol of its own, and all of them have the same size.</summary>
    private void Symbols()
    {
        foreach (var action in GameInput.Bindings.Keys) Expect(TouchGlyphs.Names.Contains(action), $"no symbol for {action}");
        var seen = new HashSet<string>();
        foreach (var name in TouchGlyphs.Names)
        {
            Expect(seen.Add(TouchGlyphs.PathOf(name)), $"the symbol {name} is the same as another one");
            var box = TouchGlyphs.Extent(name);
            Expect(box.Position.X >= -10 && box.Position.Y >= -10 && box.End.X <= 10 && box.End.Y <= 10, $"{name} is drawn over the edge: {box}");
            Expect(Mathf.Max(box.Size.X, box.Size.Y) >= 14, $"{name} is smaller than the others: {box}");
        }
    }

    private void Devices(UiBench bench)
    {
        bench.Lab.Set("lone");
        var input = bench.Lab.Game.Input;
        bench.Lab.Keys("W");
        Expect(!input.OnTouch, "after a key touch is still the device in use");
        bench.Lab.Finger(0, bench.Size / 2);
        bench.Lab.Lift(0);
        Expect(input.OnTouch, "a touch does not bring touch back");
        bench.Lab.Send(new InputEventMouseMotion { Relative = new Vector2(9, 0), ScreenRelative = new Vector2(9, 0) });
        Expect(!input.OnTouch, "a real mouse is taken for a finger");
        bench.Frames(3);
        Expect(bench.Ui.Metrics.Touch, "a keyboard at a phone makes the letters small");
        bench.Lab.Set("lone");
        bench.Ui.State.NeverAskForMouse = false;
        bench.Lab.Keys("W");
        bench.Frames(150);
        Expect(!bench.Lab.Game.Input.OnTouch && !bench.Ui.State.Prompts.Any(p => p.Id == "ui:maus"), "a keyboard at a phone makes the game ask for a mouse");
    }

    private void TurnedRound()
    {
        var hole = Cutout.Left;
        var bench = new UiBench(Root, 2400, 1080, size => ScreenShape.Bench(size.X, size.Y, 420, hole));
        bench.Lab.Set("hud");
        bench.Frames(3);
        Expect(bench.Ui.Metrics.Safe.Position.X > 0, "no hole on the left");
        hole = Cutout.Right;
        bench.Frames(30);
        Expect(bench.Ui.Metrics.Safe.Position.X == 0 && bench.Ui.Metrics.Safe.End.X < 2400, "turning the phone round is not noticed");
        bench.Close();
    }

    /// <summary>Without a touchscreen nothing changes; a first finger on a laptop makes everything large enough for it.</summary>
    private void Computer()
    {
        var bench = new UiBench(Root, 1280, 720);
        bench.Lab.Set("hud");
        bench.Ui.State.NeverAskForMouse = false;
        bench.Frames(90);
        var m = bench.Ui.Metrics;
        Expect(!m.Touch && m.Rem == (float)HudLayout.Rem(1280, 720) && m.Edge == (float)HudLayout.Edge(1280, m.Rem), "sizes without touch have changed");
        Expect(m.Safe == new Rect2(0, 0, 1280, 720), $"safe area without touch is {m.Safe}");
        Expect(bench.Ui.State.Prompts.Any(p => p.Id == "ui:maus"), "without touch nobody asks for the mouse any more");
        bench.Ui.OpenPause();
        bench.Ui.Pop(bench.Ui.TopScreen!);
        Expect(bench.Lab.MouseWanted, "closing a menu does not capture the mouse");
        bench.Lab.Finger(0, new Vector2(100, 100));
        bench.Lab.Lift(0);
        bench.Frames(2);
        Expect(bench.Ui.Metrics.Rem >= m.Rem, $"a touch on a laptop makes everything smaller: {m.Rem} to {bench.Ui.Metrics.Rem} px");
        Expect(bench.Ui.Metrics.Touch, "a touch on a laptop is not followed by sizes for fingers");
        Expect(!bench.Ui.State.Prompts.Any(p => p.Id == "ui:maus"), "a click is still asked for after a touch");
        bench.Lab.Keys("W");
        bench.Frames(2);
        Expect(!bench.Ui.Metrics.Touch, "a key does not bring the sizes back");
        bench.Close();
    }
}
