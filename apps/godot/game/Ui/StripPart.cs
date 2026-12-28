using Echolot.Core;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>What the line at the top of a touchscreen tells.</summary>
public enum StripMode { None, Flight, Foot, Dive, Trip }

/// <summary>
/// On a touchscreen the instruments are one line at the top, because the lower corners belong to the thumbs. The first readings are always there; as
/// many of the others follow as there is room for.
/// </summary>
public sealed partial class StripPart(Readouts r) : Part
{
    /// <param name="Widest">The text whose width is kept free, so that nothing moves when a digit is added.</param>
    private readonly record struct Cell(string Label, string Value, string Unit, string Widest, double? Bar = null, bool Hot = false);

    /// <summary>On a tablet there would be room for all of them, but nobody reads ten numbers.</summary>
    private const int Most = 6;
    private const float NumberSize = 1.32f, LabelSize = 0.88f, Spacing = -0.03f;
    private readonly List<Cell> _cells = [];
    private readonly float[] _widths = new float[Most];
    private Letters _number = null!, _unit = null!, _label = null!, _place = null!;
    private StripMode _mode;
    private int _version = -1;
    private bool _landing;

    /// <summary>There is room for the artificial horizon at its left end.</summary>
    public static bool HasHorizon(in Metrics m, in TouchPlan plan) => plan.Strip.W > 25 * m.Rem;

    /// <summary>Number of readings that are shown, for tests.</summary>
    public int Shown { get; private set; }

    protected override void Arrange()
    {
        _number = new Letters(Style.Mono, M.Font(NumberSize));
        _unit = new Letters(Style.Text, M.Font(0.9f));
        _label = new Letters(Style.Text, M.Font(LabelSize));
        _place = new Letters(Style.Medium, M.Font(1));
        _version = -1;
        if (!M.Touch) return;
        MoveTo((float)P.Strip.X, (float)P.Strip.Y);
        Size = P.Strip.Rect().Size;
    }

