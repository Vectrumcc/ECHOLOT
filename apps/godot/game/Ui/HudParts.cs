using Echolot.Core;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>Current objective with its hint, top left.</summary>
public sealed partial class GoalPart : Part
{
    private const float DropTime = 1;
    private string _title = "", _hint = "";
    private int _fresh;
    private float _drop = DropTime;
    private Letters _big = null!, _small = null!;
    private List<FlowLine> _titleLines = [], _hintLines = [];

    private (float Left, float Top, float Width)? _glass;

    /// <summary>On the windscreen: left and upper edge and width in px. Null = in the corner of the picture.</summary>
    public (float Left, float Top, float Width)? Glass
    {
        set
        {
            if (_glass == value) return;
            _glass = value;
            Arrange();
            QueueRedraw();
        }
    }

    /// <summary>What it covers, px.</summary>
    public Rect2 Extent => Seen ? new Rect2(Position, new Vector2(Right - Position.X, Tall)) : default;

    /// <summary>Lower edge in px; without an objective a little above where it would begin.</summary>
    public float Bottom => Seen ? Position.Y + Tall : Position.Y - 10;

    private float Tall
    {
        get
        {
            var height = Pen.Height(_big, _titleLines, 1.12f * 1.3f * M.Rem, M.Line);
            return _hintLines.Count > 0 ? height + 0.2f * M.Rem + Pen.Height(_small, _hintLines, 0.94f * 1.38f * M.Rem, M.Line) : height;
        }
    }

    public void Refresh(string? title, string hint, int fresh)
    {
        On = title is not null;
        if (title is null) return;
        if (fresh != _fresh)
        {
            _fresh = fresh;
            _drop = 0;
        }
        if (title == _title && hint == _hint) return;
        (_title, _hint) = (title, hint);
        Break();
        QueueRedraw();
    }

    protected override void Arrange()
    {
        _big = new Letters(Style.Medium, M.Font(1.12f));
        _small = new Letters(Style.Text, M.Font(0.94f));
        if (_glass is { } glass) MoveTo(glass.Left, glass.Top);
        else if (M.Touch) MoveTo((float)P.Goal.X, (float)P.Goal.Y);
        else MoveTo(M.Edge, M.Edge * 0.9f);
        Break();
    }

    /// <summary>Right edge of the longest line in px.</summary>
    public float Right => Position.X + M.Rem + Mathf.Max(Pen.Width(_titleLines), Pen.Width(_hintLines));

    private void Break()
    {
        var width = _glass is { } glass ? glass.Width - M.Rem : M.Touch ? Mathf.Min(22 * M.Rem, (float)P.Goal.W - M.Rem) : 22 * M.Rem;
        _titleLines = RichText.Layout(_title, width, _big, rich: false);
        _hintLines = RichText.Layout(_hint, width, _small);
    }

    public override void Tick(float real)
    {
        base.Tick(real);
        if (!On || _drop >= DropTime) return;
        _drop = Mathf.Min(DropTime, _drop + real);
        QueueRedraw();
    }

    public override void _Draw()
    {
        float r = M.Rem, titleHeight = 1.12f * 1.3f * r, hintHeight = 0.94f * 1.38f * r;
        var height = Tall;
        var width = r + Mathf.Max(Pen.Width(_titleLines), Pen.Width(_hintLines));
        if (_glass is not null) Pen.Haze(this, new Rect2(0, 0, width, height), r);
        else if (M.Touch) Pen.Shadow(this, Pen.CornerTopLeft, -Position.X, -Position.Y, width + 9 * r, height + 4.5f * r, 0.8f);
        else Pen.Shadow(this, Pen.CornerTopLeft, -1.2f * M.Edge, -1.2f * M.Edge, width + 9 * r, height + 4.5f * r);
        var line = Mathf.Max(1, Mathf.Round(0.125f * r));
        var grown = 1 - Mathf.Pow(1 - _drop / DropTime, 3);
        DrawRect(new Rect2(0, 0.35f * r, line, (height - 0.65f * r) * grown), Style.Sig);
        var halo = _glass is not null ? Halo.Glass : Halo.Hud;
        var y = Pen.Lines(this, _big, _titleLines, r, 0, titleHeight, M.Line, Style.Ink, halo);
        Pen.Lines(this, _small, _hintLines, r, y + 0.2f * r, hintHeight, M.Line, Style.DimHud, halo);
    }
}

/// <summary>One note, top right.</summary>
public sealed partial class NoteBox(NoteView note) : Control
{
    private Letters _text = null!, _small = null!;
    private List<FlowLine> _lines = [];
    private Metrics _m;
    private float _in, _out = 1, _widest;

    public NoteView Note { get; } = note;
    public float Height { get; private set; }
    /// <summary>A text that needs several lines fills the box, as in the browser.</summary>
    public float Wide => _lines.Count > 1 ? _widest : Mathf.Max(Pen.Width(_lines), Note.Kind == "log" ? _small.Width(LogTitle) : 0) + 1.7f * _m.Rem + Border;

    private bool _glass;

