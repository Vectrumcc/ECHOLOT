using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// The instruments in the helmet: they show what the flat ones show, stand on nothing else in any state on foot, wherever the head turns,
/// and at rest they are neither drawn again nor do they allocate anything.
/// </summary>
public sealed class Ui_Helmet : Check
{
    private static readonly string[] States = ["eva", "fight", "crewout", "crewdown", "helmetbright", "helmetlow", "helmettalk", "helmetfight", "helmetcrew", "helmetcrewdown"];
    private static readonly (int Width, int Height)[] Windows = [(1280, 720), (1920, 1080), (1280, 800), (1024, 768), (2560, 1080)];
    /// <summary>At rest, the fastest turns, looking at one's feet and at the sky: lag to the right, lag downwards, pitch.</summary>
    private static readonly (double X, double Y, double Pitch)[] Heads = [(0, 0, 0), (-0.16, -0.12, 0), (0.16, 0.12, 0), (0.16, -0.12, 0), (0, 0, -1.35), (-0.16, -0.12, -1.35), (0, 0, 1.3)];

    private int _texts;

    protected override async Task Run()
    {
        var before = Loc.Lang;
        try
        {
            foreach (var (width, height) in Windows)
            foreach (var language in (Lang[])[Lang.De, Lang.En])
            {
                Loc.Lang = language;
                var bench = new UiBench(Root, width, height);
                bench.Lab.Displays = "integrated";
                foreach (var state in States) await State(bench, state, $"{width}x{height} {Loc.Code} {state}");
                await LongWay(bench, $"{width}x{height} {Loc.Code}");
                bench.Close();
                await NextFrame();
            }
            Loc.Lang = Lang.De;
            await Places();
            await Quiet();
        }
        finally
        {
            Loc.Lang = before;
        }
        GD.Print($"{_texts} texts looked at");
        Expect(_texts > 3000, "too few texts were seen, the check does not work");
    }

    private static HelmetPart[] Parts(UiBench bench) => [.. bench.Ui.FindChildren("*", "", true, false).OfType<HelmetPart>()];

    /// <summary>The boxes around the slanting words of one instrument may touch; those are compared before the pane bends them, see LongWay.
    /// The name above a friend stands where the friend is, and may be cut off at the edge of the window.</summary>
    private static IEnumerable<string> Problems(UiBench bench, List<UiBench.Seen> texts) =>
        bench.Problems(texts).Where(p => !p.EndsWith("(AirPage, AirPage)", StringComparison.Ordinal) && !p.EndsWith("(WayPage, WayPage)", StringComparison.Ordinal)
            && !p.EndsWith("(TagNode)", StringComparison.Ordinal));

    /// <summary>Holds the head like this until everything has come to rest.</summary>
    private static void Hold(UiBench bench, (double X, double Y, double Pitch) head, int frames = 40)
    {
        var eva = bench.Lab.Game.Get<Eva>("eva")!;
        for (var i = 0; i < frames; i++)
        {
            (eva.HeadLagX, eva.HeadLagY, eva.Pitch) = head;
            bench.Frames(1);
        }
    }

    private async Task State(UiBench bench, string state, string where)
    {
        bench.Lab.Set(state);
        foreach (var head in Heads)
        {
            Hold(bench, head);
            var texts = await bench.Look();
            _texts += texts.Count;
            foreach (var problem in Problems(bench, texts)) Fail($"{where} {head}: {problem}");
            var mine = texts.FindAll(t => t.Owner is HelmetPage);
            Expect(mine.Count >= 14, $"{where} {head}: only {mine.Count} texts in the helmet");
            Expect(!texts.Any(t => t.Owner is SuitPart or SuitRightPart), $"{where}: the flat instruments are there as well");
            foreach (var t in texts)
            {
                // Names in the picture stand at their points; those held at the edge have to stand free.
                if (t.Owner is not MarkerNode { View.Edge: not MarkerEdge.None }) continue;
                foreach (var own in mine)
                {
                    var both = t.Box.Intersection(own.Box);
                    if (both.Size.X > 1.5f && both.Size.Y > 1.5f) Fail($"{where} {head}: the marker \"{t.Text}\" lies on \"{own.Text}\"");
                }
            }
            if (state != "helmetlow" && !Loc.En) Needed(mine, where);
        }
    }

    private void Needed(List<UiBench.Seen> mine, string where)
    {
        foreach (var word in (string[])["Sauerstoff", "% O", "Kaltgas", "Anzugdruck", "296 hPa", "Außen", "bis zur Kormoran", "Schwerkraft", "0,17 g", "Helmlampe", "Sonnenvisier"])
            Expect(mine.Any(t => t.Text.Contains(word, StringComparison.Ordinal)), $"{where}: \"{word}\" is missing in the helmet");
    }

