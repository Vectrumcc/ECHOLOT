using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;
using Echolot.Game.Render;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// The two instruments in the helmet, in first person on foot: air on the left, the way back on the right. They stand on the inside of the
/// pane, bend with it and lean with its rim. Where and how much is calculated in Core: <see cref="HelmetPane"/>, <see cref="HelmetLook"/>.
/// </summary>
internal sealed class HelmetParts(GameCore g, Readouts r, Markers markers)
{
    /// <summary>A marker at the edge and its distance fit between an instrument and whatever stands above it, rem.</summary>
    private const float MarkerRoom = 3.2f;
    /// <summary>Upper edge of the flat instruments above the bottom of the picture, with the marker above them; rem.</summary>
    private const float FlatTop = 12.2f;

    private readonly LowAirFlicker _flicker = new();
    private float _ceiling = float.NaN;

    public HelmetPart Left { get; } = new(new AirPage(r), false);
    public HelmetPart Right { get; } = new(new WayPage(r), true);

    /// <param name="places">Whether the helmet has the instruments at all.</param>
    /// <param name="ceiling">Lower edge of what stands above them, px.</param>
    /// <param name="real">Real seconds.</param>
    public void Refresh(HudPlaces places, in Metrics m, float ceiling, float real)
    {
        var before = Left.On || Right.On;
        Left.On = r.OnFoot && places.Of(HudItem.Suit) == HudPlace.Helmet;
        Right.On = r.OnFoot && places.Of(HudItem.SuitRight) == HudPlace.Helmet;
        if (!(Left.On || Right.On) || g.Get<Eva>("eva") is not { } eva)
        {
            markers.LiftedBy = 0;
            return;
        }
        if (!before) _flicker.Reset(r.OxygenLow);
        _flicker.Follow(real, r.OxygenLow);
        // What stands above comes and goes at once; the instruments glide.
        ceiling += MarkerRoom * m.Rem;
        _ceiling = before && !float.IsNaN(_ceiling) ? Mathf.Lerp(_ceiling, ceiling, 1 - Mathf.Exp(-real * 8)) : ceiling;
        var pane = Left.Pane;
        var look = HelmetLook.Of(pane, eva.VisorFog, eva.VisorGold);
        var down = HelmetPane.Down(eva.Pitch);
        var up = Mathf.Min(Left.Follow(eva, down, _ceiling, look, _flicker.Strength), Right.Follow(eva, down, _ceiling, look, 1));
        markers.LiftedBy = Math.Max(0, m.Height - (pane.Top + up) - FlatTop * m.Rem);
    }
}

/// <summary>One of them: a small picture that is only drawn when a value in it has changed, on a bent grid of triangles.</summary>
public sealed partial class HelmetPart : Part
{
    private const int Columns = 12, Rows = 8;
    /// <summary>The picture is larger than on the screen, so that letters on the bent grid stay sharp.</summary>
    private const float Sharp = 2;
    /// <summary>Room around the contents for halos and for long numbers, which grow towards the middle of the window; rem.</summary>
    private const float Around = 0.9f, Inner = 2.2f;
    /// <summary>How far the thickest mist spreads the letters, rem.</summary>
    private const float Soft = 0.06f;

    private static readonly StringName Page = "uPage", LookName = "uLook", StrengthName = "uStrength", SoftName = "uSoft", TintName = "uTint";

    private readonly bool _right;
    private readonly HelmetPage _page;
    private readonly SubViewport _picture = new()
    {
        Disable3D = true,
        TransparentBg = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        RenderTargetClearMode = SubViewport.ClearMode.Always,
        GuiDisableInput = true,
        HandleInputLocally = false,
    };
    private readonly ShaderMaterial _glass = new() { Shader = Assets.Keep<Shader>("res://shaders/canvas_helmet.gdshader") };
    private readonly Vector2[] _points = new Vector2[(Columns + 1) * (Rows + 1)], _uvs = new Vector2[(Columns + 1) * (Rows + 1)];
    private readonly Color[] _colors = new Color[(Columns + 1) * (Rows + 1)];
    private readonly int[] _indices = new int[Columns * Rows * 6];
    private Vector4 _look;
    private Vector2 _strength = Vector2.One;

