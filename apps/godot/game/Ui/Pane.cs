using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// Page on the right of a menu: blocks from top to bottom, with a bar if they are longer than the window. The keys walk
/// through its <see cref="IStop"/>s once Enter() has been called; a page without any is moved by them instead.
/// </summary>
public sealed partial class Pane : Control
{
    private readonly ScrollArea _area = new(fade: true);
    private readonly List<Block> _blocks = [];
    private readonly bool _wide;
    private bool _active;
    /// <summary>What the keys are on, null = nothing, and which one it was from above. The list can change without the page being asked.</summary>
    private IStop? _stop;
    private int _place;
    private Metrics _m;
    private float _left, _title, _bottom;

    /// <summary>Every frame while the page is open.</summary>
    public Action? Ticked { get; init; }
    /// <summary>The page is gone.</summary>
    public Action? Left { get; init; }

    public override void _ExitTree() => Left?.Invoke();

    /// <param name="wide">For two columns.</param>
    public Pane(bool wide = false)
    {
        _wide = wide;
        MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_area);
        _area.Tapped = () =>
        {
            if (Field is not null) Leave();
        };
    }

    public Pane(string title, bool wide = false) : this(wide) => Add(new TitleBlock(title));

    /// <summary>The keys are on this page, not on the entries of the menu.</summary>
    public bool Active => _active;
    /// <summary>A slider has the keys.</summary>
    public bool Repeats => _active && _stop?.Repeats == true;

    /// <summary>The line the keys are on, if it is one to write in.</summary>
    public TextField? Field => _active ? _stop as TextField : null;

    /// <summary>The page something lies in, or null.</summary>
    internal static Pane? Around(Control on)
    {
        for (var node = on.GetParent(); node is not null; node = node.GetParent()) if (node is Pane pane) return pane;
        return null;
    }

    public Pane Add(Block block)
    {
        _blocks.Add(block);
        _area.Body.AddChild(block);
        return this;
    }

    public Pane Heading(string text) => Add(new HeadingBlock(text));
    public Pane Text(string text) => Add(new TextBlock(text));
    public Pane Buttons(params IReadOnlyList<UiButton> buttons) => Add(new ButtonsBlock(buttons));

    /// <summary>How far one has read, 0…1; 0 as well if everything fits.</summary>
    public float Read => _area.Range > 0 ? _area.At / _area.Range : 0;

    /// <summary>Something has been written in a block that whoever scrolls with a finger would not see otherwise.</summary>
    /// <param name="top">From the upper edge of the block.</param>
    public void Reveal(Block block, float top, float bottom) => _area.Reveal(block.Position.Y + top, block.Position.Y + bottom);

    /// <summary>Builds the page anew, if it reads differently for a finger and for mouse and keys. A laptop with a touchscreen changes from one to the other.</summary>
    public Func<Pane>? Again { get; init; }

    /// <summary>Once per frame.</summary>
    public void Tick(float real) => _area.Tick(real);

    /// <param name="left">Where the line of the menu ends and the page begins.</param>
    /// <param name="title">With fingers: height of the middle of the title, beside the way back.</param>
    /// <param name="bottom">With fingers: where the page ends.</param>
    public void Fit(in Metrics m, float left, float title = 0, float bottom = 0)
    {
        // .pane: 0.5 rem of padding on the left (for the frame around what the keys are on) and 1 rem on the right.
        (_m, _left, _title, _bottom) = (m, left, title, bottom);
        // Also the fields that only stand there now.
        foreach (var block in _blocks) foreach (var stop in block.Stops) if (stop is TextField field) Mind(field);
        float r = m.Rem, x = left - 0.5f * r, right = (m.Narrow ? 1.4f : 3) * r;
        if (m.Touch) right = m.Width - m.Safe.End.X + m.Edge;
        var width = Mathf.Min((_wide ? 60 : 50) * r, m.Width - right - x);
        _area.Bare = m.Touch; // the bob on the line shows the place
        var top = m.Touch ? title - 1.42f * r : (m.Low ? 0.08f : 0.12f) * m.Height;
        var y = Block.Stack(_blocks, m, 0.5f * r, width - (m.Touch ? 0.5f : 1.5f) * r);
        _area.Fit(m, new Rect2(x, top, width, (m.Touch ? bottom : 0.93f * m.Height) - top), y);
    }

    private void Mind(TextField field)
    {
        field.Wanted ??= () => Put(field);
        field.Finished ??= () =>
        {
            if (Field == field) Leave();
        };
    }

    /// <summary>With fingers: the page ends higher up, above the keyboard, and the line that is written in can be seen.</summary>
    public void EndAt(float bottom)
    {
        Fit(_m, _left, _title, bottom);
        if (_stop is null || Stops is not { Count: > 0 } stops) return;
        var i = stops.FindIndex(p => p.Stop == _stop);
        if (i >= 0) _area.Reveal(stops[i].Top, stops[i].Bottom);
    }

    /// <summary>A block has another size or other stops: everything finds its place anew, and the keys stay where they are.</summary>
    /// <param name="change">What changes the block.</param>
    public void Refit(Action change)
    {
        change();
        if (_m.Rem > 0) Fit(_m, _left, _title, _bottom);
        Settle(Stops);
    }

    /// <summary>If what the keys are on is gone, they go to whatever stands in its place now.</summary>
    private void Settle(List<Place> stops)
    {
        if (_stop is null) return;
        var i = stops.FindIndex(p => p.Stop == _stop);
        if (i >= 0) _place = i;
        else Mark(Math.Min(_place, stops.Count - 1));
    }

    // ---------- Keys ----------

    private readonly record struct Place(IStop Stop, float Top, float Bottom);

    private List<Place> Stops
    {
        get
        {
            var all = new List<Place>();
            foreach (var block in _blocks)
            {
                foreach (var stop in block.Stops)
                {
                    var c = (Control)stop;
                    var top = block.Position.Y + (c == block ? 0 : c.Position.Y);
                    all.Add(new Place(stop, top, top + c.Size.Y));
                }
            }
            return all;
        }
    }

    /// <summary>Puts the keys on the page.</summary>
    public void Enter()
    {
        var any = Stops.Count > 0;
        _active = any || _area.Range > 0;
        // Fingers do not walk through a page, and nothing is written before a line is tapped.
        if (any && !Tap.ByFinger) Mark(0);
    }

    /// <summary>Puts the keys on one of the page's stops. With fingers a line to write in waits for a tap, unless one is being written in already.</summary>
    public void Go(IStop stop)
    {
        if (!Tap.ByFinger || stop is not TextField || Field is not null) Put(stop);
    }

    private void Put(IStop stop)
    {
        var i = Stops.FindIndex(p => p.Stop == stop);
        if (i < 0) return;
        _active = true;
        Mark(i);
    }

    public void Leave()
    {
        _active = false;
        Mark(-1);
    }

    private void Mark(int index)
    {
        var stops = Stops;
        if (_stop is Control old && IsInstanceValid(old)) _stop.Mark(false);
        _stop = index < 0 ? null : stops[index].Stop;
        if (_stop is null) return;
        _place = index;
        _stop.Mark(true);
        // Back at the first one everything above it is to be seen as well.
        if (index == 0) _area.At = 0;
        else _area.Reveal(stops[index].Top, stops[index].Bottom);
    }

    /// <summary>Also without Enter(): a page of text can always be turned.</summary>
    public bool Turn(string code) => code is "PageDown" or "PageUp" && _area.Range > 0 && _area.Key(code, false);

    /// <summary>Returns false for a key that leads out of the page.</summary>
    public bool Key(string code)
    {
        var stops = Stops;
        Settle(stops);
        if (_stop?.Key(code) == true) return true;
        if (stops.Count > 0 && code is "ArrowDown" or "ArrowUp")
        {
            // The key may have changed the page.
            var at = _stop is null ? -1 : _place;
            Mark((at + (code == "ArrowDown" ? 1 : -1) + stops.Count) % stops.Count);
            return true;
        }
        return _area.Key(code, stops.Count == 0);
    }
}
