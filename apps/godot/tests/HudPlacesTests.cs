using System.Text.Json;
using Echolot.Core;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;
using Echolot.Core.World;
using Echolot.Tests.Crew;
using static Echolot.Tests.Golden;

namespace Echolot.Tests;

/// <summary>Which display goes where: flat over the picture, on a display of the ship, on the glass or into the helmet.</summary>
[Collection("Language")]
public class HudPlacesTests : IDisposable
{
    private static readonly HudItem[] OnDisplays = [HudItem.Objective, HudItem.Notes, HudItem.Warnings, HudItem.Listener, HudItem.Trip, HudItem.Sample];
    private static readonly HudItem[] OnGlass = [HudItem.Subtitle, HudItem.Prompts, HudItem.Markers];
    private static readonly HudItem[] InHelmet = [HudItem.Suit, HudItem.SuitRight];

    public HudPlacesTests() => Loc.Lang = Lang.De;

    public void Dispose() => Loc.Lang = Lang.De;

    /// <summary>A pilot in the cockpit, everything switched on.</summary>
    private sealed class Seat
    {
        public readonly GameCore G = new(new MemoryStorage(), 1);
        public readonly Flight Flight;
        public readonly HudSources Sources = new() { Power = () => 1 };
        public readonly HudPlaces Places;
        public double Width = 1280, Height = 720;
        public double Sharp = 1;
        public bool Touch, Film;

        public Seat()
        {
            Flight = G.Add(new Flight(G));
            G.SetMode("flight");
            Flight.Cam = "cockpit";
            Places = new HudPlaces(G, Sources) { HasHelmet = true };
        }

        public HudPlace Of(HudItem item)
        {
            Places.Update(Width, Height, Sharp, Touch, Film);
            return Places.Of(item);
        }

        public void AllFlat(string why)
        {
            foreach (var item in Enum.GetValues<HudItem>()) Assert.True(Of(item) == HudPlace.Flat, $"{why}: {item} is {Places.Of(item)}");
        }
    }

    // ---------- The setting ----------

    [Fact]
    public void Displays_AreIntegratedAtFirst_AndOnlyClassicIsStored()
    {
        var storage = new MemoryStorage();
        var s = new Settings();
        Assert.False(s.ClassicDisplays);
        s.Store(storage);
        Assert.DoesNotContain("displays", storage.Get(Settings.Key));
        s.Displays = "classic";
        s.Store(storage);
        Assert.Contains("\"displays\":\"classic\"", storage.Get(Settings.Key));
        Assert.True(Settings.Load(storage).ClassicDisplays);
        storage.Set(Settings.Key, """{"displays":"hologram","fov":70}""");
        Assert.Equal(("integrated", 70.0), (Settings.Load(storage).Displays, Settings.Load(storage).Fov));
    }

    [Theory]
    [InlineData("de", "Integriert", "Klassisch")]
    [InlineData("en", "Integrated", "Classic")]
    public void Displays_HaveAGroupOfTheirOwnInTheMenu(string lang, string integrated, string classic)
    {
        Loc.Lang = Loc.Parse(lang, Lang.De);
        var s = new Settings();
        var told = 0;
        var row = Assert.IsType<ChoiceRow>(Assert.Single(SettingsPage.Displays(s, () => told++).Rows));
        Assert.Equal([integrated, classic], row.Options);
        Assert.Equal(0, row.Get());
        row.Set(1);
        Assert.Equal((true, 1, 1), (s.ClassicDisplays, row.Get(), told));
        row.Set(0);
        Assert.Equal((false, 0, 2), (s.ClassicDisplays, row.Get(), told));
    }

    // ---------- The displays in the picture ----------

