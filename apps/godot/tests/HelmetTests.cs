using System.Text.RegularExpressions;
using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>The instruments in the helmet: their shape, how they move with the rim, and what mist, golden visor and low oxygen do to them.</summary>
public class HelmetTests
{
    private static readonly string Shader = File.ReadAllText(Golden.PathOf("game", "shaders", "post", "visor.glsl"));

    public static TheoryData<int, int> Windows => new() { { 1280, 720 }, { 1920, 1080 }, { 1280, 800 }, { 1024, 768 }, { 2560, 1080 }, { 3840, 2160 }, { 1000, 600 } };

    private static HelmetPane Pane(int width, int height) => new(width, height, HudLayout.Rem(width, height));

    /// <summary>What the shader calls q, for a point of the window.</summary>
    private static (double X, double Y) Q(double x, double y, int width, int height, double lagX, double lagY)
    {
        double asp = (double)width / height;
        return ((x / width - 0.5) * 2 * asp - lagX * 1.6, (0.5 - y / height) * 2 + lagY * 1.6);
    }

    /// <summary>d of the shader: below 0 = pane.</summary>
    private static double Rim(double x, double y, int width, int height, double lagX = 0, double lagY = 0, double down = 0)
    {
        double asp = (double)width / height;
        var (qx, qy) = Q(x, y, width, height, lagX, lagY);
        double kx = Math.Abs(qx / (asp * 1.045 + 0.03)), ky = Math.Abs((qy - 0.045 - down) / 1.12);
        return Math.Pow(Math.Pow(kx, 3.4) + Math.Pow(ky, 3.4), 1 / 3.4) - 1;
    }

    [Theory]
    [InlineData("q = n + uLag.xy * vec2(-1., 1.) * 1.6")]
    [InlineData("vec2 n = vec2(vUv.x - .5, .5 - vUv.y) * 2. * vec2(asp, 1.)")]
    [InlineData("e = vec2(asp * 1.045 + .03, 1.12)")]
    [InlineData("abs((q - vec2(0., .045 + uLag.z)) / e)")]
    [InlineData("pow(pow(k.x, 3.4) + pow(k.y, 3.4), 1. / 3.4) - 1.")]
    [InlineData("smoothstep(.45, 1.2, -q.y + abs(q.x) * .12 / asp) * smoothstep(-.42, -.02, d + .08 * vn2(q * 3.))")]
    [InlineData("clamp(uLag.w * low * (.75 + .5 * vn2(q * 3. + 7.)), 0., .7)")]
    [InlineData("yE = mix(1.35, -1.5, uGold.x) + .10 * q.x * q.x / (asp * asp)")]
    [InlineData("vec3(.36, .285, .165)")]
    public void Helmet_FollowsTheNumbersOfTheShader(string line) =>
        Assert.Contains(Regex.Replace(line, @"\s+", ""), Regex.Replace(Shader, @"\s+", ""));

    [Theory, MemberData(nameof(Windows))]
    public void Rim_IsThatOfTheShader(int width, int height)
    {
        var pane = Pane(width, height);
        for (var i = 0; i <= 20; i++)
        for (var k = 0; k <= 10; k++)
        {
            double x = width * i / 20.0, y = height * k / 10.0;
            Assert.Equal(Rim(x, y, width, height), pane.Rim(x, y), 9);
        }
    }

    [Theory]
    [InlineData(0.05, 0)]
    [InlineData(-0.05, 0)]
    [InlineData(0, 0.04)]
    [InlineData(0, -0.04)]
    [InlineData(0.16, -0.12)]
    public void Lag_MovesTheRimAsInTheShader(double lagX, double lagY)
    {
        const int width = 1280, height = 720;
        var (dx, dy) = Pane(width, height).Sway(lagX, lagY, 0);
        // A point that travels like this keeps its distance to the rim, everywhere.
        foreach (var (x, y) in ((double, double)[])[(100, 600), (1200, 640), (300, 80), (640, 700)])
            Assert.Equal(Rim(x, y, width, height), Rim(x + dx, y + dy, width, height, lagX, lagY), 9);
    }

