using Echolot.Core.Crew;

namespace Echolot.Core.Ui;

/// <summary>The controls themselves and their places. All of them exist from the start, so nothing is allocated while playing.</summary>
public sealed partial class TouchControls
{
    /// <summary>Of a button with words, dp: height, space beside the words, symbol with its space, least width.</summary>
    private const double Tall = 48, Pad = 14, Symbol = 28, Least = 96;
    /// <summary>A line that only says something, dp.</summary>
    private const double Line = 26;
    /// <summary>Width of an entry of the drawer and of a call, dp.</summary>
    private const double Entry = 132, CallWidth = 156;
    private const int LeastRows = 4;

    private static readonly string[] InDrawer =
        ["map", "log", "photo", "view", "lights", "visor", "receiver", "horizon", "decouple", "look", "gear", "rollLeft", "rollRight", "seat1", "seat2", "seat3", "seat4", "cruise", "group"];

    private readonly List<TouchTarget> _all = [], _shown = [], _row = [], _items = [];
    private readonly Dictionary<string, TouchTarget> _drawerItems = [];
    private readonly TouchTarget[] _prompts = new TouchTarget[8], _extras = new TouchTarget[3], _callItems = new TouchTarget[Pings.Phrases.Count];
    private TouchTarget _up = null!, _down = null!, _boost = null!, _brake = null!, _gear = null!, _autoland = null!, _cruise = null!, _scan = null!, _rollLeft = null!, _rollRight = null!;
    private TouchTarget _forward = null!, _back = null!, _mark = null!, _phrase = null!, _more = null!, _pause = null!, _skip = null!, _lookAway = null!;
    private ITextMeasure? _words;

    /// <summary>Background of the open drawer or of the calls; empty while both are closed.</summary>
    public Zone Panel { get; private set; }

    private void Build()
    {
        TouchTarget New(string name)
        {
            var t = new TouchTarget { Name = name };
            _all.Add(t);
            return t;
        }
        _up = New("up");
        _down = New("down");
        _boost = New("boost");
        _brake = New("brake");
        _gear = New("gear");
        _autoland = New("autoland");
        _cruise = New("cruise");
        _scan = New("scan");
        _rollLeft = New("rollLeft");
        _rollRight = New("rollRight");
        _forward = New("forward");
        _back = New("back");
        _mark = New("mark");
        _phrase = New("phrase");
        _more = New("more");
        _pause = New("pause");
        _skip = New("skip");
        _lookAway = New("look");
        for (var i = 0; i < _prompts.Length; i++) _prompts[i] = New("prompt" + i);
        for (var i = 0; i < _extras.Length; i++) _extras[i] = New("asked" + i);
        for (var i = 0; i < _callItems.Length; i++) _callItems[i] = New("call" + i);
        foreach (var action in InDrawer) _drawerItems[action] = New("drawer:" + action);
    }

    // ---------- The corner of the thumb ----------

    /// <summary>A square in this corner, counted from the outer lower one.</summary>
    private Zone At(int column, int row, int wide = 1)
    {
        var (z, side, step) = (Plan.Buttons, Plan.Button, Plan.Button + Plan.Gap);
        var width = wide * step - Plan.Gap;
        var x = Plan.LeftHanded ? z.X + column * step : z.Right - column * step - width;
        return new Zone(x, z.Bottom - row * step - side, width, side);
    }

    /// <summary>A button in the corner; if the corner is too small for it, below the middle with words.</summary>
    private TouchTarget Square(TouchTarget t, string action, int column, int row, string? mode = null, TouchKind kind = TouchKind.Hold)
    {
        mode ??= g.Mode;
        if (column < Plan.Columns && row < Plan.Rows) return Cell(t, action, kind, mode, TouchSpot.Cell, At(column, row));
        Cell(t, action, kind, mode, TouchSpot.Action, default);
        t.Word = TouchNames.Short(action, mode);
        Below(t);
        return t;
    }

    private static TouchTarget Cell(TouchTarget t, string action, TouchKind kind, string mode, TouchSpot spot, in Zone zone)
    {
        t.Action = action;
        t.Kind = kind;
        t.Spot = spot;
        t.Zone = zone;
        t.Symbol = TouchNames.Symbol(action, mode);
        t.Word = spot == TouchSpot.Corner ? "" : TouchNames.Short(action, mode);
        t.Enabled = t.Wanted = true;
        t.Hot = t.Lit = false;
        t.Progress = null;
        // The thumb climbs or jumps and aims at the same time.
        t.Looks = kind == TouchKind.Hold && action != "brake" && mode != "head";
        return t;
    }

    // ---------- Below the middle ----------

    private void Below(TouchTarget t)
    {
        t.Spot = TouchSpot.Action;
        t.Wanted = true;
        _row.Add(t);
    }

