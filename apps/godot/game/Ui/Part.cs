using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// A piece of the interface that draws itself. It fades in within 0.35 s and is gone at once, as in the style sheet.
/// Nothing here runs by itself: GameUi calls Tick, and a part draws again only when something in it has changed.
/// </summary>
public abstract partial class Part : Control
{
    private bool _on;
    private float _alpha;

    /// <summary>Seconds until it is fully visible.</summary>
    protected virtual float FadeIn => 0.35f;
    /// <summary>Seconds that <see cref="Leave"/> takes.</summary>
    private const float FadeOut = 0.4f;
    protected Metrics M { get; private set; }
    /// <summary>Which part of a touchscreen belongs to what; empty without one.</summary>
    protected TouchPlan P { get; private set; }

    /// <summary>On a touchscreen: puts the buttons there in the place of keys. Null without one.</summary>
    internal static TouchText? Hints { get; set; }
    /// <summary>A text of the game as it reads here.</summary>
    internal static string Say(string text) => Hints?.Of(text) ?? text;

    protected Part()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    public bool On
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            var back = value && Leaving;
            Leaving = false;
            // Whoever comes back while going grows bright again from there.
            if (back) return;
            _alpha = 0;
            if (value) SelfFade(0);
            Visible = value;
        }
    }

    /// <summary>It is off and still fades out.</summary>
    protected bool Leaving { get; private set; }
    /// <summary>Something of it is to be seen.</summary>
    protected bool Seen => _on || Leaving;

    /// <summary>Off, but not in one frame: a display of the ship has it now. What it shows must not change any more.</summary>
    public void Leave()
    {
        if (!_on) return;
        _on = false;
        Leaving = true;
    }

    private void SelfFade(float alpha)
    {
        _alpha = alpha;
        Modulate = new Color(1, 1, 1, alpha);
    }

    /// <summary>The window has a new size, or the language has changed.</summary>
    public void Fit(in Metrics m, in TouchPlan plan = default)
    {
        M = m;
        P = plan;
        Arrange();
        QueueRedraw();
    }

    /// <summary>Sets position and fonts for M.</summary>
    protected virtual void Arrange() { }

    public virtual void Tick(float real)
    {
        if (_on && _alpha < 1) SelfFade(Mathf.Min(1, _alpha + real / FadeIn));
        if (!Leaving) return;
        SelfFade(Mathf.Max(0, _alpha - real / FadeOut));
        if (_alpha > 0) return;
        Leaving = false;
        Visible = false;
    }

    protected void MoveTo(float x, float y)
    {
        var p = new Vector2(Mathf.Round(x), Mathf.Round(y));
        if (Position != p) Position = p;
    }
}
