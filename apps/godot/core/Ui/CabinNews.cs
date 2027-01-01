using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Story;
using Echolot.Core.World;

namespace Echolot.Core.Ui;

/// <summary>A message on the mission display: a note, or what was said over the radio.</summary>
public sealed class CabinMessage
{
    private readonly string _text = "";

    /// <summary>"info", "warn", "log" or "radio".</summary>
    public string Kind { get; }
    /// <summary>Of the radio in the language of now; a note exists only in the words it came with.</summary>
    public string Text => Line is null ? _text : Line.Text;
    /// <summary>Who speaks; empty for a note.</summary>
    public string Who { get; } = "";
    /// <summary>What is said; null = a note.</summary>
    public Line? Line { get; }
    /// <summary>Nobody has had the time to read it yet: it must stand somewhere, and as a whole.</summary>
    public bool Pending => Line is null && Seen < Needed;

    /// <summary>Set by the page: it stands there from the first to the last word.</summary>
    internal bool Whole { get; set; }
    /// <summary>Set by the page: it has no room for it, even without all other messages.</summary>
    internal bool NoRoom { get; set; }

    /// <summary>The note over the picture that belongs to it.</summary>
    internal NoteView? Note { get; set; }
    /// <summary>Seconds that it could be read so far, and has to be.</summary>
    internal double Seen { get; set; }
    internal double Needed { get; set; }
    /// <summary>Seconds that it has waited for room on the page.</summary>
    internal double Waited { get; set; }
    /// <summary>It came, or its time went on, while somebody leaned in and nothing stood over the picture.</summary>
    internal bool Hidden { get; set; }
    /// <summary>Seconds since it came.</summary>
    internal double Age { get; set; }

    internal CabinMessage(NoteView note) => (Kind, _text) = (note.Kind, note.Text);

    internal CabinMessage(Line line) => (Kind, Line, Who) = ("radio", line, CabinNews.Speaker(line.Who));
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
    /// <summary>So many of the newest notes are kept, and so many if nobody has read them yet.</summary>
    private const int MaxRead = 5, MaxNotes = 12;
    /// <summary>What had to wait longer than this for room lights up its frame when it is its turn, s.</summary>
    private const double LongWait = 0.5;
    /// <summary>What nobody could read for so long is no news any more, s.</summary>
    private const double Stale = 120;
    /// <summary>
    /// So long after a change of the language the story may take to say the same in other words, s. Only for a session that goes on:
    /// the menu begins the game again, and what it says then is new.
    /// </summary>
    private const double Translating = 2;

