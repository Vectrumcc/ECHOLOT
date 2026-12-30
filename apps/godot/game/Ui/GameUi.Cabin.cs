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

    private float _warningTop;

    /// <summary>The pilot leans in to the displays, which have the news as well.</summary>
    private bool AtDisplays => _places.Cabin && LeanIn.Amount > 0.5;

    /// <summary>Upper edge of what is said, or the place for it; there the prompts begin.</summary>
    private float GlassTop => (float)Glass.Bottom - (State.Talking ? _subtitle.GlassTall + 0.5f * _m.Rem : 0) - SampleTall;

    /// <summary>If no display shows the sample it stands on the edge of the dashboard, and the texts go above it.</summary>
    private float SampleTall => _ice.On && Glass.Cabin && _places.Of(HudItem.Sample) == HudPlace.Flat && !_ice.SightOn ? _sample.Extent.Y : 0;

    /// <summary>Before anything is drawn: where everything goes in this frame.</summary>
    private void StandOnGlass()
    {
        Glass.Update(_real, _m.Rem, State.Spoken, State.Prompts.Count > 0, _ice.On && _ice.SightOn ? _ice.SightRadius : 0);
        _subtitle.Glass = _prompts.Glass = _filmPrompts.Glass = Glass.On ? (float)Glass.Width : 0;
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

    /// <summary>In the middle, below what is new on both sides. While they are there they never go up again.</summary>
    private void StandWarnings()
    {
        if (_m.Touch) return;
        if (!Glass.Cabin)
        {
            if (_warningTop > 0) _warnings.Return();
            _warningTop = 0;
            return;
        }
        var top = Mathf.Max(0.17f * _m.Height, (float)Glass.Top);
        var half = Mathf.Max(_warnings.Extent.X / 2, 7 * _m.Rem) + 0.6f * _m.Rem;
        var middle = _m.Width / 2;
        if (_goal.Extent.End.X > middle - half) top = Mathf.Max(top, _goal.Bottom + 0.8f * _m.Rem);
        if (_notes.Any && _notes.Visible && _notes.Left < middle + half) top = Mathf.Max(top, _notes.Bottom + 0.8f * _m.Rem);
        _warningTop = _warnings.There ? Mathf.Max(_warningTop, top) : top;
        _warnings.Stand(middle, _warningTop);
    }

    /// <summary>For the markers of the next frame: everything that stands in the picture.</summary>
    private void MeasureCabin(bool hud)
    {
        var all = _markers.Standing;
        all.Clear();
        if (!Glass.Cabin) return;
        float r = _m.Rem, middle = _m.Width / 2;
        Add(_subtitle.GlassExtent);
        if (_prompts.On) Add(new Rect2(middle - _prompts.Extent.Half, _prompts.Extent.Top, 2 * _prompts.Extent.Half, _prompts.Position.Y - _prompts.Extent.Top));
        if (_goal.On) Add(_goal.Extent);
        if (NotesStand) Add(new Rect2(_notes.Left, _notes.Position.Y, _notes.Position.X - _notes.Left, _notes.Bottom - _notes.Position.Y));
        if (_warnings.On) Add(new Rect2(middle - _warnings.Extent.X / 2, _warnings.Position.Y, _warnings.Extent));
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
