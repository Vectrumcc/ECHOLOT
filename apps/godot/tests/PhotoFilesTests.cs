using Echolot.Core.Ui;

namespace Echolot.Tests;

public sealed class PhotoFilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("echolot-test-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void APictureGoesToTheFirstFolder()
    {
        var path = PhotoFiles.Store([Path.Combine(_dir, "a", "ECHOLOT"), Path.Combine(_dir, "b")], "bild.png", [1, 2, 3]);
        Assert.Equal(Path.Combine(_dir, "a", "ECHOLOT", "bild.png"), path);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(path!));
        Assert.False(Directory.Exists(Path.Combine(_dir, "b")));
    }

    /// <summary>Android up to version 10 does not let an app write into the pictures of the player without a permission.</summary>
    [Fact]
    public void IfThatIsRefusedItGoesToTheNextOne()
    {
        var file = Path.Combine(_dir, "a");
        File.WriteAllText(file, "");
        var path = PhotoFiles.Store([Path.Combine(file, "ECHOLOT"), "", Path.Combine(_dir, "b")], "bild.png", [1]);
        Assert.Equal(Path.Combine(_dir, "b", "bild.png"), path);
        Assert.Null(PhotoFiles.Store([Path.Combine(file, "ECHOLOT")], "bild.png", [1]));
    }

    /// <summary>What the engine gives if it cannot pack the picture.</summary>
    [Fact]
    public void AnEmptyPictureIsNotStored()
    {
        Assert.Null(PhotoFiles.Store([_dir], "bild.png", []));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData("/storage/emulated/0/Pictures/ECHOLOT/bild.png", "Pictures/ECHOLOT/bild.png")]
    [InlineData("/home/lea/Bilder/ECHOLOT/bild.png", "/home/lea/Bilder/ECHOLOT/bild.png")]
    public void TheMessageNamesTheFolderAsAPhoneShowsIt(string path, string shown) => Assert.Equal(shown, PhotoFiles.Shown(path));
}