    [Theory]
    [InlineData(-1.35)]
    [InlineData(-0.8)]
    [InlineData(0)]
    [InlineData(1.2)]
    public void LookingDown_LiftsTheRimAsInTheShader(double pitch)
    {
        const int width = 1280, height = 720;
        var down = HelmetPane.Down(pitch);
        Assert.Equal(0.5 * Math.Pow(Math.Max(0, (-pitch - 0.55) / 0.8), 1.3) - 0.16 * Math.Max(0, (pitch - 0.5) / 0.8), down, 12);
        var (dx, dy) = Pane(width, height).Sway(0, 0, down);
        Assert.Equal(Rim(100, 600, width, height), Rim(100 + dx, 600 + dy, width, height, 0, 0, down), 9);
    }

    [Theory, MemberData(nameof(Windows))]
    public void Instruments_StandClearOfRimSubtitleAndEdge(int width, int height)
    {
        var pane = Pane(width, height);
        var rem = HudLayout.Rem(width, height);
        var side = (width - HudLayout.SubtitleWidth(width, rem)) / 2;
        foreach (var right in (bool[])[false, true])
        {
            for (var i = 0; i <= 10; i++)
            for (var k = 0; k <= 10; k++)
            {
                var (x, y) = pane.At(right, pane.Wide * i / 10, pane.Tall * k / 10);
                Assert.True(pane.Rim(x, y) < -0.03, $"{(right ? "right" : "left")} {i} {k}: {pane.Rim(x, y):0.000}");
                Assert.InRange(x, 4, width - 4);
                Assert.InRange(y, 0.6 * height, height - 4);
                Assert.True(right ? x > width - side + 4 : x < side - 4, $"{x:0} is not beside the subtitle ({side:0})");
            }
        }
    }

    [Theory, MemberData(nameof(Windows))]
    public void Instruments_AreMirroredAndCurvedModestly(int width, int height)
    {
        var pane = Pane(width, height);
        double w = pane.Wide, h = pane.Tall;
        var (outer, _) = pane.At(false, 0, h);
        var (inner, _) = pane.At(false, w, h);
        double Y(double u) => pane.At(false, u, h).Y;
        // The outer end follows the round rim upwards, and it does so more and more.
        Assert.InRange((Y(w) - Y(0)) / (inner - outer), 0.02, 0.06);
        Assert.True(Y(w / 2) - (Y(0) + Y(w)) / 2 > 0.03 * HudLayout.Rem(width, height), "the line is straight");
        // Letters keep their size.
        Assert.InRange((inner - outer) / w, 0.95, 1.05);
        for (var u = 0.0; u <= w; u += w / 4)
        for (var v = 0.0; v <= h; v += h / 4)
        {
            var left = pane.At(false, u, v);
            var right = pane.At(true, w - u, v);
            Assert.Equal(width - left.X, right.X, 6);
            Assert.Equal(left.Y, right.Y, 6);
        }
    }

    /// <summary>The check Ui_Helmet measures the same with the real words. Here: the furthest that the middle of a label and of its value are apart.</summary>
    [Theory, MemberData(nameof(Windows))]
    public void Values_StandBesideTheirLabels(int width, int height)
    {
        var pane = Pane(width, height);
        var rem = HudLayout.Rem(width, height);
        // From the outer edge, rem: "Außen" and its temperature on the left, "up" and "Sun visor" on the right.
        foreach (var (from, to) in ((double, double)[])[(1.2, 7.1), (0.5, 5.2)])
        for (var row = 0; row < 3; row++)
        {
            var v = (HelmetPane.RowsAt + (row + 0.5) * HelmetPane.RowTall) * rem;
            var offset = Math.Abs(pane.At(false, to * rem, v).Y - pane.At(false, from * rem, v).Y);
            var pitch = pane.At(false, from * rem, v + HelmetPane.RowTall * rem).Y - pane.At(false, from * rem, v).Y;
            Assert.True(offset < 0.2 * pitch, $"row {row} at {from:0.0}: {offset / pitch:0.00} of a row");
        }
    }

