using Echolot.Core;
using Echolot.Core.Ui;
using Echolot.Game.Dev;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// Writing with the keyboard on the glass: it comes with a tap on a line and not before, the line stays visible above it, it knows the text of the
/// line, and it goes when somebody does something else, closes it, or plugs in a real one.
/// </summary>
public sealed class Ui_Writing : Check
{
    private UiBench _bench = null!;
    private Hand _hand = null!;
    private string _where = "";
    private LabKeyboard Keys => _bench.Lab.Keyboard;
    private Shell Menu => (Shell)_bench.Ui.TopScreen!;
    private List<TextField> Fields => Hand.All<TextField>(Menu.Open!);

    protected override async Task Run()
    {
        var before = Loc.Lang;
        try
        {
            foreach (var (width, height, dpi) in UiBench.Phones)
            {
                Loc.Lang = Lang.De;
                _where = $"{width} × {height}";
                _bench = UiBench.Phone(Root, width, height, dpi, Cutout.Left);
                _hand = new Hand(_bench);
                Coming();
                Knowing();
                Going();
                Settings();
                Answered();
                _bench.Close();
                await NextFrame();
            }
        }
        finally
        {
            Loc.Lang = before;
        }
    }

    private void Good(bool condition, string text) => Expect(condition, $"{_where}: {text}");

    /// <summary>The page "Fly together", opened with a finger.</summary>
    private void Page()
    {
        Keys.Open = false;
        Keys.Shown.Clear();
        _bench.Lab.Set("togetherhub");
        _bench.Frames(20);
        _hand.Tap(Menu.EntryOf("crew"));
        _bench.Frames(20);
    }

    private void Pick(int field)
    {
        _hand.Reach(Fields[field]);
        _hand.Tap(Fields[field]);
        _bench.Frames(3);
    }

    private void Type(string text)
    {
        foreach (var c in text) Send(new InputEventKey { Unicode = c });
    }

    private void Send(InputEventKey key)
    {
        foreach (var down in (bool[])[true, false])
        {
            var e = (InputEventKey)key.Duplicate();
            e.Pressed = down;
            _bench.Lab.Send(e);
        }
        _bench.Frames(2);
    }

    /// <summary>The whole line lies above the keyboard and can be seen.</summary>
    private void Above(TextField field, string what)
    {
        var free = _bench.Ui.Metrics.Height * (1 - Keys.Share);
        var line = field.GetGlobalRect();
        Good(Hand.Seen(field).IsEqualApprox(line) && line.End.Y <= free, $"{what} at {line} is not visible above the keyboard at {free}");
    }

    private void Coming()
    {
        Page();
        Good(!Keys.Open && Menu.Field is null, "the keyboard comes before anybody has tapped a line");
        for (var i = 0; i < Fields.Count; i++)
        {
            Pick(i);
            Good(Keys.Open && Menu.Field == Fields[i], $"line {i + 1}: no keyboard after a tap");
            Above(Fields[i], $"line {i + 1}");
        }
        // Dragging the page is not a tap on the line it began on.
        Page();
        var at = Hand.Middle(Fields[0]);
        _hand.Drag(at, at - new Vector2(0, 40 * _bench.Ui.Metrics.Dp));
        Good(!Keys.Open, "the keyboard comes while the page is dragged");
    }

    private void Knowing()
    {
        Page();
        Pick(0);
        var times = Keys.Shown.Count;
        Type("Jo");
        Good(Fields[0].Input.Text == "Jo" && Keys.Shown.Count == times, "writing opens the keyboard again and again");
        Send(new InputEventKey { Keycode = Key.Backspace });
        Good(Fields[0].Input.Text == "J", "the keyboard cannot take a letter away");
        Pick(1);
        Type("kr-");
        Good(Fields[1].Input.Text == "KR" && Keys.Shown[^1] == "KR", $"a letter that a code does not have is still on the keyboard: \"{Keys.Shown[^1]}\"");
        Pick(0);
        Good(Keys.Shown[^1] == "J", $"back in the first line the keyboard knows \"{Keys.Shown[^1]}\"");
    }

    private void Going()
    {
        Page();
        var bottom = Hand.All<ScrollArea>(Menu.Open!)[0].Size.Y;
        // Enter ends the line.
        Pick(0);
        Type("Jo");
        Send(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter });
        Good(!Keys.Open && Menu.Field is null, "Enter does not close the keyboard");
        Good(Hand.All<ScrollArea>(Menu.Open!)[0].Size.Y == bottom, "the page keeps ending where the keyboard was");
        // A tap beside everything.
        Pick(0);
        var area = Hand.All<ScrollArea>(Menu.Open!)[0].GetGlobalRect();
        _hand.Tap(new Vector2(area.Position.X + 0.8f * area.Size.X, Fields[0].GetGlobalRect().End.Y + 3 * _bench.Ui.Metrics.Dp));
        _bench.Frames(3);
        Good(!Keys.Open, "a tap beside the line does not close the keyboard");
        // The system closes it itself.
        Pick(0);
        Keys.Open = false;
        _bench.Frames(3);
        Good(Menu.Field is null && Menu.Open is not null, "the line is still marked after the keyboard was closed");
        Pick(0);
        Good(Keys.Open, "it does not come a second time");
        // The way back ends writing first, then it closes the page.
        _bench.Ui.GoBack();
        _bench.Frames(3);
        Good(!Keys.Open && Menu.Open is not null, "the gesture of the way back does not just close the keyboard");
        Pick(0);
        _hand.Tap(Menu.Way!);
        _bench.Frames(3);
        Good(!Keys.Open && Menu.Open is null, "the keyboard stays after the page has gone");
        // Somebody plugs in a keyboard and uses it.
        Page();
        Pick(0);
        Send(new InputEventKey { Keycode = Key.Down, PhysicalKeycode = Key.Down });
        Good(!Keys.Open, "with a real keyboard the one on the glass stays");
    }

    /// <summary>Whoever presses "Go aboard" sees what comes of it, although it stands below the buttons.</summary>
    private void Answered()
    {
        Page();
        Pick(0);
        Type("Jo");
        Pick(1);
        Type("AB3");
        var block = Hand.All<BoardingBlock>(Menu.Open!)[0];
        var open = Hand.All<UiButton>(block)[0];
        _hand.Reach(open);
        // A code that is too short is a mistake that needs no net.
        _bench.Ui.Boarding.Join();
        _bench.Frames(3);
        var (top, bottom) = block.Told;
        var from = block.GetGlobalRect().Position.Y;
        var seen = Hand.All<ScrollArea>(Menu.Open!)[0].GetGlobalRect();
        Good(bottom > top && from + top >= seen.Position.Y && from + bottom <= seen.End.Y, $"the message at {from + top}…{from + bottom} is not in {seen.Position.Y}…{seen.End.Y}");
    }

    /// <summary>In the settings there may be a line at the very end of a long page.</summary>
    private void Settings()
    {
        _bench.Lab.Set("settings");
        _bench.Frames(20);
        for (var i = 0; i < Fields.Count; i++)
        {
            Pick(i);
            Above(Fields[i], $"settings, line {i + 1}");
            Type("ab");
            Good(Fields[i].Input.Text.EndsWith("ab", StringComparison.Ordinal), "writing in the settings does nothing");
            Send(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter });
            Good(!Keys.Open, "Enter does not end a line of the settings");
        }
    }
}
