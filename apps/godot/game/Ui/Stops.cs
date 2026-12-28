using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>Something in a page the keys can be on. Up and down lead from one to the next.</summary>
public interface IStop
{
    /// <summary>The keys have come here, or gone again.</summary>
    void Mark(bool on);
    /// <summary>Left, right, Enter, Space, Home, End. False = nothing here for this key; to the left that leads out of the page.</summary>
    bool Key(string code);
    /// <summary>A held button of the gamepad goes on to the left and right.</summary>
    bool Repeats => false;
}

/// <summary>A few values side by side, one of which is chosen.</summary>
public sealed partial class SegmentRow : Control, IStop
{
    private readonly List<UiButton> _buttons = [];
    private readonly Action<int> _choose;
    private int _checked, _marked = -1;

    public SegmentRow(IReadOnlyList<string> labels, int current, Action<int> choose)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _choose = choose;
        _checked = current;
        for (var i = 0; i < labels.Count; i++)
        {
            var index = i;
            var button = new UiButton(UiButton.Look.Segment, labels[i], () => Choose(index)) { Checked = i == current };
            _buttons.Add(button);
            AddChild(button);
        }
    }

    private void Choose(int index)
    {
        if (index == _checked) return;
        Show(index);
        _choose(index);
    }

    /// <summary>Another value has been chosen elsewhere.</summary>
    public void Show(int index)
    {
        _buttons[_checked].Checked = false;
        _buttons[index].Checked = true;
        _checked = index;
    }

    public void Fit(in Metrics m, float width)
    {
        var x = 0f;
        // Fingers need room between them.
        var gap = m.Touch ? m.Gap : -m.Line;
        for (var i = 0; i < _buttons.Count; i++)
        {
            if (m.Touch)
            {
                var each = Mathf.Floor((width - (_buttons.Count - 1) * gap) / _buttons.Count);
                _buttons[i].Fit(m, each);
                _buttons[i].Position = new Vector2(i * (each + gap), 0);
                continue;
            }
            // Neighbours share their border.
            var right = Mathf.Round(width * (i + 1) / _buttons.Count);
            _buttons[i].Fit(m, right - x);
            _buttons[i].Position = new Vector2(x, 0);
            x = right + gap;
        }
        Size = new Vector2(width, _buttons[0].Size.Y);
    }

    public void Mark(bool on) => MarkAt(on ? _checked : -1);

    private void MarkAt(int index)
    {
        _marked = index;
        for (var i = 0; i < _buttons.Count; i++)
        {
            _buttons[i].Marked = i == index;
            // The frame around the marked one lies above its neighbours.
            _buttons[i].ZIndex = i == index ? 1 : 0;
        }
    }

    public bool Key(string code)
    {
        switch (code)
        {
            case "ArrowRight" or "ArrowLeft":
                var next = _marked + (code == "ArrowRight" ? 1 : -1);
                if (next < 0) return false;
                if (next < _buttons.Count) MarkAt(next);
                return true;
            case "Enter" or "NumpadEnter" or "Space":
                if (_marked >= 0) _buttons[_marked].Press();
                return true;
            default:
                return false;
        }
    }
}

/// <summary>A slider with its value beside it (.rng in src/ui/style.css).</summary>
public sealed partial class Slider : Control, IStop
{
    private readonly RangeRow _row;
    private Metrics _m;
    private Letters _mono = null!;
    private float _track;
    private bool _marked, _hover, _held, _pulled;
    private ScrollArea? _area;

    public Slider(RangeRow row)
    {
        _row = row;
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        MouseEntered += () => Hover(true);
        MouseExited += () => Hover(false);
    }

    public bool Repeats => true;
    /// <summary>The value follows the slider at once instead of ending at the right edge (photo mode).</summary>
    public bool ValueBeside { get; init; }
    /// <summary>With fingers the values of the photo mode stand above the end of the slider, beside its name.</summary>
    private bool ValueAbove => ValueBeside && _m.Touch;

    /// <param name="track">Width of the slider itself; the value stands at the right end of width.</param>
    public void Fit(in Metrics m, float track, float width, float size = 0.92f)
    {
        _m = m;
        _track = Mathf.Round(track);
        _mono = new Letters(Style.Mono, m.Font(size));
        Size = m.Reach(new Vector2(width, 1.6f * m.Rem).Round());
        QueueRedraw();
    }

    private float ThumbWidth => (_m.Touch ? 1.1f : 0.8f) * _m.Rem;

    private void Hover(bool on)
    {
        if (on && !_marked && !Tap.ByFinger) GameUi.SoundOf(this)?.UiMove();
        _hover = on;
        QueueRedraw();
    }

    public void Mark(bool on)
    {
        if (on && !_marked && !Tap.ByFinger) GameUi.SoundOf(this)?.UiMove();
        _marked = on;
        QueueRedraw();
    }

    public bool Key(string code)
    {
        switch (code)
        {
            case "ArrowRight": _row.Move(1); break;
            case "ArrowLeft": _row.Move(-1); break;
            case "Home": _row.Put(_row.Min); break;
            case "End": _row.Put(_row.Max); break;
            case "Enter" or "NumpadEnter" or "Space": return true;
            default: return false;
        }
        QueueRedraw();
        return true;
    }