    /// <param name="widest">Width of the box, px.</param>
    /// <param name="glass">On the windscreen, where it is no box.</param>
    public void Fit(in Metrics m, float widest, bool glass = false)
    {
        _glass = glass;
        MouseFilter = MouseFilterEnum.Ignore;
        _m = m;
        _widest = widest;
        _text = new Letters(Style.Text, m.Font(0.96f));
        _small = new Letters(Style.Text, m.Font(0.84f));
        _lines = RichText.Layout(Part.Say(Note.Text), widest - 1.7f * m.Rem - Border, _text, balanced: true);
        Height = m.Rem + Pen.Height(_text, _lines, LineHeight, m.Line) + SmallHeight;
        Modulate = new Color(1, 1, 1, _in * _out);
        QueueRedraw();
    }

    private float Border => Note.Kind == "info" ? 0 : Mathf.Max(1, Mathf.Floor(0.125f * _m.Rem));
    private float LineHeight => 0.96f * 1.35f * _m.Rem;
    private float SmallHeight => Note.Kind == "log" ? 0.84f * 1.35f * _m.Rem : 0;

    /// <summary>Slides in from the right and fades out at the end.</summary>
    public void Tick(float real, float y)
    {
        var moving = _in < 1 || Note.Leaving;
        _in = Mathf.Min(1, _in + real / 0.35f);
        _out = Note.Leaving ? Mathf.Max(0, _out - real / 0.5f) : 1;
        if (moving) Modulate = new Color(1, 1, 1, _in * _out);
        var slide = Mathf.Pow(1 - _in, 3) * _m.Rem;
        var p = new Vector2(Mathf.Round(slide), Mathf.Round(y));
        if (Position != p) Position = p;
    }

    public override void _Draw()
    {
        var r = _m.Rem;
        var width = Wide;
        var box = new Rect2(-width, 0, width, Height);
        if (_glass) Pen.Haze(this, box, r);
        else DrawRect(box, Style.Shade);
        if (Border > 0) DrawRect(new Rect2(-Border, 0, Border, Height), Note.Kind == "log" ? Style.Ear : Style.Sig);
        if (_glass)
        {
            DrawGlass(r);
            return;
        }
        float x = Mathf.Round(-width + 0.85f * r), y = 0.5f * r;
        if (Note.Kind == "log")
        {
            Pen.Text(this, _small, x, _small.Baseline(y, SmallHeight), LogTitle, Style.Dim, Halo.None);
            y += SmallHeight;
        }
        Pen.Lines(this, _text, _lines, x, y, LineHeight, _m.Line, Style.Ink, Halo.None, frame: Style.Dim);
    }

    /// <summary>Without a box the lines end at the right, where all notes have their edge.</summary>
    private void DrawGlass(float r)
    {
        float x = -0.85f * r, y = 0.5f * r;
        if (Note.Kind == "log")
        {
            Pen.Text(this, _small, Mathf.Round(x - _small.Width(LogTitle)), _small.Baseline(y, SmallHeight), LogTitle, Style.DimHud, Halo.GlassSmall);
            y += SmallHeight;
        }
        Pen.Lines(this, _text, _lines, x, y, LineHeight, _m.Line, Style.Ink, Halo.Glass, 1, Style.Dim);
    }

    private static string LogTitle => Loc.L("Im Logbuch", "In the logbook");
}

/// <summary>Column of notes.</summary>
public sealed partial class NotesPart : Part
{
    private readonly List<NoteBox> _boxes = [];
    private int _version;
    private bool _all = true;
    private float _down;
    private readonly List<double> _heights = [];

    private (float Right, float Top, float Width)? _glass;

    /// <summary>On the windscreen: right and upper edge and width in px. Null = in the corner of the picture.</summary>
    public (float Right, float Top, float Width)? Glass
    {
        set
        {
            if (_glass == value) return;
            var same = _glass is { } a && value is { } b && a.Width == b.Width;
            _glass = value;
            if (same) MoveTo(Edge, Top + _down);
            else Arrange();
        }
    }

    private float Widest => _glass is { } glass ? glass.Width : M.Touch ? Mathf.Min(20 * M.Rem, (float)P.Side.W) : 20 * M.Rem;
    private float Edge => _glass?.Right ?? (M.Touch ? (float)P.Side.Right : M.Width - M.Edge);
    private float Top => _glass is { } glass ? glass.Top : M.Touch ? (float)P.Side.Y : M.Edge * 0.9f;

    /// <summary>Heights of all of them, oldest first, px.</summary>
    public IReadOnlyList<double> Heights => _heights;

    /// <summary>On a touchscreen, and above warnings on the windscreen, there may be room for the newest ones only.</summary>
    public int Room { get; set; } = int.MaxValue;
    /// <summary>So many of them are to be seen.</summary>
    public int Standing => Math.Min(_boxes.Count, Room);

    /// <summary>So far the column stands lower, because the list of the crew is above it, px.</summary>
    public float Down
    {
        set
        {
            if (_down == value) return;
            _down = value;
            MoveTo(Edge, Top + _down);
        }
    }

    /// <summary>A page of the menu is open while the others fly on: the notes stand at the lower right, where nothing else is.</summary>
    public bool Low { get; set; }

