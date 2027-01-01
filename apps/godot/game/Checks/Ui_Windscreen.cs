using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// The windscreen in windows of every shape, with every field of view, in both languages: what stands there lies above the dashboard and not on something else, and
/// markers keep clear of it. With the head turned away, and in a scene with black bars, everything stands where it does without integrated displays. The name of a chapter
/// stays where it is, and nothing lies on it.
/// </summary>
public sealed class Ui_Windscreen : Check
{
    private static readonly string[] States = ["cabinasking", "cabinallfresh", "cabinlanding", "cabinbeam", "cabinfresh", "cabinmanyfresh", "cabinwarn", "cabincrowdedfresh", "cabinlongfresh", "cabindown", "cabinright", "cabinscene"];

    /// <summary>Everything that has its place on the glass, or stands where markers must know of it.</summary>
    private static bool Fixed(CanvasItem owner) => owner is SubtitlePart or PromptsPart or GoalPart or NoteBox or WarningsPart or TitlePart or CrewStripPart or CrewSidePart or PhraseLinePart;

    /// <summary>The names of all chapters, with what stands above them.</summary>
    private static (string Big, string Small)[] Titles =>
    [
        ("ECHOLOT", Loc.L("1. März 2080 · 412 km über dem Pazifik", "1 March 2080 · 412 km above the Pacific")),
        (Loc.L("Rückseite", "The Far Side"), Loc.L("Mond · Krater Daedalus", "Moon · Daedalus crater")),
        (Loc.L("Fäden", "Threads"), Loc.L("Venus · Wolkenschicht", "Venus · Cloud layer")),
        (Loc.L("Rost", "Rust"), "Mars · Candor Chasma"),
        (Loc.L("Atem", "Breath"), Loc.L("Jupiter · 5,1 Astronomische Einheiten", "Jupiter · 5.1 astronomical units")),
        ("Nereus", "Europa · Conamara Chaos"),
        (Loc.L("Der dritte Schlag", "The Third Beat"), "Saturn"),
        (Loc.L("Elf Stunden", "Eleven Hours"), "Titan · Ligeia Mare"),
        (Loc.L("Stille", "Silence"), Loc.L("Uranus · 19,8 Astronomische Einheiten", "Uranus · 19.8 astronomical units")),
        (Loc.L("Das letzte Echo", "The Last Echo"), Loc.L("Neptun · 30 Astronomische Einheiten", "Neptune · 30 astronomical units")),
        (Loc.L("Heimkehr", "Homecoming"), Loc.L("Erde", "Earth")),
        (Loc.L("Elf Horchposten", "Eleven listening posts"), Loc.L("Das Sonnensystem hört zu.", "The solar system is listening.")),
    ];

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
                    await Above(bench, size, "cabincrowdedfresh", true);
                    foreach (var state in (string[])["cabinaside", "cabindeep", "cabinfilm"]) await Same(bench, size, state, fov);
                    await UnderTitles(bench, size);
                }
                bench.Close();
                await NextFrame();
            }
            Loc.Lang = Lang.De;
            await Turning();
            await Crowded();
            await Beside();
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
        // With the widest letters there may be no room above the dashboard any more once the head goes down.
        if (state == "cabindown" && !bench.Ui.Glass.On) return;
        Expect(bench.Ui.Glass.On, $"{where}: nothing stands on the windscreen");
        var all = await Seen(bench, where);
        var said = 0;
        foreach (var t in all)
        {
            if (t.Owner is SubtitlePart) said++;
            OverTheDashboard(bench, where, t);
        }
        // Name, key, its meaning and at most two lines.
        Expect(state is "cabinfresh" or "cabinmanyfresh" or "cabinwarn" or "cabinlongfresh" ? said == 0 : said is 4 or 5, $"{where}: {said} texts in the subtitle");
        if (lean && bench.Ui.Places.Of(HudItem.Objective) == HudPlace.Display) Expect(!all.Exists(t => t.Owner is GoalPart or NoteBox or WarningsPart), $"{where}: news stand over the displays that have them");
        if (state == "cabinbeam") Sight(bench, where, all);
        foreach (var t in all) if (t.Owner is GoalPart or NoteBox or PromptsPart or SubtitlePart) Expect(!bench.Ui.WarningBox.Intersects(t.Box), $"{where}: a warning lies on \"{t.Text}\"");
        if (state == "cabinlongfresh") Expect(all.Exists(t => t.Owner is GoalPart) && bench.Ui.WarningBox is { Size.Y: > 0 } box && Mathf.Abs(box.GetCenter().X - bench.Size.X / 2) < 2, $"{where}: with room below the objective the warning does not stand in the middle");
        if (state == "cabincrowdedfresh" && lean)
        {
            Expect(!all.Exists(t => t.Owner is GoalPart or NoteBox or WarningsPart), $"{where}: something lies over the displays although they can be read");
        }
        else if (state == "cabincrowdedfresh") Expect(all.FindAll(t => t.Owner is WarningsPart).Count == 4 && all.Exists(t => t.Owner is NoteBox), $"{where}: warnings or notes are missing");
        if (state != "cabinscene") return;
        var asked = all.FindAll(t => t.Owner is PromptsPart);
        Expect(asked.Count == 4 && asked.TrueForAll(t => Mathf.Abs(t.Box.GetCenter().Y - asked[0].Box.GetCenter().Y) < 6), $"{where}: the prompts of a scene do not stand side by side");
    }

    /// <summary>Takes all texts, and looks for what lies on something else.</summary>
    private async Task<List<UiBench.Seen>> Seen(UiBench bench, string where)
    {
        var dark = new List<CanvasItem>();
        Pen.AuditDark = dark.Add;
        List<UiBench.Seen> all;
        try
        {
            all = await bench.Look();
        }
        finally
        {
            Pen.AuditDark = null;
        }
        _texts += all.Count;
        if (bench.Ui.Glass.On) foreach (var item in dark) if (UiBench.Shown(item) && item is SubtitlePart or PromptsPart or MarkerNode or PhraseLinePart) Fail($"{where}: something dark lies behind {item.GetType().Name}");
        foreach (var problem in bench.Problems(all)) Fail($"{where}: {problem}");
        var known = bench.Ui.Marked.Standing;
        foreach (var t in all)
        {
            if (t.Owner is MarkerNode)
            {
                foreach (var other in all) if (other.Owner is not MarkerNode && other.Box.Intersects(t.Box)) Fail($"{where}: marker \"{t.Text}\" lies on \"{other.Text}\"");
            }
            // In a scene without the displays there are no markers.
            if (!Fixed(t.Owner) || !bench.Ui.State.HudShown) continue;
            var (middle, box) = (bench.Size / 2, t.Box);
            var area = new Area(box.Position.X - middle.X, box.End.X - middle.X, box.Position.Y - middle.Y, box.End.Y - middle.Y);
            if (!known.Exists(a => a.Left <= area.Left && a.Right >= area.Right && a.Top <= area.Top && a.Bottom >= area.Bottom)) Fail($"{where}: markers do not know of \"{t.Text}\" ({t.Owner.GetType().Name})");
        }
        return all;
    }

    private void OverTheDashboard(UiBench bench, string where, in UiBench.Seen t)
    {
        if (t.Owner is not (SubtitlePart or PromptsPart or MarkerNode)) return;
        foreach (var x in (float[])[t.Box.Position.X, t.Box.GetCenter().X, t.Box.End.X])
        {
            if (t.Box.End.Y > bench.Ui.Glass.Now.Dashboard(x)) Fail($"{where}: \"{t.Text}\" at {t.Box} lies on the dashboard ({bench.Ui.Glass.Now.Dashboard(x):0})");
        }
    }

    /// <summary>The sight for the ice is a circle in the middle of the picture.</summary>
    private void Sight(UiBench bench, string where, List<UiBench.Seen> all)
    {
        var radius = (float)bench.Ui.SightRadius;
        Expect(radius > 40, $"{where}: no sight");
        var middle = bench.Size / 2;
        foreach (var t in all)
        {
            if (t.Owner is not (SubtitlePart or PromptsPart or NoteBox or GoalPart or WarningsPart)) continue;
            var nearest = middle.Clamp(t.Box.Position, t.Box.End);
            Expect(nearest.DistanceTo(middle) > radius, $"{where}: \"{t.Text}\" lies on the sight");
        }
    }

    /// <summary>The name of a chapter comes while somebody speaks and the prompts stand there.</summary>
    private async Task UnderTitles(UiBench bench, string size)
    {
        bench.Lab.Set("cabintitle");
        foreach (var (big, small) in Titles)
        {
            _ = ((Core.Game.IUi)bench.Ui).Title(big, small, 60);
            bench.Frames(75);
            var where = $"{size} title \"{big}\"";
            Expect(bench.Ui.Glass.On, $"{where}: nothing stands on the windscreen");
            var all = await Seen(bench, where);
            Expect(all.FindAll(t => t.Owner is TitlePart).Count >= 2, $"{where}: no title");
            Expect(all.Exists(t => t.Owner is PromptsPart) && all.Exists(t => t.Owner is SubtitlePart), $"{where}: no subtitle or no prompts");
            foreach (var t in all) OverTheDashboard(bench, where, t);
        }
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
            var all = i == 0 || state == "cabinfilm" ? await bench.Look() : await Seen(bench, $"{size} {state}");
            both[i] = all.FindAll(t => t.Owner is SubtitlePart or PromptsPart);
        }
        Expect(both[0].Count > 0 && both[0].Count == both[1].Count, $"{size} {state}: {both[1].Count} texts instead of {both[0].Count}");
        for (var i = 0; i < Math.Min(both[0].Count, both[1].Count); i++)
        {
            Expect(both[0][i].Text == both[1][i].Text && both[0][i].Box.IsEqualApprox(both[1][i].Box), $"{size} {state}: \"{both[1][i].Text}\" at {both[1][i].Box} instead of {both[0][i].Box}");
        }
    }

    /// <summary>With the head going down the text glides without being drawn again; another place in the middle of a line fades in there and is still the same page.</summary>
    private async Task Turning()
    {
        var bench = new UiBench(Root, 1280, 720);
        (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", 62);
        bench.Lab.Set("cabinasking");
        bench.Frames(30);
        var (g, ui) = (bench.Lab.Game, bench.Ui);
        var (page, rest) = (ui.State.Spoken, g.View.Quat);
        void Turn(double down) => g.View.Quat = rest * Core.Maths.DQuat.FromAxisAngle(Core.Maths.DVec3.UnitX, -down);
        await bench.Look();
        float said = ui.Subtitles.Position.Y, apart = said - ui.Prompting.Position.Y;
        var drawn = 0;
        Pen.Audit = (item, _, _, _) => drawn += item is SubtitlePart or PromptsPart ? 1 : 0;
        var down = 0.0;
        for (; down < 0.8 && ui.Glass.On; down += 0.003)
        {
            Turn(down);
            bench.Frames(1);
            if (!ui.Glass.On) break;
            await NextFrame();
            Expect(ui.Subtitles.Position.Y <= said + 1, $"the subtitle goes down again at {down}");
            Expect(Mathf.Abs(ui.Subtitles.Position.Y - ui.Prompting.Position.Y - apart) <= 2, $"the prompts do not go along at {down}");
            Expect(UiBench.Shown(ui.Subtitles) && UiBench.Shown(ui.Prompting), $"something disappears at {down}");
            said = ui.Subtitles.Position.Y;
        }
        Pen.Audit = null;
        Expect(drawn == 0, $"{drawn} texts were drawn again while the head moved");
        Expect(down > 0.15 && said < 330, $"the text left the windscreen at {down}, {said}");
        Expect(!ui.Glass.On, "the line stays on the windscreen although there is no room");
        // Not there and then gliding to its place, but there from the first frame on.
        var place = ui.Prompting.Position.Y;
        bench.Frames(20);
        Expect(ui.Prompting.Position.Y == place, $"the prompts glide across the picture from {place} to {ui.Prompting.Position.Y}");
        Expect(ReferenceEquals(page, ui.State.Spoken), "another place cuts the line");
        var low = (await bench.Look()).FindAll(t => t.Owner is SubtitlePart);
        Expect(low.Count > 0 && low.TrueForAll(t => t.Box.Position.Y > 500), "with the head down the subtitle does not stand at the bottom");
        Turn(0);
        bench.Frames(30);
        Expect(!ui.Glass.On, "the line that is being said changes its place at once");
        bench.Frames(120);
        Expect(ui.Glass.On && ReferenceEquals(page, ui.State.Spoken), "back again the line has another page");
        bench.Frames(20);
        // The name of a chapter: up at once, and it fades in there.
        _ = ((Core.Game.IUi)ui).Title("Nereus", "Europa · Conamara Chaos", 60);
        said = ui.Subtitles.Position.Y;
        bench.Frames(2);
        Expect(ui.Subtitles.Position.Y < said - 50, "the subtitle does not go above the title at once");
        Expect(ui.Subtitles.Modulate.A < 0.5f && ui.Prompting.Modulate.A < 0.5f, "the texts jump without fading");
        bench.Close();
        await NextFrame();
    }

    /// <summary>One warning and notes, and the prompts come up beside them because the head goes down.</summary>
    private async Task Beside()
    {
        var bench = new UiBench(Root, 1024, 768);
        foreach (var fov in (double[])[50, 62])
        foreach (var pitch in (double[])[0, -0.1, -0.2, -0.25, -0.3, -0.35, -0.4, -0.5])
        {
            (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", fov);
            bench.Lab.Set("cabinasking");
            var g = bench.Lab.Game;
            g.Add(new Alarm(g, 1));
            for (var i = 0; i < 2; i++) ((Core.Game.IUi)bench.Ui).Notify("Kein Weg zurück? F  halten: LOT steuert den Anzug zum Schiff.");
            ((Core.Game.IUi)bench.Ui).Notify("Zu schnell für das Fahrwerk: S  bremst", "warn");
            bench.Frames(20);
            g.View.Quat *= Core.Maths.DQuat.FromAxisAngle(Core.Maths.DVec3.UnitX, pitch);
            bench.Frames(30);
            foreach (var problem in bench.Problems(await bench.Look())) Fail($"1024x768 {fov}° notes and a warning, head at {pitch}: {problem}");
        }
        bench.Close();
        await NextFrame();
    }

    /// <summary>With everything new at once a small movement of the head changes nothing, and in a scene the notes that had made room are there again.</summary>
    private async Task Crowded()
    {
        var bench = new UiBench(Root, 1280, 720);
        foreach (var fov in (double[])[50, 62, 90])
        foreach (var state in (string[])["cabinallfresh", "cabincrowdedfresh"])
        {
            (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", fov);
            bench.Lab.Set(state);
            bench.Frames(45);
            var g = bench.Lab.Game;
            var rest = g.View.Quat;
            g.View.Quat = rest * Core.Maths.DQuat.FromAxisAngle(Core.Maths.DVec3.UnitX, -0.05);
            bench.Frames(20);
            var where = $"{fov}° {state} a little down";
            Expect(bench.Ui.Glass.On, $"{where}: the text has left the windscreen");
            var all = await bench.Look();
            foreach (var problem in bench.Problems(all)) Fail($"{where}: {problem}");
            foreach (var t in all) if (t.Owner is GoalPart or NoteBox or PromptsPart or SubtitlePart) Expect(!bench.Ui.WarningBox.Intersects(t.Box), $"{where}: a warning lies on \"{t.Text}\"");
            if (state != "cabincrowdedfresh") continue;
            g.View.Quat = rest;
            ((Core.Game.IUi)bench.Ui).Hud(false);
            bench.Frames(5);
            var notes = 0;
            foreach (var t in await bench.Look()) if (t.Owner is NoteBox box) notes |= 1 << box.GetIndex();
            Expect(System.Numerics.BitOperations.PopCount((uint)notes) == 3, $"{fov}°: a note that had made room is missing in a scene");
        }
        bench.Close();
        await NextFrame();
    }

    /// <summary>While nothing changes nothing is allocated, neither at rest nor while the head moves.</summary>
    private async Task Cheap()
    {
        foreach (var state in (string[])["cabinasking", "cabintitle", "cabincrowdedfresh", "cabindeep"])
        {
            var bench = new UiBench(Root, 1280, 720);
            (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", 62);
            bench.Lab.Set(state);
            bench.Frames(state == "cabincrowdedfresh" ? 45 : 400);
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
            GD.Print($"{state}: {each} bytes per frame");
            Expect(each == 0, $"{state}: a frame of the interface allocates {each} bytes");
            bench.Close();
            await NextFrame();
        }
    }

    /// <summary>The ship has these warnings, whatever its flight computer says.</summary>
    private sealed class Alarm(Core.Game.GameCore g, int count) : Core.Game.IGameSystem
    {
        private static readonly string[] All = ["TREIBSTOFF", "SINKRATE", "AUSSENDRUCK"];

        public string Name => "alarm";

        public void Update(double dt)
        {
            g.Ship.Warnings.Clear();
            for (var i = 0; i < count; i++) g.Ship.Warnings.Add(All[i]);
        }
    }

    /// <summary>With a crew, for the pilot and for a companion.</summary>
    private async Task Crew()
    {
        foreach (var (width, height) in ((int, int)[])[(1280, 720), (1920, 1080)])
        foreach (var fov in (double[])[50, 62, 90])
        {
            var bench = new UiBench(Root, width, height);
            (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", fov);
            foreach (var state in (string[])["cabincrew", "cabinmate"])
            foreach (var warnings in (int[])[0, 2, 3])
            {
                bench.Lab.Set(state);
                bench.Lab.Game.Add(new Alarm(bench.Lab.Game, warnings));
                bench.Frames(20);
                var where = $"{width}x{height} {fov}° {state} with {warnings} warnings";
                Expect(bench.Ui.Glass.On, $"{where}: nothing stands on the windscreen");
                Expect(bench.Lab.Game.Crew?.Pilot == (state == "cabincrew"), $"{where}: the wrong seat");
                var all = await Seen(bench, where);
                Expect(all.Exists(t => t.Owner is PhraseLinePart) && all.Exists(t => t.Owner is CrewStripPart), $"{where}: no call or no names");
                if (warnings > 0 && state == "cabinmate") Expect(all.FindAll(t => t.Owner is WarningsPart).Count == warnings, $"{where}: warnings are missing");
                foreach (var t in all) if (t.Owner is GoalPart or NoteBox or PromptsPart or SubtitlePart or PhraseLinePart or CrewStripPart) Expect(!bench.Ui.WarningBox.Intersects(t.Box), $"{where}: a warning lies on \"{t.Text}\"");
                foreach (var t in all) OverTheDashboard(bench, where, t);
            }
            bench.Close();
            await NextFrame();
        }
    }
}
