using Echolot.Core.Game;
using Echolot.Core.Maths;

namespace Echolot.Core.Ui;

/// <summary>
/// Leaning in to the displays while a key is held: the camera of the picture moves until the row of the five displays fills it.
/// Nothing else notices, neither the eyes of the ship nor the others of a crew, and without the key the view is not touched.
/// </summary>
/// <remarks>
/// The game moves it between the last Update and the picture, and takes it back when the picture is done: aiming, scanning, the
/// guide and the story see the head at rest. Only what is drawn sees the camera of the picture: every Late, and the renderer.
/// </remarks>
public sealed class CabinLean(GameCore g, HudPlaces places) : IPictureCamera
{
    /// <summary>Seconds from rest to the displays, and back.</summary>
    public const double Time = 0.35;
    /// <summary>So much of the picture the row takes.</summary>
    private const double Filled = 0.97;

    private readonly bool[] _reads = new bool[Game.CockpitPages.Count];
    private double _way;
    private CabinView _solved;
    private (DVec3 Offset, DQuat Turn, double Fov) _pose;
    private DVec3 _restPos, _pos;
    private DQuat _restQuat, _quat;
    private double _restFov, _fov;
    private bool _written;

    private readonly ViewState _drawn = new();

    public ViewState? Drawn => _way > 0 ? _drawn : null;

    /// <summary>0 = at rest … 1 = at the displays.</summary>
    public double Amount { get; private set; }

    /// <summary>How far the eyes have moved, axes of the ship.</summary>
    public DVec3 Offset => _pose.Offset * Amount;

    /// <summary>Who has leaned in reads this display, whether that is possible with the head at rest or not. Only valid with <see cref="Amount"/> above 0.</summary>
    public bool Reads(int display) => _reads[display];

    private static bool Readable(in CabinView rest, in (DVec3 Offset, DQuat Turn, double Fov) pose, int display)
    {
        var (back, eye, scale) = (pose.Turn.Inverse(), rest.Eye + pose.Offset, rest.Height / 2 / Math.Tan(pose.Fov * Math.PI / 360));
        double top = 0, bottom = 0;
        var corners = CabinView.Corners(display);
        for (var i = 0; i < 4; i++)
        {
            var p = (corners[i] - eye).Rotate(back);
            if (p.Z > -0.02) return false;
            double x = p.X / -p.Z * scale, y = -p.Y / -p.Z * scale;
            if (Math.Abs(x) > rest.Width / 2 || Math.Abs(y) > rest.Height / 2) return false;
            if (i < 2) top += y / 2;
            else bottom += y / 2;
        }
        return rest.Letters(display, bottom - top) >= CabinView.SmallestLetters;
    }

    /// <summary>The camera of the picture if the head was at rest before.</summary>
    public CabinCamera Seen(in CabinView rest) => new(rest.Width, rest.Height, rest.Fov + (_pose.Fov - rest.Fov) * Amount, rest.Eye + Offset, CabinCamera.Rest.Slerp(_pose.Turn, Amount));

    /// <summary>The picture is that of the cabin. Otherwise the camera belongs to somebody else, and there is no way back.</summary>
    private bool Inside => !places.Film && !g.Settings.ClassicDisplays && g.Mode is ("flight" or "cruise")
        && g.Get<Flight>("flight")?.Cam == "cockpit" && g.Crew?.Heads.On != true;

    /// <summary>Gives the head at rest back, unless somebody else has written the view since.</summary>
    public void Rest()
    {
        var v = g.View;
        if (_written && v.Pos == _pos && v.Quat == _quat && v.Fov == _fov) (v.Pos, v.Quat, v.Fov) = (_restPos, _restQuat, _restFov);
        _written = false;
    }

