using Echolot.Core.Crew;
using Echolot.Core.Game;

namespace Echolot.Core.Ui;

/// <summary>Where a display of the interface can stand.</summary>
public enum HudPlace
{
    /// <summary>Over the picture, as in the browser version.</summary>
    Flat,
    /// <summary>On one of the six displays of the cockpit.</summary>
    Display,
    /// <summary>On the windscreen above the dashboard.</summary>
    Glass,
    /// <summary>In the helmet, in first person.</summary>
    Helmet,
}

/// <summary>The contents that have more than one possible place. Everything else is flat.</summary>
public enum HudItem { Objective, Notes, Warnings, Listener, Trip, Sample, Subtitle, Prompts, Markers, Suit, SuitRight }

/// <summary>
/// Decides who shows what: readings belong on a device, answers that are needed now on the glass, markers on their points. The
/// interface asks here and has no conditions of its own.
/// </summary>
/// <remarks>
/// Flat is right with the classic displays, on a touchscreen, from outside, at a sensor head, in scenes with black bars, without
/// power on board, and wherever a display could not be read. The answer does not depend on where the head is turned, or displays would jump while looking around.
/// </remarks>
public sealed class HudPlaces(GameCore g, HudSources sources)
{
    private readonly bool[] _readable = new bool[CockpitPages.Count];
    private CabinView _view;
    private bool _cabin, _helmet, _menu;

    /// <summary>There is a helmet to draw on.</summary>
    public bool HasHelmet { get; set; }
    /// <summary>Displays can stand somewhere else than flat over the picture, even if none does at the moment.</summary>
    public bool Integrated { get; private set; }
    /// <summary>The displays of the cockpit are in use: somebody sits in front of them, and they have power.</summary>
    public bool Cabin => _cabin;
    /// <summary>The picture is that of the cabin with integrated displays, whether they have power or not.</summary>
    public bool Seated { get; private set; }
    /// <summary>How the cabin is seen with the head at rest; only valid with <see cref="Cabin"/>.</summary>
    public CabinView View => _view;
    /// <summary>A scene with black bars is on.</summary>
    public bool Film { get; private set; }
    /// <summary>For tests: how often the displays have been measured.</summary>
    public int Measured { get; private set; }

    /// <summary>The display of the ship that an item belongs to, or −1.</summary>
    public static int DisplayOf(HudItem item) => item switch
    {
        HudItem.Warnings => 0,
        HudItem.Trip => 1,
        HudItem.Sample => 3,
        HudItem.Objective or HudItem.Notes => 4,
        HudItem.Listener => 5,
        _ => -1,
    };

    /// <summary>Once per frame, before anybody asks.</summary>
    /// <param name="width">Size of the window in px.</param>
    /// <param name="height">Size of the window in px.</param>
    /// <param name="sharp">Lines of the 3D picture per line of the window, without what the dynamic resolution takes away for a moment.</param>
    /// <param name="touch">Played on a touchscreen.</param>
    /// <param name="film">A scene with black bars: it looks as ever.</param>
    public void Update(double width, double height, double sharp, bool touch, bool film)
    {
        var integrated = !touch && !g.Settings.ClassicDisplays;
        Integrated = integrated;
        _helmet = integrated && !film && HasHelmet && g.Mode == "eva" && g.Get<Eva>("eva")?.View == "first";
        _cabin = Seated = false;
        _menu = g.Ui?.MenuOpen == true;
        Film = film;
        if (!integrated || film || g.Mode is not ("flight" or "cruise") || g.Crew?.Heads.On == true) return;
        if (g.Get<Flight>("flight") is not { Cam: "cockpit" }) return;
        Seated = true;
        if (!(sources.Power?.Invoke() >= 1)) return;
        _cabin = true;
        // The folding seats lie behind the pilot.
        var seat = g.Crew is { Pilot: false } crew ? crew.Cabin.Seat(crew.Me) : 0;
        var view = new CabinView(width, height, g.Settings.Fov, CabinCrew.Seats[seat].Eye) { Seat = seat, Sharp = sharp };
        if (view == _view) return;
        _view = view;
        Measured++;
        for (var i = 0; i < _readable.Length; i++) _readable[i] = view.Readable(i);
    }

    /// <summary>Where an item stands in this frame.</summary>
    public HudPlace Of(HudItem item)
    {
        if (item is HudItem.Suit or HudItem.SuitRight) return _helmet ? HudPlace.Helmet : HudPlace.Flat;
        if (!_cabin) return HudPlace.Flat;
        // The page of a menu lies over the displays, and with a crew the news go on there.
        if (_menu && item == HudItem.Notes) return HudPlace.Flat;
        var display = DisplayOf(item);
        if (display < 0) return HudPlace.Glass;
        return _readable[display] ? HudPlace.Display : HudPlace.Flat;
    }
}
