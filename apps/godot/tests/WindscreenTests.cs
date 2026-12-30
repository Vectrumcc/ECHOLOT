using Echolot.Core;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Story;
using Echolot.Core.Ui;
using Echolot.Core.World;
using Echolot.Tests.Crew;
using static Echolot.Tests.Golden;

namespace Echolot.Tests;

/// <summary>The glass above the dashboard: where it is, what stands on it, when it is gone, and markers above the edge of the dashboard.</summary>
[Collection("Language")]
public class WindscreenTests : IDisposable
{
    private const double Dt = 1 / 60.0;

    public WindscreenTests() => Loc.Lang = Lang.De;

    public void Dispose() => Loc.Lang = Lang.De;

    public static TheoryData<double, double, double> Windows
    {
        get
        {
            var all = new TheoryData<double, double, double>();
            foreach (var (w, h) in ((double, double)[])[(1280, 720), (1920, 1080), (1024, 768), (3440, 1440)])
            foreach (var fov in (double[])[50, 62, 90]) all.Add(w, h, fov);
            return all;
        }
    }

    // ---------- The model ----------

    [Fact]
    public void Points_AreThoseOfTheModel()
    {
        using var model = new GlbFile(File.ReadAllBytes(PathOf("game", "assets", "ship", "cockpit.glb")));
        var all = new List<DVec3>();
        foreach (var name in (string[])["cabin_paint", "cabin_panel"])
        {
            var mesh = model.Mesh(name);
            var node = model.Root.GetProperty("nodes").EnumerateArray().Single(n => n.TryGetProperty("name", out var found) && found.GetString() == name);
            var (at, size) = (node.V("translation"), node.GetProperty("scale")[0].GetDouble());
            for (var p = 0; p < mesh.Points; p++) all.Add(new DVec3(mesh.Positions[p * 3], mesh.Positions[p * 3 + 1], mesh.Positions[p * 3 + 2]) * size + at);
        }
        foreach (var point in Windscreen.Points) Assert.True(all.Min(p => p.DistanceTo(point)) < 2e-4, $"{point} is no point of the model");
    }

    private static Windscreen Seen(double w = 1280, double h = 720, double fov = 62)
    {
        var glass = new Windscreen();
        glass.See(CabinCamera.At(new CabinView(w, h, fov, default)));
        return glass;
    }

    /// <summary>Places that were read off the recorded picture cockpit_moon (62°, 1280×720).</summary>
    [Fact]
    public void Edges_LieWhereTheRecordedPictureHasThem()
    {
        var glass = Seen();
        foreach (var (x, y) in ((double, double)[])[(400, 432), (640, 432), (880, 432), (326, 432), (2, 474), (1278, 474)]) Assert.InRange(glass.Dashboard(x), y - 2, y + 2);
        Assert.InRange(glass.Frame(-1, true, 400), 386, 391);
        Assert.InRange(glass.Frame(1, true, 400), 889, 894);
        Assert.InRange(glass.Frame(-1, false, 250), 270, 276);
        Assert.InRange(glass.Dashboard(1030), 355, 363); // the receiver
        Assert.InRange(glass.Dashboard(1030, false), 438, 446);
        Assert.InRange(glass.Highest(400, 880), 430, 434);
    }

    // ---------- What stands there ----------

    /// <summary>A pilot in the cockpit whose interface runs.</summary>
    private sealed class Seat
    {
        public readonly GameCore G = new(new MemoryStorage(), 1);
        public readonly Flight Flight;
        public readonly HudPlaces Places;
        public readonly CabinLean Lean;
        public readonly CabinGlass Glass;
        public readonly UiState State;
        public double Width, Height, Yaw, Pitch, Sight, Power = 1, Ceiling;
        /// <summary>The same in rem: two lines and one row of prompts.</summary>
        public double Tall = 7;
        public bool Film;
        public int Prompts = -1;
        public Area? Title;
        public double Rem => HudLayout.Rem(Width, Height);

        public Seat(double width = 1280, double height = 720, double fov = 62, int slot = 0)
        {
            (Width, Height, G.Settings.Fov) = (width, height, fov);
            Flight = G.Add(new Flight(G));
            G.SetMode("flight");
            Flight.Cam = "cockpit";
            if (slot > 0) _ = new FakeCrew(G, 4, slot);
            G.Ship.Pos = new DVec3(4e5, -2e6, 7e5);
            G.Ship.Quat = new DQuat(0.2, -0.5, 0.1, 0.8).Normalized();
            Places = new HudPlaces(G, new HudSources { Power = () => Power });
            Lean = new CabinLean(G, Places);
            Glass = new CabinGlass(G, Places, Lean);
            State = new UiState(G);
            Run(1);
        }

        public DVec3 At(double x, double y, double z) => new DVec3(x, y, -z).Rotate(G.Ship.Quat * CabinCamera.Rest) + G.View.Pos;

        public void Look()
        {
            var nod = -CabinView.Nod * (1 - Math.Min(1, Math.Abs(Pitch) * 2));
            G.View.Pos = Flight.Eye.Rotate(G.Ship.Quat) + G.Ship.Pos;
            G.View.Quat = G.Ship.Quat * DQuat.FromAxisAngle(DVec3.UnitY, Yaw) * DQuat.FromAxisAngle(DVec3.UnitX, Pitch) * DQuat.FromAxisAngle(DVec3.UnitX, nod);
            G.View.Fov = G.Settings.Fov;
        }

