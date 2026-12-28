using System.Text.Json;
using System.Text.Json.Nodes;
using Echolot.Core.Story;

namespace Echolot.Core.Account;

/// <summary>Who is signed in on this computer. Only the user of the computer may read the file: whoever has the token is signed in.</summary>
internal sealed class SessionFile(string folder, Uri service)
{
    public const string Name = "echolot.account.v1.json";
    private const UnixFileMode Mine = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private string At => Path.Combine(folder, Name);

    /// <summary>Null = nobody. A damaged file, or one of another service, counts as none.</summary>
    public SignedIn? Load()
    {
        try
        {
            if (!File.Exists(At)) return null;
            if (JsonNode.Parse(File.ReadAllText(At), documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) is not JsonObject o) return null;
            return o["service"].Text() == service.ToString() ? LoginApi.SignedInFrom(o["token"].Text(), o["account"].Text(), o["email"].Text()) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Throws IOException or UnauthorizedAccessException.</summary>
    public void Store(SignedIn who)
    {
        Directory.CreateDirectory(folder);
        var text = new JsonObject { ["service"] = service.ToString(), ["token"] = who.Token, ["account"] = who.Account.ToString(), ["email"] = who.Email }.ToJsonString();
        var temporary = At + ".tmp";
        // An older one may have other rights, and those would stay.
        File.Delete(temporary);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = Mine;
        using (var stream = new FileStream(temporary, options))
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, At, overwrite: true);
    }

    public void Delete() => File.Delete(At);
}
