using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>Map of the solar system: port of src/ui/map.ts, whose logic is in <see cref="SystemMap"/>.</summary>
public sealed partial class MapScreen : MenuScreen
{
    private readonly SystemMap _map;
    private readonly MapCanvas _canvas;
    private readonly MapPanel _panel;
    private readonly UiButton _crumb, _way;
    private readonly PictureHand _hand = new();
    private Letters _title = null!, _date = null!, _legend = null!;
    private readonly List<List<FlowLine>> _legendLines = [];
    private string _level = "";
    private int _version = -1;
    private bool _held, _dragged;
    private Vector2 _from;

    public MapScreen(GameCore g)
    {
        _map = new SystemMap(g, MapSources.Of(g)) { Close = () => CloseSelf?.Invoke() };
        AddChild(_canvas = new MapCanvas(_map));
        AddChild(new Overlay(this));
        AddChild(_crumb = new UiButton(UiButton.Look.Crumb, SystemMap.BackLabel, () => _map.Go("sun")));
        AddChild(_panel = new MapPanel(_map));
        AddChild(_way = new UiButton(UiButton.Look.Back, "", Leave) { Visible = false });
    }

    /// <summary>For tests.</summary>
    public SystemMap Map => _map;

    /// <summary>The way back, for a finger: from the moons to the Sun, from there to the game.</summary>
    private void Leave()
    {
        GameUi.SoundOf(this)?.UiBack();
        if (!Back()) CloseSelf?.Invoke();
    }

    protected override void Arrange()
    {
        _way.Visible = M.Touch;
        if (M.Touch)
        {
            ArrangeTouch();
            return;
        }
        _title = new Letters(Style.Big, M.Font(2.7f));
        _date = new Letters(Style.Text, M.Font(1));
        _legend = new Letters(Style.Text, M.Font(0.9f));
        _canvas.Fit(M);
        _crumb.Rename(SystemMap.BackLabel);
        _crumb.Fit(M);
        _crumb.Position = new Vector2(M.Edge, 0.9f * M.Edge + (2.7f + 0.35f + 1.45f + 0.9f) * M.Rem).Round();
        _panel.Fit(M);
        _level = "";
        _version = -1;
        Follow();
    }

    /// <summary>Brings texts and panel up to date after a choice.</summary>
    private void Follow()
    {
        if (_map.LevelId != _level)
        {
            _level = _map.LevelId;
            _crumb.Visible = _level != "sun";
            var (about, selectKey, select, enterKey, enter, posts) = _map.Legend;
            var width = M.Width - (M.Narrow ? 23 : 27) * M.Rem;
            _legendLines.Clear();
            if (M.Touch)
            {
                LayTouch();
                Redraw();
                return;
            }
            _legendLines.Add(RichText.Layout(about, width, _legend, rich: false));
            _legendLines.Add(RichText.Layout([new TextPiece(selectKey, true), new TextPiece(select, false), new TextPiece(enterKey, true), new TextPiece(enter, false)], width, _legend));
            if (posts is not null) _legendLines.Add(RichText.Layout(posts, width, _legend, rich: false));
            Redraw();
        }
        if (_map.Version == _version) return;
        _version = _map.Version;
        _panel.Refresh();
    }

    private void Redraw()
    {
        foreach (var child in GetChildren()) if (child is Overlay overlay) overlay.QueueRedraw();
    }

    public override void Tick(float real)
    {
        base.Tick(real);
        if (M.Touch) _map.Tick(real, _room, M.Rem, 0.55 * M.Target);
        else _map.Tick(real, M.Width, M.Height, M.Rem, _panel.Size.X);
        _panel.Tick(real);
        Follow();
        _canvas.QueueRedraw();
    }

    public override bool Key(string code)
    {
        // The rows of the panel are pressed by the map itself.
        if (_map.Row >= 0 && code is ("Enter" or "NumpadEnter" or "Space")) GameUi.SoundOf(this)?.UiSelect();
        return _map.Key(code == "Shift+Tab" ? "Tab" : code);
    }

