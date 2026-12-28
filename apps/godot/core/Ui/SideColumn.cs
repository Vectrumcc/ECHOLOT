namespace Echolot.Core.Ui;

/// <summary>
/// What stands in the column below the corner of a touchscreen (<see cref="TouchPlan.Side"/>), from top to bottom: crew, Listener, notes. If there is
/// not enough room the Listener folds first, then the older notes give way, then the crew as long as a note is there. The Listener itself always stays.
/// </summary>
public struct SideColumn
{
    /// <summary>Distance of the upper edges from the top of the column, px.</summary>
    public double EarTop { get; private set; }
    public double NotesTop { get; private set; }
    public bool Folded { get; private set; }
    public bool CrewShown { get; private set; }
    /// <summary>So many notes are shown, the newest ones.</summary>
    public int NotesShown { get; private set; }
    /// <summary>Lower edge of everything, 0 = empty.</summary>
    public double Bottom { get; private set; }

    /// <param name="crew">Heights in px, 0 = not there.</param>
    /// <param name="folded">Height of the Listener without its wave.</param>
    /// <param name="notes">Heights of the notes, oldest first.</param>
    /// <param name="under">Notes are wide: they stand below this line, because of a warning beside the column.</param>
    public static SideColumn Of(double room, double gap, double crew, double ear, double folded, IReadOnlyList<double> notes, double under = 0)
    {
        var c = new SideColumn { CrewShown = crew > 0, NotesShown = notes.Count };
        while (true)
        {
            c.Stack(gap, crew, c.Folded ? folded : ear, notes, under);
            if (c.Bottom <= room + 0.5) return c;
            if (!c.Folded && ear > 0) c.Folded = true;
            else if (c.NotesShown > 1) c.NotesShown--;
            else if (c.CrewShown && c.NotesShown > 0) c.CrewShown = false;
            else return c;
        }
    }

    private void Stack(double gap, double crew, double ear, IReadOnlyList<double> notes, double under)
    {
        var y = 0.0;
        Bottom = 0;
        if (CrewShown)
        {
            Bottom = crew;
            y = crew + gap;
        }
        EarTop = y;
        if (ear > 0)
        {
            Bottom = y + ear;
            y = Bottom + gap;
        }
        NotesTop = NotesShown > 0 ? Math.Max(y, under) : y;
        for (var i = notes.Count - NotesShown; i < notes.Count; i++)
        {
            Bottom = NotesTop + notes[i];
            for (var k = notes.Count - NotesShown; k < i; k++) Bottom += notes[k] + gap;
        }
    }
}