    public bool Any => _boxes.Count > 0;
    private float _wide;
    public float Left => Position.X - _wide;
    public float Bottom
    {
        get
        {
            // Asked in every frame: Sum would allocate.
            var bottom = Position.Y;
            for (var i = _boxes.Count - Standing; i < _boxes.Count; i++) bottom += _boxes[i].Height + Between;
            return Standing > 0 ? bottom - Between : bottom;
        }
    }

    protected override void Arrange()
    {
        MoveTo(Edge, Top + _down);
        foreach (var box in _boxes) box.Fit(M, Widest, _glass is not null);
        Measure();
    }

    private void Measure()
    {
        _heights.Clear();
        _wide = 0;
        foreach (var box in _boxes)
        {
            _heights.Add(box.Height);
            _wide = Mathf.Max(_wide, box.Wide);
        }
    }

    /// <param name="state">Holds the notes.</param>
    /// <param name="all">False = a display of the ship has them, and only those stand here that matter now.</param>
    public void Refresh(UiState state, bool all = true)
    {
        On = true;
        if (state.NoteVersion == _version && all == _all) return;
        (_version, _all) = (state.NoteVersion, all);
        for (var i = _boxes.Count - 1; i >= 0; i--)
        {
            if (state.Notes.Contains(_boxes[i].Note) && (all || _boxes[i].Note.Glass)) continue;
            _boxes[i].QueueFree();
            _boxes.RemoveAt(i);
        }
        foreach (var note in state.Notes)
        {
            if ((!all && !note.Glass) || _boxes.Exists(b => b.Note == note)) continue;
            var box = new NoteBox(note);
            box.Fit(M, Widest, _glass is not null);
            _boxes.Add(box);
            AddChild(box);
        }
        Measure();
    }

    /// <summary>Space between two notes, px.</summary>
    public float Between => 0.5f * M.Rem;

    public override void Tick(float real)
    {
        base.Tick(real);
        var y = 0f;
        for (var i = 0; i < _boxes.Count; i++)
        {
            var box = _boxes[i];
            var shown = Low || i >= _boxes.Count - Room;
            if (box.Visible != shown) box.Visible = shown;
            box.Tick(real, y);
            if (shown) y += box.Height + Between;
        }
        var top = Low ? Mathf.Round((M.Touch ? M.Safe.End.Y - 0.6f * M.Rem : M.Height - 1.4f * M.Rem) - y) : Top + _down;
        if (Position.Y != top) MoveTo(Edge, top);
    }
}

/// <summary>Hints with their keys, one below the other in the middle of the picture.</summary>
public sealed partial class PromptsPart : Part
{
    private readonly record struct Row(string Key, string Text, double? Progress, bool Bare, bool Hot);

    private readonly List<Row> _rows = [];
    private int _version = -1;
    private float _bottom = -1;
    private bool _filmOnly;
    private Letters _text = null!, _cap = null!, _hotText = null!, _hotCap = null!;

    /// <summary>Upper edge and half of the width in px; for whatever has to stay beside it.</summary>
    public (float Top, float Half) Extent
    {
        get
        {
            float height = 0, half = 0;
            if (_glass > 0) return (Position.Y - _glassTall, _glassHalf);
            foreach (var row in _rows)
            {
                height += RowHeight(row) + 0.5f * M.Rem;
                half = Mathf.Max(half, ((row.Hot ? _hotText : _text).Width(row.Text) + 6 * M.Rem) / 2);
            }
            return (Position.Y - height, half);
        }
    }

    protected override void Arrange()
    {
        _text = new Letters(Style.Text, M.Speech(1.08f));
        _cap = new Letters(Style.Medium, M.Font(0.95f));
        _hotText = new Letters(Style.Medium, M.Font(1.32f));
        _hotCap = new Letters(Style.Medium, M.Font(1.08f));
        _bottom = -1;
        Flow();
    }

    // ---------- On the windscreen: side by side, in as many rows as they need ----------

    private const float GlassRow = 1.8f, GlassGap = 0.45f, GlassSpace = 2;
    private float _glass, _glassTall, _glassHalf;
    private readonly List<(float X, float Y)> _places = [];

    /// <summary>Width of the windscreen in px; 0 = one below the other, as everywhere else.</summary>
    public float Glass
    {
        set
        {
            if (_glass == value) return;
            _glass = value;
            Flow();
            QueueRedraw();
        }
    }

    private float _room;

    /// <summary>Width that the windscreen would have, px: then <see cref="GlassTall"/> is known before the prompts stand there.</summary>
    public float Room
    {
        set
        {
            if (_room == value) return;
            _room = value;
            Flow();
        }
    }

    /// <summary>Height of all rows on the windscreen, px.</summary>
    public float GlassTall => _glassTall;

    /// <summary>Another place: they fade in there and do not glide across the picture.</summary>
    public void Jump() => (_bottom, On) = (-1, false);

    /// <summary>The windscreen moves in the picture, px downwards, and they move with it.</summary>
    public void Carry(float down)
    {
        if (_glass > 0 && _bottom >= 0) _bottom = Mathf.Max(0, _bottom - down);
    }

