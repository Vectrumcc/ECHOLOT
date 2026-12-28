using Godot;

namespace Echolot.Game.Ui;

/// <summary>Anything that can be chosen with the keys and pressed.</summary>
public interface IPress
{
    /// <summary>The keys would press this one now.</summary>
    bool Marked { get; set; }
    bool Disabled { get; }
    void Press();
}

/// <summary>What a thing to press has in common with others: mouse, keys and sounds. A subclass draws it.</summary>
public abstract partial class PressControl : Control, IPress
{
    private readonly Tap _tap;
    private bool _marked, _disabled, _hovered;

    protected PressControl()
    {
        _tap = new Tap(this, Press);
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        MouseEntered += () => Hover(true);
        MouseExited += () => Hover(false);
    }

    /// <summary>It has been pressed.</summary>
    protected abstract void Go();

    protected Metrics M { get; set; }
    /// <summary>The mouse is over it, or a finger on it.</summary>
    protected bool Hovered => _tap.Down || (_hovered && !Tap.ByFinger);

    public bool Marked
    {
        get => _marked;
        set
        {
            if (value == _marked) return;
            if (value && !_disabled && !Tap.ByFinger) GameUi.SoundOf(this)?.UiMove();
            _marked = value;
            QueueRedraw();
        }
    }

    public bool Disabled
    {
        get => _disabled;
        set
        {
            if (value == _disabled) return;
            _disabled = value;
            MouseDefaultCursorShape = value ? CursorShape.Arrow : CursorShape.PointingHand;
            QueueRedraw();
        }
    }

    private void Hover(bool on)
    {
        _hovered = on;
        QueueRedraw();
        if (on && !_disabled && !_marked && !Tap.ByFinger) GameUi.SoundOf(this)?.UiMove();
    }

    public void Press()
    {
        if (_disabled) return;
        GameUi.SoundOf(this)?.UiSelect();
        Go();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (_tap.Take(e) || e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) return;
        AcceptEvent();
        Press();
    }

    /// <summary>The frame around whatever the keys are on.</summary>
    protected void DrawMark()
    {
        if (_marked && !Tap.ByFinger) Pen.Frame(this, new Rect2(Vector2.Zero, Size).Grow(Mathf.Round(0.3f * M.Rem)), Style.Sig, M.Line);
    }
}

/// <summary>A switch with its text (.tgl in src/crew/ui/crew.css).</summary>
public sealed partial class ToggleButton : PressControl
{
    private readonly string _label;
    private readonly Action<bool> _change;
    private Letters _text = null!;
    private bool _on;

    public ToggleButton(string label, Action<bool> change) => (_label, _change) = (label, change);

    internal string Label => _label;
    protected override void Go() => _change(!_on);

    public bool On
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            QueueRedraw();
        }
    }

    public void Fit(in Metrics m)
    {
        M = m;
        _text = new Letters(Style.Text, m.Font(1));
        Size = m.Reach(new Vector2(2.8f * m.Rem + _text.Width(_label), 1.45f * m.Rem).Round());
        QueueRedraw();
    }

    public override void _Draw()
    {
        var r = M.Rem;
        var box = new Rect2(0, Mathf.Round((Size.Y - 1.1f * r) / 2), Mathf.Round(2.1f * r), Mathf.Round(1.1f * r));
        var ink = _on ? Style.Ink : Style.Dim;
        Pen.Frame(this, box, ink, M.Line);
        DrawRect(new Rect2(Mathf.Round((_on ? 1.16f : 0.18f) * r), Mathf.Round(Size.Y / 2 - 0.34f * r), Mathf.Round(0.68f * r), Mathf.Round(0.68f * r)), ink);
        Pen.Text(this, _text, 2.8f * r, _text.Baseline(0, Size.Y), _label, Hovered || Marked || M.Touch ? Style.Ink : Style.Dim, Halo.None);
        DrawMark();
    }
}
