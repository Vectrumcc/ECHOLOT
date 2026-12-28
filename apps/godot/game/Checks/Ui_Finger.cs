using Echolot.Core;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// Menus with a finger: it presses when it is lifted and not when it comes down, dragging scrolls and presses nothing, a flick runs on, nothing stays
/// marked where a finger was, and from every page there is a way back that can be seen.
/// </summary>
public sealed class Ui_Finger : Check
{
    private UiBench _bench = null!;
    private Hand _hand = null!;
    private Shell Menu => (Shell)_bench.Ui.TopScreen!;
    private string _where = "";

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
                Entries();
                Lifting();
                Scrolling();
                Sliders();
                Pause();
                Device();
                await Map();
                _bench.Close();
                await NextFrame();
            }
            Desk();
        }
        finally
        {
            Loc.Lang = before;
        }
        await NextFrame();
    }

    private void Good(bool condition, string text) => Expect(condition, $"{_where}: {text}");

    private void Set(string state)
    {
        _bench.Lab.Set(state);
        _bench.Frames(20);
    }

    /// <summary>A laptop with a touchscreen: the open page follows from the finger to the mouse and back.</summary>
    private void Device()
    {
        var glass = _bench.Ui.Shape;
        foreach (var (id, finger, mouse) in ((string, string, string)[])[("settings", "Vibration", "Mausempfindlichkeit"), ("controls", "", "")])
        {
            Set("menu");
            _hand.Tap(Menu.EntryOf(id));
            foreach (var touch in (bool[])[true, false, true])
            {
                _bench.Ui.Shape = touch ? glass : _ => ScreenShape.None;
                _bench.Frames(30);
                Good(_bench.Ui.Metrics.Touch == touch, "the bench does not follow the device");
                if (Menu.Open is not { } page)
                {
                    Good(false, $"{id} closes with a change of the device");
                    break;
                }
                var labels = Hand.All<SettingBlock>(page).Select(b => b.Label).ToList();
                if (id == "settings") Good(labels.Contains(finger) == touch && labels.Contains(mouse) != touch, $"touch {touch}: the settings are those of the other device");
                else Good(Hand.All<KeysBlock>(page)[0].OfFingers == touch, $"touch {touch}: the page about the controls is that of the other device");
            }
            _bench.Ui.Shape = glass;
        }
    }

    /// <summary>Every entry of the main menu can be tapped and leads somewhere; every page has a way back.</summary>
    private void Entries()
    {
        foreach (var id in MenuTexts.Main(new SaveSummary("", "", false)).Select(e => e.Id))
        {
            Set("menu");
            var entry = Menu.EntryOf(id);
            Good(Hand.Seen(entry).IsEqualApprox(entry.GetGlobalRect()), $"{id} cannot be seen completely");
            Good(_bench.Ui.Metrics.Safe.Grow(1).Encloses(entry.GetGlobalRect()), $"{id} lies outside of the safe area");
            _hand.Tap(entry);
            if (id is "continue" or "quit")
            {
                _bench.Frames(150);
                Good(_bench.Lab.Asked.SequenceEqual([id]), $"{id} leads to {string.Join(' ', _bench.Lab.Asked)}");
                continue;
            }
            Good(Menu.Open is not null, $"{id} does not open a page");
            Good(!Hand.All<UiButton>(Menu).Exists(b => b.Lit), $"{id}: something stays marked after a tap");
            Good(Menu.Way is { Visible: true }, $"{id}: no way back");
            _hand.Tap(Menu.Way!);
            Good(Menu.Open is null, $"{id}: the way back does not lead back");
        }
    }

    private void Lifting()
    {
        Set("menu");
        var entry = Menu.EntryOf("settings");
        _hand.Down(entry);
        Good(Menu.Open is null, "a button acts when the finger comes down");
        Good(entry.Lit, "a finger on a button does not show");
        // Off the button, and back on it: it has been let go.
        var from = Hand.Middle(entry);
        _hand.Slide(from, from + new Vector2(0, 3 * entry.Size.Y));
        Good(!entry.Lit, "a button stays lit although the finger has slid off");
        _hand.Slide(from + new Vector2(0, 3 * entry.Size.Y), from);
        _hand.Lift();
        Good(Menu.Open is null, "a finger that slid off still presses");
        // A little trembling is allowed.
        _bench.Lab.Finger(0, from);
        _hand.Slide(from, from + new Vector2(3, 3) * _bench.Ui.Metrics.Dp, 3);
        _hand.Lift();
        Good(Menu.Open is not null, "a finger that trembles does not press");
        // The window loses the focus with a finger on a button.
        Set("menu");
        entry = Menu.EntryOf("settings");
        _hand.Down(entry);
        _bench.Ui.Notification((int)Node.NotificationWMWindowFocusOut);
        _hand.Lift();
        Good(Menu.Open is null && !entry.Lit, "a finger still counts after the window has lost the focus");
    }

    private void Scrolling()
    {
        Set("settings");
        var area = Hand.All<ScrollArea>(Menu.Open!)[0];
        var place = area.GetGlobalRect();
        Good(area.Range > 0, "the settings fit without scrolling");
        // Right over the controls: nothing may change its value.
        var settings = Values();
        foreach (var share in (float[])[0.2f, 0.4f, 0.6f, 0.8f])
        {
            area.At = 0;
            var from = new Vector2(place.Position.X + share * place.Size.X, place.End.Y - area.Soft - 10);
            _hand.Drag(from, from - new Vector2(0, 0.5f * place.Size.Y));
            var slop = 9 * _bench.Ui.Metrics.Dp;
            Good(area.At > 0 && Mathf.Abs(area.At - Mathf.Min(area.Range, 0.5f * place.Size.Y - slop)) < slop, $"dragging by {0.5f * place.Size.Y} scrolls by {area.At}");
        }
        Good(Values() == settings, "dragging has changed a setting");
        // A flick runs on, and a touch stops it.
        area.At = 0;
        var low = new Vector2(place.GetCenter().X, place.End.Y - area.Soft - 10);
        _hand.Drag(low, low - new Vector2(0, 0.4f * place.Size.Y), 5, 0);
        var at = area.At;
        _bench.Frames(4, 1 / 60.0);
        Good(area.At > at || at >= area.Range, "a flick does not run on");
        area.At = 0;
        _hand.Drag(low, low - new Vector2(0, 0.4f * place.Size.Y), 5, 0);
        _hand.Tap(place.GetCenter());
        at = area.At;
        _bench.Frames(10, 1 / 60.0);
        Good(area.At == at && Values() == settings, "a touch on a running page does not just stop it");
        Good(!Hand.All<UiButton>(Menu).Exists(b => b.Lit), "something is marked after scrolling");
    }

    private string Values()
    {
        var s = _bench.Lab.Game.Settings;
        return string.Join(' ', SettingsPage.Groups(s, () => { }).SelectMany(g => g.Rows).Select(r => r switch { RangeRow range => range.Get().ToString(System.Globalization.CultureInfo.InvariantCulture), ChoiceRow choice => choice.Get().ToString(System.Globalization.CultureInfo.InvariantCulture), _ => "" }));
    }

    /// <summary>To the side a finger moves a slider, a tap puts it there.</summary>
    private void Sliders()
    {
        Set("settings");
        var slider = Hand.All<Echolot.Game.Ui.Slider>(Menu.Open!)[0];
        _hand.Reach(slider);
        var before = Values();
        var rect = slider.GetGlobalRect();
        var middle = new Vector2(rect.Position.X + 0.3f * rect.Size.X, rect.GetCenter().Y);
        _hand.Drag(middle, middle + new Vector2(0.25f * rect.Size.X, 0));
        var dragged = Values();
        Good(dragged != before, "a slider does not follow the finger");
        _hand.Tap(new Vector2(rect.Position.X + 0.1f * rect.Size.X, middle.Y));
        Good(Values() != dragged, "a tap on a slider does nothing");
    }

    private void Pause()
    {
        foreach (var state in (string[])["pause", "crewpause"])
        foreach (var id in MenuTexts.Pause("flight", state == "crewpause").Select(e => e.Id))
        {
            Set(state);
            var entry = Menu.EntryOf(id);
            Good(Hand.Seen(entry).IsEqualApprox(entry.GetGlobalRect()) && _bench.Ui.Metrics.Safe.Grow(1).Encloses(entry.GetGlobalRect()), $"{state}: {id} cannot be seen completely");
            var menu = Menu;
            _hand.Tap(entry);
            Good(id is "resume" ? _bench.Ui.TopScreen is null : _bench.Ui.TopScreen != menu || menu.Open is not null, $"{state}: {id} does nothing");
        }
    }

    /// <summary>One finger turns the map and chooses nothing, two pull it apart, and the panel scrolls beside it.</summary>
    private async Task Map()
    {
        Set("mapfree");
        var screen = (MapScreen)_bench.Ui.TopScreen!;
        var map = screen.Map;
        map.Go("sun");
        await Drawn();
        var (safe, chosen, dp) = (_bench.Ui.Metrics.Safe, map.Selected, _bench.Ui.Metrics.Dp);
        var at = safe.Position + new Vector2(0.3f, 0.6f) * safe.Size;
        double yaw = map.Yaw, tilt = map.Tilt;
        _hand.Drag(at, at + new Vector2(90, 20) * dp);
        await Drawn();
        Good(Math.Abs(map.Yaw - yaw) > 0.3 && Math.Abs(map.Tilt - tilt) > 0.03 && map.Selected == chosen, "dragging does not turn the map, or chooses something");
        yaw = map.Yaw;
        // The second finger comes later; and the one that stays after it neither jumps nor taps.
        _bench.Lab.Finger(0, at);
        _hand.Slide(at, at + new Vector2(4, 0) * dp, 2);
        Good(map.Zoom == 1, "one finger zooms");
        var other = at + new Vector2(60, 0) * dp;
        _bench.Lab.Finger(1, other);
        _hand.Slide(other, other + new Vector2(56, 0) * dp, 12, 1);
        Good(Math.Abs(map.Zoom - 2) < 0.05, $"twice as far apart the fingers zoom by {map.Zoom}");
        _bench.Lab.Lift(1);
        _hand.Lift();
        await Drawn();
        Good(Math.Abs(map.Yaw - yaw) < 0.02 && map.Selected == chosen, "two fingers turn the map or choose something");
        // The panel keeps its fingers to itself.
        var panel = Hand.All<MapPanel>(screen)[0];
        var area = Hand.All<ScrollArea>(panel)[0];
        var from = area.GetGlobalRect().GetCenter();
        _hand.Drag(from, from - new Vector2(0, 60 * dp));
        await Drawn();
        Good((area.At > 0 || area.Range == 0) && Math.Abs(map.Yaw - yaw) < 0.02 && map.Selected == chosen, "a finger on the panel does not just scroll it");
        Good(_bench.Ui.TopScreen == screen, "the map has closed");
    }

    /// <summary>The map comes to rest, and is drawn once.</summary>
    private async Task Drawn()
    {
        _bench.Frames(60);
        await NextFrame(2);
    }

    /// <summary>Without a touchscreen a click acts at once, as it always has.</summary>
    private void Desk()
    {
        _where = "1280 × 720 without touch";
        _bench = new UiBench(Root, 1280, 720);
        Set("menu");
        var at = Hand.Middle(Menu.EntryOf("settings"));
        _bench.Lab.Send(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
        Good(Menu.Open is not null, "a click acts only when the button is let go");
        Good(Menu.Way is not { Visible: true }, "a way back for fingers is shown");
        _bench.Close();
    }
}
