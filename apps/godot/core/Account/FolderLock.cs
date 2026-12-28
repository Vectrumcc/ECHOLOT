namespace Echolot.Core.Account;

/// <summary>
/// Only one running game at a time uses the account of a folder: two of them would overwrite each other's saves without noticing. A file
/// that the program holds open. The system lets go of it when the program ends, however that happens, so nothing is left after a crash.
/// </summary>
internal sealed class FolderLock(string folder) : IDisposable
{
    public const string Name = "echolot.running";

    /// <summary>ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION.</summary>
    private const int InUse = unchecked((int)0x80070020), Locked = unchecked((int)0x80070021);
    /// <summary>EWOULDBLOCK of Linux and of macOS: there the system's own number stands in the exception.</summary>
    private const int WouldBlock = 11, WouldBlockMac = 35;

    private readonly Lock _gate = new();
    private FileStream? _file;

    /// <returns>False = another game holds it.</returns>
    /// <exception cref="IOException">There can be no such file here. So nobody else has one either.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public bool Take()
    {
        lock (_gate)
        {
            if (_file is not null) return true;
            Directory.CreateDirectory(folder);
            try
            {
                _file = new FileStream(Path.Combine(folder, Name), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
                return true;
            }
            catch (IOException e) when (OperatingSystem.IsWindows() ? e.HResult is InUse or Locked : e.HResult is WouldBlock or WouldBlockMac)
            {
                return false;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _file?.Dispose();
            _file = null;
        }
    }
}
