using Echolot.Core.Crew;
using Echolot.Core.Crew.Net;

namespace Echolot.Tests.Crew;

/// <summary>A phone puts the game into the background: from this moment on it gets no frame, and perhaps never again.</summary>
public sealed partial class SessionTests
{
    /// <summary>Like a relay: slow, but nothing gets lost.</summary>
    private static Table Phones() => new Table(71, "lan", new LoopOptions { Delay = (0.04, 0.2) }).Crewed();

    private static void PutAway(Table t, CrewClient c)
    {
        c.Run(() => c.Crew.StepAside());
        c.Frozen = true;
        t.Run(0.3); // so long the message needs
    }

    [Fact]
    public void Host_in_the_background_hands_over_at_once()
    {
        var t = Phones();
        var (a, b) = (t.All[0], t.All[1]);
        Assert.True(a.Crew.Host && a.Crew.Pilot);
        Do(a, x => x.Settle("davor", new Rec(0, [1])));
        t.Run(1);
        PutAway(t, a);
        // Without a word it would take CrewTime.Gone.
        Assert.True(t.Run(4, () => b.Crew.Host), "Nobody takes over");
        Assert.True(t.Run(12, () => b.Session.Roster.Pilot != a.Crew.Me), "The seat of the pilot stays blocked");
        Assert.Equal(1, b.Crew.Rec("davor")?.V[0]);
        t.AssertClean();
    }

    [Fact]
    public void Back_from_the_background_everybody_is_aboard_again()
    {
        var t = Phones();
        var (a, b) = (t.All[0], t.All[1]);
        PutAway(t, a);
        t.Run(40);
        a.Asleep += 40; // the time of day went on
        a.Frozen = false;
        a.Run(() => a.Crew.SetHidden(false));
        t.Run(20);
        Assert.Equal([b], t.Leads);
        Assert.All(t.Here, x => Assert.Equal(3, x.Crew.Active.Count));
        t.AssertSame();
        t.AssertClean();
    }

    [Fact]
    public void A_moment_in_the_background_changes_nothing_for_a_guest()
    {
        var t = Phones();
        var (a, c) = (t.All[0], t.All[2]);
        PutAway(t, c);
        t.Run(2);
        Assert.True(a.Crew.Members.First(m => m.Slot == c.Crew.Me).Hidden, "The others do not see that the phone is away");
        c.Frozen = false;
        c.Run(() => c.Crew.SetHidden(false));
        t.Run(3);
        Assert.Equal([a], t.Leads);
        Assert.False(a.Crew.Members.First(m => m.Slot == c.Crew.Me).Hidden);
        t.AssertSame();
        t.AssertClean();
    }
}
