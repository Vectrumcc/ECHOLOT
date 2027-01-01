using Echolot.Core;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;
using Echolot.Tests.Crew;

namespace Echolot.Tests;

/// <summary>Leaning in to the displays of the cabin: only the camera of the picture moves, and only as long as the key is held.</summary>
[Collection("Language")]
public class CabinLeanTests
{
    private const double Dt = 1 / 60.0;

    /// <summary>A pilot in the cockpit; the flight writes the view in every frame like in the game, unless the game is paused.</summary>
    private sealed class Seat
    {
        public readonly GameCore G = new(new MemoryStorage(), 1);
        public readonly Flight Flight;
        public readonly HudPlaces Places;
        public readonly CabinLean Lean;
        public double Power = 1, Width = 1280, Height = 720;
        public DVec3 Pos = new(4e5, -2e6, 7e5);
        public DQuat Quat = new DQuat(0.2, -0.5, 0.1, 0.8).Normalized();
        public bool Rewritten = true;

        public Seat()
        {
            Flight = G.Add(new Flight(G));
            G.SetMode("flight");
            Flight.Cam = "cockpit";
            G.Ship.Quat = Quat * new DQuat(0.03, 0.02, 0, 1).Normalized();
            Places = new HudPlaces(G, new HudSources { Power = () => Power });
            Lean = new CabinLean(G, Places);
            Write();
            Look();
        }

        public void Look() => Places.Update(Width, Height, 1, false, false);
        public void Write() => (G.View.Pos, G.View.Quat, G.View.Fov) = (Pos, Quat, G.Settings.Fov);

        public Seat Run(double seconds)
        {
            for (var t = 0.0; t < seconds - 1e-9; t += Dt)
            {
                if (Rewritten) Write();
                Lean.Move(Dt);
                Look();
            }
            return this;
        }

        public Seat Hold(bool on)
        {
            G.Input.Virtual["lean"] = on ? 1 : 0;
            return this;
        }

        public bool Untouched => G.View.Pos == Pos && G.View.Quat == Quat && G.View.Fov == G.Settings.Fov;
    }

    [Fact]
    public void WithoutTheKey_NotOneBitOfTheViewChanges()
    {
        var s = new Seat();
        for (var i = 0; i < 100; i++)
        {
            s.Run(Dt);
            Assert.True(s.Untouched);
        }
        s.Hold(true).Run(0.2);
        Assert.False(s.Untouched);
        s.Hold(false).Run(0.4);
        Assert.True(s.Untouched);
    }

    [Fact]
    public void HeldForAThirdOfASecond_ItIsThere_WithoutAJerk()
    {
        var s = new Seat();
        s.Hold(true);
        double fastest = 0, way = 0;
        var last = s.G.View.Pos;
        for (var i = 0; i < 30; i++)
        {
            s.Run(Dt);
            var step = s.G.View.Pos.DistanceTo(last);
            last = s.G.View.Pos;
            fastest = Math.Max(fastest, step);
            way += step;
            if (i == 0) Assert.True(step < 0.004, $"it begins with a jerk: {step}");
            if (i == 21) Assert.Equal(1, s.Lean.Amount);
        }
        Assert.InRange(way, 0.05, 0.6);
        Assert.InRange(fastest, 0, 0.05);
        s.Hold(false).Run(0.36);
        Assert.Equal((0.0, true), (s.Lean.Amount, s.Untouched));
    }

    /// <summary>Eyes, flight and the places of the displays are those of the head at rest.</summary>
    [Fact]
    public void OnlyThePictureMoves()
    {
        var s = new Seat();
        var (eye, pos, quat, rest, measured) = (s.Flight.Eye, s.G.Ship.Pos, s.G.Ship.Quat, s.Places.View, s.Places.Measured);
        s.Hold(true).Run(1);
        Assert.Equal((eye, pos, quat), (s.Flight.Eye, s.G.Ship.Pos, s.G.Ship.Quat));
        Assert.Equal((rest, measured), (s.Places.View, s.Places.Measured));
        Assert.Equal(HudPlace.Display, s.Places.Of(HudItem.Objective));
    }

