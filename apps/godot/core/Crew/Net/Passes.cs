namespace Echolot.Core.Crew.Net;

/// <summary>
/// The passes of this player for relays on the internet: fetched when one is needed, then kept until an hour before it ends. Used by the
/// connections on the thread pool; the game never waits for it.
/// </summary>
/// <param name="fetch">Asks the login service for a new one. Ends in ms since 1970. May fail; then there is none for now.</param>
/// <param name="now">Clock in ms since 1970, by default that of the computer.</param>
public sealed class Passes(Func<CancellationToken, Task<(string Text, long Ends)>> fetch, Func<long>? now = null)
{
    private const long Early = 3600_000;

    private sealed record Kept(string Text, long Ends);

    private readonly Func<long> _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    /// <summary>One request at a time: whoever comes meanwhile gets its answer too.</summary>
    private readonly SemaphoreSlim _asking = new(1, 1);
    private Kept? _kept;

    /// <summary>Null = there is none now, for example because the login service does not answer. Throws nothing.</summary>
    public async Task<string?> Get(CancellationToken stop)
    {
        try
        {
            await _asking.WaitAsync(stop);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        try
        {
            if (Volatile.Read(ref _kept) is { } kept && _now() < kept.Ends - Early) return kept.Text;
            var (text, ends) = await fetch(stop);
            // It becomes a header: nothing may stand in it that would end one.
            if (text is null || text.Any(c => c is <= ' ' or > '~')) return null;
            Volatile.Write(ref _kept, new Kept(text, ends));
            return text;
        }
        catch (Exception)
        {
            // Whatever it was: the relay decides whether it goes without.
            return null;
        }
        finally
        {
            _asking.Release();
        }
    }

    /// <summary>A relay did not accept this one: the next <see cref="Get"/> fetches another.</summary>
    public void Refused(string pass)
    {
        if (Volatile.Read(ref _kept) is { } kept && kept.Text == pass) Interlocked.CompareExchange(ref _kept, null, kept);
    }
}
