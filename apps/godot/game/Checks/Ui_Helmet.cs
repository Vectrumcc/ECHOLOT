using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// The instruments in the helmet: they show what the flat ones show, stand on nothing else in any state on foot, wherever the head turns,
/// and at rest they are neither drawn again nor do they allocate anything. Values stand beside their labels, and everything Core calculates
/// (lean, mist, tint, flicker) reaches the picture. With the classic displays and on a touchscreen there is nothing of them.
/// </summary>
public sealed class Ui_Helmet : Check
{
    private static readonly string[] States = ["eva", "fight", "crewout", "crewdown", "helmetbright", "helmetlow", "helmettalk", "helmetfight", "helmetcrew", "helmetcrewdown"];
    private static readonly (int Width, int Height)[] Windows = [(1280, 720), (1920, 1080), (1280, 800), (1024, 768), (2560, 1080)];
    /// <summary>At rest, the fastest turns, looking at one's feet and at the sky: lag to the right, lag downwards, pitch.</summary>
    private static readonly (double X, double Y, double Pitch)[] Heads = [(0, 0, 0), (-0.16, -0.12, 0), (0.16, 0.12, 0), (0.16, -0.12, 0), (0, 0, -1.35), (-0.16, -0.12, -1.35), (0, 0, 1.3)];

    /// <summary>A value may stand this much higher or lower than its label, in parts of the distance between two rows.</summary>
    private const double Beside = 0.2;

    private int _texts, _rows;
    private double _furthest;