    /// <summary>In a pause and on the bench nobody writes the view anew: the way must not add up.</summary>
    [Fact]
    public void WhenNobodyWritesTheView_ItStillComesBack()
    {
        var s = new Seat { Rewritten = false };
        s.Hold(true).Run(1);
        var there = s.G.View.Pos;
        s.Run(1);
        Assert.Equal(there, s.G.View.Pos);
        s.Hold(false).Run(0.5);
        Assert.True(s.Untouched);
    }

    /// <summary>Records what it is given to see.</summary>
    private sealed class Eyes(GameCore g, string name) : IGameSystem
    {
        public string Name => name;
        public readonly List<(DVec3 Pos, DQuat Quat, double Fov)> InUpdate = [], InLate = [];
        public void Update(double dt) => InUpdate.Add((g.View.Pos, g.View.Quat, g.View.Fov));
        public void Late(double dt) => InLate.Add((g.View.Pos, g.View.Quat, g.View.Fov));
    }

    /// <summary>The camera of the picture, taken when the renderer takes it.</summary>
    private sealed class Picture(GameCore g) : IFrameHost
    {
        public readonly List<DVec3> At = [];
        public void CameraFixed(double real)
        {
            Assert.Equal(g.World.Camera, g.View.Pos);
            At.Add(g.View.Pos);
        }
        public void FrameDone(double real) => Assert.Equal(At[^1], g.View.Pos);
    }

    /// <summary>These stages fill their numbers while the card draws, and by then the head is at rest again.</summary>
    [Fact]
    public void TheStagesBehindThePicture_AskForTheViewThatWasDrawn()
    {
        var files = Directory.GetFiles(Golden.PathOf("game", "Render", "Post"), "*.cs");
        Assert.Contains(files, f => File.ReadAllText(f).Contains("g.Drawn."));
        Assert.All(files, f => Assert.DoesNotContain("g.View", File.ReadAllText(f)));
    }

    /// <summary>In the whole frame of the game: systems in front of the flight, those behind it and the tasks of the story see the head at rest, only the picture is leaned.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NobodyInTheGame_SeesTheLeanedView(bool paused)
    {
        var g = new GameCore(new MemoryStorage(), 1);
        var before = g.Add(new Eyes(g, "before"));
        var flight = g.Add(new Flight(g));
        var after = g.Add(new Eyes(g, "after"));
        g.SetMode("flight");
        flight.Cam = "cockpit";
        g.Ship.Pos = new DVec3(0, 0, 7e6);
        var picture = new Picture(g);
        g.Host = picture;
        var places = new HudPlaces(g, new HudSources { Power = () => 1 });
        var lean = new CabinLean(g, places);
        g.PictureCamera = lean;
        var told = new List<(DVec3 Pos, DQuat Quat, double Fov)>();
        for (var i = 0; i < 3; i++) g.Step(Dt);
        g.Input.Virtual["lean"] = 1;
        for (var i = 0; i < 60; i++)
        {
            places.Update(1280, 720, 1, false, false);
            g.Paused = paused && i > 30;
            // Whatever a scene of the story waits for goes on here.
            g.Tasks.Post(() => told.Add((g.View.Pos, g.View.Quat, g.View.Fov)));
            g.Step(Dt);
            foreach (var (who, view) in (List<(string, (DVec3 Pos, DQuat Quat, double Fov))>)[("in front of the flight", before.InUpdate[^1]), ("behind it", after.InUpdate[^1]), ("the story", told[^1])])
            {
                Assert.True(view.Pos.DistanceTo(after.InUpdate[0].Pos) < 0.02 && view.Quat.AngleTo(after.InUpdate[0].Quat) < 0.02 && view.Fov == g.Settings.Fov, $"frame {i}: {who} sees the leaned view");
            }
            Assert.Equal(after.InUpdate[^1], (g.View.Pos, g.View.Quat, g.View.Fov));
        }
        Assert.Equal(1, lean.Amount);
        Assert.InRange(picture.At[^1].DistanceTo(after.InUpdate[^1].Pos), 0.1, 0.6);
        Assert.Equal(picture.At[^1], after.InLate[^1].Pos);
        // The card draws after the frame, when the view is back.
        Assert.Equal(after.InLate[^1], (g.Drawn.Pos, g.Drawn.Quat, g.Drawn.Fov));
        g.Input.Virtual.Clear();
        g.Paused = false;
        for (var i = 0; i < 30; i++) g.Step(Dt);
        Assert.Same(g.View, g.Drawn);
    }

