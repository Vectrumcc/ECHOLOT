using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>What gives way in the column on the right when a phone is small.</summary>
public class SideColumnTests
{
    [Fact]
    public void Everything_StandsBelowEachOtherWhereThereIsRoom()
    {
        var c = SideColumn.Of(300, 8, 90, 70, 30, [40, 20]);
        Assert.True(c.CrewShown && !c.Folded);
        Assert.Equal((98, 176, 2, 244), (c.EarTop, c.NotesTop, c.NotesShown, c.Bottom));
        Assert.Equal(0, SideColumn.Of(100, 8, 0, 0, 0, []).Bottom);
    }

    [Fact]
    public void Listener_FoldsFirstAndNeverGoes()
    {
        var c = SideColumn.Of(80, 8, 0, 66, 30, [40]);
        Assert.True(c.Folded);
        Assert.Equal((0, 38, 1, 78), (c.EarTop, c.NotesTop, c.NotesShown, c.Bottom));
        // Without notes it unfolds again.
        Assert.False(SideColumn.Of(80, 8, 0, 66, 30, []).Folded);
        // Much too little room: the Listener and the newest note stay.
        var tight = SideColumn.Of(40, 8, 30, 66, 30, [40, 40]);
        Assert.Equal((0, 38, 1), (tight.EarTop, tight.NotesTop, tight.NotesShown));
    }

    [Fact]
    public void Crew_GivesWayToANoteOnlyIfThereIsNoRoom()
    {
        var c = SideColumn.Of(80, 8, 32, 66, 30, [30]);
        Assert.False(c.CrewShown);
        Assert.Equal((0, 38, 68), (c.EarTop, c.NotesTop, c.Bottom));
        Assert.True(SideColumn.Of(80, 8, 32, 0, 0, [30]).CrewShown);
        Assert.True(SideColumn.Of(80, 8, 32, 66, 30, []).CrewShown);
        // Of several notes the newest one is kept first.
        Assert.Equal(1, SideColumn.Of(80, 8, 32, 0, 0, [30, 30]).NotesShown);
    }

    [Fact]
    public void Notes_StandBelowAWarning() => Assert.Equal(34, SideColumn.Of(80, 8, 0, 0, 0, [40], under: 34).NotesTop);
}
