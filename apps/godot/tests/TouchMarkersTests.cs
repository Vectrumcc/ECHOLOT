using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>Markers at the edge of a touchscreen never lie under the thumbs, on a display or on each other.</summary>
public class TouchMarkersTests
{
    private const double Width = 1280, Height = 720, Rem = 26;

    private static (Markers Markers, List<Area> Taken) Phone(int count, Func<int, DVec3> at)
    {
        var g = new GameCore(new MemoryStorage(), 1);
        var markers = new Markers(g, new HudSources()) { Taken = [], Frame = new Area(-560, 640, -360, 312) };
        g.View.Pos = default;
        g.View.Quat = DQuat.Identity;
        g.View.Fov = 60;
        for (var i = 0; i < count; i++)
        {
            var place = at(i);
            markers.Set($"m{i}", new MarkerDef(() => place, $"Station {i}", i == 0 ? "goal" : "ship"));
        }
        return (markers, markers.Taken);
    }

    private static Area Label(MarkerView v)
    {
        double w = Rem * (0.6 + Math.Max(v.Name.Length * 0.54, v.Distance.Text.Length * 0.56)), x = v.X - Width / 2, y = v.Y - Height / 2;
        return v.Edge switch
        {
            MarkerEdge.Right => new Area(x - w - 1.2 * Rem, x + 0.5 * Rem, y - 1.1 * Rem, y + 1.1 * Rem),
            MarkerEdge.Left => new Area(x - 0.5 * Rem, x + w + 1.2 * Rem, y - 1.1 * Rem, y + 1.1 * Rem),
            MarkerEdge.Top => new Area(x - w / 2, x + w / 2, y - 0.5 * Rem, y + 3.3 * Rem),
            _ => new Area(x - w / 2, x + w / 2, y - 3.3 * Rem, y + 0.5 * Rem),
        };
    }

    [Fact]
    public void EdgeMarkers_AvoidWhatIsTaken()
    {
        for (var turn = 0; turn < 24; turn++)
        {
            var angle = turn * Math.PI / 12;
            var (markers, taken) = Phone(1, _ => new DVec3(500 * Math.Cos(angle), 500 * Math.Sin(angle), 20));
            // As on the small phone: goal, strip, corner, Listener, buttons, stick, subtitle.
            taken.AddRange([new(-544, -112, -344, -130), new(-96, 400, -344, -248), new(416, 624, -344, -248), new(300, 624, -232, -100), new(268, 624, -60, 296), new(-544, -328, 80, 296), new(-312, 252, 152, 296)]);
            for (var i = 0; i < 60; i++) markers.Update(Width, Height, Rem, false);
            var v = Assert.Single(markers.Views);
            Assert.NotEqual(MarkerEdge.None, v.Edge);
            var label = Label(v);
            Assert.True(label.Left >= -562 && label.Right <= 642 && label.Top >= -362 && label.Bottom <= 314, $"{turn}: {label} is outside");
            foreach (var t in taken) Assert.False(label.Meets(t), $"{turn}: {v.Edge} {label} lies over {t}");
            Assert.Equal(MathX.WrapPi(-angle), MathX.WrapPi(v.Turn), 6);
        }
    }

    [Fact]
    public void EdgeMarkers_StandWhereTheyBelongWhenNothingIsInTheWay()
    {
        var (markers, _) = Phone(1, _ => new DVec3(500, 0, -10));
        markers.Update(Width, Height, Rem, false);
        var v = Assert.Single(markers.Views);
        Assert.Equal(MarkerEdge.Right, v.Edge);
        Assert.InRange(v.Y, Height / 2 - 40, Height / 2 + 10);
        Assert.InRange(v.X, 1230, 1280);
    }

    [Fact]
    public void EdgeMarkers_DoNotLieOnEachOther()
    {
        var (markers, _) = Phone(4, i => new DVec3(500, i, 10));
        for (var i = 0; i < 60; i++) markers.Update(Width, Height, Rem, false);
        var labels = markers.Views.Select(Label).ToList();
        for (var i = 0; i < labels.Count; i++) for (var k = 0; k < i; k++) Assert.False(labels[i].Meets(labels[k]), $"{i} lies over {k}: {labels[i]} {labels[k]}");
    }

    [Fact]
    public void Labels_InThePictureGiveWay()
    {
        var (markers, taken) = Phone(1, _ => new DVec3(0, 0, -100));
        markers.Update(Width, Height, Rem, false);
        Assert.False(markers.Views[0].Quiet);
        taken.Add(new Area(-50, 50, -200, -80));
        markers.Update(Width, Height, Rem, false);
        Assert.True(markers.Views[0].Quiet && markers.Views[0].Edge == MarkerEdge.None);
    }
}