    private readonly GameCore g;
    private readonly UiState _state;
    private readonly HudPlaces _places;
    private readonly List<CabinMessage> _messages = [];
    private readonly List<NoteView> _arrived = [];
    private readonly Dictionary<string, double> _warned = [];
    private readonly int[] _versions = new int[CockpitPages.Count];
    private readonly double[] _lit = new double[CockpitPages.Count];
    private string? _objective;
    /// <summary>Objective and hint as they stand there, and those that were new last.</summary>
    private string _hint = "", _newest = "", _newestHint = "";
    private Lang _lang = Loc.Lang;
    private double _translating;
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
    /// <summary>Counts up when there are other messages, or one of them has been read.</summary>
    public int MessageVersion { get; private set; }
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
        for (var i = _messages.Count - 1; i >= 0; i--) if (_messages[i].Line is not null) _messages.RemoveAt(i);
        // A conversation does not light up the frame with every sentence: it is heard and stands in the subtitle.
        _messages.Insert(0, new CabinMessage(line));
        Rearrange();
    }

    /// <summary>The page has to be broken into lines again.</summary>
    private void Rearrange()
    {
        MessageVersion++;
        _versions[Mission]++;
    }

    /// <summary>Old notes make room, but none that nobody could read yet.</summary>
    private void Trim()
    {
        var notes = 0;
        for (var i = 0; i < _messages.Count; i++)
        {
            if (_messages[i].Line is not null || ++notes <= MaxRead || (_messages[i].Pending && notes <= MaxNotes)) continue;
            _messages.RemoveAt(i--);
            notes--;
        }
    }

    /// <summary>Once per frame, after <see cref="HudPlaces"/> and the readouts.</summary>
    /// <param name="real">Seconds.</param>
    /// <param name="shown">The interface over the picture is to be seen.</param>
    /// <param name="touch">Played on a touchscreen.</param>
    /// <param name="leaning">Somebody leans in to the displays, and no note stands over the picture.</param>
    public void Update(double real, bool shown, bool touch, bool leaning = false)
    {
        Integrated = !touch && !g.Settings.ClassicDisplays;
        // A black picture has no glass and no displays.
        var picture = g.Pipeline.Fade > 0.3;
        if (shown && picture)
        {
            _objectiveGlass = Math.Max(0, _objectiveGlass - real);
            _warningGlass = Math.Max(0, _warningGlass - real);
        }
        // What nobody can see keeps its light until somebody looks.
        if (_places.Cabin && !_state.MenuOpen && picture) Dim(real);
        TakeLanguage(real);
        if (picture) CountReading(real, leaning);
        TakeNotes();
        TakeObjective();
        TakeWarnings();
    }

    /// <summary>The same things in other words are not new.</summary>
    private void TakeLanguage(double real)
    {
        _translating -= real;
        if (_lang == Loc.Lang) return;
        _lang = Loc.Lang;
        _translating = Translating;
        // The logbook has them in both languages.
        for (var i = _messages.Count - 1; i >= 0; i--) if (_messages[i].Line is null && !_messages[i].Pending) _messages.RemoveAt(i);
        MessageVersion++;
        for (var i = 0; i < _versions.Length; i++) _versions[i]++;
    }

    /// <summary>How long each note could be read, wherever it stands. One without any room on its display goes to the glass.</summary>
    private void CountReading(double real, bool leaning)
    {
        var rest = _places.Of(HudItem.Notes) == HudPlace.Display;
        var display = leaning || rest;
        var changed = false;
        for (var i = 0; i < _messages.Count; i++)
        {
            var m = _messages[i];
            if (!m.Pending) continue;
            var flat = !leaning && m.Note is { } note && _state.Clock <= note.Until && (!display || note.Glass);
            m.Age += real;
            if (m.Age > Stale)
            {
                m.Seen = m.Needed;
                changed = true;
                continue;
            }
            // It has no room, or it had to wait and now nobody looks at the display.
            var unseen = display && (m.NoRoom || (m.Whole && m.Waited > LongWait && Away(Mission)));
            // After leaning in only what the display does not have, or what cannot be read there at rest, begins its time again.
            m.Hidden = leaning || (m.Hidden && (!rest || m.NoRoom));
            if (!leaning && (m.Hidden || (unseen && !flat)) && _state.HasRoom(m.Note!))
            {
                m.Note = _state.OnGlass(m.Note!);
                (m.Seen, m.Hidden, flat) = (0, false, true);
            }
            if (display && !m.Whole && !flat) m.Waited += real;
            if (!flat && !(display && m.Whole)) continue;
            if (display && m.Waited > LongWait) Light(Mission);
            m.Waited = 0;
            m.Seen += real;
            // Over the picture its own time decides, and that began a frame earlier.
            if (flat && m.Seen > m.Needed - 0.3) m.Seen = m.Needed;
            changed |= !m.Pending;
        }
        if (!changed) return;
        Trim();
        Rearrange();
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
            var at = Find(note.Text);
            // Those that were over the picture when they came stay there for their time.
            var stands = at >= 0 && _messages[at].Note == note && note.Glass;
            var glass = stands || _places.Of(HudItem.Notes) != HudPlace.Display || away || note.Kind == "warn" || RichText.HasKey(note.Text);
            if (glass != note.Glass) _state.SetGlass(note, glass);
            var message = at < 0 ? new CabinMessage(note) : _messages[at];
            if (at >= 0) _messages.RemoveAt(at);
            _messages.Insert(0, message);
            (message.Note, message.Seen, message.Age) = (note, 0, 0);
            // The same words a second time stand over the picture for five seconds more, however many they are.
            message.Needed = at < 0 ? UiState.ReadingTime(note.Text) : GlassTime;
        }
        _arrived.Clear();
        Trim();
        Rearrange();
        Light(Mission);
    }

    private int Find(string note)
    {
        for (var i = 0; i < _messages.Count; i++) if (_messages[i].Line is null && _messages[i].Text == note) return i;
        return -1;
    }

    private void TakeObjective()
    {
        if (ReferenceEquals(_objective, _state.ObjectiveText) && ReferenceEquals(_hint, _state.ObjectiveHint)) return;
        if (_objective != _state.ObjectiveText || _hint != _state.ObjectiveHint) _versions[Mission]++;
        (_objective, _hint) = (_state.ObjectiveText, _state.ObjectiveHint);
        if (_objective is null) return;
        var other = !SameWords(_objective, _newest);
        if (!other && (_hint.Length == 0 || SameWords(_hint, _newestHint))) return;
        var key = NamesAnotherKey(_hint, _newestHint);
        _newest = _objective;
        _newestHint = _hint;
        if (_translating > 0)
        {
            _translating = 0;
            return;
        }
        if (other || key || (_places.Cabin && Away(Mission))) _objectiveGlass = GlassTime;
        Light(Mission);
    }

    /// <summary>A key to press that was not named before: that is needed now.</summary>
    private static bool NamesAnotherKey(string hint, string before)
    {
        var known = RichText.Parse(before);
        foreach (var piece in RichText.Parse(hint)) if (piece.Key && !known.Exists(p => p.Key && p.Text == piece.Text)) return true;
        return false;
    }

    /// <summary>The same text, maybe with other numbers: a countdown or a distance is not news.</summary>
    private static bool SameWords(string a, string b)
    {
        if (ReferenceEquals(a, b)) return true;
        int i = 0, k = 0;
        while (true)
        {
            i = AfterNumbers(a, i);
            k = AfterNumbers(b, k);
            if (i == a.Length || k == b.Length) return i == a.Length && k == b.Length;
            if (a[i++] != b[k++]) return false;
        }
    }

    /// <summary>The next place in a text after numbers with their units, such as "1 min 20 s" or "940 m".</summary>
    private static int AfterNumbers(string text, int i)
    {
        while (true)
        {
            var from = i;
            while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] is ',' or '.')) i++;
            if (i == from || !char.IsAsciiDigit(text[from])) return i;
            var unit = i < text.Length && IsSpace(text[i]) ? i + 1 : i;
            var end = unit;
            while (end < text.Length && char.IsLetter(text[end])) end++;
            if (text.AsSpan(unit, end - unit) is "km" or "m" or "h" or "min" or "s") i = end;
            if (i + 1 >= text.Length || !IsSpace(text[i]) || !char.IsAsciiDigit(text[i + 1])) return i;
            i++;
        }
    }

    private static bool IsSpace(char c) => c is ' ' or '\u00a0';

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