    /// <summary>For the frame around a key, or for the bar of something without a key.</summary>
    private float CapWidth(in Row row) => row.Key.Length > 0 ? Mathf.Round(Mathf.Max(GlassRow * M.Rem, (row.Hot ? _hotCap : _cap).Width(row.Key) + 0.9f * M.Rem)) : 5 * M.Rem;
    private float GlassWidth(in Row row) => (row.Bare ? 0 : CapWidth(row) + 0.6f * M.Rem) + (row.Hot ? _hotText : _text).Width(row.Text);

    private void Flow()
    {
        _places.Clear();
        (_glassTall, _glassHalf) = (0, 0);
        var width = _glass > 0 ? _glass : _room;
        if (width <= 0 || _rows.Count == 0) return;
        float r = M.Rem, step = (GlassRow + GlassGap) * r, y = 0;
        for (var from = 0; from < _rows.Count;)
        {
            var (to, wide) = (from + 1, GlassWidth(_rows[from]));
            // What matters right now stands alone.
            while (to < _rows.Count && !_rows[from].Hot && !_rows[to].Hot && wide + GlassSpace * r + GlassWidth(_rows[to]) <= width) wide += GlassSpace * r + GlassWidth(_rows[to++]);
            _glassHalf = Mathf.Max(_glassHalf, wide / 2);
            var x = -wide / 2;
            for (; from < to; from++)
            {
                _places.Add((Mathf.Round(x), y));
                x += GlassWidth(_rows[from]) + GlassSpace * r;
            }
            y += step;
        }
        _glassTall = y - GlassGap * r;
    }

    private void DrawGlass()
    {
        float r = M.Rem, height = Mathf.Round(GlassRow * r), line = M.Line;
        Pen.Haze(this, new Rect2(-_glassHalf, -_glassTall, 2 * _glassHalf, _glassTall), r, 0.5f);
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var (letters, capLetters) = row.Hot ? (_hotText, _hotCap) : (_text, _cap);
            float x = _places[i].X, y = Mathf.Round(_places[i].Y - _glassTall);
            if (!row.Bare)
            {
                var cap = CapWidth(row);
                var key = row.Key.Length > 0;
                var bar = Mathf.Max(2 * line, Mathf.Round(0.16f * r));
                var box = key ? new Rect2(x, y, cap, height) : new Rect2(x, Mathf.Round(y + height / 2 - bar), cap, 2 * bar);
                DrawRect(box, row.Hot ? Style.Sig : Style.KeyGlass);
                if (!row.Hot) Pen.Frame(this, box, new Color(Style.Ink, 0.6f), line);
                if (key) Pen.Text(this, capLetters, Mathf.Round(x + (cap - capLetters.Width(row.Key)) / 2), capLetters.Baseline(y, height), row.Key, row.Hot ? Colors.Black : Style.Ink, Halo.None);
                if (row.Progress is > 0) DrawRect(new Rect2(x, box.End.Y - (key ? bar : 2 * bar), cap * (float)row.Progress, key ? bar : 2 * bar), Style.Sig);
                x = Mathf.Round(x + cap + 0.6f * r);
            }
            Pen.Text(this, letters, x, letters.Baseline(y, height), row.Text, row.Hot ? Style.GoalInk : Style.Ink, Halo.Glass);
        }
    }

    /// <param name="bottom">Distance of the lower edge from the bottom of the picture; the column glides there.</param>
    /// <param name="filmOnly">Only what belongs to a scene: the displays are off.</param>
    public void Refresh(UiState state, float bottom, float real, bool filmOnly = false)
    {
        if (filmOnly != _filmOnly || state.PromptVersion != _version)
        {
            _filmOnly = filmOnly;
            _version = state.PromptVersion;
            _rows.Clear();
            foreach (var p in state.Prompts) if (p.Film || !filmOnly) _rows.Add(new Row(p.Key, p.Text, p.Progress, p.Bare, p.Hot));
            Flow();
            QueueRedraw();
        }
        On = _rows.Count > 0;
        if (_bottom < 0 || !On) _bottom = bottom;
        else if (_bottom != bottom)
        {
            _bottom = Mathf.Lerp(_bottom, bottom, 1 - Mathf.Exp(-real * 12));
            if (Mathf.Abs(_bottom - bottom) < 0.5f) _bottom = bottom;
        }
        MoveTo(M.Width / 2, M.Height - _bottom);
    }

    private float RowHeight(in Row row) => Mathf.Round(row.Bare ? (0.56f + (row.Hot ? 1.32f : 1.08f) * 1.45f) * M.Rem : (row.Hot ? 2.3f : 2) * M.Rem);

    public override void _Draw()
    {
        if (_glass > 0)
        {
            DrawGlass();
            return;
        }
        var r = M.Rem;
        var y = 0.5f * r;
        foreach (var row in _rows) y -= RowHeight(row) + 0.5f * r;
        foreach (var row in _rows)
        {
            var height = RowHeight(row);
            y = Mathf.Round(y);
            if (row.Bare) DrawBare(row, y, height);
            else DrawRow(row, y, height);
            y += height + 0.5f * r;
        }
    }

    private void DrawBare(in Row row, float y, float height)
    {
        var letters = row.Hot ? _hotText : _text;
        var width = letters.Width(row.Text) + 3.2f * M.Rem;
        Pen.Band(this, new Rect2(-width / 2, y, width, height), 0.2f);
        Pen.Text(this, letters, Mathf.Round(-width / 2 + 1.6f * M.Rem), letters.Baseline(y, height), row.Text, row.Hot ? Style.GoalInk : Style.Ink);
    }

    private void DrawRow(in Row row, float y, float height)
    {
        float r = M.Rem, line = M.Line;
        var key = row.Key.Length > 0;
        var (letters, capLetters) = row.Hot ? (_hotText, _hotCap) : (_text, _cap);
        var capText = capLetters.Width(row.Key);
        var cap = Mathf.Round(key ? Mathf.Max(2 * r, capText + r + 2 * line) : 7 * r);
        var capHeight = key ? height : Mathf.Round(0.375f * r);
        var width = cap + 0.7f * r + letters.Width(row.Text) + 1.6f * r;
        var x = Mathf.Round(-width / 2);
        Pen.Gradient(this, new Rect2(x, y, width, height), false, (0, Style.Band), (0.65f, Style.Band), (1, Pen.Clear));
        var box = new Rect2(x, Mathf.Round(y + (height - capHeight) / 2), cap, capHeight);
        DrawRect(box, row.Hot ? Style.Sig : Style.Shade);
        if (!row.Hot) Pen.Frame(this, box, Style.DimHud, line);
        if (key) Pen.Text(this, capLetters, Mathf.Round(x + (cap - capText) / 2), capLetters.Baseline(y, height), row.Key, row.Hot ? Colors.Black : Style.Ink, Halo.None);
        if (row.Progress is > 0)
        {
            var bar = Mathf.Round(0.1875f * r);
            DrawRect(new Rect2(x, box.End.Y - bar, cap * (float)row.Progress, bar), Style.Sig);
        }
        Pen.Text(this, letters, Mathf.Round(x + cap + 0.7f * r), letters.Baseline(y, height), row.Text, row.Hot ? Style.GoalInk : Style.Ink);
    }
}

