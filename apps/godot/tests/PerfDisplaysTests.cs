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

    /// <summary>Only the median of the hidden frames at quality "niedrig" is compared with the limit, and the output says so in words.</summary>
    [Theory]
    [InlineData("niedrig", "hidden", 0.3, "within the limit of 0.50 ms")]
    [InlineData("niedrig", "hidden", 0.5, "within the limit of 0.50 ms")]
    [InlineData("niedrig", "hidden", 0.7, "above the limit of 0.50 ms")]
    [InlineData("niedrig", "hidden", 1.2, "far too much: above 1.00 ms another way is needed")]
    [InlineData("niedrig", "played", 1.2, null)]
    [InlineData("mittel", "hidden", 1.2, null)]
    public void TheLimit_IsNamedWhereItCounts(string quality, string kind, double more, string? words)
    {
        var c = new PerfDisplays(quality, "Moon on foot", kind);
        c.Add("classic", new PerfDisplays.Times(10, 13, 3, 8));
        Assert.Null(c.Verdict);
        c.Add("integrated", new PerfDisplays.Times(10 + more, 13, 3, 8));
        Assert.Equal(words, c.Verdict);
        if (words is not null) Assert.EndsWith(words, c.Line, StringComparison.Ordinal);
    }

    /// <summary>A computer that needs longer than 50 ms for a frame has no hidden frames that count: that is no result, and no good one.</summary>
    [Fact]
    public void WithoutFrames_NoLimitIsKept()
    {
        var c = new PerfDisplays("niedrig", "Moon on foot", "hidden");
        c.Add("classic", new PerfDisplays.Times(0, 0, 3, 170));
        c.Add("integrated", new PerfDisplays.Times(0, 0, 3, 170));
        Assert.Equal("no result: too slow to be measured like this", c.Verdict);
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
        Assert.Contains("0.50 ms", PerfDisplays.Notes[0], StringComparison.Ordinal);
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
