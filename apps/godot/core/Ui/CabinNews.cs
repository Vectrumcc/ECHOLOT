using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Story;
using Echolot.Core.World;

namespace Echolot.Core.Ui;

/// <summary>A message on the mission display: a note, or what was said over the radio.</summary>
public sealed class CabinMessage
{
    /// <summary>"info", "warn", "log" or "radio".</summary>
    public required string Kind { get; init; }
    public required string Text { get; init; }
    /// <summary>Who speaks; empty for a note.</summary>
    public string Who { get; init; } = "";
}

/// <summary>
/// Everything the integrated displays of the cockpit show besides the values of the ship: objective, messages, warnings, cruise,
/// sample and reception. It also decides what is new: a new thing lights up the frame of its display, and what matters now stands
/// on the glass for a few seconds as well.
/// </summary>
/// <remarks>
/// New is what somebody has not read yet, not what has only come back: a display that gets its power again or a pilot who returns from
/// outside changes nothing. The interface updates it last, so the pages read the frame before.
/// </remarks>
public sealed class CabinNews
{
    /// <summary>Displays with a frame that can light up: warnings, and objective with messages.</summary>
    public const int Flight = 0, Mission = 4;

    /// <summary>Seconds on the glass, and of the lit frame.</summary>
    public const double GlassTime = 5, FrameTime = 4;
    /// <summary>A warning that comes back sooner than this was never away, s.</summary>
    private const double Forgotten = 10;
    /// <summary>So much further than at rest the head may be turned away from a display, rad.</summary>
    private const double Tolerance = 0.15;
    private const int MaxMessages = 5;

    private readonly GameCore g;
    private readonly UiState _state;
    private readonly HudPlaces _places;
    private readonly List<CabinMessage> _messages = [];
    private readonly List<NoteView> _arrived = [];
    private readonly Dictionary<string, double> _warned = [];
    private readonly int[] _versions = new int[CockpitPages.Count];
    private readonly double[] _lit = new double[CockpitPages.Count];
    private string? _objective;
    private string _newest = "", _hint = "";
    private int _warningVersion;
    private double _objectiveGlass, _warningGlass;

    public CabinNews(GameCore game, UiState state, Readouts readouts, IceReadout ice, HudPlaces places)
    {
        g = game;
        _state = state;
        _places = places;
        Readouts = readouts;
        Ice = ice;
        state.Noted = _arrived.Add;
        g.Events.On("say", (SayStart? said) =>
        {
            if (said is not null && (Lines.Find(said.Id) ?? Lines.FindCrew(said.Id)) is { } line) Say(line);
        });
    }

    /// <summary>The setting wants the contents on the displays of the ship. Otherwise the pages are those of the browser version.</summary>
    public bool Integrated { get; private set; }
    /// <summary>Warnings, cruise and reception with their texts.</summary>
    public Readouts Readouts { get; }
    /// <summary>The sample while it is being collected.</summary>
    public IceReadout Ice { get; }

    /// <summary>Null = no objective.</summary>
    public string? Objective => _state.ObjectiveText;
    public string Hint => _state.ObjectiveText is null ? "" : _state.ObjectiveHint;
    /// <summary>Newest first. Of the radio only the last message is kept.</summary>
    public IReadOnlyList<CabinMessage> Messages => _messages;
    /// <summary>Where the cruise goes; null = there is none.</summary>
    public BodyDef? Destination => g.Mode == "cruise" && g.Get<Cruise>("cruise")?.Target is { } target ? Bodies.Get(target.Body) : null;

    /// <summary>The Listener is switched on, whether it hears something or not.</summary>
    public bool ReceiverOn => g.Get<Receiver>("receiver")?.On == true;

    /// <summary>Counts up when something on this display has changed that must not wait for its turn.</summary>
    public int Version(int display) => _versions[display];

    /// <summary>How bright the frame of a display is, 0…1. It fades out in a few steps, because every step has to be drawn.</summary>
    public double Frame(int display) => _lit[display] switch { <= 0 => 0, < 0.33 => 0.25, < 0.66 => 0.5, < 1 => 0.75, _ => 1 };

    /// <summary>It is new and stands on the glass, although a display has it.</summary>
    public bool OnGlass(HudItem item) => item switch
    {
        HudItem.Objective => _objectiveGlass > 0,
        HudItem.Warnings => _warningGlass > 0,
        HudItem.Notes => NoteOnGlass(),
        _ => false,
    };

    private bool NoteOnGlass()
    {
        for (var i = 0; i < _state.Notes.Count; i++) if (_state.Notes[i].Glass) return true;
        return false;
    }

    /// <summary>Who speaks, as it stands on the display.</summary>
    public static string Speaker(string who) => who switch { "lot" => "LOT", "falk" => "FALK · DARMSTADT", "mika" => "MIKA", _ => who.ToUpperInvariant() };

