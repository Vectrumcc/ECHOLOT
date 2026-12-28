using Echolot.Core.Maths;

namespace Echolot.Core.Ui;

/// <summary>The map under fingers: one turns it, two of them come closer and move it, a tap chooses.</summary>
public sealed partial class SystemMap
{
    /// <summary>From this zoom on, the system of moons between the fingers opens; below this one a system of moons closes.</summary>
    private const double Into = 3.4, Out = 0.75;
    private const double Closest = 9;

    /// <summary>Where the picture has room between the texts, px; null = the window beside the panel, as in the browser.</summary>
    private Zone? _room;
    /// <summary>So far from a body a finger still means it, px.</summary>
    private double _reach;
    private double _panX, _panY;

    /// <summary>Once per frame in place of the other Tick on a touchscreen.</summary>
    /// <param name="room">Where the picture has room.</param>
    /// <param name="reach">So far from a body a finger still means it, px.</param>
    public void Tick(double dt, in Zone room, double rem, double reach)
    {
        Tick(dt, room.W, room.H, rem, 0);
        (_room, _reach) = (room, reach);
        _radius = Math.Min(room.W * 0.47, _level.Sun ? room.H * 0.48 / Math.Max(0.62, Math.Sin(Tilt)) : room.H * 0.45);
        Hold();
        _middleX = room.X + room.W / 2 + _panX;
        _middleY = room.Y + room.H / 2 + _panY;
    }

    /// <summary>What does not fit into the picture any more can be moved into it, and no more.</summary>
    private void Hold()
    {
        var most = _radius * Math.Max(0, _zoomGoal - 1);
        _panX = MathX.Clamp(_panX, -most, most);
        _panY = MathX.Clamp(_panY, -most, most);
    }

    /// <summary>Two fingers: the place between them stays under them.</summary>
    /// <param name="factor">How much further apart they are than before.</param>
    /// <param name="x">The middle between them now, px.</param>
    /// <param name="dx">How far it has moved.</param>
    /// <returns>True if it led to another level: these fingers have done their work.</returns>
    public bool Pinch(double factor, double x, double y, double dx, double dy)
    {
        if (_room is not { } room || !(factor > 0)) return false;
        var before = _zoomGoal;
        Zoom = _zoomGoal = MathX.Clamp(before * factor, _level.Sun ? 1 : 0.6, Closest);
        var f = _zoomGoal / before;
        double centerX = room.X + room.W / 2, centerY = room.Y + room.H / 2;
        _panX = x - centerX - (x - dx - centerX - _panX) * f;
        _panY = y - centerY - (y - dy - centerY - _panY) * f;
        Hold();
        if (factor < 1 && _zoomGoal < Out && !_level.Sun)
        {
            Go("sun");
            return true;
        }
        if (factor <= 1 || _zoomGoal < Into || !_level.Sun || Nearest(x, y, 2 * _reach) is not { } id || !HasMoons(id)) return false;
        Pick(id);
        Go(id);
        return true;
    }

    /// <summary>A tap: chooses a body, and leads to the moons of the one that is already chosen. False = there is nothing.</summary>
    public bool Tap(double x, double y)
    {
        if (At(x, y) is not { } id) return false;
        if (id == Selected && CanEnter) Go(id);
        else Pick(id);
        return true;
    }

    private static bool HasMoons(string id) => id != "sun" && Moons(id).Length > 0;

    /// <summary>The chosen body has moons that are not shown yet.</summary>
    public bool CanEnter => _level.Sun && HasMoons(Selected);

    /// <summary>Of bodies close to each other the one whose middle is nearest: then every one of them can be reached.</summary>
    private string? Nearest(double x, double y, double reach)
    {
        string? found = null;
        var best = reach;
        for (var i = 0; i < _hits; i++)
        {
            ref var hit = ref _hit[i];
            var d = MathX.Hypot(hit.X - x, hit.Y - y);
            // On a large disc a finger may be further from the middle.
            if (d >= Math.Max(best, found is null ? hit.R : 0)) continue;
            best = d;
            found = hit.Id;
        }
        return found;
    }

    /// <summary>What fingers can do here, and how to read the picture.</summary>
    public IReadOnlyList<string> TouchLegend
    {
        get
        {
            var lines = new List<string>
            {
                _level.Sun ? Loc.L("Ziehen dreht, zwei Finger zoomen, noch einmal antippen: Monde.", "Drag to turn, two fingers to zoom, tap again for moons.") : Loc.L("Ziehen dreht, zwei Finger zoomen.", "Drag to turn, two fingers to zoom."),
                Loc.L("Abstände gestaucht, Größen nicht maßstäblich.", "Distances compressed, sizes not to scale."),
            };
            if (_sources is { Done: true, Posts: > 0 }) lines.Add(Loc.L($"Horchposten: {_sources.Posts} von {_sources.AllPosts}, mit einem Ring am Namen.", $"Listening posts: {_sources.Posts} of {_sources.AllPosts}, with a ring at the name."));
            return lines;
        }
    }
}