/// <summary>What is being said, with speaker and the key that skips it.</summary>
public sealed partial class SubtitlePart : Part
{
    private static readonly Color Falk = new("f0b98f"), Recording = new("dfe9ec");
    private Letters _who = null!, _say = null!, _skip = null!;
    private string? _votes;
    private List<FlowLine> _lines = [];
    private string _spoken = "", _speaker = "", _skipKey = "", _skipText = "";
    /// <summary>With a crew nobody skips alone: votes stand there instead of the hint about holding the key.</summary>
    public bool Crewed { get; set; }

    private float _glass;

    /// <summary>On the windscreen: width of the lines in px. 0 = above the lower edge of the picture.</summary>
    public float Glass
    {
        set
        {
            if (_glass == value) return;
            _glass = value;
            Break();
            QueueRedraw();
        }
    }

    private const float GlassLine = 1.32f * 1.28f, GlassHead = 0.88f * 1.5f;
    /// <summary>Height of a subtitle of two lines on the windscreen, px.</summary>
    public float GlassTall => (GlassHead + 2 * GlassLine) * M.Rem;

    private float SayWidth => _glass > 0 ? _glass : M.Touch ? (float)P.Subtitle.W - 1.2f * M.Rem : (float)HudLayout.SubtitleWidth(M.Width, M.Rem);

    /// <summary>Letters that fit on one page.</summary>
    public int PageLength => _glass > 0 ? HudLayout.GlassPageLength(_glass, M.Rem) : M.Touch ? HudLayout.TouchPageLength(SayWidth, M.Speech(1.32f)) : HudLayout.PageLength(M.Width, M.Rem);

    private string SkipText(string? votes) => !Crewed ? Loc.L("\u00a0weiter · halten: Gespräch überspringen", "\u00a0next · hold: skip conversation")
        : Loc.L("\u00a0weiter", "\u00a0next") + (votes is null ? "" : $"   ·   {votes}");

    protected override void Arrange()
    {
        _who = new Letters(Style.Text, M.Font(0.88f));
        _say = new Letters(Style.Text, M.Speech(1.32f));
        _skip = new Letters(Style.Text, M.Font(0.8f));
        Break();
    }

    private void Break()
    {
        var width = SayWidth;
        _lines = RichText.Layout(_spoken, width, _say, rich: false, balanced: true);
        // A page that was begun somewhere with longer lines still gets no third one here.
        while (_glass > 0 && _lines.Count > 2 && width < 0.9f * M.Width)
        {
            width += M.Rem;
            _lines = RichText.Layout(_spoken, width, _say, rich: false, balanced: true);
        }
    }