    [Fact]
    public void Corners_AreThoseOfTheModel()
    {
        using var model = new GlbFile(File.ReadAllBytes(PathOf("game", "assets", "ship", "cockpit.glb")));
        for (var i = 0; i < CockpitPages.Count; i++)
        {
            var mesh = model.Mesh($"screen_{i}");
            var node = model.Root.GetProperty("nodes").EnumerateArray().Single(n => n.TryGetProperty("name", out var name) && name.GetString() == $"screen_{i}");
            var (at, size) = (node.V("translation"), node.GetProperty("scale")[0].GetDouble());
            // Their order is that of the corners of the page.
            (double U, double V)[] order = [(0, 0), (1, 0), (1, 1), (0, 1)];
            for (var c = 0; c < 4; c++)
            {
                var (found, corner) = (false, CabinView.Corners(i)[c]);
                for (var p = 0; p < mesh.Points; p++)
                {
                    if (Math.Abs(mesh.Uvs[p * 2] - order[c].U) > 1e-3 || Math.Abs(mesh.Uvs[p * 2 + 1] - order[c].V) > 1e-3) continue;
                    found = true;
                    var point = new DVec3(mesh.Positions[p * 3], mesh.Positions[p * 3 + 1], mesh.Positions[p * 3 + 2]) * size + at;
                    Assert.True((point - corner).Length < 2e-4, $"display {i}, corner {c}: {corner}, in the model {point}");
                }
                Assert.True(found, $"display {i}: the model has no corner {c}");
            }
        }
    }

    /// <summary>Places that were read off the recorded picture cockpit_moon (62°, 1280×720).</summary>
    [Fact]
    public void Displays_LieWhereTheRecordedPictureHasThem()
    {
        var view = new CabinView(1280, 720, 62, default);
        (int Display, double Left, double Top, double Right, double Bottom)[] seen =
            [(0, 331, 499, 522, 647), (1, 545, 499, 735, 647), (2, 973, 496, 1216, 685), (3, 758, 499, 949, 647), (4, 64, 496, 307, 685), (5, 959, 366, 1058, 423)];
        foreach (var (display, left, top, right, bottom) in seen)
        {
            double minX = 1e9, minY = 1e9, maxX = -1e9, maxY = -1e9;
            foreach (var corner in CabinView.Corners(display))
            {
                var p = view.Project(corner);
                (minX, minY, maxX, maxY) = (Math.Min(minX, p.X), Math.Min(minY, p.Y), Math.Max(maxX, p.X), Math.Max(maxY, p.Y));
            }
            Assert.InRange(minX, left - 1.5, left + 1.5);
            Assert.InRange(minY, top - 1.5, top + 1.5);
            Assert.InRange(maxX, right - 1.5, right + 1.5);
            Assert.InRange(maxY, bottom - 1.5, bottom + 1.5);
        }
    }

    [Theory]
    [InlineData(1280, 720, 62, "012345")]
    [InlineData(1920, 1080, 62, "012345")]
    [InlineData(1920, 1080, 90, "012345")]
    [InlineData(3440, 1440, 62, "012345")]
    [InlineData(1280, 720, 50, "0135")] // the outer ones leave the picture
    [InlineData(1920, 1080, 50, "0135")]
    [InlineData(1024, 768, 62, "0135")] // a narrow window does the same
    [InlineData(1280, 720, 90, "")] // in the picture, but too small to be read
    public void Displays_CountOnlyWhenTheyCanBeRead(double width, double height, double fov, string readable)
    {
        var view = new CabinView(width, height, fov, default);
        var ours = string.Concat(Enumerable.Range(0, CockpitPages.Count).Where(view.Readable));
        Assert.Equal(readable, ours);
    }

    [Fact]
    public void Share_IsThePartInsideThePicture()
    {
        Assert.Equal(1, new CabinView(1280, 720, 62, default).Share(4), 1e-9);
        var cut = new CabinView(1280, 720, 50, default).Share(4);
        Assert.InRange(cut, 0.2, 0.75);
        // Somebody whose eyes are in front of the displays has them behind.
        Assert.Equal(0, new CabinView(1280, 720, 62, new DVec3(0, 0, -2)).Share(1));
        // Far to the side nothing is left.
        Assert.Equal(0, new CabinView(1280, 720, 62, new DVec3(5, 0, 0)).Share(1));
    }

    // ---------- Who shows what ----------

