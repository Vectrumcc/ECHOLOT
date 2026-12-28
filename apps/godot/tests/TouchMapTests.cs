using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;
using Echolot.Core.World;

namespace Echolot.Tests;

/// <summary>The map under fingers, in the room that the smallest phone leaves for the picture.</summary>
public class TouchMapTests
{
    /// <summary>Notes where the names are.</summary>
    private sealed class Paper : IMapCanvas
    {
        public List<(string Text, double Left, double Right, double Y)> Texts { get; } = [];
        public Dictionary<string, (double X, double Y)> Bodies { get; } = [];
        public double Alpha { set { } }
        public double Width(string text, double size, bool medium) => text.Length * size * 0.5;
        public void Ring(ReadOnlySpan<MapPoint> points) { }
        public void Dot(double x, double y) { }
        public void Orbit(ReadOnlySpan<MapPoint> points, bool chosen, double alpha) { }
        public void Course(in MapPoint from, in MapPoint bend, in MapPoint to, double phase) { }
        public void Sun(double x, double y, double r) => Bodies["sun"] = (x, y);
        public void Body(string id, double x, double y, double half) => Bodies[id] = (x, y);
        public void Choice(double x, double y, double r) { }
        public void Label(string text, double x, double y, double size, double align, double width, MapInk ink) => Texts.Add((text, x - width * align, x - width * align + width, y));
        public void Post(double x, double y) { }
        public void Wish(string name, string color, double x, double y, double width, double? line) { }
        public void Ship(double x, double y) { }
    }

    private static readonly Zone Room = new(20, 60, 330, 220);
    private const double Rem = 13, Reach = 26;

    private static (SystemMap Map, Func<Paper> Look) Open()
    {
        var map = new SystemMap(new GameCore(new MemoryStorage(), 1), new MapSources());
        return (map, () =>
        {
            for (var i = 0; i < 60; i++) map.Tick(0.05, Room, Rem, Reach);
            var paper = new Paper();
            map.Draw(paper);
            return paper;
        });
    }

    [Fact]
    public void EveryBodyCanBeTapped()
    {
        var (map, look) = Open();
        foreach (var level in (string[])["sun", "jupiter", "saturn", "uranus", "neptune", "earth"])
        {
            map.Go(level);
            var ids = look().Bodies.Keys.ToArray();
            Assert.True(ids.Length > 1);
            foreach (var id in ids)
            {
                map.Pick(ids.First(i => i != id));
                var at = look().Bodies[id];
                Assert.True(Room.Holds(at.X, at.Y), $"{level}: {id} lies outside of the picture at {at}");
                Assert.True(map.Tap(at.X, at.Y));
                Assert.Equal((level, id), (map.LevelId, map.Selected));
                // A thumb does not meet the middle.
                map.Pick(ids.First(i => i != id));
                look();
                map.Tap(at.X + 2, at.Y - 2);
                Assert.Equal(id, map.Selected);
            }
        }
    }

    [Fact]
    public void SecondTapShowsTheMoons()
    {
        var (map, look) = Open();
        var saturn = look().Bodies["saturn"];
        map.Tap(saturn.X, saturn.Y);
        Assert.Equal(("sun", "saturn", true), (map.LevelId, map.Selected, map.CanEnter));
        saturn = look().Bodies["saturn"];
        map.Tap(saturn.X, saturn.Y);
        Assert.Equal(("saturn", false), (map.LevelId, map.CanEnter));
        var venus = Open();
        var at = venus.Look().Bodies["venus"];
        venus.Map.Tap(at.X, at.Y);
        venus.Map.Tap(at.X, at.Y);
        Assert.Equal(("sun", "venus"), (venus.Map.LevelId, venus.Map.Selected));
        Assert.False(venus.Map.Tap(Room.X + 1, Room.Bottom - 1));
    }

    [Fact]
    public void WhatIsBetweenTwoFingersStaysThere()
    {
        var (map, look) = Open();
        var mars = look().Bodies["mars"];
        for (var i = 0; i < 10; i++) Assert.False(map.Pinch(1.1, mars.X, mars.Y, 0, 0));
        var near = look().Bodies["mars"];
        Assert.Equal(mars.X, near.X, 0.5);
        Assert.Equal(mars.Y, near.Y, 0.5);
        Assert.Equal(Math.Pow(1.1, 10), map.Zoom, 1e-6);
        // Both fingers move the picture, but not out of sight.
        map.Pinch(1, mars.X + 10, mars.Y, 10, 0);
        Assert.Equal(mars.X + 10, look().Bodies["mars"].X, 0.5);
        for (var i = 0; i < 100; i++) map.Pinch(1, 300, 100, 50, 0);
        Assert.True(look().Bodies["sun"].X < Room.Right + Room.W * 2);
        // All the way back it stands as before.
        for (var i = 0; i < 20; i++) map.Pinch(0.8, 100, 100, 0, 0);
        Assert.Equal(1, map.Zoom);
        Assert.Equal(mars.X, look().Bodies["mars"].X, 0.5);
    }

    [Fact]
    public void FingersLeadIntoASystemOfMoonsAndBack()
    {
        var (map, look) = Open();
        var jupiter = look().Bodies["jupiter"];
        var steps = 0;
        while (!map.Pinch(1.1, jupiter.X, jupiter.Y, 0, 0)) Assert.True(++steps < 30);
        Assert.Equal(("jupiter", "jupiter", 1.0), (map.LevelId, map.Selected, map.Zoom));
        look();
        steps = 0;
        while (!map.Pinch(0.95, 180, 160, 0, 0)) Assert.True(++steps < 30);
        Assert.Equal("sun", map.LevelId);
        // Where nothing has moons it only comes closer.
        var venus = look().Bodies["venus"];
        for (var i = 0; i < 40; i++) Assert.False(map.Pinch(1.1, venus.X, venus.Y, 0, 0));
        Assert.Equal(9, map.Zoom);
    }

    [Fact]
    public void NamesStayInThePictureAndApart()
    {
        var (map, look) = Open();
        foreach (var level in (string[])["sun", "jupiter", "saturn", "uranus"])
        {
            map.Go(level);
            foreach (var id in look().Bodies.Keys.ToArray())
            {
                map.Pick(id);
                var texts = look().Texts;
                Assert.Contains(texts, t => t.Text == Bodies.Get(id).Name);
                foreach (var t in texts.Where(t => t.Text != "Kormoran" && !t.Text.EndsWith(" AE", StringComparison.Ordinal))) Assert.True(t.Left >= Room.X - 3 && t.Right <= Room.Right + 3, $"{level}: {t} is not in {Room}");
                var far = texts.Where(t => t.Text.EndsWith(" AE", StringComparison.Ordinal)).ToList();
                Assert.True(level != "sun" || far.Any(t => t.Text == "30 AE"));
                for (var i = 1; i < far.Count; i++) Assert.True(Math.Abs(far[i].Y - far[i - 1].Y) >= Rem * 1.2, $"{far[i]} on {far[i - 1]}");
            }
        }
    }
}