    public HelmetPart(HelmetPage page, bool right)
    {
        (_page, _right) = (page, right);
        _picture.AddChild(page);
        AddChild(_picture);
        Material = _glass;
        Array.Fill(_colors, Colors.White);
        for (int y = 0, n = 0; y < Rows; y++)
        for (var x = 0; x < Columns; x++)
        {
            int a = y * (Columns + 1) + x, b = a + Columns + 1;
            (_indices[n++], _indices[n++], _indices[n++], _indices[n++], _indices[n++], _indices[n++]) = (a, a + 1, b, a + 1, b + 1, b);
        }
    }

    public HelmetPane Pane { get; private set; } = new(1280, 720, 16);
    /// <summary>For checks: how often the picture has been drawn.</summary>
    internal int Drawn => _page.Drawn;
    /// <summary>For checks: draws the picture again.</summary>
    internal void Redraw() => _page.QueueRedraw();

    private Vector2 Corner => new(-(_right ? Inner : Around) * M.Rem, -Around * M.Rem);
    private Vector2 Extent => new((float)Pane.Wide + (Inner + Around) * M.Rem, (float)Pane.Tall + 2 * Around * M.Rem);

    protected override void Arrange()
    {
        Pane = new HelmetPane(M.Width, M.Height, M.Rem);
        for (int y = 0, n = 0; y <= Rows; y++)
        for (var x = 0; x <= Columns; x++, n++)
        {
            _uvs[n] = new Vector2((float)x / Columns, (float)y / Rows);
            _points[n] = OnPane(Corner + _uvs[n] * Extent);
        }
        var size = (Extent * Sharp).Ceil();
        if (_picture.Size != (Vector2I)size) _picture.Size = (Vector2I)size;
        _page.Position = -Corner * Sharp;
        _page.Fit(new Metrics(M.Width * Sharp, M.Height * Sharp, M.Rem * Sharp), (float)Pane.Wide * Sharp);
        _glass.SetShaderParameter(Page, _picture.GetTexture());
        _glass.SetShaderParameter(TintName, new Vector3((float)HelmetLook.Tint.X, (float)HelmetLook.Tint.Y, (float)HelmetLook.Tint.Z));
        _glass.SetShaderParameter(SoftName, new Vector2(Soft * M.Rem, Soft * M.Rem) / Extent);
    }

    private Vector2 OnPane(Vector2 at)
    {
        var (x, y) = Pane.At(_right, at.X, at.Y);
        return new Vector2((float)x, (float)y);
    }

    /// <summary>Moves with the rim and takes on mist and tint. Returns how far down it has moved, px.</summary>
    internal float Follow(Eva eva, double down, double ceiling, in HelmetLook look, double flicker)
    {
        if (!On) return 0;
        _page.Refresh();
        var (x, y) = Pane.Shift(_right, eva.HeadLagX, eva.HeadLagY, down, ceiling);
        // Steps of an eighth of a pixel cannot be seen, and at rest nothing moves any more.
        var at = new Vector2(MathF.Round((float)x * 8) / 8, MathF.Round((float)y * 8) / 8);
        if (at != Position) Position = at;
        var seen = new Vector4((float)look.MistTop, (float)look.MistBottom, (float)look.GoldTop, (float)look.GoldBottom);
        if (seen != _look) _glass.SetShaderParameter(LookName, _look = seen);
        var strength = new Vector2((float)HelmetLook.Strength(look.MistTop, flicker), (float)HelmetLook.Strength(look.MistBottom, flicker));
        if (strength != _strength) _glass.SetShaderParameter(StrengthName, _strength = strength);
        return at.Y;
    }

    public override void _Draw()
    {
        var bounds = new Rect2(_points[0], Vector2.Zero);
        foreach (var point in _points) bounds = bounds.Expand(point);
        // Godot takes a list of triangles for a single point at the origin, and leaves it out as soon as that has moved beyond the edge of the window.
        RenderingServer.CanvasItemSetCustomRect(GetCanvasItem(), true, bounds);
        RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), _indices, _points, _colors, _uvs);
    }

    /// <summary>For checks: where the pane shows a part of the page, px of the window.</summary>
    internal Rect2 InWindow(Rect2 onPage)
    {
        var at = onPage.Position / Sharp;
        var size = onPage.Size / Sharp;
        var box = new Rect2(OnPane(at), Vector2.Zero);
        foreach (var corner in (Vector2[])[new(1, 0), new(0, 1), new(1, 1)]) box = box.Expand(OnPane(at + size * corner));
        return GetGlobalTransformWithCanvas() * box;
    }

    /// <summary>For checks: the picture has room for a text at this place of the page.</summary>
    internal bool Fits(Rect2 onPage) => new Rect2(Vector2.Zero, _picture.Size).Encloses(new Rect2(_page.Position + onPage.Position, onPage.Size));

    /// <summary>For checks: the part that carries this page.</summary>
    internal static HelmetPart Of(HelmetPage page) => (HelmetPart)page.GetParent().GetParent();
    /// <summary>For checks: size of a letter in the window against that on the page.</summary>
    internal const float OnScreen = 1 / Sharp;
}