    [Fact]
    public void InTheCockpit_ReadingsGoToTheDisplays_AndAnswersToTheGlass()
    {
        var seat = new Seat();
        foreach (var item in OnDisplays) Assert.Equal((item, HudPlace.Display), (item, seat.Of(item)));
        foreach (var item in OnGlass) Assert.Equal((item, HudPlace.Glass), (item, seat.Of(item)));
        foreach (var item in InHelmet) Assert.Equal((item, HudPlace.Flat), (item, seat.Of(item)));
        // During the cruise one sits there, too.
        seat.G.SetMode("cruise");
        Assert.Equal(HudPlace.Display, seat.Of(HudItem.Trip));
    }

    [Fact]
    public void EverythingIsFlat_WhereNobodySeesTheDisplays()
    {
        var seat = new Seat();
        seat.G.Settings.Displays = "classic";
        seat.AllFlat("classic");
        seat.G.Settings.Displays = "integrated";
        Assert.Equal(HudPlace.Display, seat.Of(HudItem.Objective));

        seat.Touch = true;
        seat.AllFlat("touchscreen");
        seat.Touch = false;

        seat.Flight.Cam = "chase";
        seat.AllFlat("outside");
        seat.Flight.Cam = "cockpit";

        seat.Sources.Power = () => 0.99;
        seat.AllFlat("still starting");
        seat.Sources.Power = null;
        seat.AllFlat("nobody knows whether there is power");
        seat.Sources.Power = () => 1;

        foreach (var mode in (string[])["menu", "dive"])
        {
            seat.G.SetMode(mode);
            seat.AllFlat(mode);
        }
        seat.G.SetMode("flight");
        Assert.Equal(HudPlace.Display, seat.Of(HudItem.Objective));
    }

    [Fact]
    public void ADisplayOutsideThePicture_LeavesItsContentsFlat()
    {
        var seat = new Seat();
        seat.G.Settings.Fov = 50;
        Assert.Equal((HudPlace.Flat, HudPlace.Flat), (seat.Of(HudItem.Objective), seat.Of(HudItem.Notes)));
        Assert.Equal((HudPlace.Display, HudPlace.Display), (seat.Of(HudItem.Warnings), seat.Of(HudItem.Trip)));
        Assert.Equal(HudPlace.Glass, seat.Of(HudItem.Subtitle));
        seat.G.Settings.Fov = 62;
        Assert.Equal(HudPlace.Display, seat.Of(HudItem.Objective));
    }

    /// <summary>With a crew the others fly on behind an open page, and their news go on there.</summary>
    [Fact]
    public void OverAnOpenMenu_NotesStayFlat()
    {
        var seat = new Seat();
        var ui = new PartBench.FakeUi();
        seat.G.Add(ui);
        Assert.Equal(HudPlace.Display, seat.Of(HudItem.Notes));
        ui.MenuOpen = true;
        Assert.Equal((HudPlace.Flat, HudPlace.Display), (seat.Of(HudItem.Notes), seat.Of(HudItem.Objective)));
    }

    [Fact]
    public void TurningTheHead_MovesNothing()
    {
        var seat = new Seat();
        Assert.Equal(HudPlace.Display, seat.Of(HudItem.Objective));
        var worked = seat.Places.Measured;
        for (var i = 0; i < 40; i++)
        {
            seat.Flight.Head.Yaw = i * 0.06;
            seat.G.View.Fov = 62 - i * 0.5;
            Assert.Equal(HudPlace.Display, seat.Of(HudItem.Objective));
        }
        Assert.Equal(worked, seat.Places.Measured);
        seat.Width = 1300;
        seat.Of(HudItem.Objective);
        Assert.Equal(worked + 1, seat.Places.Measured);
    }

