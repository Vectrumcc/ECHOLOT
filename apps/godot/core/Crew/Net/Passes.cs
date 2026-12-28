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
    /// <summary>For one request, in ms, if the service takes it and then says nothing.</summary>
    private const int Longest = 15_000;

    private sealed record Kept(string Text, long Ends);

    private readonly Func<long> _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    private readonly Lock _gate = new();
    /// <summary>One request at a time: whoever comes meanwhile waits for it too.</summary>
    private Task? _asking;
    private Kept? _kept;

    /// <summary>Null = there is none now, for example because the login service does not answer. Throws nothing.</summary>
    /// <param name="stop">Nobody waits any longer. The request goes on, so that the next one who comes finds the pass.</param>
    public async Task<string?> Get(CancellationToken stop)
    {
        if (stop.IsCancellationRequested) return null;
        if (Valid(Early) is { } good) return good;
        Task asking;
        lock (_gate)
        {
            if (_asking is not { IsCompleted: false }) _asking = Task.Run(Ask, CancellationToken.None);
            asking = _asking;
        }
        await asking.WaitAsync(stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        // In its last hour the old one is still better than none.
        return Valid(0);
    }

    private string? Valid(long early) => Volatile.Read(ref _kept) is { } kept && _now() < kept.Ends - early ? kept.Text : null;

    private async Task Ask()
    {
        using var limit = new CancellationTokenSource(Longest);
        try
        {
            var (text, ends) = await fetch(limit.Token).WaitAsync(limit.Token);
            // It becomes a header: nothing may stand in it that would end one.
            if (!string.IsNullOrEmpty(text) && !text.Any(c => c is <= ' ' or > '~')) Volatile.Write(ref _kept, new Kept(text, ends));
        }
        catch (Exception)
        {
            // Whatever it was: the relay decides whether it goes without.
        }
    }

    /// <summary>A relay did not accept this one: the next <see cref="Get"/> fetches another.</summary>
    public void Refused(string pass)
    {
        if (Volatile.Read(ref _kept) is { } kept && kept.Text == pass) Interlocked.CompareExchange(ref _kept, null, kept);
    }
}
