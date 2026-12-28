using Echolot.Core.World;

namespace Echolot.Tests;

public class Ktx2Tests
{
    private static readonly string Maps = Path.GetFullPath(Path.Combine(Folder(), "../../web/public/assets/bodies/earth"));

    private static string Folder([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetDirectoryName(here)!;

    [Fact]
    public void CloudsHaveOneChannel_AndOnlyItsKindChanges()
    {
        var before = File.ReadAllBytes(Path.Combine(Maps, "clouds.ktx2"));
        var after = before.ToArray();
        Assert.True(Ktx2.GreyAsColour(after));
        Assert.Single(Enumerable.Range(0, before.Length), i => before[i] != after[i]);
        Assert.False(Ktx2.GreyAsColour(after));
    }

    [Fact]
    public void MapsWithColoursStay()
    {
        var day = File.ReadAllBytes(Path.Combine(Maps, "day.ktx2"));
        var after = day.ToArray();
        Assert.False(Ktx2.GreyAsColour(after));
        Assert.Equal(day, after);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    [InlineData(60)]
    public void FilesThatAreTooShortStay(int length) => Assert.False(Ktx2.GreyAsColour(new byte[length]));
}