    /// <param name="real">Seconds.</param>
    public void Move(double real)
    {
        // A frame that broke off has left it moved.
        Rest();
        var v = g.View;
        // When the displays lose their power the head goes back by itself.
        var held = places.Cabin && g.Input.Held("lean") > 0;
        _way = Inside ? MathX.Clamp(_way + (held ? real : -real) / Time, 0, 1) : 0;
        Amount = _way * _way * (3 - 2 * _way);
        if (_way <= 0) return;
        if (places.View != _solved)
        {
            _solved = places.View;
            _pose = Solve(_solved);
            for (var i = 0; i < _reads.Length; i++) _reads[i] = Readable(_solved, _pose, i);
        }
        (_restPos, _restQuat, _restFov) = (v.Pos, v.Quat, v.Fov);
        _pos = v.Pos = v.Pos + _pose.Offset.Rotate(g.Ship.Quat) * Amount;
        _quat = v.Quat = v.Quat.Slerp(g.Ship.Quat * _pose.Turn, Amount);
        _fov = v.Fov = v.Fov + (_pose.Fov - v.Fov) * Amount;
        _written = true;
        (_drawn.Pos, _drawn.Quat, _drawn.Fov, _drawn.Near) = (v.Pos, v.Quat, v.Fov, v.Near);
        (_drawn.Focus, _drawn.FocusOn, _drawn.FineShadows) = (v.Focus, v.FocusOn, v.FineShadows);
    }

    /// <summary>
    /// Where the head has to be: as close as the field of view allows. Only if the way is too short for that the field of view
    /// changes, too.
    /// </summary>
    /// <param name="rest">The head at rest.</param>
    /// <returns>Way of the eyes and direction of the view in the axes of the ship, and the field of view in degrees.</returns>
    public static (DVec3 Offset, DQuat Turn, double Fov) Solve(in CabinView rest)
    {
        var aspect = rest.Width / Math.Max(1, rest.Height);
        // The folding seats must first get past the pilot, whose head would be in the way.
        double from = rest.Seat == 0 ? 0 : 0.7, to = 1;
        if (Needed(rest, to, aspect, out _) <= rest.Fov)
        {
            from = to;
        }
        else if (Needed(rest, from, aspect, out _) < rest.Fov)
        {
            for (var i = 0; i < 24; i++)
            {
                var middle = (from + to) / 2;
                if (Needed(rest, middle, aspect, out _) <= rest.Fov) from = middle;
                else to = middle;
            }
        }
        var fov = Needed(rest, from, aspect, out var turn);
        return (Along(rest, from) - rest.Eye, turn, fov);
    }

    /// <summary>Way of the eyes, 0…1, in the axes of the ship from the eyes of the pilot.</summary>
    private static DVec3 Along(in CabinView rest, double s)
    {
        if (rest.Seat == 0) return new DVec3(0, -0.14, 0).Lerp(new DVec3(0, -0.24, -0.42), s);
        // Around the shoulder of the pilot, on the side of the own seat.
        var side = rest.Seat == 2 ? -1 : 1;
        DVec3 bend = new(side * 0.66, 0.1, 0.3), end = new(side * 0.24, -0.06, -0.3);
        return rest.Eye * ((1 - s) * (1 - s)) + bend * (2 * s * (1 - s)) + end * (s * s);
    }

    /// <summary>The field of view that just holds the row from there, in degrees, and the view at its middle.</summary>
    private static double Needed(in CabinView rest, double s, double aspect, out DQuat turn)
    {
        var eye = Along(rest, s);
        var middle = new DVec3(0, -0.33, -0.7) - eye;
        double yaw = Math.Atan2(-middle.X, -middle.Z), pitch = Math.Atan2(middle.Y, MathX.Hypot(middle.X, middle.Z)), wide = 0, high = 0;
        turn = default;
        for (var i = 0; i < 24; i++)
        {
            turn = DQuat.FromAxisAngle(DVec3.UnitY, yaw) * DQuat.FromAxisAngle(DVec3.UnitX, pitch);
            var back = turn.Inverse();
            double left = 1e9, right = -1e9, bottom = 1e9, top = -1e9;
            for (var display = 0; display < 5; display++)
            {
                foreach (var corner in CabinView.Corners(display))
                {
                    var p = (corner - eye).Rotate(back);
                    double x = p.X / -p.Z, y = p.Y / -p.Z;
                    (left, right, bottom, top) = (Math.Min(left, x), Math.Max(right, x), Math.Min(bottom, y), Math.Max(top, y));
                }
            }
            (wide, high) = ((right - left) / 2, (top - bottom) / 2);
            // Far from the middle of a picture the same turn moves things further.
            yaw -= (left + right) / 2 / (1 + wide * wide);
            pitch += (bottom + top) / 2 / (1 + high * high);
        }
        return 2 * Math.Atan(Math.Max(wide / aspect, high) / Filled) * 180 / Math.PI;
    }
}
