using Echolot.Core.Crew;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// In the cockpit with integrated displays: what is said and asked stands on the windscreen just above the dashboard, and what is new for a few
/// seconds further up. Where that is <see cref="CabinGlass"/> knows; without it nothing here changes anything.
/// </summary>
public sealed partial class GameUi
{
    /// <summary>What stands on the windscreen, and where.</summary>
    internal CabinGlass Glass { get; }

    private float _warningTop, _warningMiddle;
    private int _glassMoves;

    /// <summary>For checks.</summary>
    internal Markers Marked => _markers;
    internal PromptsPart Prompting => _prompts;
    internal TitlePart Titled => _title;
    /// <summary>What the warnings cover, px.</summary>
    internal Rect2 WarningBox => new(_warnings.Position.X - _warnings.Extent.X / 2, _warnings.Position.Y, _warnings.Extent);
    /// <summary>Radius of the sight for the ice, px; 0 = there is none.</summary>
    internal double SightRadius => _ice.On && _ice.SightOn ? _ice.SightRadius : 0;

    /// <summary>The pilot leans in to the displays, which have the news as well.</summary>
    private bool AtDisplays => _places.Cabin && LeanIn.Amount > 0.5;

    /// <summary>
    /// Leaned in this can be read on its display, even if it cannot be read there at rest: then nothing lies over the displays. The page of a menu does.
    /// </summary>
    private bool ReadLeaning(HudItem item) => AtDisplays && !State.MenuOpen && HudPlaces.DisplayOf(item) is >= 0 and var display && LeanIn.Reads(display);

    /// <summary>Height of what is being said on the windscreen, with the gap above it.</summary>
    private float GlassSaid => State.Talking ? _subtitle.GlassTall + 0.5f * _m.Rem : 0;
    /// <summary>Upper edge of what is said, or the place for it; there the prompts begin.</summary>
    private float GlassTop => (float)Glass.Bottom - GlassSaid - SampleTall;

    /// <summary>If no display shows the sample it stands on the edge of the dashboard, and the texts go above it.</summary>
    private float SampleTall => _ice.On && Glass.Cabin && _places.Of(HudItem.Sample) == HudPlace.Flat && !_ice.SightOn ? _sample.Extent.Y : 0;

    /// <summary>With a crew the line with a call stands above the prompts.</summary>
    private float CallTall => _phrase.On ? _phrase.Extent.Size.Y + 0.5f * _m.Rem : 0;

    /// <summary>
    /// Lower edge of everything that stands above subtitle and prompts in the middle of the windscreen and cannot step aside, px. Notes give way
    /// to warnings, and warnings stand beside an objective, see <see cref="StandWarnings"/>.
    /// </summary>
    private float GlassCeiling
    {
        get
        {
            float bottom = 0, half = (float)Glass.Width / 2, middle = _m.Width / 2;
            if (_hud.Visible && _strip.On && _strip.Left < middle + half) bottom = Mathf.Max(bottom, _strip.Bottom);
            if (_hud.Visible && _side.On && _side.Extent.End.X > middle - half) bottom = Mathf.Max(bottom, _side.Extent.End.Y);
            if (_warnings.On) bottom = Mathf.Max(bottom, 0.4f * _m.Rem) + _warnings.Extent.Y + 1.6f * _m.Rem;
            else if (NotesStand && _notes.Left < middle + half) bottom = Mathf.Max(bottom, _notes.Bottom);
            return _goal.On && _goal.Extent.End.X > middle - half ? Mathf.Max(bottom, _goal.Bottom) : bottom;
        }
    }

    /// <summary>Before anything is drawn: where everything goes in this frame.</summary>
    private void StandOnGlass()
    {
        var asked = State.Prompts.Count > 0;
        Area? title = _title.Extent is { Size.Y: > 0 } t ? new Area(t.Position.X, t.End.X, t.Position.Y, t.End.Y) : null;
        _prompts.Room = _filmPrompts.Room = (float)Glass.Width;
        Glass.Update(_real, _m.Rem, new GlassTexts(State.Spoken, asked ? State.PromptVersion : -1, GlassSaid + SampleTall + (asked ? _prompts.GlassTall : 0) + CallTall, GlassCeiling, SightRadius, title));
        _subtitle.Glass = _prompts.Glass = _filmPrompts.Glass = Glass.On ? (float)Glass.Width : 0;
        if (Glass.Moves != _glassMoves)
        {
            // They fade in there.
            _glassMoves = Glass.Moves;
            _subtitle.On = false;
            _prompts.Jump();
            _filmPrompts.Jump();
        }
        _prompts.Carry((float)Glass.Carried);
        _filmPrompts.Carry((float)Glass.Carried);
        // The line that is being said stays as it is.
        State.Reflow(_subtitle.PageLength);
        _markers.Cabin = Glass.Cabin ? Glass.Now : null;
        _markersPart.OnGlass = Glass.Cabin;
        // Only what comes from a display: what cannot be read there stands in the corner as ever.
        var news = Glass.Cabin && _places.Of(HudItem.Objective) == HudPlace.Display;
        var (left, right) = _side.On ? (_m.Edge, _m.Edge + 22 * _m.Rem) : Glass.Goal;
        _goal.Glass = news ? ((float)left, (float)Glass.Top, (float)(right - left)) : null;
        _notes.Glass = Glass.Cabin && _places.Of(HudItem.Notes) == HudPlace.Display ? ((float)Glass.Notes.Right, (float)Glass.Top, (float)(Glass.Notes.Right - Glass.Notes.Left)) : null;
    }

