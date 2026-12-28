using Echolot.Core.Crew;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>Where the displays stand on a touchscreen: in the zones of <see cref="Plan"/>, beside the controls.</summary>
public sealed partial class GameUi
{
    private SideColumn _column;

    /// <summary>What stands above the place of the stick now.</summary>
    private Rect2? AidNow => _landing.On ? _landing.Extent : AtHead ? _headPart!.Extent : _roll?.On == true ? _roll.Extent : null;

    /// <summary>The instruments as one line at the top.</summary>
    private void ShowLine()
    {
        var mode = AtHead || State.Boxed ? StripMode.None : _readouts.Cruising ? StripMode.Trip : _readouts.OnFoot ? StripMode.Foot : _readouts.Diving ? StripMode.Dive : _readouts.Flying ? StripMode.Flight : StripMode.None;
        var version = mode switch { StripMode.Trip => _readouts.CruiseVersion, StripMode.Foot => _readouts.SuitVersion, StripMode.Dive => _readouts.DiveVersion, _ => _readouts.FlightVersion };
        _line.Refresh(mode, version, _readouts.Landing);
        _horizon.Refresh(mode == StripMode.Flight && StripPart.HasHorizon(_m, Plan));
        if (_warnings.On) _warnings.Stand(UnderMiddle(_warnings.Extent.X), (float)Plan.Strip.Bottom + _m.Gap);
        if (_headWay?.On == true) _headWay.Stand(UnderMiddle(_headWay.Extent.Size.X));
    }

    /// <summary>Middle of something of this width below the line: in the middle of the picture, or as near to it as goal and Listener let it.</summary>
    private float UnderMiddle(float width)
    {
        float left = Mathf.Max((float)Plan.Safe.X + _m.Gap, _goal.On ? _goal.Right + _m.Gap : 0), right = (_listener.On ? _listener.Position.X : (float)Plan.Side.Right) - _m.Gap;
        return left + width > right ? (left + right) / 2 : Mathf.Clamp(_m.Width / 2, left + width / 2, right - width / 2);
    }

    private string HeadHeight() => _readouts.Altitude.Text.Length == 0 ? "" : _headHeight.Of(_readouts.Altitude.Text, _readouts.AltitudeUnit.Text);

    /// <summary>Two texts as one, put together only when one of them changes.</summary>
    private struct Joined
    {
        private string _a, _b, _both;

        public string Of(string a, string b)
        {
            if (ReferenceEquals(a, _a) && ReferenceEquals(b, _b)) return _both;
            (_a, _b, _both) = (a, b, $"{a} {b}");
            return _both;
        }
    }

    private Joined _headHeight;

    /// <summary>Crew, Listener and notes below the corner.</summary>
    private void ShowColumn(bool hud, CrewHud? crew)
    {
        var ear = hud && _readouts.ListenerOn;
        var wide = Mathf.Max(_warnings.On && hud ? _warnings.Extent.Y : 0, _headWay?.On == true && hud ? _headWay.Extent.Size.Y : 0);
        _column = Column(wide);
        if (_headWay?.On == true)
        {
            // On the smallest phone a note takes the place of the hint for a moment.
            var fits = _column.Bottom <= Plan.Side.H + 1;
            if (!fits) _column = Column(0);
            if (_headWay.Visible != fits) _headWay.Visible = fits;
        }
        _listener.Fold(_column.Folded);
        _notes.Room = _column.NotesShown;
        _notes.Down = (float)_column.NotesTop;

        SideColumn Column(float under) =>
            SideColumn.Of(Plan.Side.H, _m.Gap, hud && crew is not null ? _strip.Tall : 0, ear ? _listener.Tall : 0, _listener.FoldedTall, _notes.Heights, under);
    }

    /// <summary>Tells the markers where they have no room.</summary>
    private void MarkTaken()
    {
        float x = _m.Width / 2, y = _m.Height / 2;
        var taken = _markers.Taken!;
        taken.Clear();
        _markers.Frame = Of(_m.Safe);
        Add(Plan.Corner.Rect());
        Add(Plan.Buttons.Rect());
        Add(Plan.StickRest.Rect());
        if (Touch.Stick.Down)
        {
            // It stands where the thumb came down.
            var r = (float)Touch.Stick.R;
            Add(new Rect2((float)Touch.Stick.X0 - r, (float)Touch.Stick.Y0 - r, 2 * r, 2 * r));
        }
        if (_forCrew) Add(Plan.Calls.Rect());
        // A name between the goal and the readings would look like one more reading: the whole row belongs to them.
        if (_line.On || AtHead) Add(new Rect2((float)Plan.Goal.X, (float)Plan.Strip.Y, (float)(Plan.Corner.Right - Plan.Goal.X), (float)Plan.Strip.H));
        if (_goal.On) Add(new Rect2(_goal.Position, new Vector2(_goal.Right - _goal.Position.X, _goal.Bottom - _goal.Position.Y)));
        if (_side.On) Add(_side.Extent);
        if (AidNow is { } aid) Add(aid);
        if (_strip.Visible) Add(new Rect2(_strip.Left, _strip.Position.Y, _strip.Position.X - _strip.Left, _strip.Tall));
        // Its dark band begins farther left than the text.
        var ear = _listener.Extent.Left - 2 * _m.Rem;
        if (_listener.On) Add(new Rect2(ear, _listener.Extent.Top, (float)Plan.Side.Right - ear, _listener.Extent.Bottom - _listener.Extent.Top));
        if (_notes.Any) Add(new Rect2(_notes.Left, _notes.Position.Y, _notes.Position.X - _notes.Left, (float)(Plan.Side.Y + _column.Bottom) - _notes.Position.Y));
        if (_warnings.On) Add(new Rect2(_warnings.Position.X - _warnings.Extent.X / 2, _warnings.Position.Y, _warnings.Extent.X, _warnings.Extent.Y));
        if (_sample.On) Add(new Rect2(_sample.Position, _sample.Extent));
        if (_headWay?.Visible == true) Add(_headWay.Extent);
        if (_repair?.On == true) Add(_repair.Extent);
        if (State.SubtitleShown) Add(Plan.Subtitle.Rect());
        if (State.Prompts.Count > 0) Add(Plan.Actions.Rect());

        Area Of(Rect2 r) => new(r.Position.X - x, r.End.X - x, r.Position.Y - y, r.End.Y - y);
        void Add(Rect2 r) => taken.Add(Of(r));
    }
}
