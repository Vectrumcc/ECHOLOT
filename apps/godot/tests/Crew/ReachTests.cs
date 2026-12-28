using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Story;
using Echolot.Core.Ui;
using Xunit.Abstractions;

namespace Echolot.Tests.Crew;

/// <summary>
/// Two bots play the whole story as a crew, both on the smallest phone: for everything they do there has to be a control in reach at that moment
/// (<see cref="TouchReach"/>). The check Ui_StoryByTouch is the same for somebody alone, in the real session. Takes half a minute; in check.sh beside the story.
/// </summary>
[Trait("Suite", "reach")]
[Trait("Category", "Slow")]
public sealed class ReachTests(ITestOutputHelper output)
{
    /// <summary>What a phone shows of the interface; stands behind all other systems.</summary>
    private sealed class Glass : IGameSystem
    {
        private readonly UiState _ui;
        private readonly TouchControls _controls;

        public Glass(CrewClient c, Bot bot)
        {
            var g = c.G;
            _ui = new UiState(g) { NeverAskForMouse = true };
            _controls = new TouchControls(g, _ui);
            g.Input.TouchDevice = true;
            _controls.Fit(TouchPlan.Of(1280, 720, ScreenShape.Bench(1280, 720, 320, Cutout.Left), 1, false), null);
            c.Bench.Ui.Shown = _ui;
            // The bench dives in a ball of its own, for which there are no controls. Ui_StoryByTouch has the real capsule, TouchCrewTests.Capsule_… the one with a crew.
            Reach = new TouchReach(g, _controls, c.Story, bot) { Blind = () => g.Mode == "dive" };
        }

        public TouchReach Reach { get; }
        public string Name => "glass";

        public void Late(double dt)
        {
            _ui.Update(dt, dt);
            _controls.Update(dt);
            Reach.Frame();
        }
    }

    [Fact]
    public void A_crew_of_two_can_do_everything_by_finger()
    {
        var all = new List<Glass>();
        var round = Round.Play(new RoundOptions(), r => r.OnAdd = mate => mate.C.Run(() =>
        {
            var glass = new Glass(mate.C, mate.G.Get<Bot>("bot")!);
            mate.G.Add(glass);
            all.Add(glass);
        }));
        round.AssertClean();
        var gaps = all.SelectMany((glass, i) => glass.Reach.Gaps().Select(gap => $"{Table.Names[i]}: {gap}")).ToList();
        foreach (var glass in all) output.WriteLine($"{glass.Reach.Count} uses of {string.Join(' ', glass.Reach.Actions)}");
        foreach (var gap in gaps) output.WriteLine(gap);
        Assert.All(all, glass => Assert.True(glass.Reach.Count > 80, "too few actions were seen, the check does not work"));
        Assert.True(gaps.Count == 0, string.Join("\n", gaps));
    }
}