    /// <summary>To the side the finger moves the slider, up and down the page. A tap puts it there.</summary>
    private void Finger(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } button:
                _area = ScrollArea.Around(this);
                _area?.FingerDown();
                _pulled = false;
                _held = _area is not { Caught: true } && button.Position.X <= _track + ThumbWidth;
                QueueRedraw();
                break;
            case InputEventMouseMotion motion:
                _area?.FingerMove(motion.Relative);
                if (_area is { Dragging: true } && _held)
                {
                    _held = false;
                    QueueRedraw();
                }
                if (!_held) break;
                _pulled |= _area is null or { Aside: true };
                if (_pulled) Pull(motion.Position.X);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                _area?.FingerUp();
                _area = null;
                if (!_held) break;
                _held = false;
                Pull(button.Position.X);
                GameUi.SoundOf(this)?.UiSelect();
                break;
        }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (Tap.Of(e))
        {
            AcceptEvent();
            Finger(e);
            return;
        }
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                if (_held && !button.Pressed) GameUi.SoundOf(this)?.UiSelect();
                _held = button.Pressed && button.Position.X <= _track;
                if (_held) Pull(button.Position.X);
                AcceptEvent();
                break;
            case InputEventMouseMotion motion when _held:
                Pull(motion.Position.X);
                AcceptEvent();
                break;
        }
    }

    private void Pull(float x)
    {
        var share = (x - ThumbWidth / 2) / Mathf.Max(1, _track - ThumbWidth);
        _row.Put(_row.Min + Mathf.Clamp(share, 0, 1) * (_row.Max - _row.Min));
        QueueRedraw();
    }

    private readonly Vector2[] _thumb = new Vector2[5];

    public override void _Draw()
    {
        float r = _m.Rem, high = _m.Touch ? 1.375f * r : r, y = Mathf.Round(Size.Y / 2), share = (float)_row.Share;
        DrawRect(new Rect2(0, y, _track, _m.Line), Style.Faint);
        var bar = Mathf.Max(1, Mathf.Round(0.125f * r));
        DrawRect(new Rect2(0, y - Mathf.Floor(bar / 2), share * _track, bar), Style.Ink);
        float x = share * (_track - ThumbWidth), top = y - 0.575f * high;
        (_thumb[0], _thumb[1], _thumb[2], _thumb[3], _thumb[4]) = (new Vector2(x, top), new Vector2(x + ThumbWidth, top), new Vector2(x + ThumbWidth, top + 0.63f * high), new Vector2(x + ThumbWidth / 2, top + 1.15f * high), new Vector2(x, top + 0.63f * high));
        Pen.Shape(this, _thumb, _held || (!Tap.ByFinger && (_marked || _hover)) ? Style.Sig : Style.Ink);
        var text = _row.Show(_row.Get());
        if (ValueAbove) Pen.Number(this, _mono, _track - Pen.NumberWidth(_mono, text), _mono.Baseline(-1.45f * r, 1.45f * r), text, Style.Ink, Halo.None);
        else Pen.Number(this, _mono, ValueBeside ? _track + 0.8f * r : Size.X - Pen.NumberWidth(_mono, text), _mono.Baseline(0, Size.Y), text, Style.Ink, Halo.None);
    }
}

/// <summary>Buttons side by side, in a new line where there is no room.</summary>
public sealed partial class ButtonRow : Control, IStop
{
    private readonly IReadOnlyList<UiButton> _buttons;
    private int _marked = -1;

    public ButtonRow(IReadOnlyList<UiButton> buttons)
    {
        _buttons = buttons;
        MouseFilter = MouseFilterEnum.Ignore;
        foreach (var b in buttons) AddChild(b);
    }

    public void Fit(in Metrics m, float width)
    {
        float x = 0, y = 0, gap = Mathf.Max(0.8f * m.Rem, m.Gap);
        foreach (var b in _buttons)
        {
            b.Fit(m);
            if (x > 0 && x + b.Size.X > width)
            {
                x = 0;
                y += b.Size.Y + gap;
            }
            b.Position = new Vector2(x, y).Round();
            x += b.Size.X + gap;
        }
        Size = new Vector2(width, y + _buttons[0].Size.Y);
    }

    public void Mark(bool on) => MarkAt(on ? 0 : -1);

    private void MarkAt(int index)
    {
        _marked = index;
        for (var i = 0; i < _buttons.Count; i++) _buttons[i].Marked = i == index;
    }

    public bool Key(string code)
    {
        switch (code)
        {
            case "ArrowRight":
                MarkAt(Math.Min(_buttons.Count - 1, _marked + 1));
                return true;
            case "ArrowLeft":
                if (_marked <= 0) return false;
                MarkAt(_marked - 1);
                return true;
            case "Enter" or "NumpadEnter" or "Space":
                if (_marked >= 0) _buttons[_marked].Press();
                return true;
            default:
                return false;
        }
    }
}
