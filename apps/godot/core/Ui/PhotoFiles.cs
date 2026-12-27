namespace Echolot.Core.Ui;

/// <summary>Where the pictures of the photo mode go.</summary>
public static class PhotoFiles
{
    /// <summary>The memory a phone shows to its owner, without the part nobody knows.</summary>
    private const string Shared = "/storage/emulated/0/";

    /// <summary>Writes the picture into the first folder that takes it and returns its path, or null.</summary>
    /// <param name="png">Empty if the engine could not pack the picture.</param>
    public static string? Store(IReadOnlyList<string> folders, string name, byte[] png)
    {
        if (png.Length == 0) return null;
        foreach (var folder in folders)
        {
            if (folder.Length == 0) continue;
            var path = Path.Combine(folder, name);
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(path, png);
                return path;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The next folder.
            }
        }
        return null;
    }

    public static string Shown(string path) => path.StartsWith(Shared, StringComparison.Ordinal) ? path[Shared.Length..] : path;
}
