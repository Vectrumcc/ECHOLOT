using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// The windscreen in windows of every shape, with every field of view, in both languages: what stands there lies above the dashboard and not on something else, and
/// markers keep clear of it. With the head turned away, and in a scene with black bars, everything stands where it does without integrated displays.
/// </summary>
public sealed class Ui_Windscreen : Check
{
    private static readonly string[] States = ["cabinasking", "cabinallfresh", "cabinlanding", "cabinbeam", "cabinfresh", "cabinmanyfresh", "cabinwarn"];

    private int _texts;

    protected override async Task Run()
    {
        var before = Loc.Lang;
        try
        {
            foreach (var (width, height) in Ui_SubtitlesFit.Windows)
            foreach (var language in (Lang[])[Lang.De, Lang.En])
            {
                Loc.Lang = language;
                var bench = new UiBench(Root, width, height);
                foreach (var fov in (double[])[50, 62, 90])
                {
                    var size = FormattableString.Invariant($"{width}x{height} {fov}° {Loc.Code}");
                    (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", fov);
                    foreach (var state in States) await Above(bench, size, state, false);
                    await Above(bench, size, "cabinasking", true);
                    foreach (var state in (string[])["cabinaside", "cabindown", "cabinfilm"]) await Same(bench, size, state, fov);
                }
                bench.Close();
                await NextFrame();
            }
            Loc.Lang = Lang.De;
            await Turning();
            await Cheap();
            await Crew();
        }
        finally
        {
            Loc.Lang = before;
        }
        GD.Print($"{_texts} texts looked at");
        Expect(_texts > 2000, "too few texts were seen, the check does not work");
    }

    /// <summary>Everything over the picture has its place, and nothing lies on the dashboard.</summary>
    private async Task Above(UiBench bench, string size, string state, bool lean)
    {
        bench.Lab.Set(state);
        if (lean) bench.Lab.Game.Input.Virtual["lean"] = 1;
        bench.Frames(45);
        var where = $"{size} {state}{(lean ? " leaning in" : "")}";
        Expect(bench.Ui.Glass.On, $"{where}: nothing stands on the windscreen");
        var all = await bench.Look();
        _texts += all.Count;
        foreach (var problem in bench.Problems(all)) Fail($"{where}: {problem}");
        var said = 0;
        foreach (var t in all)
        {
            if (t.Owner is SubtitlePart) said++;
            if (t.Owner is MarkerNode)
            {
                foreach (var other in all) if (other.Owner is not MarkerNode && other.Box.Intersects(t.Box)) Fail($"{where}: marker \"{t.Text}\" lies on \"{other.Text}\"");
            }
            if (t.Owner is not (SubtitlePart or PromptsPart or MarkerNode)) continue;
            foreach (var x in (float[])[t.Box.Position.X, t.Box.GetCenter().X, t.Box.End.X])
            {
                if (t.Box.End.Y > bench.Ui.Glass.Now.Dashboard(x)) Fail($"{where}: \"{t.Text}\" at {t.Box} lies on the dashboard ({bench.Ui.Glass.Now.Dashboard(x):0})");
            }
        }
        // Name, key, its meaning and at most two lines.
        Expect(state is "cabinfresh" or "cabinmanyfresh" or "cabinwarn" ? said == 0 : said is 4 or 5, $"{where}: {said} texts in the subtitle");
        if (lean && bench.Ui.Places.Of(HudItem.Objective) == HudPlace.Display) Expect(!all.Exists(t => t.Owner is GoalPart or NoteBox or WarningsPart), $"{where}: news stand over the displays that have them");
    }

    /// <summary>Subtitle and prompts stand where the classic displays have them.</summary>
    private async Task Same(UiBench bench, string size, string state, double fov)
    {
        var both = new List<UiBench.Seen>[2];
        for (var i = 0; i < 2; i++)
        {
            (bench.Lab.Displays, bench.Lab.Fov) = (i == 0 ? "classic" : "integrated", fov);
            bench.Lab.Set(state);
            bench.Frames(45);
            Expect(!bench.Ui.Glass.On, $"{size} {state}: something stands on the windscreen");
            both[i] = (await bench.Look()).FindAll(t => t.Owner is SubtitlePart or PromptsPart);
        }
        Expect(both[0].Count > 0 && both[0].Count == both[1].Count, $"{size} {state}: {both[1].Count} texts instead of {both[0].Count}");
        for (var i = 0; i < Math.Min(both[0].Count, both[1].Count); i++)
        {
            Expect(both[0][i].Text == both[1][i].Text && both[0][i].Box.IsEqualApprox(both[1][i].Box), $"{size} {state}: \"{both[1][i].Text}\" at {both[1][i].Box} instead of {both[0][i].Box}");
        }
    }

    /// <summary>Another place in the middle of a line: it fades in there and is still the same page.</summary>
    private async Task Turning()
    {
        var bench = new UiBench(Root, 1280, 720);
        (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", 62);
        bench.Lab.Set("cabinasking");
        bench.Frames(30);
        var g = bench.Lab.Game;
        var (page, rest) = (bench.Ui.State.Spoken, g.View.Quat);
        g.View.Quat = g.View.Quat * Core.Maths.DQuat.FromAxisAngle(Core.Maths.DVec3.UnitX, -0.5);
        bench.Frames(30);
        Expect(bench.Ui.Glass.On, "the line that is being said changes its place at once");
        bench.Frames(120);
        Expect(!bench.Ui.Glass.On, "the line stays on the windscreen although it is gone");
        bench.Frames(20);
        Expect(ReferenceEquals(page, bench.Ui.State.Spoken), "another place cuts the line");
        var low = (await bench.Look()).FindAll(t => t.Owner is SubtitlePart);
        Expect(low.Count > 0 && low.TrueForAll(t => t.Box.Position.Y > 500), "with the head down the subtitle does not stand at the bottom");
        g.View.Quat = rest;
        bench.Frames(150);
        Expect(bench.Ui.Glass.On && ReferenceEquals(page, bench.Ui.State.Spoken), "back again the line has another page");
        bench.Close();
        await NextFrame();
    }

    /// <summary>While nothing changes nothing is allocated, neither at rest nor while the head moves.</summary>
    private async Task Cheap()
    {
        var bench = new UiBench(Root, 1280, 720);
        (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", 62);
        bench.Lab.Set("cabinasking");
        bench.Frames(400);
        var (g, ui) = (bench.Lab.Game, bench.Ui);
        var rest = g.View.Quat;
        long before = 0;
        for (var i = 0; i < 400; i++)
        {
            // The first ones fill the caches.
            if (i == 200) before = GC.GetAllocatedBytesForCurrentThread();
            g.View.Quat = rest * Core.Maths.DQuat.FromAxisAngle(Core.Maths.DVec3.UnitY, 0.2 * Math.Sin(i * 0.1));
            ui.Late(0);
        }
        var each = (GC.GetAllocatedBytesForCurrentThread() - before) / 200;
        GD.Print($"{each} bytes per frame");
        Expect(each < 64, $"a frame of the interface allocates {each} bytes");
        bench.Close();
        await NextFrame();
    }

    /// <summary>With a crew, for the pilot and for a companion.</summary>
    private async Task Crew()
    {
        foreach (var (width, height) in ((int, int)[])[(1280, 720), (1920, 1080)])
        {
            var bench = new UiBench(Root, width, height);
            (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", 62);
            foreach (var state in (string[])["cabincrew", "cabinmate"])
            {
                bench.Lab.Set(state);
                bench.Frames(20);
                var where = $"{width}x{height} {state}";
                Expect(bench.Ui.Glass.On, $"{where}: nothing stands on the windscreen");
                Expect(bench.Lab.Game.Crew?.Pilot == (state == "cabincrew"), $"{where}: the wrong seat");
                var all = await bench.Look();
                _texts += all.Count;
                foreach (var problem in bench.Problems(all)) Fail($"{where}: {problem}");
                foreach (var t in all)
                {
                    if (t.Owner is MarkerNode)
                    {
                        foreach (var other in all) if (other.Owner is not MarkerNode && other.Box.Intersects(t.Box)) Fail($"{where}: marker \"{t.Text}\" lies on \"{other.Text}\"");
                    }
                    if (t.Owner is not (SubtitlePart or PromptsPart)) continue;
                    if (t.Box.End.Y > bench.Ui.Glass.Now.Dashboard(t.Box.GetCenter().X)) Fail($"{where}: \"{t.Text}\" lies on the dashboard");
                }
            }
            bench.Close();
            await NextFrame();
        }
    }
}
