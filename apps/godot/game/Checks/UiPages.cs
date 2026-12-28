using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>Goes through everything the interface can show at a test bench: all states, all bodies of the map, all pages of the logbook.</summary>
public abstract class UiPages : Check
{
    private protected abstract Task Look(UiBench bench, string where);

    private protected async Task Visit(UiBench bench, IEnumerable<string> states, string where)
    {
        foreach (var state in states) await State(bench, state, $"{where} {state}");
        await Map(bench, where);
        await Log(bench, where);
    }

    private async Task State(UiBench bench, string state, string where)
    {
        bench.Lab.Set(state);
        bench.Frames(60);
        await Look(bench, where);
        // The hints in the main menu differ from entry to entry. Fingers have none.
        if (state is not ("menu" or "menu1") || bench.Ui.Metrics.Touch) return;
        for (var i = 0; i < 8; i++)
        {
            bench.Lab.Keys("ArrowDown");
            bench.Frames(20);
            await Look(bench, $"{where} {i + 1}");
        }
    }

    private async Task Map(UiBench bench, string where)
    {
        foreach (var free in (bool[])[false, true])
        {
            bench.Lab.Set(free ? "mapfree" : "map");
            bench.Frames(20);
            foreach (var body in Echolot.Core.World.Bodies.All)
            {
                ((MapScreen)bench.Ui.TopScreen!).Map.Pick(body.Id);
                bench.Frames(1);
                await Look(bench, $"{where} {(free ? "mapfree" : "map")} {body.Id}");
            }
        }
    }

    private async Task Log(UiBench bench, string where)
    {
        bench.Lab.Set("log");
        while (bench.Ui.MenuOpen) bench.Ui.GoBack();
        bench.Lab.FillLog();
        LogPages.LastTab = LogTab.Places;
        bench.Ui.OpenLog();
        bench.Frames(20);
        var screen = (LogScreen)bench.Ui.TopScreen!;
        foreach (var tab in LogPages.Tabs)
        {
            Expect(screen.Tab == tab, $"{where}: Tab leads to {screen.Tab} instead of {tab}");
            for (var i = 0; i < screen.Items.Count; i++)
            {
                await Look(bench, $"{where} log {tab} {screen.CurrentId}");
                screen.Key("ArrowDown");
                bench.Frames(1);
            }
            screen.Key("Tab");
            bench.Frames(1);
        }
    }
}
