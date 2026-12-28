using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>Which part of a touchscreen belongs to what.</summary>
public class TouchPlanTests
{
    private static IEnumerable<(TouchPlan Plan, string Where)> All()
    {
        foreach (var (w, h, dpi) in new[] { (2400, 1080, 420), (1280, 720, 320), (1600, 720, 280), (3120, 1440, 560), (2560, 1600, 320), (2048, 1536, 264) })
        foreach (var hole in new[] { Cutout.None, Cutout.Left, Cutout.Right })
        foreach (var left in new[] { false, true })
        foreach (var size in new[] { Settings.SmallestTouch, 1, Settings.LargestTouch })
            yield return (TouchPlan.Of(w, h, ScreenShape.Bench(w, h, dpi, hole), size, left), $"{w}x{h}@{dpi} hole {hole} lefthanded {left} size {size}");
    }

    [Fact]
    public void Zones_LieInTheSafeAreaAndBesideEachOther()
    {
        foreach (var (p, where) in All())
        {
            var zones = new (string Name, Zone Zone)[] { ("goal", p.Goal), ("strip", p.Strip), ("corner", p.Corner), ("side", p.Side), ("buttons", p.Buttons), ("actions", p.Actions), ("subtitle", p.Subtitle), ("rest", p.StickRest), ("aid", p.Aid) };
            for (var i = 0; i < zones.Length; i++)
            {
                var (name, a) = zones[i];
                Assert.True(a.W > 0 && a.H > 0 && p.Safe.Holds(a), $"{where}: {name} {a} is not inside {p.Safe}");
                for (var k = 0; k < i; k++) Assert.False(a.Meets(zones[k].Zone), $"{where}: {name} {a} lies over {zones[k].Name} {zones[k].Zone}");
            }
            var crew = p.ForCrew();
            foreach (var (name, zone) in zones) if (name != "aid") Assert.False(zone.Meets(crew.Aid) || zone.Meets(p.Calls), $"{where}: with a crew {name} lies over calls or aid");
            Assert.True(p.Safe.Holds(p.Calls) && !crew.Aid.Meets(p.Calls) && crew.Aid.W >= 130 * p.Dp, $"{where}: aid with a crew {crew.Aid}, calls {p.Calls}");
            // The crosshair is 26 dp wide.
            var middle = new Zone(p.Width / 2 - 20 * p.Dp, p.Height / 2 - 20 * p.Dp, 40 * p.Dp, 40 * p.Dp);
            foreach (var (name, zone) in zones) Assert.False(zone.Meets(middle), $"{where}: {name} covers the middle");
        }
    }

    [Fact]
    public void Zones_AreLargeEnough()
    {
        foreach (var (p, where) in All())
        {
            Assert.True(p.Buttons.W >= 2 * p.Button + p.Gap && p.Buttons.H >= 2 * p.Button + p.Gap, $"{where}: buttons {p.Buttons}, one is {p.Button}");
            Assert.True(p.Button >= 48 * p.Dp, where);
            Assert.True(p.Actions.H >= 48 * p.Dp && p.Actions.W >= 200 * p.Dp, $"{where}: actions {p.Actions}");
            Assert.True(p.StickRest.W >= 104 * p.Dp && p.Calls.W >= 104 * p.Dp && p.Calls.H >= 48 * p.Dp, where);
            Assert.True(p.Corner.W >= 104 * p.Dp && p.Corner.H >= 48 * p.Dp, $"{where}: corner {p.Corner}");
            Assert.True(p.Subtitle.W >= 200 * p.Dp && p.Subtitle.H >= 72 * p.Dp, $"{where}: subtitle {p.Subtitle.W / p.Dp} x {p.Subtitle.H / p.Dp} dp");
            Assert.True(p.Strip.W >= 180 * p.Dp, $"{where}: strip {p.Strip.W / p.Dp} dp");
            Assert.True(p.Aid.H >= 48 * p.Dp && p.Aid.W >= 200 * p.Dp, $"{where}: aid {p.Aid.W / p.Dp} x {p.Aid.H / p.Dp} dp");
            Assert.True(p.Side.H >= 48 * p.Dp && p.Side.W >= 160 * p.Dp, $"{where}: side {p.Side.W / p.Dp} x {p.Side.H / p.Dp} dp");
        }
    }