    public override bool Back() => _map.Back();

    public override void _GuiInput(InputEvent e)
    {
        if (Tap.Of(e))
        {
            // Fingers come through _Input, because there may be two.
            AcceptEvent();
            return;
        }
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true } wheel:
                _map.Wheel(wheel.ButtonIndex == MouseButton.WheelDown ? 100 : -100);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                Click(button);
                break;
            case InputEventMouseMotion motion when _held:
                if (_dragged || motion.Position.DistanceTo(_from) > 4)
                {
                    var way = motion.Position - _from;
                    _dragged = true;
                    _from = motion.Position;
                    _map.Drag(way.X, way.Y);
                    MouseDefaultCursorShape = CursorShape.Drag;
                }
                break;
            case InputEventMouseMotion motion:
                _map.PointAt(motion.Position.X, motion.Position.Y);
                MouseDefaultCursorShape = _map.Hover.Length > 0 ? CursorShape.PointingHand : CursorShape.Arrow;
                break;
            default:
                return;
        }
        AcceptEvent();
    }

    private void Click(InputEventMouseButton e)
    {
        if (e.Pressed && !e.DoubleClick)
        {
            (_held, _dragged, _from) = (true, false, e.Position);
            return;
        }
        var hit = _map.At(e.Position.X, e.Position.Y);
        if (e.Pressed)
        {
            if (hit is not null) _map.Enter(hit);
            return;
        }
        var clicked = _held && !_dragged;
        (_held, _dragged) = (false, false);
        if (clicked && hit is not null) _map.Pick(hit);
    }

    /// <summary>Title and explanation, above the picture.</summary>
    private sealed partial class Overlay : Control
    {
        private readonly MapScreen _s;

        public Overlay(MapScreen screen)
        {
            _s = screen;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            var m = _s.M;
            if (m.Touch)
            {
                _s.DrawTouch(this);
                return;
            }
            float x = m.Edge, y = 0.9f * m.Edge;
            Pen.Text(this, _s._title, x, _s._title.Baseline(y, 2.7f * m.Rem), _s._map.Title, Style.Ink, Halo.None);
            Pen.Text(this, _s._date, x, _s._date.Baseline(y + 3.05f * m.Rem, 1.45f * m.Rem), _s._map.Date, Style.Dim, Halo.None);
            var line = 0.9f * 1.45f * m.Rem;
            var height = 0f;
            foreach (var part in _s._legendLines) height += Pen.Height(_s._legend, part, line, m.Line);
            y = m.Height - 0.8f * m.Edge - height;
            foreach (var part in _s._legendLines) y = Pen.Lines(this, _s._legend, part, x, y, line, m.Line, Style.Dim, Halo.None);
        }
    }
}

/// <summary>Panel on the right of the map: facts of the chosen body, its destinations and the button.</summary>
public sealed partial class MapPanel : Control
{
    private readonly SystemMap _map;
    private readonly ScrollArea _area = new(fade: false);
    private readonly List<Block> _blocks = [];
    private DestinationsBlock? _places;
    private UiButton? _go;
    private MapInfo? _info;
    private Letters _why = null!;
    private List<FlowLine> _advice = [];
    private Metrics _m;
    private float _left, _inner, _adviceTop;
    /// <summary>What lies above the first line, below the last one and on the right.</summary>
    private float _over, _under, _aside;

    /// <summary>With fingers, on a small phone, name and picture are smaller.</summary>
    private float Heading => _m is { Touch: true, Low: true } ? 1.9f : 2.7f;
    private float Picture => _m is { Touch: true, Low: true } ? 3.9f : 5.6f;

    public MapPanel(SystemMap map)
    {
        _map = map;
        MouseFilter = MouseFilterEnum.Stop;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        AddChild(_area);
    }