    [Theory, MemberData(nameof(Windows))]
    public void Instruments_AreNotLargerThanTheFlatOnes(int width, int height)
    {
        var rem = HudLayout.Rem(width, height);
        var pane = Pane(width, height);
        Assert.InRange(pane.Wide, 8 * rem, 11 * 0.945 * rem + 0.01);
        Assert.InRange(pane.Tall, 6 * rem, 8.6 * rem);
    }

    [Theory, MemberData(nameof(Windows))]
    public void Swaying_StaysInTheWindowAndBesideTheSubtitle(int width, int height)
    {
        var pane = Pane(width, height);
        var rem = HudLayout.Rem(width, height);
        var side = (width - HudLayout.SubtitleWidth(width, rem)) / 2;
        const double ceiling = 0;
        foreach (var right in (bool[])[false, true])
        foreach (var lagX in (double[])[-0.16, -0.05, 0, 0.05, 0.16])
        foreach (var lagY in (double[])[-0.12, 0, 0.12])
        {
            var (dx, dy) = pane.Shift(right, lagX, lagY, 0, ceiling);
            var (rawX, rawY) = pane.Sway(lagX, lagY, 0);
            Assert.True(dx * rawX >= 0 && dy * rawY >= 0, "against the rim");
            Assert.True(Math.Abs(dx) <= Math.Abs(rawX) + 1e-9 && Math.Abs(dy) <= Math.Abs(rawY) + 1e-9, "further than the rim");
            if (lagX != 0) Assert.True(Math.Abs(dx) > 1, "does not lean");
            if (lagY != 0) Assert.True(Math.Abs(dy) > 1, "does not lean");
            foreach (var u in (double[])[0, pane.Wide / 2, pane.Wide])
            foreach (var v in (double[])[0, pane.Tall])
            {
                var (x, y) = pane.At(right, u, v);
                (x, y) = (x + dx, y + dy);
                Assert.InRange(x, 1, width - 1);
                Assert.InRange(y, 1, height - 1);
                Assert.True(right ? x > width - side : x < side, $"lag {lagX}: {x:0} reaches the subtitle ({side:0})");
            }
        }
    }

    [Fact]
    public void SmallMovements_FollowTheRimExactly()
    {
        var pane = Pane(1280, 720);
        var (x, y) = pane.Shift(false, 0.004, 0.003, 0, 0);
        var (rawX, rawY) = pane.Sway(0.004, 0.003, 0);
        Assert.InRange(x / rawX, 0.97, 1);
        Assert.InRange(y / rawY, 0.97, 1);
        Assert.Equal((0, 0), pane.Shift(true, 0, 0, 0, 0));
    }

    [Fact]
    public void LookingDown_LiftsTheInstrumentsButNotOntoWhatStandsAbove()
    {
        var pane = Pane(1280, 720);
        var (_, free) = pane.Shift(false, 0, 0, HelmetPane.Down(-1.35), 0);
        Assert.InRange(free, -180, -100);
        foreach (var ceiling in (double[])[300, 400, 480, 700])
        {
            var (_, y) = pane.Shift(true, 0, -0.12, HelmetPane.Down(-1.35), ceiling);
            Assert.True(y <= 0 && (y == 0 || pane.Top + y >= ceiling), $"ceiling {ceiling}: {pane.Top + y:0}");
        }
        // Looking up moves the rim out of the picture; the instruments stay.
        Assert.Equal((0, 0), pane.Shift(true, 0, 0, HelmetPane.Down(1.3), 0));
    }

