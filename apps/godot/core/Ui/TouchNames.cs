namespace Echolot.Core.Ui;

/// <summary>
/// The word of an action on a touchscreen: beside its symbol, in hints instead of a key, and on the page about the controls. Short enough for a button.
/// </summary>
public static class TouchNames
{
    /// <param name="action">Name in <see cref="Game.GameInput.Bindings"/>.</param>
    /// <param name="mode">"flight", "eva", "dive", "head" (sensor head) …: some actions mean something else there.</param>
    public static string Of(string action, string mode = "flight") => action switch
    {
        "forward" => Loc.L("Vor", "Forward"),
        "back" => Loc.L("Zurück", "Back"),
        "left" => Loc.L("Links", "Left"),
        "right" => Loc.L("Rechts", "Right"),
        "up" => mode switch { "eva" => Loc.L("Springen", "Jump"), "dive" => Loc.L("Auftauchen", "Rise"), "head" => Loc.L("Kraft geben", "Give power"), _ => Loc.L("Steigen", "Climb") },
        "down" => mode == "dive" ? Loc.L("Abtauchen", "Dive") : Loc.L("Sinken", "Descend"),
        "rollLeft" => Loc.L("Rollen links", "Roll left"),
        "rollRight" => mode == "dive" ? Loc.L("Ping", "Ping") : Loc.L("Rollen rechts", "Roll right"),
        "boost" => mode == "eva" ? Loc.L("Laufen", "Run") : Loc.L("Voller Schub", "Full thrust"),
        "brake" => mode == "dive" ? Loc.L("Anhalten", "Stop") : Loc.L("Bremsen", "Brake"),
        "interact" => Loc.L("Benutzen", "Use"),
        "scan" => Loc.L("Messen", "Scan"),
        "gear" => Loc.L("Fahrwerk", "Gear"),
        "lights" => mode == "eva" ? Loc.L("Helmlampe", "Helmet lamp") : Loc.L("Scheinwerfer", "Floodlights"),
        "view" => Loc.L("Ansicht", "View"),
        "map" => Loc.L("Karte", "Map"),
        "log" => Loc.L("Logbuch", "Logbook"),
        "autoland" => Loc.L("Autoland", "Autoland"),
        "cruise" => mode switch { "flight" => Loc.L("Reiseflug", "Cruise"), "cruise" => Loc.L("Abkürzen", "Shorten"), _ => Loc.L("Automatik", "Autopilot") },
        "horizon" => Loc.L("Horizont", "Horizon"),
        "receiver" => Loc.L("Horcher", "Listener"),
        "photo" => Loc.L("Foto", "Photo"),
        "visor" => Loc.L("Sonnenvisier", "Sun visor"),
        "pause" => Loc.L("Pause", "Pause"),
        "lean" => Loc.L("Vorbeugen", "Lean in"),
        "decouple" => Loc.L("Frei treiben", "Drift"),
        "help" => Loc.L("Hilfe", "Help"),
        "skip" => Loc.L("Weiter", "Next"),
        "seat1" => Loc.L("Steuer", "Controls"),
        "seat2" => Loc.L("Mast", "Mast"),
        "seat3" => Loc.L("Bauch", "Belly"),
        "seat4" => Loc.L("Heck", "Stern"),
        "mark" => Loc.L("Marke", "Mark"),
        "phrase" => Loc.L("Zurufen", "Call"),
        "group" => Loc.L("Aufschließen", "Catch up"),
        _ => throw new ArgumentException("unknown action " + action),
    };

    /// <summary>The same in a small square button, below the symbol: shorter where it has to be.</summary>
    public static string Short(string action, string mode = "flight") => (action, mode) switch
    {
        ("boost", not "eva") => Loc.L("Schub", "Thrust"),
        ("rollLeft", _) or ("rollRight", not "dive") => Loc.L("Rollen", "Roll"),
        ("up", "head") => Loc.L("Kraft", "Power"),
        ("up", "dive") => Loc.L("Steigen", "Rise"),
        ("down", "dive") => Loc.L("Sinken", "Dive"),
        ("up", "landed") => Loc.L("Abheben", "Lift off"),
        ("forward", "head") => Loc.L("Näher", "Closer"),
        ("back", "head") => Loc.L("Ferner", "Wider"),
        ("phrase", _) => Loc.L("Rufen", "Call"),
        ("cruise", not ("flight" or "cruise")) => Loc.L("Autopilot", "Autopilot"),
        _ => Of(action, mode),
    };

    /// <summary>Name of the symbol of an action (Ui/TouchGlyphs): some actions look different on foot and in the capsule.</summary>
    /// <param name="mode">"flight", "eva", "dive", or "head" at a sensor head.</param>
    public static string Symbol(string action, string mode = "flight") => (action, mode) switch
    {
        ("up", "eva") => "jump",
        ("boost", "eva") => "run",
        ("rollRight", "dive") => "ping",
        ("up", "head") => "power",
        ("forward", "head") => "nearer",
        ("back", "head") => "farther",
        _ => action,
    };
}