    public void Fit(in Metrics m)
    {
        _m = m;
        var narrow = m.Narrow;
        // Its ground reaches under the camera hole and the bar for gestures, but not what stands on it.
        (_aside, _over, _under) = m.Touch ? (m.Width - m.Safe.End.X + m.Edge, m.Safe.Position.Y + m.Edge, m.Height - m.Safe.End.Y + m.Edge) : (m.Edge, 0.9f * m.Edge, m.Edge);
        _area.Fade = m.Touch;
        Size = new Vector2(Mathf.Round((narrow ? m.Touch ? 18.4f : 20 : 23) * m.Rem + (m.Touch ? _aside - m.Edge : 0)), m.Height);
        Position = new Vector2(m.Width - Size.X, 0);
        _left = Mathf.Round((narrow ? 1.4f : 2) * m.Rem);
        _inner = Size.X - _left - _aside;
        _why = new Letters(Style.Text, m.Font(0.92f));
        _info = null;
    }

    /// <summary>Once per frame: a flicked list runs on.</summary>
    public void Tick(float real) => _area.Tick(real);

    public void Refresh()
    {
        var fresh = _info != _map.Info;
        if (fresh) Build();
        for (var i = 0; i < _places!.Buttons.Count; i++)
        {
            var button = _places.Buttons[i];
            button.Checked = _info!.Destinations[i].Id == _info.Place;
            button.Marked = _map.Row == i;
        }
        _go!.Disabled = !_info!.Open;
        _go.Marked = _map.Row == _places.Buttons.Count;
        Arrange(fresh);
        if (_map.Row >= 0 && _map.Row < _places.Buttons.Count) _area.Reveal(_places.Position.Y + _places.Buttons[_map.Row].Position.Y, _places.Position.Y + _places.Buttons[_map.Row].Position.Y + _places.Buttons[_map.Row].Size.Y);
        QueueRedraw();
    }

    private void Build()
    {
        foreach (var block in _blocks) block.QueueFree();
        _blocks.Clear();
        _go?.QueueFree();
        var info = _info = _map.Info;
        _blocks.Add(new ParagraphBlock(info.Name) { Font = Style.Big, FontSize = Heading, LineHeight = 1.05f, Color = Style.Ink, Room = Picture + 0.4f });
        _blocks.Add(new ParagraphBlock(info.Kind) { Room = Picture + 0.4f });
        _blocks.Add(new ParagraphBlock(info.About) { Color = Style.Ink, Over = _m is { Touch: true, Low: true } ? 1.1f : 2.1f, Under = 0.5f, Least = 2.6f });
        _blocks.Add(new ParagraphBlock(info.Landing) { FontSize = 0.95f });
        if (info.Post is { } post) _blocks.Add(new ParagraphBlock(post) { FontSize = 0.95f });
        foreach (var wish in info.Wishes) _blocks.Add(new WishBlock(wish));
        _blocks.Add(_places = new DestinationsBlock(info.Destinations, _map.Choose));
        _blocks.Add(new ReadingsBlock(info.Readings));
        foreach (var block in _blocks) _area.Body.AddChild(block);
        AddChild(_go = new UiButton(UiButton.Look.Go, info.Go, _map.SetCourse));
    }

    private void Arrange(bool fresh)
    {
        float r = _m.Rem, top = _over, line = 0.92f * 1.45f * r;
        _advice = RichText.Layout(_info!.Advice, _inner, _why, rich: false);
        var advice = Mathf.Max(2.6f * 0.92f * r, _advice.Count * line);
        _adviceTop = Mathf.Round(_m.Height - _under - advice);
        if (fresh) _go!.Fit(_m, _inner);
        _go!.Position = new Vector2(_left, Mathf.Round(_adviceTop - 0.5f * r - _go.Size.Y));
        var length = Block.Stack(_blocks, _m, 0, _inner);
        if (fresh) _area.At = 0;
        // With fingers the bar stands in the margin, beside the picture.
        _area.Fit(_m, new Rect2(_left, top, _inner + (_m.Touch ? 0.6f * _m.Edge : 0), _go.Position.Y - r - top), length);
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(6 / 255f, 7 / 255f, 8 / 255f, 0.86f));
        DrawRect(new Rect2(0, 0, _m.Line, Size.Y), Style.Hair);
        if (_info is null) return;
        var side = Picture * _m.Rem;
        var picture = _info.Body.Id == "sun" ? Thumbs.Disc : Thumbs.Of(_info.Body.Id);
        if (picture is not null) DrawTextureRect(picture, new Rect2(Size.X - _aside - side, _over, side, side), false);
        Pen.Lines(this, _why, _advice, _left, _adviceTop, 0.92f * 1.45f * _m.Rem, _m.Line, Style.Dim, Halo.None);
    }
}