/// <summary>
/// What is printed on the pane: a large number, what it means, a thin scale and three readings. Letters have a soft halo instead of a
/// dark box behind them.
/// </summary>
public abstract partial class HelmetPage : Control
{
    private const float NumberSize = 2.25f, CaptionSize = 0.88f, ValueSize = 0.88f, RowTall = 1.32f, ScaleAt = 3.62f, RowsAt = 3.95f;
    private const float Tight = -0.03f;
    /// <summary>Secondary letters have to stand in front of sunlit ground, so they are hardly weaker.</summary>
    private static readonly Color Second = new(Style.Ink, 0.9f), Thin = new(Style.Ink, 0.7f);

    private Letters _number = null!, _unit = null!, _index = null!, _caption = null!, _value = null!;
    protected Metrics M { get; private set; }
    private float _wide;

    protected HelmetPage() => MouseFilter = MouseFilterEnum.Ignore;

    internal int Drawn { get; private set; }

    /// <param name="wide">Width of the contents, px of the picture.</param>
    public void Fit(in Metrics m, float wide)
    {
        (M, _wide) = (m, wide);
        _number = new Letters(Style.Mono, m.Font(NumberSize));
        _unit = new Letters(Style.Medium, m.Font(1));
        _index = new Letters(Style.Text, m.Font(0.62f));
        _caption = new Letters(Style.Medium, m.Font(CaptionSize));
        _value = new Letters(Style.Mono, m.Font(ValueSize));
        QueueRedraw();
    }

    /// <summary>Draws again if one of its values has changed.</summary>
    public void Refresh()
    {
        if (Changed()) QueueRedraw();
    }

    protected abstract bool Changed();
    protected abstract void DrawPage();

    public override void _Draw()
    {
        Drawn++;
        DrawPage();
        // Here and not where the change was noticed: what is drawn now belongs into the picture.
        ((SubViewport)GetParent()).RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    protected void Head(string number, string unit, string caption, bool right, bool hot)
    {
        var r = M.Rem;
        var ink = hot ? Style.Sig : Style.Ink;
        // The font has no small digit two.
        var oxygen = unit.EndsWith('₂');
        if (oxygen) unit = unit[..^1];
        float digits = Pen.NumberWidth(_number, number, Tight), units = _unit.Width(unit) + (oxygen ? _index.Width("2") : 0), gap = 0.32f * r;
        var x = Mathf.Round(right ? _wide - digits - gap - units : 0);
        var baseline = _number.Baseline(0, 1.9f * r);
        x += Pen.Number(this, _number, x, baseline, number, ink, Halo.Helmet, Tight);
        x = Mathf.Round(x + gap);
        Pen.Text(this, _unit, x, baseline, unit, hot ? Style.Sig : Second, Halo.Helmet);
        if (oxygen) Pen.Text(this, _index, x + _unit.Width(unit), baseline + 0.12f * r, "2", hot ? Style.Sig : Second, Halo.Helmet);
        Pen.Text(this, _caption, Mathf.Round(right ? _wide - _caption.Width(caption) : 0), _caption.Baseline(2 * r, 1.2f * r), caption, hot ? Style.Sig : Second, Halo.Helmet);
    }

    /// <summary>A thin line over the whole width, on which the bend of the pane can be seen; with a value it is a scale.</summary>
    protected void Ruler(double? value, bool hot)
    {
        float r = M.Rem, y = ScaleAt * r, line = 0.055f * r;
        Line(0, _wide, y, line, Thin);
        if (value is not { } part) return;
        for (var i = 0; i <= 4; i++)
        {
            var x = Mathf.Clamp(_wide * i / 4, line / 2, _wide - line / 2);
            var tall = (i % 2 == 0 ? 0.34f : 0.22f) * r;
            Shade(new Rect2(x - line / 2, y - tall, line, tall));
            DrawRect(new Rect2(x - line / 2, y - tall, line, tall), Thin);
        }
        Line(0, _wide * (float)part, y, 0.15f * r, hot ? Style.Sig : Style.Ink);
    }

    /// <summary>One of the readings below the scale.</summary>
    protected void Row(int n, string label, string value, double? bar = null)
    {
        float r = M.Rem, tall = RowTall * r, y = RowsAt * r + n * tall;
        var baseline = _caption.Baseline(y, tall);
        Pen.Text(this, _caption, 0, baseline, label, Second, Halo.Helmet);
        if (bar is { } part)
        {
            float wide = 4.6f * r, middle = y + tall / 2 + 0.04f * r;
            Line(_wide - wide, wide, middle, 0.055f * r, Thin);
            Line(_wide - wide, wide * (float)part, middle, 0.15f * r, Style.Ink);
        }
        else Pen.Number(this, _value, _wide - Pen.NumberWidth(_value, value), baseline, value, Style.Ink, Halo.Helmet);
    }

    private void Line(float x, float wide, float y, float thick, Color color)
    {
        if (wide <= 0) return;
        var line = new Rect2(x, y - thick / 2, wide, thick);
        Shade(line);
        DrawRect(line, color);
    }

    private void Shade(Rect2 line)
    {
        DrawRect(line.Grow(0.17f * M.Rem), new Color(0, 0, 0, 0.07f));
        DrawRect(line.Grow(0.1f * M.Rem), new Color(0, 0, 0, 0.12f));
        DrawRect(line.Grow(0.045f * M.Rem), new Color(0, 0, 0, 0.25f));
    }
}

/// <summary>Oxygen, gas for the jets, pressure and temperature.</summary>
public sealed partial class AirPage(Readouts r) : HelmetPage
{
    private string _oxygen = "", _pressure = "", _outside = "";
    private double _bar, _gas;
    private bool _low;