    public void Refresh(UiState state, float bottom)
    {
        On = state.SubtitleShown;
        if (state.Spoken is not { } spoken) return;
        if (M.Touch) MoveTo((float)P.Subtitle.MiddleX, Mathf.Min((float)P.Subtitle.Bottom, M.Height - bottom));
        else MoveTo(M.Width / 2, M.Height - bottom);
        if (spoken == _spoken && state.Speaker == _speaker && state.SkipKey == _skipKey && ReferenceEquals(state.SkipVotes, _votes)) return;
        (_spoken, _speaker, _skipKey, _votes) = (spoken, state.Speaker, state.SkipKey, state.SkipVotes);
        _skipText = SkipText(_votes);
        Break();
        QueueRedraw();
    }

    /// <summary>Lines that this would take, for checks.</summary>
    internal int LinesOf(string page) => RichText.Layout(page, SayWidth, _say, rich: false, balanced: true).Count;

    /// <summary>What it covers with its letters, px; nothing on a touchscreen, see <see cref="Place"/>.</summary>
    public Rect2 Extent
    {
        get
        {
            if (!On || M.Touch) return default;
            float text = Pen.Width(_lines) / 2, left = -text, right = text;
            if (_glass > 0)
            {
                (left, right) = (Mathf.Min(left, HeadLeft), Mathf.Max(right, HeadLeft + HeadWidth));
            }
            else
            {
                right = Mathf.Max(text, Mathf.Max(_who.Width(UiState.SpeakerName(_speaker)), SkipWidth) / 2);
                left = -right;
            }
            var height = _glass > 0 ? (GlassHead + _lines.Count * GlassLine) * M.Rem : FlatTall;
            return new Rect2(Position.X + left, Position.Y - height, right - left, height);
        }
    }

    private float SkipWidth => (float)_skip.Key(_skipKey) + _skip.Width(_skipText);
    private float SkipHeight => Mathf.Max(0.8f * 1.5f * M.Rem, Mathf.Round(_skip.KeySize * 1.4f) + 2 * M.Line);
    /// <summary>Height above the lower edge of the picture: name, text and the line about the key.</summary>
    private float FlatTall => 0.5f * M.Rem + 0.88f * 1.3f * M.Rem + _lines.Count * (1.32f * 1.36f * M.Rem) + 0.3f * M.Rem + SkipHeight + 0.65f * M.Rem;

    /// <summary>Left end of the line with name and key. It is in the middle, unless it would reach beyond the text on the right, where the receiver can stand.</summary>
    private float HeadLeft => Mathf.Min(-HeadWidth / 2, Mathf.Max(_glass, Pen.Width(_lines)) / 2 - HeadWidth);
    private float HeadWidth => _who.Width(UiState.SpeakerName(_speaker)) + 0.8f * M.Rem + (float)_skip.Key(_skipKey) + _skip.Width(_skipText);

    /// <summary>Name and key stand in one line above the text, so that it stays low and hides little.</summary>
    private void DrawGlass()
    {
        float r = M.Rem, head = GlassHead * r, line = GlassLine * r, y = Mathf.Round(-head - _lines.Count * line);
        var extent = Extent;
        Pen.Haze(this, extent with { Position = extent.Position - Position }, r);
        var who = UiState.SpeakerName(_speaker);
        var x = Mathf.Round(HeadLeft);
        var baseline = _who.Baseline(y, head);
        Pen.Text(this, _who, x, baseline, who, WhoColor(_speaker) == Style.Dim ? Style.DimHud : WhoColor(_speaker), Halo.GlassSmall);
        x += _who.Width(who) + 0.8f * r;
        _skip.DrawKey(this, x, baseline, _skipKey, new Color(Style.Ink, 0.6f), M.Line, true);
        Pen.Text(this, _skip, Mathf.Round(x + (float)_skip.Key(_skipKey)), baseline, _skipText, new Color(Style.Ink, 0.88f), Halo.GlassSmall);
        Pen.Lines(this, _say, _lines, 0, y + head, line, M.Line, _speaker == "johanna" ? Recording : Style.Ink, Halo.Glass, 0.5f);
    }

    /// <summary>What is written on a touchscreen, name and text, px of the screen: the place to tap.</summary>
    public Zone Place
    {
        get
        {
            if (!On || _lines.Count == 0) return default;
            float r = M.Rem, width = Mathf.Max(Pen.Width(_lines), _who.Width(UiState.SpeakerName(_speaker))) + 2 * r, height = (_lines.Count * 1.32f * 1.3f + 0.88f * 1.3f + 0.55f) * r;
            return new Zone(Position.X - width / 2, Position.Y - height, width, height);
        }
    }

    private static Color WhoColor(string speaker) => speaker switch { "falk" => Falk, "johanna" => Style.Ear, _ => Style.Dim };

