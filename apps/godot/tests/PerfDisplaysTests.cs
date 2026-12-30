using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>The option --displays of the measurement (game/Perf.cs), and the difference it prints.</summary>
public class PerfDisplaysTests
{
    [Theory]
    [InlineData]
    [InlineData("--perf", "--seconds", "20")]
    public void WithoutTheOption_NothingIsCompared(params string[] args) => Assert.Empty(PerfDisplays.Of(args));

    [Theory]
    [InlineData("classic,integrated", "classic", "integrated")]
    [InlineData("integrated,classic", "integrated", "classic")]
    [InlineData("integrated", "integrated")]
    public void Names_AreTakenInTheirOrder(string value, params string[] expected) => Assert.Equal(expected, PerfDisplays.Of(["--perf", "--displays", value, "--out", "x"]));

    [Theory]
    [InlineData("--displays")]
    [InlineData("--displays", "--seconds")]
    [InlineData("--displays", "holo")]
    [InlineData("--displays", "classic,")]
    [InlineData("--displays", "classic,classic")]
    public void Mistakes_AreNamed(params string[] args) => Assert.Contains("--displays", Assert.Throws<ArgumentException>(() => PerfDisplays.Of(args)).Message);

    [Fact]
    public void Difference_IsIntegratedMinusClassic()
    {
        var c = new PerfDisplays("niedrig", "Moon on foot", "played");
        c.Add("integrated", new PerfDisplays.Times(10.42, 14, 3.25, 8.1));
        Assert.Null(c.Difference);
        c.Add("classic", new PerfDisplays.Times(10, 13.5, 3.25, 8.3));
        Assert.Equal(0.42, c.Difference!.Value.Median, 9);
        Assert.Equal(0.5, c.Difference!.Value.P95, 9);
        Assert.Equal(-0.2, c.Difference!.Value.Gpu, 9);
        Assert.Equal("niedrig  Moon on foot       played  integrated - classic: median +0.42, 95 % +0.50, cpu 0.00, gpu -0.20 ms", c.Line);
    }

    [Fact]
    public void Difference_OfOneAloneIsNotThere()
    {
        var c = new PerfDisplays("mittel", "Triton ice", "hidden");
        c.Add("classic", new PerfDisplays.Times(10, 12, 3, 8));
        Assert.Null(c.Difference);
        Assert.Null(c.Line);
    }

    [Fact]
    public void Notes_ExplainBothWaysOfMeasuring()
    {
        Assert.Contains(PerfDisplays.Notes, n => n.StartsWith("hidden ", StringComparison.Ordinal));
        Assert.Contains(PerfDisplays.Notes, n => n.StartsWith("played ", StringComparison.Ordinal));
        Assert.All(PerfDisplays.Notes, n => Assert.InRange(n.Length, 1, 150));
    }

    /// <summary>Whoever measures may choose the quality: Perf takes the first of two equal options, so the usual one stands behind.</summary>
    [Fact]
    public void Script_LeavesTheQualityToWhoeverMeasures()
    {
        var line = File.ReadAllLines(Golden.PathOf("scripts", "portable", "measure.sh")).Single(l => l.StartsWith("./echolot", StringComparison.Ordinal));
        Assert.True(line.IndexOf("--quality mittel,niedrig", StringComparison.Ordinal) > line.IndexOf("\"$@\"", StringComparison.Ordinal));
    }
}