    /// <summary>
    /// In the middle, below what is new on both sides and above prompts and subtitle. While they are there they do not go up again without need, and if there is
    /// too little room the oldest notes go: their display has them.
    /// </summary>
    private void StandWarnings()
    {
        if (_m.Touch) return;
        if (!Glass.Cabin)
        {
            if (_warningTop > 0)
            {
                _warnings.Return();
                _notes.Room = int.MaxValue;
            }
            (_warningTop, _warningMiddle) = (0, 0);
            return;
        }
        float gap = 0.8f * _m.Rem, tall = _warnings.Extent.Y, middle = _m.Width / 2, top = Mathf.Max(0.17f * _m.Height, (float)Glass.Top);
        var half = Mathf.Max(_warnings.Extent.X / 2, 7 * _m.Rem) + 0.6f * _m.Rem;
        // On the glass both have their place already, even if they come only in this frame.
        var low = _m.Height;
        if (Glass.On && State.Talking) low = GlassTop;
        if (_prompts.On) low = Mathf.Min(low, _prompts.Extent.Top);
        if (_phrase.On) low = Mathf.Min(low, _phrase.Extent.Position.Y);
        low -= gap;
        if (_goal.On && _goal.Extent.End.X > middle - half) top = Mathf.Max(top, _goal.Bottom + gap);
        // Those that no display has come back as soon as there is room again.
        if (!_warnings.There || _places.Of(HudItem.Notes) == HudPlace.Flat) _notes.Room = int.MaxValue;
        if (_notes.Any && _notes.Visible && _notes.Left < middle + half)
        {
            while (_warnings.There && _notes.Standing > 0 && _notes.Bottom + gap + tall > low) _notes.Room = _notes.Standing - 1;
            if (_notes.Standing > 0) top = Mathf.Max(top, _notes.Bottom + gap);
        }
        // Prompts and subtitle are wider than the warnings, and may have come up beside them.
        if (Glass.On && _notes.Any && _notes.Visible && _notes.Left < middle + (float)Glass.Width / 2)
        {
            while (_warnings.There && _notes.Standing > 0 && _notes.Bottom > low) _notes.Room = _notes.Standing - 1;
        }
        _warningTop = Mathf.Min(_warnings.There ? Mathf.Max(_warningTop, top) : top, low - tall);
        // Whatever happens they are seen.
        _warningTop = Mathf.Max(_warningTop, 0.4f * _m.Rem);
        // An objective of many lines still reaches down to them: then they stand beside it.
        if (_goal.On && _warningTop < _goal.Bottom) middle = Mathf.Max(middle, _goal.Extent.End.X + 0.5f * _m.Rem + _warnings.Extent.X / 2);
        _warningMiddle = _warnings.There ? Mathf.Max(_warningMiddle, middle) : middle;
        _warnings.Stand(_warningMiddle, _warningTop);
    }

    /// <summary>For the markers of the next frame: everything that stands in the picture.</summary>
    private void MeasureCabin(bool hud)
    {
        var all = _markers.Standing;
        all.Clear();
        if (!Glass.Cabin) return;
        float r = _m.Rem, middle = _m.Width / 2;
        Add(_subtitle.Extent);
        Add(_title.Extent);
        if (_prompts.On) Add(new Rect2(middle - _prompts.Extent.Half, _prompts.Extent.Top, 2 * _prompts.Extent.Half, _prompts.Position.Y - _prompts.Extent.Top));
        if (_goal.On) Add(_goal.Extent);
        if (NotesStand) Add(new Rect2(_notes.Left, _notes.Position.Y, _notes.Position.X - _notes.Left, _notes.Bottom - _notes.Position.Y));
        if (_warnings.On) Add(WarningBox);
        if (_listener.On)
        {
            var (left, top, bottom) = _listener.Extent;
            Add(new Rect2(left, top, _m.Width - left, bottom - top));
        }
        if (_sample.On) Add(new Rect2(_sample.Position, _sample.Extent));
        if (!hud || g.Crew is null) return;
        if (_strip.On) Add(new Rect2(_strip.Left, 0, _m.Width - _strip.Left, _strip.Bottom));
        if (_side.On) Add(_side.Extent);
        if (_phrase.On) Add(_phrase.Extent);

        // A little air around everything.
        void Add(Rect2 box)
        {
            if (box.Size.X <= 0 || box.Size.Y <= 0) return;
            box = box.Grow(0.35f * r);
            all.Add(new Area(box.Position.X - middle, box.End.X - middle, box.Position.Y - _m.Height / 2, box.End.Y - _m.Height / 2));
        }
    }
}