    private void Say(Line line)
    {
        for (var i = _messages.Count - 1; i >= 0; i--) if (_messages[i].Kind == "radio") _messages.RemoveAt(i);
        // A conversation does not light up the frame with every sentence: it is heard and stands in the subtitle.
        Add(new CabinMessage { Kind = "radio", Who = Speaker(line.Who), Text = line.Text });
    }

    private void Add(CabinMessage message)
    {
        _messages.Insert(0, message);
        if (_messages.Count > MaxMessages) _messages.RemoveAt(_messages.Count - 1);
        _versions[Mission]++;
    }

    /// <summary>Once per frame, after <see cref="HudPlaces"/> and the readouts.</summary>
    /// <param name="real">Seconds.</param>
    /// <param name="shown">The interface over the picture is to be seen.</param>
    /// <param name="touch">Played on a touchscreen.</param>
    public void Update(double real, bool shown, bool touch)
    {
        Integrated = !touch && !g.Settings.ClassicDisplays;
        if (shown)
        {
            _objectiveGlass = Math.Max(0, _objectiveGlass - real);
            _warningGlass = Math.Max(0, _warningGlass - real);
        }
        // What nobody can see keeps its light until somebody looks.
        if (_places.Cabin && !_state.MenuOpen && g.Pipeline.Fade > 0.3) Dim(real);
        TakeNotes();
        TakeObjective();
        TakeWarnings();
    }

    private void Dim(double real)
    {
        for (var i = 0; i < _lit.Length; i++)
        {
            if (_lit[i] <= 0) continue;
            var before = Frame(i);
            _lit[i] -= real;
            if (Frame(i) != before) _versions[i]++;
        }
    }

    private void Light(int display)
    {
        if (Frame(display) < 1) _versions[display]++;
        _lit[display] = FrameTime;
    }

    private void TakeNotes()
    {
        if (_arrived.Count == 0) return;
        var away = _places.Cabin && Away(Mission);
        foreach (var note in _arrived)
        {
            // Those that were over the picture when they came stay there for their time.
            note.Glass = _places.Of(HudItem.Notes) != HudPlace.Display || away || note.Kind == "warn" || RichText.HasKey(note.Text);
            for (var i = _messages.Count - 1; i >= 0; i--) if (_messages[i].Text == note.Text) _messages.RemoveAt(i);
            Add(new CabinMessage { Kind = note.Kind, Text = note.Text });
        }
        _arrived.Clear();
        Light(Mission);
    }

    private void TakeObjective()
    {
        if (!ReferenceEquals(_objective, _state.ObjectiveText) || !ReferenceEquals(_hint, _state.ObjectiveHint))
        {
            if (_objective != _state.ObjectiveText || _hint != _state.ObjectiveHint) _versions[Mission]++;
            (_objective, _hint) = (_state.ObjectiveText, _state.ObjectiveHint);
        }
        if (_objective is null || SameWords(_objective, _newest)) return;
        _newest = _objective;
        _objectiveGlass = GlassTime;
        Light(Mission);
    }

    /// <summary>The same text, maybe with other numbers: a countdown is not news.</summary>
    private static bool SameWords(string a, string b)
    {
        if (ReferenceEquals(a, b)) return true;
        int i = 0, k = 0;
        while (true)
        {
            while (i < a.Length && IsNumber(a[i])) i++;
            while (k < b.Length && IsNumber(b[k])) k++;
            if (i == a.Length || k == b.Length) return i == a.Length && k == b.Length;
            if (a[i++] != b[k++]) return false;
        }
    }

    private static bool IsNumber(char c) => char.IsAsciiDigit(c) || c is ',' or '.';

    private void TakeWarnings()
    {
        var ids = Readouts.WarningIds;
        if (Readouts.WarningVersion != _warningVersion)
        {
            _warningVersion = Readouts.WarningVersion;
            _versions[Flight]++;
            for (var i = 0; i < ids.Count; i++)
            {
                if (_warned.TryGetValue(ids[i], out var last) && _state.Clock - last < Forgotten) continue;
                _warningGlass = GlassTime;
                Light(Flight);
            }
        }
        for (var i = 0; i < ids.Count; i++) _warned[ids[i]] = _state.Clock;
    }

    /// <summary>The head is turned away from this display.</summary>
    private bool Away(int display) => Away(g.Ship.Quat.Inverse() * g.View.Quat, _places.View, display);

    /// <param name="head">Direction of the view, from the axes of the ship.</param>
    /// <param name="rest">The view with the head at rest.</param>
    /// <param name="display">Which display.</param>
    public static bool Away(in DQuat head, in CabinView rest, int display)
    {
        var corners = CabinView.Corners(display);
        var to = (corners[0] + corners[1] + corners[2] + corners[3]) * 0.25 - rest.Eye;
        var ahead = new DVec3(0, -Math.Sin(CabinView.Nod), -Math.Cos(CabinView.Nod));
        return new DVec3(0, 0, -1).Rotate(head).AngleTo(to) > ahead.AngleTo(to) + Tolerance;
    }
}
