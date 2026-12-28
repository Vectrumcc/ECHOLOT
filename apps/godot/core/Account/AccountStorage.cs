using Echolot.Core.Crew;

namespace Echolot.Core.Account;

/// <summary>
/// What the game stores. Its saves belong to the account and are uploaded beside the game; settings, language, relay and the key for the
/// seat stay with the computer. Story and crew notice nothing of it.
/// </summary>
internal sealed class AccountStorage(PlayerAccount account, IStorage computer) : IStorage
{
    /// <summary>With this one <see cref="CoopSaves"/> tries whether anything can be stored. Here the upload works even with a full disk.</summary>
    private static bool Trial(string key) => key.StartsWith(CoopSaves.NewestKey, StringComparison.Ordinal);

    public string? Get(string key) => SaveSlots.Of(key) is { } slot ? account.Read(slot) : Trial(key) ? null : computer.Get(key);

    public void Set(string key, string value)
    {
        if (SaveSlots.Of(key) is { } slot) account.Write(slot, value);
        else if (!Trial(key)) computer.Set(key, value);
    }

    public void Remove(string key)
    {
        if (SaveSlots.Of(key) is { } slot) account.Write(slot, null);
        else if (!Trial(key)) computer.Remove(key);
    }
}
