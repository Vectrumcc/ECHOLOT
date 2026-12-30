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
        var c = new PerfDisplays("niedrig", "Moon on foot");
        c.Add("integrated", 10.42, 8.1);
        Assert.Null(c.Difference);
        c.Add("classic", 10, 8.3);
        Assert.Equal(0.42, c.Difference!.Value.Frame, 9);
        Assert.Equal(-0.2, c.Difference!.Value.Gpu, 9);
        Assert.Equal("niedrig  Moon on foot       integrated - classic: median +0.42 ms, gpu -0.20 ms", c.Line);
    }

    [Fact]
    public void Difference_OfOneAloneIsNotThere()
    {
        var c = new PerfDisplays("mittel", "Triton ice");
        c.Add("classic", 10, 8);
        Assert.Null(c.Difference);
        Assert.Null(c.Line);
    }
}