    [Fact]
    public void Update_AllocatesNothing()
    {
        var seat = new Seat();
        for (var i = 0; i < 50; i++) seat.Of(HudItem.Objective);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            seat.Width = 1280 + i;
            seat.Of(HudItem.Objective);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // ---------- On foot ----------

    [Fact]
    public void OnFoot_OnlyTheSuitGoesIntoTheHelmet()
    {
        var seat = new Seat();
        var eva = seat.G.Add(new Eva(seat.G));
        seat.G.SetMode("eva");
        eva.View = "first";
        foreach (var item in Enum.GetValues<HudItem>()) Assert.Equal((item, InHelmet.Contains(item) ? HudPlace.Helmet : HudPlace.Flat), (item, seat.Of(item)));
        // The power of the ship has nothing to do with it.
        seat.Sources.Power = null;
        Assert.Equal(HudPlace.Helmet, seat.Of(HudItem.Suit));
        eva.View = "third";
        seat.AllFlat("from outside");
        eva.View = "first";
        seat.Touch = true;
        seat.AllFlat("touchscreen");
        seat.Touch = false;
        seat.G.Settings.Displays = "classic";
        seat.AllFlat("classic");
        seat.G.Settings.Displays = "integrated";
        seat.Places.HasHelmet = false;
        seat.AllFlat("no helmet to draw on");
    }

    // ---------- With a crew ----------

    [Fact]
    public void ASensorHead_HasNoCabin()
    {
        var seat = new Seat();
        var crew = new FakeCrew(seat.G, me: 1);
        crew[1].Station = Station.Belly;
        seat.Flight.Cam = "chase";
        Assert.True(crew.Heads.On);
        seat.AllFlat("at the head");
        // Even if somebody forgets to change the camera.
        seat.Flight.Cam = "cockpit";
        seat.AllFlat("at the head");
    }

    /// <summary>The folding seats are more than a metre behind the pilot: in a small window the letters are too small there.</summary>
    [Fact]
    public void ACompanion_IsAskedWithTheOwnEye()
    {
        var seat = new Seat();
        var crew = new FakeCrew(seat.G, me: 1);
        Assert.Equal(HudPlace.Flat, seat.Of(HudItem.Trip));
        (seat.Width, seat.Height) = (3840, 2160);
        crew.GiveSeat(2);
        // The first companion sits at the back on the right, or in the middle, and never sees everything.
        Assert.Contains(OnDisplays, item => seat.Of(item) == HudPlace.Flat);
        // In the pilot's seat even the small window is enough.
        (seat.Width, seat.Height) = (1280, 720);
        crew.GiveSeat(1);
        foreach (var item in OnDisplays) Assert.Equal(HudPlace.Display, seat.Of(item));
    }

    /// <summary>The pilot sits in front of the folding seats and hides a part of the displays from each of them.</summary>
    [Theory]
    [InlineData(0, "012345")]
    [InlineData(1, "25")] // at the back on the right
    [InlineData(2, "04")] // on the left
    [InlineData(3, "5")] // in the middle
    public void ThePilot_HidesDisplaysFromTheFoldingSeats(int place, string seen)
    {
        var view = new CabinView(3840, 2160, 62, CabinCrew.Seats[place].Eye) { Seat = place };
        Assert.Equal(seen, string.Concat(Enumerable.Range(0, CockpitPages.Count).Where(view.Readable)));
    }

    /// <summary>The displays are a part of the 3D picture: at a lower resolution of it their letters have fewer pixels than the window.</summary>
    [Fact]
    public void ALowResolution_MakesTheDisplaysUnreadable()
    {
        var seat = new Seat { Sharp = 0.75 }; // quality "niedrig"
        foreach (var item in OnDisplays) Assert.Equal(HudPlace.Display, seat.Of(item));
        seat.Sharp = 0.5;
        foreach (var item in OnDisplays) Assert.Equal(HudPlace.Flat, seat.Of(item));
        (seat.Width, seat.Height) = (2560, 1440);
        foreach (var item in OnDisplays) Assert.Equal(HudPlace.Display, seat.Of(item));
    }

    [Fact]
    public void FilmScenes_OnFootAreAsEver()
    {
        var seat = new Seat();
        seat.G.Add(new Eva(seat.G)).View = "first";
        seat.G.SetMode("eva");
        Assert.Equal(HudPlace.Helmet, seat.Of(HudItem.Suit));
        seat.Film = true;
        seat.AllFlat("a scene with black bars, on foot");
        seat.Film = false;
        Assert.Equal(HudPlace.Helmet, seat.Of(HudItem.SuitRight));
    }

    [Fact]
    public void FilmScenes_AreAsEver()
    {
        var seat = new Seat { Film = true };
        seat.AllFlat("black bars");
    }
}
