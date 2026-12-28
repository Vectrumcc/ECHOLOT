namespace Echolot.Core.Ui;

/// <summary>What a finger on a target does.</summary>
public enum TouchKind
{
    /// <summary>Only a text: no finger can do anything with it.</summary>
    Text,
    /// <summary>Counts at once when the finger comes down.</summary>
    Tap,
    /// <summary>Held as long as the finger lies there, wherever it slides.</summary>
    Hold,
    /// <summary>Held as well, but over as soon as the finger leaves it.</summary>
    Stay,
    /// <summary>Counts when the finger is lifted on it; sliding off changes one's mind.</summary>
    Lift,
    /// <summary>What is being said: lifted at once it counts as a tap, held for a while the action is held, and sliding away was not meant for it.</summary>
    Talk,
}

/// <summary>Where a target belongs, which also says what it looks like.</summary>
public enum TouchSpot
{
    /// <summary>A square for the thumb: symbol, short word below it.</summary>
    Cell,
    /// <summary>A wide one in the same corner: symbol, words beside it.</summary>
    Wide,
    /// <summary>Below the middle: words, what can be done here and now.</summary>
    Action,
    /// <summary>Small, only the symbol.</summary>
    Corner,
    /// <summary>In the drawer: symbol and word.</summary>
    Drawer,
    /// <summary>One of the calls to the crew.</summary>
    Call,
    /// <summary>What is being said.</summary>
    Subtitle,
}

/// <summary>Something that can be touched while playing. The same object for as long as the game runs; only <see cref="Shown"/> ones are there.</summary>
public sealed class TouchTarget
{
    private readonly record struct Face(bool Shown, bool Enabled, Zone Zone, string Symbol, string Word, bool Hot, bool Lit, bool Down, double Progress, double Shine);

    private Face _before;

    /// <summary>Name for checks, unique.</summary>
    public required string Name { get; init; }
    /// <summary>What it stands for at the moment, if that changes: the id of a prompt.</summary>
    internal string Id = "";
    /// <summary>Action of <see cref="Game.GameInput.Bindings"/> it stands for, or a word of its own ("more", "look").</summary>
    public string Action { get; internal set; } = "";
    public TouchKind Kind { get; internal set; }
    public TouchSpot Spot { get; internal set; }
    public Zone Zone { get; internal set; }
    /// <summary>Name in Ui/TouchGlyphs, "" = without a symbol.</summary>
    public string Symbol { get; internal set; } = "";
    public string Word { get; internal set; } = "";

    public bool Shown { get; private set; }
    /// <summary>Does something at the moment. Otherwise it is pale and dead.</summary>
    public bool Enabled { get; internal set; } = true;
    /// <summary>Now is the moment, or the story asks for it: orange.</summary>
    public bool Hot { get; internal set; }
    /// <summary>What it switches is on.</summary>
    public bool Lit { get; internal set; }
    /// <summary>A finger holds it.</summary>
    public bool Down { get; internal set; }
    /// <summary>How far it has been held, 0…1; null = there is nothing to hold.</summary>
    public double? Progress { get; internal set; }
    /// <summary>Lights up for a moment after a touch, 0…1.</summary>
    public double Shine { get; internal set; }
    /// <summary>A finger that slides away from it turns the view.</summary>
    public bool Looks { get; internal set; }

    /// <summary>Wanted in this frame.</summary>
    internal bool Wanted;
    /// <summary>It would be there, but the drawer or the calls lie on it and a finger still holds it.</summary>
    internal bool Covered;
    // Width of the word, measured once for each word.
    internal string? Measured;
    internal double WordWidth;

    /// <summary>After the layout: takes over what is wanted. True if it looks different now.</summary>
    internal bool Settle()
    {
        Shown = Wanted;
        // Nothing of a target that is not there counts.
        var face = Shown ? new Face(true, Enabled, Zone, Symbol, Word, Hot, Lit, Down, Progress is { } p ? Math.Round(p, 2) : -1, Math.Round(Shine, 1)) : default;
        if (face == _before) return false;
        _before = face;
        return true;
    }
}

/// <summary>Where an action can be touched now.</summary>
/// <param name="Name">Of the target, "stick" or "view".</param>
/// <param name="InDrawer">One tap away: the zone is that of the button that opens the drawer.</param>
/// <param name="Kind">What a finger does there; stick and view are held.</param>
public readonly record struct TouchPlace(string Name, Zone Zone, bool Enabled, bool InDrawer, TouchKind Kind);