    /// <summary>The longest numbers have to fit into the small pictures, and their words must not touch each other.</summary>
    private async Task LongWay(UiBench bench, string where)
    {
        foreach (var metres in (double[])[4, 996, 9_940, 99_400, 994_000, 2_900_000])
        {
            bench.Lab.Set("helmetbright");
            var game = bench.Lab.Game;
            game.Ship.Pos += game.Ship.Pos.Normalized() * metres;
            bench.Frames(10);
            List<(HelmetPage Page, Rect2 Box, string Text)> drawn = [];
            Pen.Audit = (item, box, _, text) =>
            {
                if (item is HelmetPage page) drawn.Add((page, box, text));
            };
            foreach (var part in Parts(bench)) part.Redraw();
            await NextFrame(2);
            Pen.Audit = null;
            Expect(drawn.Count >= 14, $"{where}: nothing was drawn");
            foreach (var (page, box, text) in drawn) Expect(HelmetPart.Of(page).Fits(box), $"{where}, {metres} m: \"{text}\" does not fit into the picture");
            for (var i = 0; i < drawn.Count; i++)
            for (var k = 0; k < i; k++)
            {
                var both = drawn[i].Box.Intersection(drawn[k].Box);
                if (drawn[i].Page == drawn[k].Page && both.Size.X > 3 && both.Size.Y > 0.12f * Math.Min(drawn[i].Box.Size.Y, drawn[k].Box.Size.Y)) Fail($"{where}, {metres} m: \"{drawn[i].Text}\" lies over \"{drawn[k].Text}\"");
            }
            foreach (var problem in Problems(bench, await bench.Look())) Fail($"{where}, {metres} m: {problem}");
        }
    }

    /// <summary>Classic, third person and film scenes have the flat ones; back in the helmet everything is there again.</summary>
    private async Task Places()
    {
        var bench = new UiBench(Root, 1280, 720);
        bench.Lab.Set("eva");
        bench.Frames(10);
        await Flat("classic");
        bench.Lab.Displays = "integrated";
        bench.Lab.Set("eva");
        bench.Frames(10);
        await InHelmet("integrated");
        var eva = bench.Lab.Game.Get<Eva>("eva")!;
        eva.View = "third";
        bench.Frames(2);
        await Flat("third person");
        eva.View = "first";
        bench.Frames(10);
        await InHelmet("back in the helmet");
        bench.Ui.State.Boxed = true;
        bench.Frames(2);
        await Flat("film scene");
        bench.Close();
        await NextFrame();

        async Task Flat(string what)
        {
            var texts = await bench.Look();
            Expect(texts.Any(t => t.Owner is SuitPart) && !texts.Any(t => t.Owner is HelmetPage), $"{what}: the instruments are not flat");
        }

        async Task InHelmet(string what)
        {
            var texts = await bench.Look();
            Expect(!texts.Any(t => t.Owner is SuitPart) && texts.Any(t => t.Owner is HelmetPage), $"{what}: the instruments are not in the helmet");
        }
    }

    /// <summary>Only what has changed is drawn, and nothing is allocated, not even while the head turns and the pane mists up.</summary>
    private async Task Quiet()
    {
        var bench = new UiBench(Root, 1280, 720);
        bench.Lab.Displays = "integrated";
        bench.Lab.Set("helmetbright");
        var eva = bench.Lab.Game.Get<Eva>("eva")!;
        bench.Lab.Interface.State.Subtitle("lot", "", 0);
        bench.Lab.Breathe(0, 0);
        bench.Frames(200);
        await NextFrame(2);
        var parts = Parts(bench);
        Expect(parts.Length == 2, $"{parts.Length} instruments");
        var drawn = parts.Sum(p => p.Drawn);
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 600; i++)
        {
            (eva.HeadLagX, eva.HeadLagY, eva.Pitch) = (0.15 * Math.Sin(i * 0.1), 0.1 * Math.Cos(i * 0.13), -0.7 + 0.6 * Math.Sin(i * 0.02));
            bench.Lab.Breathe(0.5 + 0.45 * Math.Sin(i * 0.05), 0.5 + 0.5 * Math.Sin(i * 0.03));
            bench.Frames(1);
        }
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        await NextFrame(2);
        Expect(bytes == 0, $"{bytes} bytes in 600 frames in which only the head moved");
        Expect(parts.Sum(p => p.Drawn) == drawn, $"drawn {parts.Sum(p => p.Drawn) - drawn} times although no value changed");
        eva.O2 = 0.51;
        bench.Frames(10);
        await NextFrame(2);
        Expect(parts.Sum(p => p.Drawn) == drawn + 1, $"a new value was drawn {parts.Sum(p => p.Drawn) - drawn} times");
        bench.Close();
        await NextFrame();
    }
}