    // ---------- Mist, golden visor ----------

    [Fact]
    public void Mist_SoftensTheLowerEdgeMore_AndNeverHidesTheNumbers()
    {
        var pane = Pane(1280, 720);
        Assert.Equal(0, HelmetLook.Of(pane, 0, 0).MistBottom);
        for (var fog = 0.0; fog <= 1; fog += 0.05)
        {
            var look = HelmetLook.Of(pane, fog, 0);
            Assert.InRange(look.MistTop, 0, look.MistBottom);
            Assert.InRange(look.MistBottom, 0, 1);
            Assert.InRange(HelmetLook.Strength(look.MistBottom, 1), HelmetLook.Faintest, 1);
        }
        Assert.True(HelmetLook.Of(pane, 0.95, 0).MistBottom > 0.3, "mist can hardly be seen");
        Assert.True(HelmetLook.Of(pane, 0.95, 0).MistBottom > 1.5 * HelmetLook.Of(pane, 0.95, 0).MistTop);
    }

    [Fact]
    public void GoldenVisor_TintsFromAbove()
    {
        var pane = Pane(1280, 720);
        Assert.Equal((0, 0), (HelmetLook.Of(pane, 0, 0).GoldTop, HelmetLook.Of(pane, 0, 0).GoldBottom));
        Assert.Equal((1, 1), (HelmetLook.Of(pane, 0, 1).GoldTop, HelmetLook.Of(pane, 0, 1).GoldBottom));
        double top = 0, bottom = 0;
        var between = false;
        for (var gold = 0.0; gold <= 1; gold += 0.01)
        {
            var look = HelmetLook.Of(pane, 0, gold);
            Assert.True(look.GoldTop >= look.GoldBottom && look.GoldTop >= top && look.GoldBottom >= bottom);
            (top, bottom) = (look.GoldTop, look.GoldBottom);
            between |= look.GoldTop > look.GoldBottom + 0.2;
        }
        Assert.True(between, "the edge of the visor does not pass");
    }

    /// <summary>Colours of the letters: warm white, and orange when the oxygen is low (game/Ui/Style.cs).</summary>
    private static readonly DVec3 Ink = new DVec3(0xed, 0xe6, 0xd6) / 255, Orange = new DVec3(0xff, 0x7a, 0x33) / 255;

    /// <summary>Light that a display gives for a colour; opacity makes a letter in front of black darker before the display does.</summary>
    private static double Luminance(DVec3 c, double opacity = 1)
    {
        static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(c.X * opacity) + 0.7152 * Linear(c.Y * opacity) + 0.0722 * Linear(c.Z * opacity);
    }

    private static DVec3 Tinted(DVec3 c) => new(c.X * HelmetLook.Tint.X, c.Y * HelmetLook.Tint.Y, c.Z * HelmetLook.Tint.Z);

    [Fact]
    public void GoldenVisor_LeavesAtLeast70PercentOfTheLight()
    {
        foreach (var ink in (DVec3[])[Ink, Orange]) Assert.InRange(Luminance(Tinted(ink)) / Luminance(ink), 0.7, 0.9);
        // Still the colour of the visor: least of all blue.
        Assert.True(Math.Abs(HelmetLook.Tint.X - 1) < 1e-9 && HelmetLook.Tint.Y < 0.9 && HelmetLook.Tint.Z < 0.7);
    }

    [Fact]
    public void MistAndFlicker_LeaveAtLeast70PercentOfTheLight()
    {
        for (var mist = 0.0; mist <= 1; mist += 0.1)
        for (var flicker = 0.0; flicker <= 1; flicker += 0.1)
        foreach (var ink in (DVec3[])[Ink, Orange, Tinted(Ink), Tinted(Orange)])
            Assert.InRange(Luminance(ink, HelmetLook.Strength(mist, flicker)) / Luminance(ink), 0.7, 1);
        Assert.Equal(1, HelmetLook.Strength(0, 1));
    }

