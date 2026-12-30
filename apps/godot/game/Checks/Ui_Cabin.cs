using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// The flat interface in front of a cockpit: with the integrated displays it shows nothing that stands on a display of the ship, and as
/// soon as a display cannot be read, its contents are there again. The classic displays show everything as ever.
/// </summary>
public sealed class Ui_Cabin : Check
{
    /// <summary>Texts of the bench in German that belong to a display, and the item they come from.</summary>
    private static readonly (string State, HudItem Item, string Text)[] Readings =
    [
        ("cabinflight", HudItem.Objective, "Fliege zum Mond"), ("cabinflight", HudItem.Notes, "Station Daedalus"), ("cabinflight", HudItem.Listener, "Horcher"),
        ("cabinwarn", HudItem.Warnings, "Treibstoff unter 20 %"), ("cabincruise", HudItem.Trip, "Jupiter"), ("cabinice", HudItem.Sample, "Eisprobe 46 %"),
    ];

    private int _looked;

    protected override async Task Run()
    {
        var before = Loc.Lang;
        Loc.Lang = Lang.De;
        try
        {
            foreach (var (width, height) in ((int, int)[])[(1280, 720), (1920, 1080)])
            {
                var bench = new UiBench(Root, width, height);
                var size = $"{width}x{height}";
                foreach (var (state, item, text) in Readings)
                {
                    await Look(bench, $"{size} integrated", state, item, text, "integrated", 62, false);
                    await Look(bench, $"{size} classic", state, item, text, "classic", 62, true);
                }
                // The mission display leaves the picture, the others stay.
                await Look(bench, $"{size} 50°", "cabinflight", HudItem.Objective, "Fliege zum Mond", "integrated", 50, true);
                await Look(bench, $"{size} 50°", "cabinwarn", HudItem.Warnings, "Treibstoff unter 20 %", "integrated", 50, false);
                // While the power comes up the displays only show their self-test.
                await Look(bench, $"{size} self-test", "cabintest", HudItem.Objective, "Fliege zum Mond", "integrated", 62, true);

                // Outside nobody sees the cockpit; back inside it is all on the displays again.
                bench.Lab.Set("cabinflight");
                var flight = bench.Lab.Game.Get<Flight>("flight")!;
                flight.Cam = "chase";
                bench.Frames(30);
                Expect(await Shows(bench, "Fliege zum Mond"), $"{size}: from outside the objective is missing");
                flight.Cam = "cockpit";
                bench.Frames(2);
                Expect(!await Shows(bench, "Fliege zum Mond"), $"{size}: back in the cockpit the objective still lies over the picture");
                bench.Close();
                await NextFrame();
            }
        }
        finally
        {
            Loc.Lang = before;
        }
        GD.Print($"{_looked} pictures looked at");
    }

    private async Task Look(UiBench bench, string where, string state, HudItem item, string text, string displays, double fov, bool flat)
    {
        (bench.Lab.Displays, bench.Lab.Fov) = (displays, fov);
        bench.Lab.Set(state);
        bench.Frames(30);
        Expect(bench.Ui.Places.Of(item) == (flat ? HudPlace.Flat : HudPlace.Display), $"{where} {state}: {item} is {bench.Ui.Places.Of(item)}");
        Expect(await Shows(bench, text) == flat, $"{where} {state}: \"{text}\" is {(flat ? "missing" : "still over the picture")}");
    }

    private async Task<bool> Shows(UiBench bench, string text)
    {
        _looked++;
        foreach (var seen in await bench.Look()) if (seen.Text.Contains(text, StringComparison.Ordinal)) return true;
        return false;
    }
}