    private double WidthOf(TouchTarget t)
    {
        if (t.Measured != t.Word)
        {
            t.Measured = t.Word;
            t.WordWidth = _words?.Text(t.Word) ?? t.Word.Length * 7.5 * Plan.Dp;
        }
        return t.WordWidth;
    }

    /// <summary>
    /// Texts above, buttons side by side below them, as low as there is room: closest to the thumbs. While nobody speaks the place of the subtitle is
    /// free as well.
    /// </summary>
    private void LayoutActions()
    {
        if (_row.Count == 0) return;
        if (_drawer || _calls)
        {
            foreach (var t in _row) Cover(t);
            return;
        }
        var zone = Plan.Actions;
        double dp = Plan.Dp, tall = Tall * dp, gap = Plan.Gap, need = 0, texts = 0;
        // Several buttons of the corner that found no place there would push away what is offered: they lose their words first.
        var narrow = false;
        var rows = Rows(narrow, false);
        foreach (var t in _row) if (t.Kind == TouchKind.Text) texts += LinesOf(t) * Line * dp;
        need = rows * (tall + gap) - gap + texts + (texts > 0 && rows > 0 ? 0.5 * gap : 0);
        var bottom = zone.Bottom;
        // In a scene with black bars the subtitle stands higher.
        if (_skip is { Wanted: true, Spot: TouchSpot.Subtitle }) bottom = Math.Min(bottom, _skip.Zone.Y - gap);
        if (need > zone.H)
        {
            narrow = true;
            rows = Rows(narrow, false);
            need = rows * (tall + gap) - gap + texts;
        }
        if (need > zone.H && !_skip.Wanted) bottom = Math.Min(Plan.Subtitle.Bottom, zone.Y + need);
        var top = bottom - need;
        foreach (var t in _row)
        {
            if (t.Kind != TouchKind.Text) continue;
            var high = LinesOf(t) * Line * dp;
            var wide = Plan.ActionsAside ? Math.Min(zone.W, WidthOf(t) + 2 * Pad * dp) : zone.W;
            t.Zone = new Zone(Plan.ActionsAside && !Plan.LeftHanded ? zone.Right - wide : zone.X, top, wide, high);
            top += high;
        }
        _rowTop = bottom - (rows * (tall + gap) - gap);
        Rows(narrow, true);
    }

    private double _rowTop;

    private int LinesOf(TouchTarget t) => WidthOf(t) > Plan.Actions.W ? 2 : 1;

    private double ButtonWidth(TouchTarget t, bool narrow)
    {
        var dp = Plan.Dp;
        if (t == _lookAway) return Tall * dp;
        if (narrow && t.Symbol.Length > 0 && Array.IndexOf(_prompts, t) < 0 && Array.IndexOf(_extras, t) < 0 && t != _scan) return Tall * dp;
        var width = WidthOf(t) + 2 * Pad * dp + (t.Symbol.Length > 0 ? Symbol * dp : 0);
        return Math.Ceiling(Math.Clamp(width, Least * dp, Plan.Actions.W));
    }

    /// <summary>Fills one row after the other; with <paramref name="place"/> it also puts the buttons there. Returns the number of rows.</summary>
    private int Rows(bool narrow, bool place)
    {
        double gap = Plan.Gap, width = 0, y = _rowTop;
        int rows = 0, first = 0;
        for (var i = 0; i <= _row.Count; i++)
        {
            var last = i == _row.Count;
            if (!last && _row[i].Kind == TouchKind.Text) continue;
            var next = last ? 0 : ButtonWidth(_row[i], narrow);
            if (last || (width > 0 && width + gap + next > Plan.Actions.W + 0.5))
            {
                if (width > 0) rows++;
                if (place) PutRow(first, i, width, y, narrow);
                y += Tall * Plan.Dp + gap;
                first = i;
                width = 0;
            }
            width += (width > 0 ? gap : 0) + next;
        }
        return rows;
    }

    private void PutRow(int from, int to, double width, double y, bool narrow)
    {
        // Beside the thumb if the middle is too far away.
        var x = !Plan.ActionsAside ? Plan.Actions.MiddleX - width / 2 : Plan.LeftHanded ? Plan.Actions.X : Plan.Actions.Right - width;
        for (var i = from; i < to; i++)
        {
            var t = _row[i];
            if (t.Kind == TouchKind.Text) continue;
            var w = ButtonWidth(t, narrow);
            t.Zone = new Zone(x, y, w, Tall * Plan.Dp);
            if (w <= Tall * Plan.Dp + 0.5) t.Word = "";
            x += w + Plan.Gap;
        }
    }

    // ---------- Drawer and calls ----------

    /// <summary>What belongs together shares the place of one entry: the seats, and rolling to both sides.</summary>
    private static bool Half(TouchTarget t) => t.Action.StartsWith("seat", StringComparison.Ordinal) || t.Action.StartsWith("roll", StringComparison.Ordinal);