    [Theory]
    [InlineData("outside")]
    [InlineData("on foot")]
    [InlineData("classic")]
    [InlineData("film")]
    [InlineData("sensor head")]
    public void OnlyInTheCabin_AndOnlyWithIntegratedDisplays(string where)
    {
        var s = new Seat();
        var crew = where == "sensor head" ? new FakeCrew(s.G, 3, 1) : null;
        s.Hold(true).Run(0.5);
        Assert.False(s.Untouched);
        if (crew is not null) crew[1].Station = Station.Mast;
        if (where == "outside") s.Flight.Cam = "chase";
        if (where == "on foot") s.G.SetMode("eva");
        if (where == "classic") s.G.Settings.Displays = "classic";
        if (where == "film") s.Places.Update(1280, 720, 1, false, true);
        // The camera outside must not be moved even in the frame of the cut.
        s.Write();
        s.Lean.Move(Dt);
        Assert.True(s.Untouched, where);
        if (where == "film") return;
        s.Look();
        s.Run(0.1);
        Assert.True(s.Untouched, where);
    }

    /// <summary>Lightning takes the power: the head goes back, but it does not jump.</summary>
    [Fact]
    public void WithoutPower_TheHeadGoesBackSoftly()
    {
        var s = new Seat();
        s.Hold(true).Run(1);
        var there = s.G.View.Pos;
        s.Power = 0;
        s.Look();
        s.Run(Dt);
        Assert.InRange(s.G.View.Pos.DistanceTo(there), 0, 0.02);
        s.Run(0.4);
        Assert.True(s.Untouched);
        s.Run(1);
        Assert.True(s.Untouched);
    }

    /// <summary>A companion on a folding seat: the seat is taken before the interface leans in, and the others see nothing of it.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Companion_LeansInFromTheOwnSeat(int slot)
    {
        var g = new GameCore(new MemoryStorage(), 1);
        var flight = g.Add(new Flight(g));
        var crew = new FakeCrew(g, 3, slot);
        g.SetMode("flight");
        flight.Cam = "cockpit";
        var places = new HudPlaces(g, new HudSources { Power = () => 1 });
        var lean = new CabinLean(g, places);
        places.Update(1280, 720, 1, false, false);
        var seat = crew.Cabin.Seat(slot);
        Assert.Equal((seat, CabinCrew.Seats[seat].Eye), (places.View.Seat, places.View.Eye));
        g.Input.Virtual["lean"] = 1;
        var rest = new DVec3(100, 200, 300);
        for (var i = 0; i < 30; i++)
        {
            (g.View.Pos, g.View.Quat, g.View.Fov) = (rest, g.Ship.Quat, 62);
            lean.Move(Dt);
        }
        var eye = CabinCrew.Seats[seat].Eye + (g.View.Pos - rest).Rotate(g.Ship.Quat.Inverse());
        Assert.InRange(eye.Z, -0.35, 0.3);
        Assert.True(Math.Sign(eye.X) == Math.Sign(CabinCrew.Seats[seat].Eye.X), "past the pilot on the wrong side");
        Assert.Empty(crew.Sent);
    }

    // ---------- What is to be seen then ----------