    public void Refresh(StripMode mode, int version, bool landing)
    {
        On = mode != StripMode.None;
        if (!On || (mode == _mode && version == _version && landing == _landing)) return;
        (_mode, _version, _landing) = (mode, version, landing);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_mode == StripMode.Trip)
        {
            DrawTrip();
            return;
        }
        _cells.Clear();
        switch (_mode)
        {
            case StripMode.Flight: Flight(); break;
            case StripMode.Foot: Foot(); break;
            case StripMode.Dive: Dive(); break;
        }
        DrawCells();
    }

    // ---------- Which readings, the most important ones first ----------

    private void Flight()
    {
        _cells.Add(new Cell(Loc.L("Tempo", "Speed"), r.Speed.Text, r.SpeedUnit.Text, "88,88"));
        if (_landing && r.Radar.Text.Length > 0) Add(Loc.L("Über Grund", "Above ground"), r.Radar.Text, "8.888");
        else _cells.Add(new Cell(Loc.L("Höhe", "Altitude"), r.Altitude.Text, r.AltitudeUnit.Text, "8.888"));
        Add(r.Sinking ? Loc.L("Sinken", "Sink") : Loc.L("Steigen", "Climb"), r.Climb.Text, "888", _landing && r.SinkBad);
        var fuel = new Cell(Loc.L("Treibstoff", "Fuel"), "", "", "", r.Fuel.Value, r.FuelLow);
        if (r.FuelLow) _cells.Add(fuel);
        if (r.Warp.Text.Length > 0) _cells.Add(new Cell(Loc.L("Zeitraffer", "Time-lapse"), r.Warp.Text, "", "×888"));
        if (_landing) _cells.Add(new Cell(Loc.L("Fahrwerk", "Gear"), "", r.Gear.Text, ""));
        if (!r.FuelLow) _cells.Add(fuel);
        _cells.Add(new Cell(Loc.L("Kurs", "Heading"), r.Heading.Text, "", "888°"));
        if (r.Pressure.Text.Length > 0) Add(Loc.L("Außendruck", "Pressure"), r.Pressure.Text, "8.888");
        _cells.Add(new Cell(Loc.L("Schub", "Thrust"), "", "", "", r.Thrust.Value));
        if (!_landing) _cells.Add(new Cell(Loc.L("Fahrwerk", "Gear"), "", r.Gear.Text, ""));
    }

    private void Foot()
    {
        _cells.Add(new Cell(Loc.L("Sauerstoff", "Oxygen"), r.Oxygen.Text, "%", "100", null, r.OxygenLow));
        _cells.Add(new Cell("Kormoran", r.ShipDistance.Text, r.ShipDistanceUnit.Text, "888"));
        _cells.Add(new Cell(Loc.L("Kaltgas", "Cold gas"), "", "", "", r.Gas.Value));
        Add(Loc.L("Außen", "Outside"), r.Outdoors.Text, "−888");
        Add(Loc.L("Schwerkraft", "Gravity"), r.Gravity.Text, "8,888");
        Add(Loc.L("Anzugdruck", "Suit pressure"), r.SuitPressure.Text, "888");
        _cells.Add(new Cell(Loc.L("Helmlampe", "Helmet lamp"), "", r.Lamp ? Loc.L("an", "on") : Loc.L("aus", "off"), ""));
    }

    private void Dive()
    {
        _cells.Add(new Cell(Loc.L("Tiefe", "Depth"), r.Depth.Text, "m", "8.888"));
        Add(Loc.L("Fahrt", "Speed"), r.DiveSpeed.Text, "88,8");
        _cells.Add(new Cell(Loc.L("Kurs", "Heading"), r.DiveHeading.Text, "", "888°"));
        Add(Loc.L("Wasserdruck", "Water pressure"), r.WaterPressure.Text, "88,8");
        _cells.Add(new Cell(Loc.L("Scheinwerfer", "Floodlights"), "", r.DiveLampText, ""));
        Add(Loc.L("Wasser", "Water"), r.Water.Text, "−88");
    }

    /// <summary>A reading that comes with its unit in one text.</summary>
    private void Add(string label, string text, string widest, bool hot = false)
    {
        var space = text.LastIndexOf(' ');
        var number = space > 0 && char.IsAsciiDigit(text[space - 1]);
        _cells.Add(number ? new Cell(label, text[..space], text[(space + 1)..], widest, null, hot) : new Cell(label, "", text, "", null, hot));
    }

    // ---------- Drawing ----------

    private float WidthOf(in Cell c)
    {
        if (c.Bar is not null) return Mathf.Max(_label.Width(c.Label), 4.4f * M.Rem);
        var number = c.Value.Length > 0 ? Mathf.Max(Pen.NumberWidth(_number, c.Value, Spacing), Pen.NumberWidth(_number, c.Widest, Spacing)) + 0.25f * M.Rem : 0;
        return Mathf.Max(_label.Width(c.Label), number + _unit.Width(c.Unit));
    }

    /// <summary>The whole upper edge is a little darker, so that the line can be read in front of bright ice.</summary>
    private void Darken()
    {
        Darken(this, new Rect2(-Position.X, -Position.Y, M.Width, Position.Y + 1.9f * Size.Y));
    }

    internal static void Darken(CanvasItem on, Rect2 box) =>
        Pen.Gradient(on, box, true, (0, new Color(Style.Band, 0.62f)), (0.4f, new Color(Style.Band, 0.42f)), (1, new Color(Style.Band, 0)));

    private void DrawCells()
    {
        float rem = M.Rem, gap = 0.75f * rem, room = Size.X, left = 0;
        if (_mode == StripMode.Flight && HasHorizon(M, P)) left = Size.Y + gap;
        var sum = left - gap;
        Shown = 0;
        while (Shown < _cells.Count && Shown < Most)
        {
            _widths[Shown] = WidthOf(_cells[Shown]);
            if (sum + gap + _widths[Shown] > room) break;
            sum += gap + _widths[Shown];
            Shown++;
        }
        // Air between the readings, but they stay together.
        if (Shown > 1) gap += Mathf.Min(1.1f * rem, (room - sum) / (Shown - 1));
        float number = NumberSize * 1.2f * rem, label = LabelSize * 1.35f * rem, top = Mathf.Round((Size.Y - number - label) / 2), x = left;
        Darken();
        for (var i = 0; i < Shown; i++)
        {
            var c = _cells[i];
            var at = Mathf.Round(x);
            var baseline = _number.Baseline(top, number);
            if (c.Bar is { } bar)
            {
                var line = Mathf.Max(2, Mathf.Round(0.1875f * rem));
                var place = new Rect2(at, Mathf.Round(top + number * 0.62f), _widths[i], line);
                DrawRect(place, Style.Faint);
                DrawRect(new Rect2(place.Position, new Vector2(place.Size.X * (float)bar, line)), c.Hot ? Style.Sig : Style.Ink);
            }
            else
            {
                var end = c.Value.Length > 0 ? at + Pen.Number(this, _number, at, baseline, c.Value, c.Hot ? Style.Sig : Style.Ink, Halo.Hud, Spacing) + 0.25f * rem : at;
                Pen.Text(this, _unit, Mathf.Round(end), baseline, c.Unit, c.Value.Length > 0 ? Style.DimHud : Style.Ink);
            }
            Pen.Text(this, _label, at, _label.Baseline(top + number, label), c.Label, c.Hot ? Style.Sig : Style.DimHud);
            x += _widths[i] + gap;
        }
    }

    /// <summary>The journey between two worlds: both ends, the line with the plumb bob, day and distance.</summary>
    private void DrawTrip()
    {
        float rem = M.Rem, width = Mathf.Min(Size.X, 30 * rem), left = Mathf.Round((Size.X - width) / 2), high = 1.35f * rem, low = 1.25f * rem;
        var top = Mathf.Round((Size.Y - high - low - 0.7f * rem) / 2);
        Darken();
        var baseline = _place.Baseline(top, high);
        Pen.Text(this, _place, left, baseline, r.From.Text, Style.Ink);
        Pen.Text(this, _place, Mathf.Round(left + width - _place.Width(r.To.Text)), baseline, r.To.Text, Style.Ink);
        var lineY = Mathf.Round(top + high + 0.35f * rem);
        DrawRect(new Rect2(left, lineY, width, M.Line), Style.Faint);
        var done = Mathf.Round(width * (float)r.Way.Value);
        DrawRect(new Rect2(left, lineY, done, M.Line), Style.Sig);
        Pen.Diamond(this, new Vector2(left + done, lineY + M.Line / 2), 0.3f * rem, Style.Sig);
        baseline = _label.Baseline(lineY + 0.35f * rem, low);
        Pen.Text(this, _label, left, baseline, r.Days.Text, Style.DimHud);
        Pen.Text(this, _label, Mathf.Round(left + width - _label.Width(r.Left.Text)), baseline, r.Left.Text, Style.DimHud);
    }
}