/// <summary>Somebody would like to go here, with a line in their colour (.wish in src/crew/ui/crew.css).</summary>
public sealed partial class WishBlock(MapWish wish) : Block
{
    private Letters _font = null!;
    private List<FlowLine> _lines = [];

    protected override float Arrange(float width)
    {
        _font = new Letters(Style.Text, M.Font(0.95f));
        _lines = RichText.Layout(wish.Text, width - 0.8f * M.Rem, _font, rich: false);
        return _lines.Count * 0.95f * 1.45f * M.Rem;
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(0, 0, Mathf.Max(2, Mathf.Round(0.18f * M.Rem)), Size.Y), new Color(wish.Color));
        Pen.Lines(this, _font, _lines, 0.8f * M.Rem, 0, 0.95f * 1.45f * M.Rem, M.Line, Style.Ink, Halo.None);
    }
}

/// <summary>Where one can fly on a body.</summary>
public sealed partial class DestinationsBlock : Block
{
    public DestinationsBlock(IReadOnlyList<MapPlace> places, Action<int> choose)
    {
        for (var i = 0; i < places.Count; i++)
        {
            var index = i;
            var button = new UiButton(UiButton.Look.Place, places[i].Name, () => choose(index), places[i].Where);
            Buttons.Add(button);
            AddChild(button);
        }
    }

    public List<UiButton> Buttons { get; } = [];
    public override float Above => 0.7f;

    protected override float Arrange(float width)
    {
        var y = 0f;
        foreach (var button in Buttons)
        {
            button.Fit(M, width);
            button.Position = new Vector2(0, y);
            y += button.Size.Y + (M.Touch ? M.Gap : 0);
        }
        return y;
    }
}

/// <summary>Measurements of a body (dl of .info).</summary>
public sealed partial class ReadingsBlock(IReadOnlyList<(string Label, string Value)> rows) : Block
{
    private Letters _label = null!, _value = null!;
    private readonly List<(List<FlowLine> Label, float Y, float Height)> _lines = [];

    public override float Above => 1.1f;

    protected override float Arrange(float width)
    {
        var r = M.Rem;
        _label = new Letters(Style.Text, M.Font(0.95f));
        _value = new Letters(Style.Mono, M.Font(0.86f));
        _lines.Clear();
        var widest = 0f;
        foreach (var (_, value) in rows) widest = Mathf.Max(widest, Pen.NumberWidth(_value, value));
        var y = M.Line;
        foreach (var (label, _) in rows)
        {
            var lines = RichText.Layout(label, width - widest, _label, rich: false);
            var height = Mathf.Round(Mathf.Max(lines.Count * 0.95f * 1.45f, 0.86f * 1.65f) * r + 0.6f * r + M.Line);
            _lines.Add((lines, y, height));
            y += height;
        }
        return y;
    }

    public override void _Draw()
    {
        var r = M.Rem;
        DrawRect(new Rect2(0, 0, Size.X, M.Line), Style.Hair);
        for (var i = 0; i < _lines.Count; i++)
        {
            var (label, y, height) = _lines[i];
            var value = rows[i].Value;
            Pen.Lines(this, _label, label, 0, y + 0.3f * r, 0.95f * 1.45f * r, M.Line, Style.Dim, Halo.None);
            Pen.Number(this, _value, Mathf.Round(Size.X - Pen.NumberWidth(_value, value)), _value.Baseline(y + 0.3f * r, 0.86f * 1.65f * r), value, Style.Ink, Halo.None);
            DrawRect(new Rect2(0, y + height - M.Line, Size.X, M.Line), Style.Hair);
        }
    }
}