    [Fact]
    public void Shader_KeepsTheFadingOfTheInterface() =>
        Assert.Matches(@"COLOR = vec4\(.*\* COLOR\.a\);", File.ReadAllText(Golden.PathOf("game", "shaders", "canvas_helmet.gdshader")));

    // ---------- Low oxygen ----------

    /// <summary>Moments at which the display begins to dim, for a level of oxygen over time.</summary>
    private static List<double> Dips(Func<double, bool> low, double seconds, double dt, out double weakest)
    {
        var flicker = new LowAirFlicker();
        flicker.Reset(low(0));
        List<double> starts = [];
        var before = 1.0;
        weakest = 1;
        var falling = false;
        for (var t = 0.0; t < seconds; t += dt)
        {
            flicker.Follow(dt, low(t));
            var now = flicker.Strength;
            weakest = Math.Min(weakest, now);
            if (now < before && !falling) starts.Add(t);
            if (now != before) falling = now < before;
            before = now;
        }
        return starts;
    }

    private static void AtMostThreePerSecond(List<double> starts)
    {
        for (var i = 3; i < starts.Count; i++) Assert.True(starts[i] - starts[i - 3] >= 1, $"four within a second at {starts[i]:0.00}");
        for (var i = 1; i < starts.Count; i++) Assert.True(starts[i] - starts[i - 1] >= 1 / 3.0, $"faster than three per second at {starts[i]:0.00}");
    }

    [Theory]
    [InlineData(1 / 144.0)]
    [InlineData(1 / 60.0)]
    [InlineData(1 / 20.0)]
    public void LowOxygen_FlickersAtMostThreeTimes(double dt)
    {
        var starts = Dips(t => t > 1, 60, dt, out var weakest);
        Assert.InRange(starts.Count, 2, 3);
        Assert.True(starts[^1] < 3, "goes on for too long");
        AtMostThreePerSecond(starts);
        // It can be seen, and 70 % of the light are left.
        Assert.InRange(weakest, HelmetLook.Faintest, 0.9);
    }

    [Fact]
    public void LowOxygen_AroundTheLimitDoesNotFlickerOn()
    {
        var starts = Dips(t => t > 1 && (int)(t * 10) % 2 == 0, 9, 1 / 60.0, out _);
        Assert.InRange(starts.Count, 1, 3);
        AtMostThreePerSecond(starts);
        AtMostThreePerSecond(Dips(t => (int)(t / 3) % 2 == 1, 120, 1 / 60.0, out _));
    }

    [Fact]
    public void LowOxygen_ThatWasLowBeforeDoesNotFlicker()
    {
        Assert.Empty(Dips(_ => true, 10, 1 / 60.0, out var weakest));
        Assert.Equal(1, weakest);
        Assert.Empty(Dips(_ => false, 10, 1 / 60.0, out _));
        // Refilled and used up again: it says so again.
        Assert.InRange(Dips(t => t is > 1 and < 20 or > 40, 60, 1 / 60.0, out _).Count, 4, 6);
    }

    // ---------- Markers ----------

    [Fact]
    public void Markers_AtTheEdgeKeepClearOfTheInstruments()
    {
        var g = new GameCore(new MemoryStorage(), 1);
        var markers = new Markers(g, new HudSources());
        g.View.Fov = 62;
        g.View.Quat = DQuat.Identity;
        DVec3? pos = g.View.Pos + new DVec3(-300, -200, -100);
        markers.Set("ship", new MarkerDef(() => pos, "Kormoran", "ship"));
        double Y(double raised)
        {
            markers.LiftedBy = raised;
            markers.Update(1280, 720, 16, false);
            return markers.Views[0].Y;
        }
        Assert.Equal(720 - 13.5 * 16, Y(0), 6);
        Assert.Equal(720 - 13.5 * 16 - 60, Y(60), 6);
    }
}