    protected override bool Changed()
    {
        if (ReferenceEquals(_oxygen, r.Oxygen.Text) && ReferenceEquals(_pressure, r.SuitPressure.Text) && ReferenceEquals(_outside, r.Outdoors.Text)
            && _bar == r.OxygenBar.Value && _gas == r.Gas.Value && _low == r.OxygenLow) return false;
        (_oxygen, _pressure, _outside, _bar, _gas, _low) = (r.Oxygen.Text, r.SuitPressure.Text, r.Outdoors.Text, r.OxygenBar.Value, r.Gas.Value, r.OxygenLow);
        return true;
    }

    protected override void DrawPage()
    {
        Head(r.Oxygen.Text, "% O₂", Loc.L("Sauerstoff", "Oxygen"), false, r.OxygenLow);
        Ruler(r.OxygenBar.Value, r.OxygenLow);
        Row(0, Loc.L("Kaltgas", "Cold gas"), "", r.Gas.Value);
        Row(1, Loc.L("Anzugdruck", "Suit pressure"), r.SuitPressure.Text);
        Row(2, Loc.L("Außen", "Outside"), r.Outdoors.Text);
    }
}

/// <summary>Way back to the ship, gravity, lamp and visor.</summary>
public sealed partial class WayPage(Readouts r) : HelmetPage
{
    private string _way = "", _unit = "", _gravity = "";
    private bool _lamp, _visor;

    protected override bool Changed()
    {
        if (ReferenceEquals(_way, r.ShipDistance.Text) && ReferenceEquals(_unit, r.ShipDistanceUnit.Text) && ReferenceEquals(_gravity, r.Gravity.Text)
            && _lamp == r.Lamp && _visor == r.Visor) return false;
        (_way, _unit, _gravity, _lamp, _visor) = (r.ShipDistance.Text, r.ShipDistanceUnit.Text, r.Gravity.Text, r.Lamp, r.Visor);
        return true;
    }

    protected override void DrawPage()
    {
        Head(r.ShipDistance.Text, r.ShipDistanceUnit.Text, Loc.L("bis zur Kormoran", "to the Kormoran"), true, false);
        Ruler(null, false);
        Row(0, Loc.L("Schwerkraft", "Gravity"), r.Gravity.Text);
        Row(1, Loc.L("Helmlampe", "Helmet lamp"), r.Lamp ? Loc.L("an", "on") : Loc.L("aus", "off"));
        Row(2, Loc.L("Sonnenvisier", "Sun visor"), r.Visor ? Loc.L("unten", "down") : Loc.L("oben", "up"));
    }
}