    protected override async Task Run()
    {
        var before = Loc.Lang;
        try
        {
            Loc.Lang = Lang.De;
            await Note();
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
            await Wiring();
            await Values();
            await Anew();
            await Nothing();
            await Quiet();
        }
        finally
        {
            Loc.Lang = before;
        }
        GD.Print($"{_texts} texts looked at; {_rows} values, at most {_furthest:0.00} of a row beside their labels");
        Expect(_rows >= 5 * 2 * Windows.Length, $"only {_rows} values were compared with their labels");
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
            List<(HelmetPage Page, Vector2 Middle)> bases = [];
            Pen.Audit = (item, box, size, text) =>
            {
                if (item is not HelmetPage page) return;
                drawn.Add((page, box, text));
                bases.Add((page, new Vector2(box.GetCenter().X, box.Position.Y + 0.72f * size)));
            };
            foreach (var part in Parts(bench)) part.Redraw();
            await NextFrame(2);
            Pen.Audit = null;
            Expect(drawn.Count >= 14, $"{where}: nothing was drawn");
            Rows(bases, $"{where}, {metres} m");
            foreach (var (page, box, text) in drawn) Expect(page.Part.Fits(box), $"{where}, {metres} m: \"{text}\" does not fit into the picture");
            for (var i = 0; i < drawn.Count; i++)
            for (var k = 0; k < i; k++)
            {
                var both = drawn[i].Box.Intersection(drawn[k].Box);
                if (drawn[i].Page == drawn[k].Page && both.Size.X > 3 && both.Size.Y > 0.12f * Math.Min(drawn[i].Box.Size.Y, drawn[k].Box.Size.Y)) Fail($"{where}, {metres} m: \"{drawn[i].Text}\" lies over \"{drawn[k].Text}\"");
            }
            foreach (var problem in Problems(bench, await bench.Look())) Fail($"{where}, {metres} m: {problem}");
        }
    }

    /// <summary>How much higher or lower than its label a value stands on the bent pane, measured at the middle of their base lines.</summary>
    private void Rows(List<(HelmetPage Page, Vector2 Middle)> bases, string where)
    {
        foreach (var page in bases.GroupBy(b => b.Page))
        {
            var rows = page.GroupBy(b => b.Middle.Y).OrderBy(r => r.Key).TakeLast(3).ToArray();
            for (var i = 0; i < rows.Length; i++)
            {
                var row = rows[i].Select(b => b.Middle).ToArray();
                var pitch = Math.Abs(rows[i].Key - rows[i == 0 ? 1 : i - 1].Key);
                var a = page.Key.Part.InWindow(row[0]);
                var tall = page.Key.Part.InWindow(row[0] + new Vector2(0, pitch / 2)).Y - page.Key.Part.InWindow(row[0] - new Vector2(0, pitch / 2)).Y;
                foreach (var other in row.Skip(1))
                {
                    var off = Math.Abs(page.Key.Part.InWindow(other).Y - a.Y) / tall;
                    _rows++;
                    _furthest = Math.Max(_furthest, off);
                    Expect(off < Beside, $"{where}: the value in row {i} of {page.Key.GetType().Name} stands {off:0.00} of a row beside its label");
                }
            }
        }
    }

    private static UiBench Integrated(Node root)
    {
        var bench = new UiBench(root, 1280, 720);
        bench.Lab.Displays = "integrated";
        bench.Lab.Set("helmetbright");
        bench.Lab.Breathe(0, 0);
        bench.Frames(20);
        return bench;
    }

    /// <summary>What Core calculates arrives: the way of the rim, mist and golden visor, the flicker, the markers.</summary>
    private async Task Wiring()
    {
        var bench = Integrated(Root);
        var lab = bench.Lab;
        var eva = lab.Game.Get<Eva>("eva")!;
        // Below the picture and to the left: it is held above the instruments.
        var below = lab.Game.View.Pos + new DVec3(-20, -16, -4).Rotate(lab.Game.View.Quat);
        bench.Ui.Marker("probe", new MarkerDef(() => below, "Probe", "goal"));
        await NextFrame(2);
        var parts = Parts(bench);
        var (left, right) = (parts[0], parts[1]);

        foreach (var (x, y) in ((double, double)[])[(0.03, 0.02), (-0.03, 0.02), (0.03, -0.02), (-0.03, -0.02)])
        {
            Hold(bench, (x, y, 0), 3);
            foreach (var part in parts)
            {
                var (dx, dy) = part.Pane.Sway(x, y, 0);
                Expect(part.Position.X / dx is > 0.4 and < 1.02 && part.Position.Y / dy is > 0.4 and < 1.02, $"lag {x} {y}: moves by {part.Position}, the rim by {dx:0.0} {dy:0.0}");
            }
        }
        Hold(bench, (0, 0, 0), 40);
        Expect(left.Position == Vector2.Zero && right.Position == Vector2.Zero, "does not come to rest");
        var rest = Probe();
        Hold(bench, (0, 0, -1.35), 40);
        foreach (var part in parts) Expect(part.Position.Y < -60, $"looking down moves an instrument by {part.Position.Y}");
        Expect(Probe() < rest - 40, $"a marker at the lower edge stands at {Probe():0} while looking down, and at {rest:0} otherwise");
        Hold(bench, (0, 0, 0), 40);
        Expect(Math.Abs(Probe() - rest) < 1, "the marker stays above");

        foreach (var (fog, gold) in ((double, double)[])[(0.9, 0), (0, 1), (0.6, 0.5), (0, 0)])
        {
            lab.Breathe(fog, gold);
            bench.Frames(1);
            foreach (var part in parts)
            {
                var look = HelmetLook.Of(part.Pane, fog, gold);
                var told = part.Told(HelmetPart.LookName).AsVector4();
                Expect(told.DistanceTo(new Vector4((float)look.MistTop, (float)look.MistBottom, (float)look.GoldTop, (float)look.GoldBottom)) < 1e-4, $"mist {fog}, visor {gold}: the shader has {told}");
                var strength = part.Told(HelmetPart.StrengthName).VariantType == Variant.Type.Nil ? Vector2.One : part.Told(HelmetPart.StrengthName).AsVector2();
                Expect(Math.Abs(strength.Y - HelmetLook.Strength(look.MistBottom, 1)) < 1e-4, $"mist {fog}: strength {strength}");
            }
        }
        Expect(HelmetLook.Of(left.Pane, 0.9, 0).MistBottom > 0.2, "there is no mist in this check");
        foreach (var part in parts)
        {
            var tint = part.Told(HelmetPart.TintName).AsVector3();
            Expect(tint.DistanceTo(new Vector3((float)HelmetLook.Tint.X, (float)HelmetLook.Tint.Y, (float)HelmetLook.Tint.Z)) < 1e-4, $"tint {tint}");
            Expect(part.Told(HelmetPart.SoftName).AsVector2().X > 0, "mist does not make the letters softer");
            Expect(part.Told(HelmetPart.Page).AsGodotObject() is ViewportTexture && part.Told(HelmetPart.ShadeName).AsGodotObject() is ViewportTexture, "the shader has no picture");
        }

        eva.O2 = 0.17;
        List<float> seen = [];
        for (var i = 0; i < 90; i++)
        {
            bench.Frames(1);
            seen.Add(left.Told(HelmetPart.StrengthName).AsVector2().X);
            Expect(right.Told(HelmetPart.StrengthName).AsVector2().X > 0.999f, "the right instrument flickers as well");
        }
        var dips = 0;
        for (var i = 1; i < seen.Count; i++) if (seen[i] < 0.95f && seen[i - 1] >= 0.95f) dips++;
        Expect(dips is >= 1 and <= 3 && seen.Min() >= (float)HelmetLook.Faintest - 1e-4f && seen[^1] == 1, $"low oxygen: {dips} times weaker, down to {seen.Min():0.00}, {seen[^1]:0.00} in the end");
        bench.Close();
        await NextFrame();

        double Probe() => bench.Ui.FindChildren("*", "", true, false).OfType<MarkerNode>().First(n => n.View.Name == "Probe").View.Y;
    }

    /// <summary>Every value has its page drawn again, once, and the picture made from it.</summary>
    private async Task Values()
    {
        var bench = Integrated(Root);
        var g = bench.Lab.Game;
        var eva = g.Get<Eva>("eva")!;
        var parts = Parts(bench);
        eva.O2 = 0.6;
        await Changes("oxygen", () => eva.O2 = 0.51, 1, 0);
        eva.O2 = 0.5152;
        await Changes("text of the oxygen, with the bar as it was", () => eva.O2 = 0.5148, 1, 0);
        eva.O2 = 0.252;
        await Changes("low oxygen", () => eva.O2 = 0.249, 1, 0);
        await Changes("gas", () => eva.Gas = 0.4, 1, 0);
        await Changes("lamp", () => eva.Lamp = !eva.Lamp, 0, 1);
        await Changes("visor", () => eva.Visor = !eva.Visor, 0, 1);
        await Changes("distance", () => g.Ship.Pos += g.Ship.Pos.Normalized() * 200, 0, 1);
        await Changes("gravity and temperature", () => g.World.SetRef("enceladus"), 1, 1);
        bench.Close();
        await NextFrame();

        async Task Changes(string what, Action change, int left, int right)
        {
            bench.Frames(12);
            await NextFrame(2);
            int[] before = [parts[0].Drawn, parts[1].Drawn], expected = [left, right];
            foreach (var part in parts) part.Pictures.Letters!.RenderTargetUpdateMode = part.Pictures.Ground!.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            change();
            bench.Frames(12);
            await NextFrame(2);
            for (var i = 0; i < 2; i++)
            {
                Expect(parts[i].Drawn - before[i] == expected[i], $"{what}: instrument {i} was drawn {parts[i].Drawn - before[i]} times, expected {expected[i]}");
                var (letters, ground) = parts[i].Pictures;
                var made = expected[i] > 0 ? SubViewport.UpdateMode.Once : SubViewport.UpdateMode.Disabled;
                Expect(letters!.RenderTargetUpdateMode == made && ground!.RenderTargetUpdateMode == made, $"{what}: picture {i} is {letters.RenderTargetUpdateMode}, its ground {ground!.RenderTargetUpdateMode}");
            }
        }
    }

    /// <summary>Another language and another size of the window while the game runs.</summary>
    private async Task Anew()
    {
        var bench = Integrated(Root);
        var before = (await bench.Look()).FindAll(t => t.Owner is HelmetPage);
        var size = Parts(bench)[0].Pictures.Letters!.Size;
        Loc.Lang = Lang.En;
        bench.Ui.Relabel();
        Loc.Lang = Lang.De;
        var drawn = Parts(bench)[0].Drawn;
        await NextFrame(2);
        Expect(Parts(bench)[0].Drawn > drawn, "a new language does not have the instruments drawn again");
        bench.Resize(1920, 1080);
        bench.Frames(12);
        var after = (await bench.Look()).FindAll(t => t.Owner is HelmetPage);
        double small = before.Max(t => t.Font), large = after.Max(t => t.Font);
        Expect(large > small * 1.2, $"letters of {large:0} px in the larger window and of {small:0} px in the smaller one");
        Expect(Parts(bench)[0].Pictures.Letters!.Size.X > size.X * 1.2, "the picture has kept its size");
        foreach (var problem in Problems(bench, await bench.Look())) Fail($"larger window: {problem}");
        bench.Close();
        await NextFrame();
    }

    /// <summary>Classic displays and touchscreens have no pictures; with the integrated ones they are there before anybody stands on the ground.</summary>
    private async Task Nothing()
    {
        var bench = new UiBench(Root, 1280, 720);
        bench.Lab.Set("eva");
        bench.Frames(5);
        await NextFrame(2);
        Expect(Parts(bench).All(p => p.Pictures is (null, null) && p.Drawn == 0), "classic: something was made for the helmet");
        bench.Lab.Displays = "integrated";
        bench.Lab.Set("menu");
        bench.Frames(5);
        await NextFrame(2);
        Expect(Parts(bench).All(p => !p.On && p.Pictures.Letters is not null && p.Drawn == 1), "integrated: the first drawing is left for the walk");
        bench.Lab.Game.Settings.Displays = "classic";
        bench.Frames(2);
        await NextFrame(2);
        Expect(Parts(bench).All(p => p.Pictures is (null, null) && p.GetChildCount() == 0), "back to classic: the pictures are still there");
        bench.Close();
        var phone = UiBench.Phone(Root, 1280, 720, 320, Cutout.None);
        phone.Lab.Displays = "integrated";
        phone.Lab.Set("eva");
        phone.Frames(5);
        await NextFrame(2);
        Expect(Parts(phone).All(p => p.Pictures is (null, null) && p.Drawn == 0), "touchscreen: something was made for the helmet");
        phone.Close();
        await NextFrame();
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

    /// <summary>
    /// The instruments allocate nothing, with a note above them either: a frame takes as much as with the classic displays. This comes first
    /// and takes few frames. Later .NET has translated everything again and leaves small objects out by itself, and mistakes would not be seen.
    /// </summary>
    private async Task Note()
    {
        var classic = await Bytes("classic", false);
        var integrated = await Bytes("integrated", false);
        var note = await Bytes("integrated", true);
        Expect(integrated <= classic && note <= classic, $"bytes in 4 frames: {classic} classic, {integrated} integrated, {note} with a note");

        async Task<long> Bytes(string displays, bool withNote)
        {
            var bench = new UiBench(Root, 1280, 720);
            bench.Lab.Displays = displays;
            bench.Lab.Set("helmetbright");
            if (withNote) bench.Lab.Interface.Notify("Ada ist an Bord");
            bench.Frames(5);
            await NextFrame(2);
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            bench.Frames(4);
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Expect((await bench.Look()).Any(t => t.Text.Contains("Ada", StringComparison.Ordinal)) == withNote, "the note is not as this check needs it");
            bench.Close();
            await NextFrame();
            return bytes;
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
        bench.Close();
        await NextFrame();
    }
}
