using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// The flat interface in front of a cockpit: with the integrated displays it shows nothing that stands on a display of the ship, and as
/// soon as a display cannot be read, its contents are there again. Only what is new and matters now stands there for some seconds. The
/// classic displays show everything as ever. Leaning in moves the camera and gives it back, and the key stands in the help.
/// </summary>
public sealed class Ui_Cabin : Check
{
    /// <summary>Texts of the bench in German that belong to a display, and the item they come from.</summary>
    private static readonly (string State, HudItem Item, string Text)[] Readings =
    [
        ("cabinflight", HudItem.Objective, "Fliege zum Mond"), ("cabinflight", HudItem.Notes, "Station Daedalus"), ("cabinflight", HudItem.Listener, "Horcher"),
        ("cabinwarn", HudItem.Warnings, "Treibstoff unter 20 %"), ("cabincruise", HudItem.Trip, " von "), ("cabinice", HudItem.Sample, "Eisprobe 46 %"),
    ];

    /// <summary>Frames after which nothing in a state is new any more.</summary>
    private const int Settled = 270;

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

                await News(bench, size);
                Leaving(bench, size);
                await Lean(bench, size);

                // Outside nobody sees the cockpit; back inside it is all on the displays again.
                (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", 62);
                bench.Lab.Set("cabinflight");
                bench.Frames(Settled);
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
        bench.Frames(flat ? 30 : Settled);
        Expect(bench.Ui.Places.Of(item) == (flat ? HudPlace.Flat : HudPlace.Display), $"{where} {state}: {item} is {bench.Ui.Places.Of(item)}");
        Expect(await Shows(bench, text) == flat, $"{where} {state}: \"{text}\" is {(flat ? "missing" : "still over the picture")}");
    }

    /// <summary>New: objective, warnings and notes that matter now stand over the picture too, for their time; the others only on the display.</summary>
    private async Task News(UiBench bench, string size)
    {
        (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", 62);
        bench.Lab.Set("cabinwarn");
        bench.Frames(30);
        Expect(await Shows(bench, "Lande bei der Station Daedalus"), $"{size}: a new objective does not stand over the picture");
        Expect(await Shows(bench, "Treibstoff unter 20 %"), $"{size}: a new warning does not stand over the picture");
        Expect(await Shows(bench, "Harter Aufprall droht"), $"{size}: a new note of warning does not stand over the picture");
        bench.Frames(Settled);
        foreach (var text in (string[])["Lande bei der Station Daedalus", "Treibstoff unter 20 %", "Harter Aufprall droht"]) Expect(!await Shows(bench, text), $"{size}: \"{text}\" stays over the picture");
        bench.Ui.Notify("Funkspruch aus Darmstadt");
        bench.Ui.Notify("Kein Weg zurück? F  halten: LOT steuert.");
        bench.Frames(10);
        Expect(!await Shows(bench, "Funkspruch"), $"{size}: a note that can wait stands over the picture");
        Expect(await Shows(bench, "Kein Weg zurück?"), $"{size}: a note with a key does not stand over the picture");
        Expect(bench.Ui.News.Messages.Count >= 2 && bench.Ui.News.Messages[0].Text.StartsWith("Kein Weg") && bench.Ui.News.Messages[1].Text.StartsWith("Funkspruch"), $"{size}: a note is missing on the display");
    }

    /// <summary>What a display has taken over leaves the picture softly; with the classic displays things go at once, as ever.</summary>
    private void Leaving(UiBench bench, string size)
    {
        (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", 62);
        foreach (var warning in (bool[])[false, true])
        {
            bench.Lab.Set("cabinwarn");
            bench.Frames(60);
            Part part = warning ? One<WarningsPart>(bench.Ui) : One<GoalPart>(bench.Ui);
            var what = $"{size}: {part.GetType().Name}";
            var last = part.Modulate.A;
            Expect(part.Visible && last == 1, $"{what} is not over the picture");
            var frames = 0;
            for (var i = 0; i < 400 && part.Visible; i++)
            {
                bench.Frames(1);
                Expect(part.Modulate.A <= last && last - part.Modulate.A < 0.1f, $"{what} goes from {last} to {part.Modulate.A} in one frame");
                last = part.Modulate.A;
                if (last < 1) frames++;
            }
            Expect(!part.Visible && frames is > 9 and < 15, $"{what} takes {frames} frames to leave");
        }
        bench.Lab.Displays = "classic";
        bench.Lab.Set("cabinwarn");
        bench.Frames(60);
        bench.Ui.State.Objective(null, null);
        bench.Lab.Game.Ship.Warnings.Clear();
        bench.Frames(20);
        Expect(!One<GoalPart>(bench.Ui).Visible && !One<WarningsPart>(bench.Ui).Visible, $"{size}: classic: something stays");
        bench.Ui.State.Objective("Fliege zum Mond", "");
        bench.Frames(60);
        bench.Ui.State.Objective(null, null);
        bench.Frames(1);
        Expect(!One<GoalPart>(bench.Ui).Visible, $"{size}: classic: the objective fades out");
    }

    private static T One<T>(Node node) where T : Node
    {
        foreach (var child in node.GetChildren())
        {
            if (child is T found) return found;
            if (One<T>(child) is { } below) return below;
        }
        return null!;
    }

    private async Task Lean(UiBench bench, string size)
    {
        foreach (var displays in (string[])["integrated", "classic"])
        {
            bench.Lab.Displays = displays;
            bench.Lab.Set("cabinflight");
            bench.Frames(2);
            var g = bench.Lab.Game;
            var (pos, quat, fov) = (g.View.Pos, g.View.Quat, g.View.Fov);
            g.Input.KeyDown("KeyY");
            bench.Frames(20);
            Expect(g.Drawn.Pos != pos == (displays == "integrated"), $"{size} {displays}: leaning in moves the camera, or not");
            Expect((g.View.Pos, g.View.Quat, g.View.Fov) == (pos, quat, fov), $"{size} {displays}: the game sees the camera of the picture");
            g.Input.KeyUp("KeyY");
            bench.Frames(20);
            Expect(g.Drawn == g.View, $"{size} {displays}: the camera does not come back");
            bench.Lab.Set("controls");
            g = bench.Lab.Game;
            bench.Frames(10);
            Expect(await Shows(bench, "beugen") == (displays == "integrated"), $"{size} {displays}: the key for leaning in stands in the help, or not");
        }
    }

    private async Task<bool> Shows(UiBench bench, string text)
    {
        _looked++;
        foreach (var seen in await bench.Look()) if (seen.Text.Contains(text, StringComparison.Ordinal)) return true;
        return false;
    }
}