    /// <summary>Beside the two buttons of the corner, from the top; filled column by column.</summary>
    private void LayoutDrawer()
    {
        if (_items.Count == 0) return;
        double dp = Plan.Dp, gap = Plan.Gap, tall = Tall * dp;
        var places = 0.0;
        foreach (var t in _items) places += Half(t) ? 0.5 : 1;
        var count = (int)Math.Ceiling(places);
        var room = Math.Max(1, (int)Math.Floor((Plan.Safe.H - gap) / (tall + gap)));
        var rows = Math.Min(Math.Min(room, count), Math.Max(LeastRows, (count + 2) / 3));
        var columns = (count + rows - 1) / rows;
        var free = Plan.Corner.X - gap - Plan.Safe.X;
        var wide = Math.Min(Entry * dp, (free - gap) / columns - gap);
        double w = columns * (wide + gap) + gap, h = rows * (tall + gap) + gap;
        Panel = new Zone(Plan.Corner.X - gap - w, Math.Max(Plan.Safe.Y, Plan.Corner.Y - gap), w, h);
        var at = 0.0;
        foreach (var t in _items)
        {
            var place = (int)at;
            double x = Panel.X + gap + place / rows * (wide + gap), y = Panel.Y + gap + place % rows * (tall + gap), half = (wide - gap) / 2;
            t.Spot = TouchSpot.Drawer;
            t.Zone = Half(t) ? new Zone(at > place ? x + half + gap : x, y, half, tall) : new Zone(x, y, wide, tall);
            if (Half(t)) t.Word = TouchNames.Short(t.Action, g.Mode);
            t.Wanted = t.Enabled = true;
            at += Half(t) ? 0.5 : 1;
        }
        Uncover();
    }

    /// <summary>Hidden by what is open. A finger that holds it already goes on holding.</summary>
    private static void Cover(TouchTarget t)
    {
        t.Wanted = false;
        t.Covered = t.Down;
    }

    /// <summary>What lies below the panel cannot be touched. The corner of the thumb goes as a whole, except for what a finger is holding.</summary>
    private void Uncover()
    {
        var thumb = Plan.Buttons.Meets(Panel);
        foreach (var t in _all)
        {
            if (!t.Wanted || t.Spot is TouchSpot.Drawer or TouchSpot.Call || (_calls && t == _phrase)) continue;
            if (t.Zone.Meets(Panel) || (thumb && !t.Down && t.Spot is (TouchSpot.Cell or TouchSpot.Wide))) Cover(t);
        }
    }

    private void LayoutCalls()
    {
        double dp = Plan.Dp, gap = Plan.Gap, tall = Tall * dp, wide = CallWidth * dp, h = 4 * (tall + gap) + gap, w = 2 * (wide + gap) + gap;
        var z = Plan.Calls;
        var y = Math.Clamp(z.MiddleY - h / 2, Plan.Safe.Y, Plan.Safe.Bottom - h);
        Panel = new Zone(Plan.LeftHanded ? z.X - gap - w : z.Right + gap, y, w, h);
        for (var i = 0; i < _callItems.Length; i++)
        {
            var t = _callItems[i];
            t.Kind = TouchKind.Lift;
            t.Spot = TouchSpot.Call;
            t.Action = "";
            t.Word = Pings.Phrases[i].ToString();
            t.Zone = new Zone(Panel.X + gap + i / 4 * (wide + gap), Panel.Y + gap + i % 4 * (tall + gap), wide, tall);
            t.Wanted = t.Enabled = true;
        }
        Uncover();
    }

    private bool AnyCall()
    {
        foreach (var t in _callItems) if (t.Down) return true;
        for (var i = 0; i < _fingers.Length; i++) if (_fingers[i].Owner == Owner.Calls) return true;
        return false;
    }

    /// <summary>The finger slides from the button to a call.</summary>
    private void Point(double x, double y)
    {
        foreach (var t in _callItems)
        {
            var on = t.Shown && t.Zone.Holds(x, y);
            if (on && !t.Down) Feel?.Invoke(TouchFeel.Press);
            t.Down = on;
        }
    }

    /// <summary>The finger that opened the calls is lifted: on one of them it is called, on the button itself they stay open.</summary>
    private void Say(double x, double y)
    {
        foreach (var t in _callItems)
        {
            if (!t.Down) continue;
            t.Down = false;
            Call(t);
            return;
        }
        if (!Near(_phrase.Zone, x, y)) _calls = false;
    }

    private void Call(TouchTarget t)
    {
        _calls = false;
        if (g.Crew?.Pings is Pings pings) pings.Phrase(Array.IndexOf(_callItems, t));
        Feel?.Invoke(TouchFeel.Done);
    }

    // ---------- Done ----------

    private void Settle()
    {
        _shown.Clear();
        var changed = false;
        foreach (var t in _all)
        {
            changed |= t.Settle();
            if (t.Shown) _shown.Add(t);
        }
        if (changed) Version++;
    }
}