        public Seat Run(int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                State.Update(Dt, Dt);
                Look();
                Lean.Move(Dt);
                State.Late();
                Places.Update(Width, Height, 1, false, Film);
                Glass.Update(Dt, Rem, new GlassTexts(State.Spoken, Prompts, Tall * Rem, Ceiling, Sight, Title));
            }
            return this;
        }
    }

    /// <summary>The highest point of dashboard and receiver below a text of this width in the middle.</summary>
    private static double Top(Windscreen glass, double w, double width)
    {
        double left = w / 2 - width / 2, right = w / 2 + width / 2, edge = glass.Highest(left, right);
        return glass.Box is { } box && box.Left < right && box.Right > left ? Math.Min(edge, box.Top) : edge;
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void TheText_StandsJustAboveTheDashboard(double w, double h, double fov)
    {
        var s = new Seat(w, h, fov);
        Assert.True(s.Glass.On);
        var r = s.Rem;
        Assert.InRange(Top(Seen(w, h, fov), w, s.Glass.Width) - s.Glass.Bottom, 0.2 * r, r);
        Assert.InRange(s.Glass.Width, 23.5 * r - 0.01, 44 * r + 0.01);
        Assert.InRange(HudLayout.GlassPageLength(s.Glass.Width, r), 58, 104);
        // Room for two lines of a subtitle, two rows of prompts and the news above them.
        Assert.True(s.Glass.Bottom - s.Glass.Top > 16 * r, $"only {(s.Glass.Bottom - s.Glass.Top) / r:0.0} rem");
        var (goal, notes) = (s.Glass.Goal, s.Glass.Notes);
        Assert.True(goal.Left >= 0 && notes.Right <= w && goal.Right < notes.Left, $"{goal} {notes}");
        Assert.True(goal.Right - goal.Left >= 12 * r && notes.Right - notes.Left >= 12 * r, $"{goal} {notes}, rem {r}");
    }

    [Theory]
    [InlineData(1280, 720, 62, false)] // both halves of the middle window
    [InlineData(3440, 1440, 62, true)] // the windows beside it are wide enough
    [InlineData(1920, 1080, 90, true)]
    public void News_CrossNoFrame(double w, double h, double fov, bool beside)
    {
        var s = new Seat(w, h, fov);
        var glass = Seen(w, h, fov);
        foreach (var y in (double[])[s.Glass.Top, s.Glass.Top + 6 * s.Rem])
        {
            double inner = glass.Frame(-1, true, y), outer = glass.Frame(-1, false, y);
            if (beside) Assert.True(s.Glass.Goal.Right < outer, $"{s.Glass.Goal.Right} {outer}");
            else Assert.True(s.Glass.Goal.Left > inner, $"{s.Glass.Goal.Left} {inner}");
        }
    }

    /// <summary>To the left and up nothing comes nearer to the text.</summary>
    [Fact]
    public void LookingAround_MovesNothing()
    {
        var s = new Seat();
        var before = (s.Glass.Bottom, s.Glass.Width, s.Glass.Goal, s.Glass.Moves);
        for (var i = 0; i < 80; i++)
        {
            (s.Yaw, s.Pitch) = (0.06 + 0.06 * Math.Sin(i * 0.2), 0.2 + 0.2 * Math.Sin(i * 0.31));
            // The nod of the head goes away with it, see Look.
            s.Run(1);
            Assert.True(s.Glass.On);
            Assert.Equal(before, (s.Glass.Bottom, s.Glass.Width, s.Glass.Goal, s.Glass.Moves));
        }
    }

    [Theory]
    [InlineData(1.2, 0)]
    [InlineData(-1.2, 0)]
    [InlineData(2.6, 0)] // it is behind
    [InlineData(0, 0.7)] // up at the roof
    [InlineData(0, -0.75)] // down at the displays: between them and the upper edge of the picture is no room
    public void WhereTheWindscreenIsGone_TheTextStandsAsEver(double yaw, double pitch)
    {
        var s = new Seat();
        (s.Yaw, s.Pitch) = (yaw, pitch);
        s.Run(2);
        Assert.False(s.Glass.On);
        (s.Yaw, s.Pitch) = (0, 0);
        s.Run(2);
        Assert.True(s.Glass.On);
    }

    /// <summary>Found in the review: a glance of six degrees threw the text onto the displays, with the windscreen in full view.</summary>
    [Theory]
    [MemberData(nameof(Windows))]
    public void LookingDown_TheTextRisesWithTheDashboard(double w, double h, double fov)
    {
        var s = new Seat(w, h, fov);
        s.State.Subtitle("lot", "Kurs liegt an.", 400);
        s.Run(5);
        var (rest, last, moves, r) = (s.Glass.Bottom, s.Glass.Bottom, s.Glass.Moves, s.Rem);
        for (var i = 0; i < 900 && s.Glass.On; i++)
        {
            // Slowly down, and the head trembles.
            s.Pitch = -0.001 * i + 0.001 * Math.Sin(i * 1.7);
            s.Run(1);
            if (!s.Glass.On) break;
            var edge = s.Glass.Now.Highest(w / 2 - s.Glass.Width / 2, w / 2 + s.Glass.Width / 2);
            Assert.True(s.Glass.Bottom < edge, $"at {s.Pitch} the text at {s.Glass.Bottom} lies on the dashboard at {edge}");
            Assert.True(s.Glass.Bottom <= last + 0.5, $"it trembles at {s.Pitch}: {last} {s.Glass.Bottom}");
            Assert.True(last - s.Glass.Bottom < 0.012 * h, $"it jumps at {s.Pitch}: {last} {s.Glass.Bottom}");
            Assert.Equal(moves, s.Glass.Moves);
            last = s.Glass.Bottom;
        }
        Assert.True(s.Pitch < -0.12, $"gone at {s.Pitch}");
        Assert.True(last < rest - 5 * r, $"it stayed at {last}, at rest {rest}");
        Assert.InRange(last, 7 * r, 14 * r);
        // Gone, and at once: there is no place where it could wait.
        Assert.False(s.Glass.On);
        Assert.Equal(moves + 1, s.Glass.Moves);
        // Still with the next line, back at rest.
        s.Pitch = 0;
        s.State.Subtitle("lot", "Kurs liegt immer noch an.", 400);
        s.Run(60);
        Assert.True(s.Glass.On);
        Assert.Equal(rest, s.Glass.Bottom);
    }

    [Fact]
    public void WithTheHeadStill_NothingTrembles()
    {
        var s = new Seat { Pitch = -0.2 };
        s.Run(60);
        var before = s.Glass.Bottom;
        for (var i = 0; i < 200; i++)
        {
            s.Pitch = -0.2 + 0.003 * Math.Sin(i * 0.9);
            s.Run(1);
            Assert.Equal(before, s.Glass.Bottom);
        }
    }

    /// <summary>What is new and the warnings need their room, too.</summary>
    [Fact]
    public void LookingDown_TheTextStaysBelowTheNews()
    {
        var s = new Seat { Ceiling = 150 };
        for (var i = 0; i < 700 && s.Glass.On; i++)
        {
            Assert.True(s.Glass.Bottom - s.Tall * s.Rem > 150, $"{s.Glass.Bottom} at {s.Pitch}");
            s.Pitch = -0.001 * i;
            s.Run(1);
        }
        Assert.False(s.Glass.On);
        Assert.InRange(s.Pitch, -0.6, -0.1);
        // At rest it has the first right.
        s = new Seat { Ceiling = 420 };
        s.Run(5);
        Assert.True(s.Glass.On);
    }

    [Fact]
    public void AtTheLimit_ItDoesNotFlicker()
    {
        foreach (var down in (bool[])[false, true])
        {
            var s = new Seat();
            var moves = s.Glass.Moves;
            for (var i = 0; i <= 600; i++)
            {
                // Slowly away, trembling.
                var way = i / 600.0 + 0.012 * Math.Sin(i * 1.7);
                if (down) s.Pitch = -0.8 * way;
                else s.Yaw = 1.2 * way;
                s.Run(1);
            }
            Assert.False(s.Glass.On);
            Assert.Equal(moves + 1, s.Glass.Moves);
        }
    }

    /// <summary>Up at the roof there is no window any more behind the text, from no seat and with no field of view.</summary>
    [Theory]
    [MemberData(nameof(Windows))]
    public void LookingUp_TheTextLeavesTheRoof(double w, double h, double fov)
    {
        for (var slot = 0; slot < 4; slot++)
        {
            var s = new Seat(w, h, fov, slot);
            var where = $"seat {s.Places.View.Seat}";
            Assert.True(s.Glass.On, where);
            var moves = s.Glass.Moves;
            for (var i = 0; i <= 500; i++)
            {
                s.Pitch = 0.0022 * i + 0.006 * Math.Sin(i * 1.7);
                s.Run(1);
                if (s.Glass.On) Assert.True(s.Glass.Now.Top <= s.Glass.Bottom + s.Rem, $"{where}: at {s.Pitch} it stands on the roof");
            }
            Assert.False(s.Glass.On, where);
            Assert.True(s.Glass.Moves == moves + 1, $"{where}: it flickers");
            // Back at rest it stands there again, and a little earlier too.
            s.Pitch = 0.02;
            s.Run(5);
            Assert.True(s.Glass.On, where);
        }
    }

    /// <summary>With the head turned to the right the receiver comes into the way, and from seat 1 it is there at rest.</summary>
    [Theory]
    [MemberData(nameof(Windows))]
    public void TheText_NeverLiesOnTheReceiver(double w, double h, double fov)
    {
        var s = new Seat(w, h, fov);
        double last = s.Glass.Bottom, half = s.Glass.Width / 2;
        var seen = 0;
        for (var i = 0; i < 400; i++)
        {
            s.Yaw = -0.003 * i;
            s.Run(1);
            if (!s.Glass.On) break;
            Assert.True(Math.Abs(s.Glass.Bottom - last) < 0.02 * h, $"it jumps at {s.Yaw}: {last} {s.Glass.Bottom}");
            last = s.Glass.Bottom;
            if (s.Glass.Now.Box is not { } box || box.Left > w / 2 + half || box.Right < w / 2 - half) continue;
            // With the widest view it stands close beside the text already at rest: then the text needs a moment to make room.
            if (++seen > (fov > 80 ? 20 : 0)) Assert.True(s.Glass.Bottom < box.Top + 0.3 * s.Rem, $"at {s.Yaw} the text at {s.Glass.Bottom} lies on the receiver at {box.Top}");
        }
        Assert.True(seen > 20, $"until {s.Yaw}");
        foreach (var seat in (int[])[1, 2, 3])
        {
            s = new Seat(w, h, fov);
            _ = new FakeCrew(s.G, players: 4, me: seat);
            s.Run(5);
            Assert.Equal(seat, s.Places.View.Seat);
            half = s.Glass.Width / 2;
            foreach (var x in (double[])[w / 2 - half, w / 2 - half / 2, w / 2, w / 2 + half / 2, w / 2 + half]) Assert.True(s.Glass.Bottom < s.Glass.Now.Dashboard(x), $"seat {seat}: {s.Glass.Bottom} lies on {s.Glass.Now.Dashboard(x)}");
        }
    }

    /// <summary>What would be covered does not wait until a line has been said.</summary>
    [Fact]
    public void WhenTheBeamBegins_TheTextMakesRoomAtOnce()
    {
        var s = new Seat();
        s.State.Subtitle("lot", "Es werden weniger.", 40);
        s.Run(30);
        var (moves, low) = (s.Glass.Moves, s.Glass.Bottom);
        s.Sight = 86;
        s.Run(1);
        Assert.True(s.Glass.On);
        Assert.InRange(s.Glass.Bottom, 180, 360 - 86);
        Assert.Equal(moves + 1, s.Glass.Moves);
        // The beam is off: down again only with what is said next.
        s.Sight = 0;
        s.Run(400);
        Assert.InRange(s.Glass.Bottom, 180, 360 - 86);
        s.State.Subtitle("lot", "Das reicht.", 40);
        s.Run(3);
        Assert.Equal(low, s.Glass.Bottom);
        Assert.Equal(moves + 2, s.Glass.Moves);
    }

    [Fact]
    public void WhileATitleStands_TheTextsStandAboveIt()
    {
        var s = new Seat { Prompts = 3 };
        s.State.Subtitle("falk", "Willkommen auf der Rückseite.", 40);
        s.Run(30);
        var (moves, low) = (s.Glass.Moves, s.Glass.Bottom);
        s.Title = new Area(90, 560, 330, 446);
        s.Run(1);
        Assert.InRange(s.Glass.Bottom, 330 - 1.5 * s.Rem, 330 - 0.4 * s.Rem);
        Assert.Equal(moves + 1, s.Glass.Moves);
        // Its line goes on when it is over.
        s.Title = null;
        s.Run(400);
        Assert.InRange(s.Glass.Bottom, 330 - 1.5 * s.Rem, 330 - 0.4 * s.Rem);
        s.State.Subtitle("falk", "Schön, dass du da bist.", 40);
        s.Run(3);
        Assert.Equal((low, moves + 2), (s.Glass.Bottom, s.Glass.Moves));
        // Prompts alone go down with the next one.
        s = new Seat { Prompts = 3, Title = new Area(90, 560, 330, 446) };
        s.Run(30);
        Assert.InRange(s.Glass.Bottom, 300, 330);
        s.Title = null;
        s.Run(60);
        Assert.InRange(s.Glass.Bottom, 300, 330);
        s.Prompts = 4;
        s.Run(2);
        Assert.Equal(low, s.Glass.Bottom);
        // One that ends beside the texts, or above them, does not touch them.
        foreach (var beside in (Area[])[new(20, 300, 330, 446), new(90, 560, 150, 300)])
        {
            s = new Seat { Prompts = 3, Title = beside };
            s.Run(30);
            Assert.Equal(low, s.Glass.Bottom);
        }
        // The head goes down: still above the dashboard.
        s = new Seat { Prompts = 3, Title = new Area(90, 560, 330, 446), Pitch = -0.35 };
        s.Run(30);
        Assert.True(!s.Glass.On || s.Glass.Bottom < s.Glass.Now.Highest(400, 880), $"{s.Glass.Bottom}");
    }

    /// <summary>Whoever looks down and leans in has the text on the displays for no moment.</summary>
    [Fact]
    public void LeaningInWithTheHeadDown_TakesTheTextUpAtOnce()
    {
        var s = new Seat { Pitch = -0.75 };
        s.Run(5);
        Assert.False(s.Glass.On);
        s.State.Subtitle("lot", "Kurs liegt an.", 40);
        s.Run(10);
        s.G.Input.Virtual["lean"] = 1;
        s.Run(2);
        Assert.True(s.Glass.On);
        for (var i = 0; i < 40; i++)
        {
            s.Run(1);
            Assert.True(s.Glass.Bottom < s.Glass.Now.Highest(500, 780));
        }
        Assert.True(s.Glass.Bottom > 5.5 * s.Rem);
    }

    /// <summary>At the beginning of the story the displays start while somebody speaks.</summary>
    [Fact]
    public void WhenThePowerComesOrGoes_ALineStaysWhereItIs()
    {
        var s = new Seat { Power = 0 };
        s.Run(2);
        Assert.False(s.Glass.On);
        s.State.Subtitle("lot", "Guten Morgen. Bordsysteme laufen hoch.", 9);
        s.Run(20);
        s.Power = 1;
        while (s.State.Spoken is not null)
        {
            Assert.False(s.Glass.On);
            s.Run(1);
        }
        s.State.Subtitle("lot", "Alles grün.", 9);
        s.Run(1);
        Assert.True(s.Glass.On);
        // A stroke of lightning: dark for a moment, and nothing moves.
        s.Run(10);
        var (moves, bottom) = (s.Glass.Moves, s.Glass.Bottom);
        s.Power = 0;
        s.Run(170);
        Assert.True(s.Glass.On);
        s.Power = 1;
        s.Run(20);
        Assert.Equal((moves, bottom), (s.Glass.Moves, s.Glass.Bottom));
        // For good: down with the next line.
        s.Power = 0;
        s.State.Subtitle("lot", "Der Strom ist weg.", 9);
        s.Run(2);
        Assert.False(s.Glass.On);
    }

    [Fact]
    public void PromptsAlone_WaitAMomentBeforeTheyChangeTheirPlace()
    {
        var s = new Seat { Prompts = 3 };
        s.Run(5);
        s.Yaw = 1.2;
        s.Run(8);
        Assert.True(s.Glass.On);
        s.Yaw = 0;
        s.Run(30);
        Assert.True(s.Glass.On);
        s.Yaw = 1.2;
        s.Run(30);
        Assert.False(s.Glass.On);
    }

    [Fact]
    public void ALineStaysWhereItIs_UntilItHasBeenSaid()
    {
        var s = new Seat();
        s.State.PageLength = 60;
        s.State.Subtitle("lot", "Fahrwerk nicht vergessen, sonst wird das hier teuer. Unter zwei Metern pro Sekunde aufsetzen.", 6);
        s.Run(30);
        var first = s.State.Spoken;
        s.Yaw = 1.2;
        while (ReferenceEquals(s.State.Spoken, first))
        {
            Assert.True(s.Glass.On);
            s.Run(1);
        }
        Assert.NotNull(s.State.Spoken);
        Assert.False(s.Glass.On);
        // A line that stands there for very long does not wait for its end.
        s.State.Subtitle("lot", "Kurs liegt an.", 40);
        s.Run(30);
        s.Yaw = 0;
        s.Run(60);
        Assert.False(s.Glass.On);
        s.Run(240);
        Assert.True(s.Glass.On);
    }

    [Fact]
    public void ACutOrAFilmScene_TakesEffectAtOnce()
    {
        var s = new Seat();
        s.State.Subtitle("lot", "Kurs liegt an.", 40);
        s.Run(10);
        s.Flight.Cam = "chase";
        s.Run(1);
        Assert.False(s.Glass.On);
        s.Flight.Cam = "cockpit";
        s.Run(1);
        Assert.True(s.Glass.On);
        s.Film = true;
        s.Run(1);
        Assert.False(s.Glass.On);
        s.Film = false;
        s.G.Settings.Displays = "classic";
        s.Run(1);
        Assert.False(s.Glass.On);
    }

    /// <summary>The text goes along with the windscreen and leaves all displays free.</summary>
    [Theory]
    [MemberData(nameof(Windows))]
    public void LeaningIn_KeepsTheTextAboveTheDisplays(double w, double h, double fov)
    {
        var s = new Seat(w, h, fov);
        s.State.Subtitle("lot", "Kurs liegt an.", 40);
        s.G.Input.Virtual["lean"] = 1;
        var (last, moves) = (s.Glass.Bottom, s.Glass.Moves);
        for (var i = 0; i < 40; i++)
        {
            s.Run(1);
            Assert.True(s.Glass.On && s.Glass.Moves == moves);
            Assert.True(Math.Abs(s.Glass.Bottom - last) < 0.09 * h, $"it jumps from {last} to {s.Glass.Bottom}");
            last = s.Glass.Bottom;
        }
        s.Run(30);
        // The receiver comes near, too.
        var edge = s.Glass.Now.Highest(w / 2 - 100, w / 2 + 100);
        Assert.True(s.Glass.Bottom < Math.Min(edge, Top(s.Glass.Now, w, s.Glass.Width)) - 0.2 * s.Rem);
        Assert.InRange(edge - s.Glass.Bottom, 0.2 * s.Rem, 6 * s.Rem);
        Assert.True(s.Glass.Bottom > 5.5 * s.Rem, $"no room above the displays: {s.Glass.Bottom}");
        s.G.Input.Virtual["lean"] = 0;
        s.Run(40);
        Assert.InRange(s.Glass.Bottom, last + 1, h);
    }

    [Fact]
    public void WhileTheBeamWorks_TheTextStandsAboveTheSight()
    {
        var s = new Seat { Sight = 94 };
        s.Run(2);
        Assert.True(s.Glass.On);
        Assert.InRange(s.Glass.Bottom, 180, 360 - 94);
        s.Sight = 0;
        s.Run(2);
        // Nobody says anything, so nothing has to wait.
        Assert.InRange(s.Glass.Bottom, 410, 432);
    }

    /// <summary>From the folding seats the dashboard is further away and higher up in the picture.</summary>
    [Fact]
    public void ACompanion_HasTheTextAboveTheDashboardToo()
    {
        foreach (var seat in (int[])[1, 2, 3])
        {
            var s = new Seat();
            _ = new FakeCrew(s.G, me: 1);
            s.Run(1);
            var view = s.Places.View;
            Assert.True(s.Glass.On);
            var glass = new Windscreen();
            glass.See(CabinCamera.At(view));
            Assert.InRange(Top(glass, 1280, s.Glass.Width) - s.Glass.Bottom, 0.2 * s.Rem, s.Rem);
            Assert.InRange(s.Glass.Bottom, 250, 420);
            // The other two seats have the same dashboard.
            glass.See(CabinCamera.At(new CabinView(1280, 720, 62, CabinCrew.Seats[seat].Eye) { Seat = seat }));
            Assert.InRange(glass.Highest(400, 880), 300, 430);
        }
    }

    // ---------- The pages of a subtitle ----------

    [Fact]
    public void AnotherWidth_CutsNothingAndRepeatsNothing()
    {
        const string text = "Kurz die Lage. Seit elf Tagen hört unser Teleskop auf der Mondrückseite etwas, das in Jupiters Radiorauschen nicht hineingehört. Einen Rhythmus. Wir wissen nicht, woher er kommt, und wir wissen nicht, wer ihn macht.";
        foreach (var (from, to) in ((int, int)[])[(104, 70), (62, 104)])
        {
            var ui = new Seat().State;
            ui.PageLength = from;
            ui.Subtitle("falk", text, 12);
            var said = new List<string>();
            double t = 0;
            void Frame()
            {
                ui.Update(Dt, Dt);
                ui.Late();
                t += Dt;
                if (ui.Spoken is { } page && (said.Count == 0 || !ReferenceEquals(said[^1], page))) said.Add(page);
            }
            while (t < 1) Frame();
            var page = ui.Spoken;
            ui.Reflow(to);
            Assert.Same(page, ui.Spoken);
            while (ui.Talking)
            {
                Frame();
                Assert.True(t < 20);
            }
            Assert.Equal(text, string.Join(' ', said));
            Assert.InRange(t, 12.2, 12.35);
            Assert.All(said.Skip(1), p => Assert.True(p.Length <= to, p));
        }
    }

    [Fact]
    public void AMessageOfThisFrame_IsDividedAsAWhole()
    {
        var ui = new Seat().State;
        ui.PageLength = 104;
        ui.Subtitle("falk", "Seit elf Tagen hört unser Teleskop auf der Mondrückseite etwas, das hier nicht hineingehört. Einen Rhythmus.", 9);
        ui.Update(Dt, Dt);
        ui.Late();
        ui.Reflow(60);
        Assert.True(ui.Spoken!.Length <= 60, ui.Spoken);
        Assert.StartsWith("Seit elf Tagen", ui.Spoken);
    }

    // ---------- Markers ----------

    private static (Seat Seat, Markers Markers) Sky(double yaw = 0, double pitch = 0)
    {
        var s = new Seat { Yaw = yaw, Pitch = pitch };
        s.Run(1);
        return (s, new Markers(s.G, new HudSources()) { Cabin = s.Glass.Now });
    }

    private static MarkerView Mark(Markers markers, string id, string kind, DVec3 at, string name = "Station Daedalus")
    {
        DVec3? pos = at;
        markers.Set(id, new MarkerDef(() => pos, name, kind));
        return Again(markers, "m:" + id);
    }

    private static MarkerView Again(Markers markers, string key)
    {
        for (var i = 0; i < 60; i++) markers.Update(1280, 720, 16, false);
        return markers.Views.Single(v => v.Key == key);
    }

    [Fact]
    public void AMarkerBelowTheDashboard_IsHeldAtItsEdge()
    {
        var (s, markers) = Sky();
        var above = Mark(markers, "goal", "goal", s.At(0, -10, 200));
        Assert.Equal(MarkerEdge.None, above.Edge);
        Near(360 + 10 / 200.0 * 360 / Math.Tan(31 * Math.PI / 180), above.Y);
        var below = Mark(markers, "goal", "goal", s.At(20, -40, 200));
        Assert.Equal(MarkerEdge.Bottom, below.Edge);
        Assert.InRange(below.Y, 405, 432);
        Assert.InRange(below.Turn, 0.5, 2.6);
        // Exactly below its place, not somewhere on the way to the middle.
        Near(640 + 20 / 200.0 * 360 / Math.Tan(31 * Math.PI / 180), below.X, 0.01);
        // At the sides the dashboard lies lower.
        var beside = Mark(markers, "goal", "goal", s.At(-190, -80, 200));
        Assert.InRange(beside.Y, 432, 470);
        // Straight below the ship, outside the picture, and behind.
        foreach (var at in (DVec3[])[s.At(0, -500, 100), s.At(30, -100, -300)])
        {
            var held = Mark(markers, "goal", "goal", at);
            Assert.NotEqual(MarkerEdge.None, held.Edge);
            Assert.True(held.Y <= markers.Dashboard(held.X - 640) + 360 - 8, $"{held.X} {held.Y}");
        }
    }

    [Fact]
    public void WhatIsNotHeld_DisappearsBehindTheDashboard()
    {
        var (s, markers) = Sky();
        Assert.Equal(1, Mark(markers, "poi", "poi", s.At(0, -10, 200)).Opacity);
        Assert.Equal(0, Mark(markers, "poi", "poi", s.At(0, -40, 200)).Opacity);
        // On the receiver as well.
        Assert.Equal(0, Mark(markers, "poi", "poi", s.At(130, -8, 200)).Opacity);
    }

    /// <summary>Markers belong to the world: with the head up the dashboard is out of the way, with the head down it is higher up.</summary>
    [Fact]
    public void ForMarkers_TheDashboardFollowsTheHead()
    {
        var (s, markers) = Sky(pitch: 0.6);
        var up = Mark(markers, "goal", "goal", new DVec3(0, -60, -200).Rotate(s.G.View.Quat) + s.G.View.Pos);
        Assert.Equal(MarkerEdge.None, up.Edge);
        (s, markers) = Sky(pitch: -0.4);
        var down = Mark(markers, "goal", "goal", new DVec3(0, 0, -200).Rotate(s.G.View.Quat) + s.G.View.Pos);
        Assert.Equal(MarkerEdge.Bottom, down.Edge);
        Assert.InRange(down.Y, 30, 300);
    }

    /// <summary>Found in the review: with the head far down the edge leaves the picture at the top, and took the goal along.</summary>
    [Fact]
    public void WhatIsHeld_IsAlwaysInThePicture()
    {
        DVec3[] ways = [new(0, 0, 1), new(1, 0, 1), new(-1, 0, 1), new(0, 1, 1), new(0, -1, 1), new(1, 0, 0), new(-1, 0, 0), new(0, 0, -1), new(0.3, 0.5, -1), new(-0.4, -0.5, -1), new(0, 1, 0.01), new(0, -1, 0.01), new(0.8, -0.7, 1), new(-0.8, 0.7, 1)];
        var held = 0;
        for (var pitch = -1.2; pitch < 1.11; pitch += 0.1)
        {
            foreach (var yaw in (double[])[0, 0.6, -1.4])
            {
                var (s, markers) = Sky(yaw, pitch);
                foreach (var kind in (string[])["goal", "target"])
                foreach (var text in (bool[])[false, true])
                {
                    markers.Standing.Clear();
                    // The subtitle at the bottom of the picture.
                    if (text) markers.Standing.Add(new Area(-240, 240, 210, 320));
                    foreach (var way in ways)
                    {
                        var v = Mark(markers, "goal", kind, s.G.View.Pos + new DVec3(way.X, way.Y, -way.Z).Rotate(s.G.View.Quat) * 2000);
                        if (v.Edge == MarkerEdge.None || v.Opacity <= 0) continue;
                        held++;
                        var where = $"pitch {pitch:0.0} yaw {yaw} {kind} {way}: {v.Edge} at {v.X:0} {v.Y:0}";
                        Assert.True(v.Y >= 2.4 * 16 - 0.01 && v.Y <= 720 - 0.6 * 16, where);
                        var label = markers.TouchLabel(v, v.Edge, v.X - 640, v.Y - 360);
                        Assert.True(label.Left >= -640 && label.Right <= 640 && label.Top >= -360 && label.Bottom <= 360, $"{where}, label {label}");
                        Assert.False(v.Quiet, where);
                    }
                }
            }
        }
        Assert.True(held > 2000, $"{held}");
    }

    /// <summary>In thick air nobody sees where something is, held or not.</summary>
    [Fact]
    public void WhatTheHazeHides_IsNotBroughtBack()
    {
        var s = new Seat();
        s.G.SetRef("titan");
        s.G.World.Update(0);
        s.G.Ship.Pos = new DVec3(Bodies.Get("titan").R + 5e4, 0, 0);
        s.G.Ship.Alt = 5e4;
        s.Run(1);
        foreach (var cabin in (bool[])[false, true])
        {
            var markers = new Markers(s.G, new HudSources { Nav = () => new TravelTarget("uranus") }) { Cabin = cabin ? s.Glass.Now : null };
            for (var yaw = 0; yaw < 4; yaw++)
            {
                s.Yaw = yaw * 0.6;
                s.Run(2);
                for (var i = 0; i < 30; i++) markers.Update(1280, 720, 16, false);
                foreach (var v in markers.Views) if (v.Key == "b:uranus") Assert.Equal(0, v.Opacity);
            }
        }
    }

    [Fact]
    public void Markers_KeepClearOfTheTexts()
    {
        var (s, markers) = Sky();
        // A subtitle and three rows of prompts.
        var text = new Area(-240, 240, -110, 64);
        markers.Standing.Add(text);
        var held = Mark(markers, "goal", "goal", s.At(0, -40, 200));
        Assert.Equal(MarkerEdge.Bottom, held.Edge);
        Assert.False(held.Quiet);
        // Beside the text, still at the dashboard, and its arrow points back to the place.
        Assert.InRange(held.Y - 360, text.Top, text.Bottom);
        Assert.True(Math.Abs(held.X - 640) > text.Right + 60, $"at {held.X}");
        Assert.True(Math.Cos(held.Turn) * (640 - held.X) > 0, $"points to {held.Turn}");
        // If the whole dashboard is taken, above it.
        markers.Standing.Add(new Area(-640, -240, -110, 100));
        markers.Standing.Add(new Area(240, 640, -110, 100));
        held = Mark(markers, "goal", "goal", s.At(0, -40, 200));
        Assert.InRange(held.Y - 360, -160, text.Top);
        Assert.False(held.Quiet);
        markers.Standing.RemoveRange(1, 2);
        // The point stays where it is, only its label goes up.
        var there = Mark(markers, "goal", "goal", s.At(0, -8, 200));
        Assert.Equal(MarkerEdge.None, there.Edge);
        Assert.InRange(there.Y - 360, text.Top, text.Bottom);
        Assert.False(there.Quiet);
        Assert.True(there.Veiled);
        Assert.True(there.Y - 360 - 3.1 * 16 - there.Up <= text.Top + 1, $"the label stands {there.Up} px higher");
        // Two that are held do not lie on each other.
        Mark(markers, "ship", "ship", s.At(3, -45, 200), "Kormoran");
        var goal = Mark(markers, "goal", "goal", s.At(0, -40, 200));
        var ship = markers.Views.Single(v => v.Key == "m:ship");
        Assert.True(Math.Abs(goal.Y - ship.Y) > 32 || Math.Abs(goal.X - ship.X) > 80, $"{goal.X} {goal.Y} / {ship.X} {ship.Y}");
        Assert.True(goal.Y >= ship.Y - 1, $"the ship stands nearer to the dashboard than the goal: {goal.X} {goal.Y} / {ship.X} {ship.Y}");
    }

    /// <summary>Found in the review of H1: the corners were kept free although nothing stands there.</summary>
    [Fact]
    public void WhereNothingFlatStands_LabelsStandInTheCorners()
    {
        var (s, markers) = Sky();
        DVec3 left = s.At(-170, 90, 200), right = s.At(170, 90, 200);
        Assert.False(Mark(markers, "goal", "goal", left).Quiet);
        Assert.False(Mark(markers, "goal", "goal", right).Quiet);
        // Held at the edge it stays at its height.
        var held = Mark(markers, "goal", "goal", s.At(-800, 320, 600));
        Assert.Equal(MarkerEdge.Left, held.Edge);
        Assert.InRange(held.Y, 38, 160);
        // With the objective there it is as ever.
        markers.Standing.Add(new Area(-640, -260, -360, -240));
        Assert.True(Mark(markers, "goal", "goal", left).Quiet);
        // Without a cabin nothing changes.
        var flat = new Markers(s.G, new HudSources());
        Assert.True(Mark(flat, "goal", "goal", left).Quiet);
        Assert.True(Mark(flat, "goal", "goal", right).Quiet);
    }

    [Fact]
    public void ANamePlateOnTheDashboard_IsHidden_OrHeldIfSomethingIsTheMatter()
    {
        var s = new Seat();
        var crew = new FakeCrew(s.G, me: 0);
        s.Run(1);
        var markers = new Markers(s.G, new HudSources()) { Cabin = s.Glass.Now };
        markers.Update(1280, 720, 16, false);
        var tags = new Tags(s.G) { Screen = (1280, 720, 16), Markers = markers };
        void Place(double down)
        {
            var body = new CrewBody { Pos = s.At(0, -down, 60), Up = DVec3.UnitY.Rotate(s.G.Ship.Quat) };
            crew[1].Body = body;
            for (var i = 0; i < 30; i++) tags.Late(Dt);
        }
        Place(5);
        Assert.True(tags.Views[1].Opacity > 0.9);
        Place(14);
        Assert.Equal(0, tags.Views[1].Opacity);
        crew[1].Station = Station.Down;
        Place(14);
        Assert.True(tags.Views[1].Opacity > 0.9);
        Assert.InRange(tags.Views[1].Y, 300, 432);
        // With the head far down the edge is above the picture, and the plate stays where the figure is.
        s.Pitch = -0.9;
        s.Run(1);
        markers.Update(1280, 720, 16, false);
        crew[1].Body = new CrewBody { Pos = new DVec3(0, 2, -60).Rotate(s.G.View.Quat) + s.G.View.Pos, Up = DVec3.UnitY.Rotate(s.G.Ship.Quat) };
        for (var i = 0; i < 30; i++) tags.Late(Dt);
        Assert.True(tags.Views[1].Opacity > 0.9);
        Assert.InRange(tags.Views[1].Y, 250, 400);
    }

    [Fact]
    public void ANamePlate_KeepsClearOfTheTexts()
    {
        var s = new Seat();
        var crew = new FakeCrew(s.G, me: 0);
        s.Run(1);
        var markers = new Markers(s.G, new HudSources()) { Cabin = s.Glass.Now };
        markers.Update(1280, 720, 16, false);
        var tags = new Tags(s.G) { Screen = (1280, 720, 16), Markers = markers };
        crew[1].Body = new CrewBody { Pos = s.At(0, -5, 60), Up = DVec3.UnitY.Rotate(s.G.Ship.Quat) };
        for (var i = 0; i < 30; i++) tags.Late(Dt);
        var alone = tags.Views[1].Y;
        // A subtitle just there: the plate goes up.
        markers.Standing.Add(new Area(-240, 240, alone - 360 - 40, alone - 360 + 20));
        for (var i = 0; i < 60; i++) tags.Late(Dt);
        Assert.True(tags.Views[1].Opacity > 0.9);
        Assert.InRange(tags.Views[1].Y - 360, -200, alone - 360 - 40 + 6);
        // No room above it either: nothing lies on the text.
        markers.Standing.Add(new Area(-640, 640, -360, alone - 360 - 40));
        for (var i = 0; i < 60; i++) tags.Late(Dt);
        Assert.Equal(0, tags.Views[1].Opacity);
    }

    [Fact]
    public void Update_AllocatesNothing()
    {
        var (s, markers) = Sky();
        DVec3? pos = s.At(0, -40, 200), other = s.At(-20, -8, 200);
        markers.Set("goal", new MarkerDef(() => pos, "Station", "goal"));
        markers.Set("ship", new MarkerDef(() => other, "Kormoran", "ship"));
        markers.Standing.Add(new Area(-240, 240, -10, 64));
        s.State.Subtitle("lot", "Kurs liegt an.", 1000);
        void Frame(int i)
        {
            s.Yaw = 0.9 * Math.Sin(i * 0.05);
            s.G.Input.Virtual["lean"] = i % 100 < 50 ? 1 : 0;
            s.Run(1);
            markers.Update(1280, 720, 16, true);
        }
        for (var i = 0; i < 300; i++) Frame(i);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 600; i++) Frame(i);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