    public static TheoryData<int, double, double, double> Views()
    {
        var data = new TheoryData<int, double, double, double>();
        foreach (var seat in (int[])[0, 1, 2, 3])
        foreach (var fov in (double[])[50, 62, 75, 90])
        foreach (var (w, h) in ((double, double)[])[(1280, 720), (1920, 1080), (1024, 768), (2560, 1080), (1920, 1200)])
            data.Add(seat, fov, w, h);
        return data;
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void TheFiveDisplays_FillThePicture(int seat, double fov, double width, double height)
    {
        var rest = new CabinView(width, height, fov, CabinCrew.Seats[seat].Eye) { Seat = seat };
        var (offset, turn, wide) = CabinLean.Solve(rest);
        var eye = rest.Eye + offset;
        var back = turn.Inverse();
        var k = height / 2 / Math.Tan(wide * Math.PI / 360);
        double left = 1e9, right = -1e9, top = 1e9, bottom = -1e9;
        for (var i = 0; i < 5; i++)
        {
            foreach (var corner in CabinView.Corners(i))
            {
                var p = (corner - eye).Rotate(back);
                Assert.True(p.Z < -0.15, $"too close to display {i}: {p.Z}");
                var (x, y) = (width / 2 - p.X / p.Z * k, height / 2 + p.Y / p.Z * k);
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
            }
        }
        Assert.True(left >= 0 && right <= width && top >= 0 && bottom <= height, $"cut: {left:0}–{right:0}, {top:0}–{bottom:0}");
        var share = Math.Max((right - left) / width, (bottom - top) / height);
        Assert.InRange(share, 0.94, 0.985);
        // Nobody's head goes through the desk, the pane or the pilot.
        Assert.InRange(eye.Y, -0.3, 0.12);
        Assert.True(eye.Z > -0.5);
        if (seat > 0) Assert.True(eye.DistanceTo(new DVec3(0, 0, 0.05)) > 0.24, $"through the pilot: {eye}");
        Assert.InRange(wide, 30, 100);
        // The horizon of the cabin stays level.
        Assert.Equal(0, new DVec3(1, 0, 0).Rotate(turn).Y, 9);
    }

    /// <summary>What cannot be read with the head at rest can be read then, or nobody would lean in.</summary>
    [Fact]
    public void LeanedIn_TheDisplaysCanBeRead()
    {
        foreach (var fov in (double[])[50, 62, 90])
        {
            var s = new Seat { Width = 1280, Height = 720 };
            s.G.Settings.Fov = fov;
            s.Look();
            s.G.Input.Virtual["lean"] = 1;
            for (var i = 0; i < 60; i++) s.Lean.Move(1 / 60.0);
            Assert.Equal(1, s.Lean.Amount);
            for (var i = 0; i < 5; i++) Assert.True(s.Lean.Reads(i), $"display {i} at {fov}°");
        }
        var small = new Seat { Width = 480, Height = 270 };
        small.Look();
        small.G.Input.Virtual["lean"] = 1;
        for (var i = 0; i < 60; i++) small.Lean.Move(1 / 60.0);
        Assert.False(small.Lean.Reads(4));
    }

    [Fact]
    public void Update_AllocatesNothing()
    {
        var s = new Seat();
        s.Hold(true).Run(1);
        s.Hold(false).Run(0.1);
        s.G.Settings.Fov = 71;
        var before = GC.GetAllocatedBytesForCurrentThread();
        s.Lean.Move(Dt);
        s.Look();
        s.Lean.Move(Dt);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // ---------- The key ----------

    [Fact]
    public void TheKey_BelongsToNothingElse()
    {
        Assert.Equal(["KeyY"], GameInput.Bindings["lean"]);
        Assert.Equal(["lean"], GameInput.Bindings.Where(b => b.Value.Contains("KeyY")).Select(b => b.Key));
        Assert.DoesNotContain(Controls.All.Concat(Controls.AllOfCrew).SelectMany(x => x.Rows).SelectMany(r => r.Keys), k => k.Action == "lean");
        foreach (var groups in (IEnumerable<ControlGroup>[])[Controls.All, Controls.AllOfCrew])
        {
            var rows = Controls.Integrated(groups).SelectMany(x => x.Rows).ToList();
            Assert.Equal(groups.Sum(x => x.Rows.Count) + 1, rows.Count);
            var at = rows.FindIndex(r => r.Keys[0].Action == "lean");
            Assert.Equal("view", rows[at - 1].Keys[0].Action);
        }
    }
}