    /// <summary>On a tablet the middle is out of reach: what can be done here lies beside the buttons of the thumb.</summary>
    [Fact]
    public void Zones_ActionsAreWithinReach()
    {
        foreach (var (p, where) in All())
        {
            var edge = p.LeftHanded ? p.Actions.X : p.Width - p.Actions.Right;
            // In dp from the edge of the glass: where the closest button with words begins or, on a phone, where the middle one ends.
            var far = (p.ActionsAside ? edge + 96 * p.Dp : p.Width / 2 + 48 * p.Dp) / p.Dp;
            Assert.True(far <= 510, $"{where}: {far} dp");
            Assert.Equal(p.Width / p.Dp > 1000, p.ActionsAside);
            if (p.ActionsAside) Assert.True(p.LeftHanded ? p.Actions.X > p.Buttons.Right : p.Actions.Right < p.Buttons.X, where);
        }
    }

    /// <summary>The thumb that steers lands anywhere on its half; everything else moves the view.</summary>
    [Fact]
    public void Zones_BelongToTheHands()
    {
        var shape = ScreenShape.Bench(2400, 1080, 420, Cutout.Left);
        TouchPlan right = TouchPlan.Of(2400, 1080, shape, 1, false), left = TouchPlan.Of(2400, 1080, shape, 1, true);
        Assert.True(right.Stick.X < 1200 && right.Buttons.X > 1200);
        Assert.True(left.Stick.X + left.Stick.W > 1200 && left.Buttons.X < 1200);
        Assert.True(right.Stick.Holds(right.StickRest) && left.Stick.Holds(left.StickRest));
        // What is read stays where it is.
        Assert.Equal(right.Goal, left.Goal);
        Assert.Equal(right.Corner, left.Corner);
        Assert.Equal(default, TouchPlan.Of(1280, 720, ScreenShape.None, 1, false));
    }

    [Fact]
    public void Names_ExistForEveryActionInBothLanguages()
    {
        var before = Loc.Lang;
        try
        {
            foreach (var lang in new[] { Lang.De, Lang.En })
            {
                Loc.Lang = lang;
                foreach (var action in GameInput.Bindings.Keys)
                foreach (var mode in new[] { "flight", "eva", "dive" })
                {
                    var name = TouchNames.Of(action, mode);
                    Assert.InRange(name.Length, 2, 14);
                }
                Assert.NotEqual(TouchNames.Of("up", "flight"), TouchNames.Of("up", "eva"));
                Assert.NotEqual(TouchNames.Of("rollRight", "flight"), TouchNames.Of("rollRight", "dive"));
            }
        }
        finally
        {
            Loc.Lang = before;
        }
    }

    [Fact]
    public void Settings_OfTouchAreKeptAndDoNotShowOnAComputer()
    {
        var storage = new MemoryStorage();
        var s = new Settings();
        s.Store(storage);
        Assert.DoesNotContain("touch", storage.Get(Settings.Key)!);
        (s.TouchSize, s.TouchStrength, s.TouchSensitivity, s.LeftHanded, s.Vibration, s.FirstSteps) = (1.2, 0.4, 1.7, true, false, false);
        s.TouchLearned.Add("stick");
        s.Store(storage);
        var again = Settings.Load(storage);
        Assert.Equal((1.2, 0.4, 1.7, true, false, false), (again.TouchSize, again.TouchStrength, again.TouchSensitivity, again.LeftHanded, again.Vibration, again.FirstSteps));
        Assert.Equal(["stick"], again.TouchLearned);
        storage.Set(Settings.Key, """{"touch":{"size":99,"strength":"x","learned":[1,"scan",null]}}""");
        again = Settings.Load(storage);
        Assert.Equal((1, 1), (again.TouchSize, again.TouchSensitivity));
        Assert.Equal(["scan"], again.TouchLearned);
        storage.Set(Settings.Key, """{"touch":7}""");
        Assert.Equal(1, Settings.Load(storage).TouchSize);
    }
}