    /// <summary>On a touchscreen one taps the text itself to go on, so there is no line about a key. The votes of the crew stand beside the name.</summary>
    private void DrawTouch()
    {
        float r = M.Rem, whoHeight = 0.88f * 1.3f * r, sayHeight = 1.32f * 1.3f * r;
        // The dark band fades out beside the text.
        var width = Mathf.Clamp(Pen.Width(_lines) + 6 * r, 0.6f * (float)P.Subtitle.W, (float)P.Subtitle.W + 5 * r);
        var y = -(_lines.Count * sayHeight + whoHeight + 0.55f * r);
        Pen.Band(this, new Rect2(Mathf.Round(-width / 2), Mathf.Round(y - 0.25f * r), width, -y + 0.25f * r), 0.16f);
        var who = UiState.SpeakerName(_speaker);
        var votes = Crewed && _votes is not null ? $"   ·   {_votes}" : "";
        var x = -(_who.Width(who) + _who.Width(votes)) / 2;
        Pen.Text(this, _who, Mathf.Round(x), _who.Baseline(y, whoHeight), who, WhoColor(_speaker), Halo.Subtitle);
        if (votes.Length > 0) Pen.Text(this, _who, Mathf.Round(x + _who.Width(who)), _who.Baseline(y, whoHeight), votes, Style.Dim, Halo.Subtitle);
        Pen.Lines(this, _say, _lines, 0, y + whoHeight + 0.1f * r, sayHeight, M.Line, _speaker == "johanna" ? Recording : Style.Ink, Halo.Subtitle, 0.5f);
    }

    public override void _Draw()
    {
        if (M.Touch)
        {
            DrawTouch();
            return;
        }
        if (_glass > 0)
        {
            DrawGlass();
            return;
        }
        float r = M.Rem, whoHeight = 0.88f * 1.3f * r, sayHeight = 1.32f * 1.36f * r, skipHeight = SkipHeight;
        var who = UiState.SpeakerName(_speaker);
        var skip = _skipText;
        var skipWidth = SkipWidth;
        // A text of two lines fills the whole width, as in the browser.
        var text = _lines.Count > 1 ? (float)HudLayout.SubtitleWidth(M.Width, r) : Pen.Width(_lines);
        var width = Mathf.Max(Mathf.Max(text, _who.Width(who)), skipWidth) + 6 * r;
        var height = FlatTall;
        var y = -height;
        Pen.Band(this, new Rect2(Mathf.Round(-width / 2), Mathf.Round(y), width, height), 0.16f);
        y += 0.5f * r;
        Pen.Text(this, _who, Mathf.Round(-_who.Width(who) / 2), _who.Baseline(y, whoHeight), who, WhoColor(_speaker), Halo.Subtitle);
        y += whoHeight;
        y = Pen.Lines(this, _say, _lines, 0, y, sayHeight, M.Line, _speaker == "johanna" ? Recording : Style.Ink, Halo.Subtitle, 0.5f);
        y += 0.3f * r;
        var x = -skipWidth / 2;
        var baseline = _skip.Baseline(y, skipHeight);
        _skip.DrawKey(this, x, baseline, _skipKey, Style.Dim, M.Line);
        Pen.Text(this, _skip, Mathf.Round(x + (float)_skip.Key(_skipKey)), baseline, skip, Style.Dim, Halo.Subtitle);
    }
}

/// <summary>Name of a place in large letters, with date.</summary>
public sealed partial class TitlePart : Part
{
    private Letters _big = null!, _small = null!;
    private List<FlowLine> _lines = [];
    private string _title = "", _above = "";
    /// <summary>A whole sentence of the crew's journey (.card.satz): smaller, and at the top.</summary>
    private bool _sentence;
    private int _version;
    private float _t, _gone = 1;
    private bool _shown;

    protected override void Arrange()
    {
        _small = new Letters(Style.Text, M.Font(1.15f));
        Break();
    }

    private float BigSize => _sentence ? M.Width <= 760 || (M.Touch && M.Tiny) ? 2 : 2.9f : M.Touch && M.Low ? 4.4f : 5.4f;
    private float Left => M.Touch ? (float)P.Goal.X : 0.07f * M.Width;
    private float BigHeight => (_sentence ? 1.05f : 0.95f) * BigSize * M.Rem;
    private float SmallHeight => 1.15f * 1.45f * M.Rem;
    private float Tall => (_above.Length > 0 ? SmallHeight + 0.5f * M.Rem : 0) + _lines.Count * BigHeight;

    /// <summary>What it covers with its line and letters, px; empty when there is none.</summary>
    public Rect2 Extent => Visible ? new Rect2(Position.X, Position.Y - Tall, 1.35f * M.Rem + Mathf.Max(Pen.Width(_lines), _above.Length > 0 ? _small.Width(_above) : 0), Tall + Below) : default;
    /// <summary>The tails of the letters in the last line hang a little out of it.</summary>
    private float Below => 0.15f * BigSize * M.Rem;

    private void Break()
    {
        _big = new Letters(Style.Big, M.Font(BigSize));
        _lines = RichText.Layout(_title, (_sentence ? M.Width <= 760 ? 0.46f : 0.6f : 0.8f) * M.Width, _big, rich: false, balanced: true);
    }

    public void Refresh(UiState state, float bottom, float real)
    {
        if (state.TitleVersion != _version)
        {
            _version = state.TitleVersion;
            (_title, _above, _sentence) = (state.TitleBig, state.TitleSmall, state.TitleIsSentence);
            _t = 0;
            Break();
            QueueRedraw();
        }
        _shown = state.TitleShown;
        _gone = _shown ? 0 : Mathf.Min(1, _gone + real / 0.9f);
        Visible = _gone < 1 && !state.Covered;
        if (!Visible) return;
        // On a touchscreen above everything one can press.
        var end = M.Touch ? (float)Math.Min(P.Actions.Y, P.LeftHanded ? P.Buttons.Y : P.StickRest.Y) - M.Gap : M.Height - bottom;
        MoveTo(Left, _sentence ? 0.24f * M.Height + Tall : end);
        if (_t < 2)
        {
            _t += real;
            QueueRedraw();
        }
        if (Modulate.A != 1 - _gone) Modulate = new Color(1, 1, 1, 1 - _gone);
    }

    public override void _Draw()
    {
        float r = M.Rem, bigHeight = BigHeight, smallHeight = SmallHeight;
        var above = _above.Length > 0 ? smallHeight + 0.5f * r : 0;
        var top = -(above + _lines.Count * bigHeight);
        // The line drops down first, then the letters appear.
        var drop = 1 - Mathf.Pow(1 - Mathf.Min(1, _t / 0.9f), 3);
        DrawRect(new Rect2(0, Mathf.Round(top + 0.3f * r), Mathf.Round(0.125f * r), (-top - 0.65f * r) * drop), Style.Sig);
        var ink = new Color(Style.Ink, 1 - Mathf.Pow(1 - Mathf.Clamp((_t - 0.25f) / 1.4f, 0, 1), 2));
        var halo = ink.A >= 1 ? Halo.Title : Halo.None;
        if (_above.Length > 0) Pen.Text(this, _small, Mathf.Round(1.35f * r), _small.Baseline(top, smallHeight), _above, ink, halo);
        Pen.Lines(this, _big, _lines, 1.2f * r, top + above, bigHeight, M.Line, ink, halo);
    }
}

/// <summary>Black bars of a film scene.</summary>
public sealed partial class FilmBars : Part
{
    private float _in, _drawn = -1;

    public void Refresh(bool on, float real)
    {
        _in = Mathf.Clamp(_in + (on ? real : -real) / 0.9f, 0, 1);
        Visible = _in > 0;
        if (_in == _drawn) return;
        _drawn = _in;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var height = Mathf.Round(0.095f * M.Height * Mathf.SmoothStep(0, 1, _in));
        DrawRect(new Rect2(0, 0, M.Width, height), Colors.Black);
        DrawRect(new Rect2(0, M.Height - height, M.Width, height), Colors.Black);
    }
}

/// <summary>Warnings of the ship, black on orange and blinking.</summary>
public sealed partial class WarningsPart : Part
{
    private Letters _text = null!;
    private IReadOnlyList<string> _warnings = [];
    private int _version;
    private float _t;

    protected override void Arrange()
    {
        _text = new Letters(Style.Medium, M.Font(1.12f));
        if (!M.Touch) MoveTo(M.Width / 2, 0.17f * M.Height);
    }

    private float RowHeight => Mathf.Round((0.36f + 1.12f * 1.45f) * M.Rem);
    /// <summary>Its size in px; empty without a warning.</summary>
    public Vector2 Extent
    {
        get
        {
            if (!On) return Vector2.Zero;
            var width = 0f;
            // Asked in every frame: foreach over an interface would allocate.
            for (var i = 0; i < _warnings.Count; i++) width = Mathf.Max(width, _text.Width(_warnings[i]));
            return new Vector2(Mathf.Round(width + 1.6f * M.Rem), _warnings.Count * (RowHeight + Mathf.Round(0.3f * M.Rem)));
        }
    }

    /// <summary>On a touchscreen and on the windscreen: middle and upper edge.</summary>
    public void Stand(float x, float y) => MoveTo(x, y);
    /// <summary>Back to where they stand in every other picture.</summary>
    public void Return() => MoveTo(M.Width / 2, 0.17f * M.Height);
    /// <summary>They are there, or still fading out.</summary>
    public bool There => Seen;

    public void Refresh(Readouts r, float real)
    {
        _warnings = r.Warnings;
        On = _warnings.Count > 0;
        // The last ones may still fade out.
        if (On && r.WarningVersion != _version)
        {
            _version = r.WarningVersion;
            QueueRedraw();
        }
        var dark = _t >= 0.5f;
        _t = (_t + real) % 1;
        if (On && dark != _t >= 0.5f) SelfModulate = new Color(1, 1, 1, _t >= 0.5f ? 0.55f : 1);
    }

    public override void _Draw()
    {
        var r = M.Rem;
        var width = 0f;
        foreach (var w in _warnings) width = Mathf.Max(width, _text.Width(w));
        width = Mathf.Round(width + 1.6f * r);
        var height = RowHeight;
        var y = 0f;
        foreach (var w in _warnings)
        {
            DrawRect(new Rect2(Mathf.Round(-width / 2), y, width, height), Style.Sig);
            Pen.Text(this, _text, Mathf.Round(-_text.Width(w) / 2), _text.Baseline(y, height), w, Colors.Black, Halo.None);
            y += height + Mathf.Round(0.3f * r);
        }
    }
}
