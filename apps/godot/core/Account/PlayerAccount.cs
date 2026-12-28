using System.Net.Http;
using System.Net.Sockets;
using Echolot.Core.Crew.Net;

namespace Echolot.Core.Account;

/// <summary>What a <see cref="PlayerAccount"/> is made of. Tests replace the clocks and the way to the service.</summary>
public sealed record AccountOptions
{
    /// <summary>Folder of the game for everything it stores.</summary>
    public required string Folder { get; init; }
    public Uri Service { get; init; } = new(LoginApi.BuiltIn);
    public HttpMessageHandler? Handler { get; init; }
    /// <summary>Clock of this computer in ms since 1970. It may be wrong.</summary>
    public Func<long> Wall { get; init; } = static () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    /// <summary>ms that only ever go on.</summary>
    public Func<long> Ticks { get; init; } = static () => Environment.TickCount64;
    /// <summary>Something went wrong that nobody has to do anything about. Called on any thread.</summary>
    public Action<string, Exception?> Warn { get; init; } = static (_, _) => { };
}

/// <summary>
/// The account of the player: signing in, whose turn it is, and keeping the saves the same here and on the service. One object for the
/// whole time the program runs.
/// </summary>
/// <remarks>
/// All requests are made by one thread, <see cref="Run"/>, one after the other. Between it and the game lie the properties of
/// <see cref="IAccount"/>, the wishes and the <see cref="LocalSaves"/>. <see cref="Step"/> does what is due and says when it wants to be
/// called again, so tests can play through hours without waiting.
/// </remarks>
public sealed class PlayerAccount : IAccount, IDisposable
{
    /// <summary>"I am still here", uploads of one slot, and how long the game may take to save for another computer, all in ms.</summary>
    private const int AskEvery = 3000, UploadEvery = 5000, SaveWithin = 3000;
    /// <summary>Pauses after a lost connection, waiting for the turn, tries at the start.</summary>
    private const int FirstPause = 1000, LongestPause = 30000, ClaimEvery = 500, LongestClaim = 30000, Tries = 3;
    private const int SignInWithin = 10 * 60 * 1000;
    /// <summary>While somebody plays, the clock is looked at so often; if it is further ahead than this, the computer slept.</summary>
    private const int LookEvery = 10000, Slept = 30000;
    /// <summary>For taking back the question for the turn when the program ends, in ms.</summary>
    private const int WithdrawWithin = 1000;
    private const int Idle = int.MaxValue;

    private readonly AccountOptions _options;
    private readonly LoginApi _api;
    private readonly SessionFile _file;
    private readonly FolderLock _lock;
    private readonly AutoResetEvent _signal = new(false);
    /// <summary>The program ends: the first questions of a start are given up.</summary>
    private readonly CancellationTokenSource _closing = new();
    private volatile bool _stop;

    // Between the two threads, guarded by _gate.
    private readonly Lock _gate = new();
    private readonly Queue<Wish> _wishes = [];
    private Stand _stand = Stand.Looking;
    private Hint _hint;
    private int _version;
    private string _email = "", _link = "";
    private LocalSaves? _saves;
    /// <summary>From the clock of this computer to that of the service. Null = not known yet.</summary>
    private long? _offset;
    /// <summary>When the service last confirmed the turn, once it is lost. Whoever saves after that has not played later than this.</summary>
    private long? _playedUntil;
    /// <summary>The clock of this computer when the program last looked at it.</summary>
    private long _awake;
    /// <summary>
    /// The computer slept, and this is when it was last awake. Until the service has confirmed the turn again, nobody knows whether
    /// somebody has played elsewhere meanwhile: what is saved until then does not count as played later than this.
    /// </summary>
    private long? _asleepSince;

    // Only the thread of the account.
    private SignInListener? _listener;
    private Guid _turn;
    private int _tries, _pause;
    private long _began, _askAt, _goOnAt, _saveUntil;
    private bool _named;
    private readonly long[] _uploadAt = new long[SaveSlots.All.Count];
    /// <summary>Versions the service does not take, for example because they are too large: only a new state is tried again.</summary>
    private readonly Guid?[] _refused = new Guid?[SaveSlots.All.Count];
    /// <summary>Versions on whose upload no answer came. The service may have them all the same.</summary>
    private readonly Guid?[] _unanswered = new Guid?[SaveSlots.All.Count];
    /// <summary>Why the game has to stop: another computer asks for the turn, has it already, or the session has ended.</summary>
    private Failure? _lost;
    private long _confirmed;

    public PlayerAccount(AccountOptions options)
    {
        _options = options;
        _api = new LoginApi(options.Service, options.Handler);
        _file = new SessionFile(options.Folder, options.Service);
        _lock = new FolderLock(options.Folder);
        Passes = new Passes(Pass, () => Now);
        Storage = new AccountStorage(this, new FileStorage(options.Folder));
    }

    /// <summary>For relays on the internet.</summary>
    public Passes Passes { get; }

    /// <summary>What the game stores: saves go to the account, everything else stays with the computer.</summary>
    public IStorage Storage { get; }

    public Stand Stand
    {
        get
        {
            lock (_gate) return _stand;
        }
    }

    public Hint Hint
    {
        get
        {
            lock (_gate) return _hint;
        }
    }

    public int Version => Volatile.Read(ref _version);

    public string Email
    {
        get
        {
            lock (_gate) return _email;
        }
    }

    public string Link
    {
        get
        {
            lock (_gate) return _link;
        }
    }

    public void Do(Wish wish)
    {
        lock (_gate) _wishes.Enqueue(wish);
        if (wish == Wish.Close) _closing.Cancel();
        _signal.Set();
    }

    /// <summary>The time of the service, as well as it is known.</summary>
    private long Now
    {
        get
        {
            lock (_gate) return _options.Wall() + (_offset ?? 0);
        }
    }

    /// <summary>The thread of the account: ends when the account is closed or let go.</summary>
    public void Run()
    {
        while (!_stop && Stand != Stand.Closed)
        {
            int wait;
            try
            {
                wait = Step();
            }
            catch (Exception e)
            {
                // Whatever it was: the progress lies on the disk, and the next step may go better.
                _options.Warn("account", e);
                wait = FirstPause;
            }
            if (wait > 0) _signal.WaitOne(wait == Idle ? Timeout.Infinite : wait);
        }
        _listener?.Dispose();
        LetGoOfFolder();
    }

    /// <summary>From now on another game may use it. Tests also call this for a program that is gone.</summary>
    internal void LetGoOfFolder() => _lock.Dispose();

    /// <summary>Gives up everything at once. What has not been uploaded is, the next time.</summary>
    public void Dispose()
    {
        _stop = true;
        _api.Dispose();
        _signal.Set();
    }

    // ---------- The game reads and writes ----------

    internal string? Read(SaveSlot slot)
    {
        lock (_gate) return Playable ? _saves?.Text(slot) : null;
    }

    /// <summary>Whoever is not allowed to play writes nothing: what a game leaves behind while it is closed must not look like the newest state.</summary>
    internal void Write(SaveSlot slot, string? text)
    {
        lock (_gate)
        {
            if (!Playable || _saves is not { } saves) return;
            try
            {
                LookAtClock();
                var until = _playedUntil ?? _asleepSince;
                var time = until is { } u && u < Now ? Math.Max(u, saves.Read(slot).Note.PlayedAt) : Now;
                if (!saves.Write(slot, text, time, _offset is null)) return;
            }
            finally
            {
                _signal.Set();
            }
        }
    }

    private bool Playable => ((IAccount)this).MayPlay;

    private void Set(Stand stand, Hint hint = Hint.None)
    {
        lock (_gate)
        {
            (_stand, _hint) = (stand, hint);
            if (stand != Stand.Yielding) _playedUntil = null;
        }
        Interlocked.Increment(ref _version);
    }

    private void Clock(long now)
    {
        lock (_gate) _offset = now - _options.Wall();
    }

    private void Confirm(long now)
    {
        _confirmed = now;
        lock (_gate)
        {
            _asleepSince = null;
            _awake = _options.Wall();
        }
    }

    /// <summary>
    /// Notices that the computer slept: the clock went on, and this program did not. Every step and every save calls this, also between
    /// requests that take long, so nothing else makes such a gap.
    /// </summary>
    private void LookAtClock()
    {
        lock (_gate)
        {
            var now = _options.Wall();
            if (Playable && now - _awake > Slept) _asleepSince ??= _awake + (_offset ?? 0);
            _awake = now;
        }
    }

    private async Task<(string Text, long Ends)> Pass(CancellationToken stop) =>
        Stand == Stand.Playing ? await _api.Pass(stop) : throw new LoginException(Failure.NoAnswer);

    // ---------- One step ----------

    /// <returns>ms until the next one is due, if nothing happens before.</returns>
    internal int Step()
    {
        LookAtClock();
        Wish? wish;
        lock (_gate) wish = _wishes.TryDequeue(out var next) ? next : null;
        if (wish is { } w && Fulfil(w)) return 0;
        var wait = Stand switch
        {
            Stand.Looking => Look(),
            Stand.Browser => WaitForBrowser(),
            Stand.Claiming => Claim(),
            Stand.Playing or Stand.Yielding => Keep(),
            _ => Idle,
        };
        lock (_gate) return _wishes.Count > 0 ? 0 : Playable ? Math.Min(wait, LookEvery) : wait;
    }

    /// <summary>A wish that does not fit any more does nothing. True = something has changed.</summary>
    private bool Fulfil(Wish wish)
    {
        switch (Stand, wish)
        {
            case (Stand.Closed, _):
                return false;
            case (_, Wish.Close):
                Close();
                return true;
            case (Stand.NeedsInternet or Stand.AlreadyRunning, Wish.TryAgain):
                Set(Stand.Looking);
                return true;
            case (Stand.SignedOut, Wish.SignIn):
                SignIn();
                return true;
            case (Stand.Browser, Wish.Cancel):
                EndSignIn();
                return true;
            case (Stand.Offline, Wish.PlayOffline):
                PlayOffline();
                return true;
            case (Stand.Elsewhere, Wish.ContinueHere):
                Begin();
                return true;
            case (Stand.Yielding, Wish.Yield):
                Yield();
                return true;
            case (Stand.Playing or Stand.PlayingOffline, Wish.SignOut):
                SignOut();
                return true;
            case (Stand.Playing or Stand.PlayingOffline, Wish.SignOutAnyway):
                Forget();
                return true;
            case (Stand.Playing or Stand.PlayingOffline, Wish.Cancel) when Hint != Hint.None:
                Set(Stand);
                return true;
            default:
                return false;
        }
    }

    private int Look()
    {
        if (!TakeFolder())
        {
            Set(Stand.AlreadyRunning);
            return Idle;
        }
        if (_file.Load() is { } who)
        {
            Enter(who);
            return 0;
        }
        try
        {
            Clock(_api.Time(_closing.Token));
            Set(Stand.SignedOut);
        }
        catch (LoginException)
        {
            if (_closing.IsCancellationRequested) return 0;
            Set(Stand.NeedsInternet);
        }
        return Idle;
    }

    /// <summary>Before the account is used at all. False = another game does that already.</summary>
    private bool TakeFolder()
    {
        try
        {
            return _lock.Take();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A folder where nothing can be written, for example. The game works there as well as it can.
            _options.Warn("folder of the game", e);
            return true;
        }
    }

    /// <summary>From here on this account counts: its folder, its session.</summary>
    private void Enter(SignedIn who)
    {
        _api.Token = who.Token;
        _named = false;
        lock (_gate)
        {
            _email = who.Email;
            _saves = new LocalSaves(FolderOf(who.Account)) { Failed = e => _options.Warn("saving", e) };
        }
        Begin();
    }

    private string FolderOf(Guid account) => Path.Combine(_options.Folder, "accounts", account.ToString());

    private void Begin()
    {
        _turn = Guid.NewGuid();
        _tries = 0;
        _began = _options.Ticks();
        lock (_gate) _asleepSince = null;
        Set(Stand.Claiming);
    }

    // ---------- Signing in ----------

    private void SignIn()
    {
        try
        {
            _listener = new SignInListener(_api.Address, Loc.Code, () => _signal.Set());
        }
        catch (SocketException e)
        {
            _options.Warn("signing in", e);
            Set(Stand.SignedOut, Hint.Failed);
            return;
        }
        _began = _options.Ticks();
        lock (_gate) _link = _listener.Link;
        Set(Stand.Browser);
    }

    private void EndSignIn(Hint hint = Hint.None)
    {
        LetGoOfBrowser();
        Set(Stand.SignedOut, hint);
    }

    private void LetGoOfBrowser()
    {
        _listener?.Dispose();
        _listener = null;
        lock (_gate) _link = "";
    }

    private int WaitForBrowser()
    {
        var listener = _listener!;
        if (!listener.Done)
        {
            var left = _began + SignInWithin - _options.Ticks();
            if (left > 0) return (int)left;
            EndSignIn(Hint.TooLate);
            return Idle;
        }
        if (listener.Code is not { } code)
        {
            EndSignIn();
            return Idle;
        }
        try
        {
            var who = _api.Exchange(code, listener.Verifier, listener.Redirect);
            LetGoOfBrowser();
            try
            {
                _file.Store(who);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Then the game asks again the next time.
                _options.Warn("signing in", e);
            }
            Enter(who);
            return 0;
        }
        catch (LoginException)
        {
            EndSignIn(Hint.Failed);
            return Idle;
        }
    }

    // ---------- The start ----------

    /// <summary>Asks for the turn until it is given, and then makes the saves here and there the same.</summary>
    private int Claim()
    {
        try
        {
            if (_api.Claim(_turn, _closing.Token) is not { } given)
            {
                _tries = 0;
                if (_options.Ticks() - _began < LongestClaim) return ClaimEvery;
                Set(Stand.Offline);
                return Idle;
            }
            Clock(given.Now);
            _saves!.Load();
            for (var i = 0; i < SaveSlots.All.Count; i++) _saves.Correct(SaveSlots.All[i], _offset ?? 0, Now);
            if (Newer() || SaveSlots.All.Any(s => SaveSlots.TooNew(s, given.Saves[s.Index]?.Data)))
            {
                LetGo();
                Set(Stand.Outdated);
                return Idle;
            }
            Reconcile([.. given.Saves.Select((save, i) => BroughtBack(SaveSlots.All[i], save))]);
            (_pause, _goOnAt, _askAt) = (0, 0, _options.Ticks() + AskEvery);
            Array.Clear(_uploadAt);
            Array.Clear(_refused);
            Array.Clear(_unanswered);
            Confirm(given.Now);
            Set(Stand.Playing);
            return 0;
        }
        catch (LoginException e)
        {
            if (_closing.IsCancellationRequested) return 0;
            switch (e.Why)
            {
                case Failure.SignedOut:
                    SessionEnded();
                    return Idle;
                case Failure.Gone:
                    Set(Stand.Elsewhere);
                    return Idle;
                case Failure.SlowDown when _options.Ticks() - _began + e.Wait < LongestClaim:
                    return e.Wait;
            }
            if (++_tries < Tries) return FirstPause / 2 * _tries;
            Set(Stand.Offline);
            return Idle;
        }
    }

    /// <summary>A journey with a crew that the player has brought back on the account page still says when it was played.</summary>
    private static ServerSave? BroughtBack(SaveSlot slot, ServerSave? save) =>
        slot == SaveSlots.Crew && save?.Data is { } data && SaveSlots.PlayedAt(data) < save.PlayedAt ? save with { Data = SaveSlots.Tidy(slot, data, save.PlayedAt) } : save;

    private bool Newer() => SaveSlots.All.Any(s => SaveSlots.TooNew(s, _saves!.Text(s)));

    private void PlayOffline()
    {
        _saves!.Load();
        Set(Newer() ? Stand.Outdated : Stand.PlayingOffline);
    }

    /// <summary>The saves stay: they belong to this account, and it may sign in again.</summary>
    private void SessionEnded()
    {
        ForgetSession();
        Set(Stand.SignedOut, Hint.Ended);
    }

    private void ForgetSession()
    {
        _api.Token = null;
        lock (_gate) (_saves, _email) = (null, "");
        try
        {
            _file.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _options.Warn("signing out", e);
        }
    }

    private enum Side { Same, Here, There, Both }

    /// <summary>Who has changed since both were the same?</summary>
    private Side Compare(SaveSlot slot, ServerSave? there)
    {
        var (text, note) = _saves!.Read(slot);
        // Only the answer was lost: what was sent has arrived.
        if (there is not null && (there.Version == note.Sent || there.Version == note.Open))
        {
            _saves.Stored(slot, there.Version);
            (text, note) = _saves.Read(slot);
        }
        var damaged = text is null && !note.Empty;
        if (damaged) return Side.There;
        if (there?.Version == note.Base) return note.Open is null ? Side.Same : Side.Here;
        if (note.Open is not null) return there is null ? Side.Here : Side.Both;
        // Nothing new here, but the service has something else. If that is older, its database was restored, and this computer knows more.
        return note.Base is null || there?.PlayedAt >= note.PlayedAt ? Side.There : Side.Here;
    }

    /// <summary>The table of both games. What has to be uploaded is only marked: that happens while the player plays already.</summary>
    private void Reconcile(IReadOnlyList<ServerSave?> there)
    {
        var journey = SaveSlots.Journey;
        var mine = _saves!.Read(journey);
        switch (Compare(journey, there[journey.Index]))
        {
            case Side.Both when mine.Note.PlayedAt > there[journey.Index]!.PlayedAt:
                _saves.Win(journey, there[journey.Index]!.Version);
                break;
            case Side.Both:
                if (mine.Text is not null) _saves.Aside(journey, new ServerSave(mine.Note.Open!.Value, mine.Note.PlayedAt, mine.Text));
                Take(journey, there[journey.Index]);
                break;
            case var side:
                Settle(journey, side, there[journey.Index]);
                break;
        }
        ReconcileCrews(there);
    }

    /// <summary>Both slots of the crews together: a journey can move from one to the other.</summary>
    private void ReconcileCrews(IReadOnlyList<ServerSave?> there)
    {
        SaveSlot[] slots = [SaveSlots.Crew, SaveSlots.Crews];
        var sides = slots.Select(s => Compare(s, there[s.Index])).ToArray();
        if (!sides.Contains(Side.Both) && !(sides.Contains(Side.Here) && sides.Contains(Side.There)))
        {
            foreach (var (i, slot) in slots.Index()) Settle(slot, sides[i], there[slot.Index]);
            return;
        }
        var (crew, crews, lost) = SaveSlots.Merge(slots.Select(s => there[s.Index]?.Data).Concat(slots.Select(_saves!.Text)));
        SetAside(lost);
        foreach (var (slot, text) in slots.Zip([crew, crews]))
        {
            var s = there[slot.Index];
            if (s is not null && SaveSlots.Same(s.Data, text)) Take(slot, s);
            else _saves!.Take(slot, text, s?.Version, Math.Max(_saves.Read(slot).Note.PlayedAt, s?.PlayedAt ?? 0), open: s is not null || text is not null);
        }
    }

    private void Settle(SaveSlot slot, Side side, ServerSave? there)
    {
        if (side == Side.There) Take(slot, there);
        // On top of whatever lies there. Nothing is set aside: it is what this state came from, or older.
        else if (side == Side.Here) _saves!.Win(slot, there?.Version, _saves.Read(slot).Note.Keep);
    }

    private void Take(SaveSlot slot, ServerSave? there) => _saves!.Take(slot, there?.Data, there?.Version, there?.PlayedAt ?? 0);

    // ---------- While playing ----------

    private int Keep()
    {
        var now = _options.Ticks();
        if (Stand == Stand.Yielding)
        {
            // The game does not always get round to saving, for example while it is loading.
            if (now >= _saveUntil) Yield();
            else return (int)(_saveUntil - now);
            return Idle;
        }
        if (now < _goOnAt) return Until(_goOnAt, now);
        try
        {
            if (now >= _askAt)
            {
                var (wanted, time) = _api.Ask(_turn);
                Clock(time);
                Confirm(time);
                _askAt = now + AskEvery;
                if (wanted) return Stop(null);
            }
            foreach (var slot in SaveSlots.All) if (now >= _uploadAt[slot.Index]) Upload(slot);
            UploadAside();
            if (!_named) Name();
            _pause = 0;
        }
        catch (LoginException e)
        {
            return Trouble(e);
        }
        var next = _askAt;
        foreach (var slot in SaveSlots.All) if (Waits(slot)) next = Math.Min(next, _uploadAt[slot.Index]);
        return Until(next, now);
    }

    private static int Until(long at, long now) => (int)Math.Clamp(at - now, 1, LongestPause);

    /// <summary>The game gets a moment to save, then it has to stop.</summary>
    /// <param name="lost">Null = the turn is still here, but wanted.</param>
    private int Stop(Failure? lost)
    {
        _lost = lost;
        _saveUntil = _options.Ticks() + SaveWithin;
        lock (_gate)
        {
            _stand = Stand.Yielding;
            _hint = Hint.None;
            // Also if the session has ended: whatever happened elsewhere meanwhile is newer than what this game still saves.
            if (lost is not null) _playedUntil = _confirmed;
        }
        Interlocked.Increment(ref _version);
        return SaveWithin;
    }

    private bool Waits(SaveSlot slot) => _saves!.Read(slot).Note.Open is { } open && open != _refused[slot.Index];
    private bool Refused(SaveSlot slot) => _saves!.Read(slot).Note.Open is { } open && open == _refused[slot.Index];

    /// <summary>The connection is lost, or somebody else plays.</summary>
    private int Trouble(LoginException e)
    {
        if (e.Why is Failure.SignedOut or Failure.Gone) return Stop(e.Why);
        // The game goes on, and what it saves waits here.
        _pause = Math.Clamp(_pause * 2, FirstPause, LongestPause);
        var wait = e.Why == Failure.SlowDown ? e.Wait : _pause;
        _goOnAt = _options.Ticks() + wait;
        return Until(_goOnAt, _options.Ticks());
    }

    /// <summary>The newest state of one slot, if there is something new.</summary>
    private void Upload(SaveSlot slot)
    {
        LookAtClock();
        if (!Waits(slot) || _saves!.Send(slot) is not var (save, on, keep)) return;
        _uploadAt[slot.Index] = _options.Ticks() + UploadEvery;
        try
        {
            var (stored, instead) = _api.Put(slot, _turn, on, save, keep);
            if (!stored && instead is not null && instead.Version == _unanswered[slot.Index])
            {
                // It has arrived after all, only the answer was lost.
                (stored, instead) = _api.Put(slot, _turn, instead.Version, save, null);
            }
            if (!stored && SaveSlots.TooNew(slot, instead?.Data)) throw new LoginException(Failure.Refused);
            if (!stored)
            {
                // Something else lies there although this game has the turn. What is being played wins; other journeys with crews stay.
                if (slot == SaveSlots.Crews) _saves.Combine(slot, instead?.Version, here => WithOthers(here, instead?.Data));
                else _saves.Win(slot, instead?.Version);
                (save, on, keep) = _saves.Send(slot)!.Value;
                (stored, _) = _api.Put(slot, _turn, on, save, keep);
                if (!stored) throw new LoginException(Failure.NoAnswer);
            }
            _saves.Stored(slot, save.Version);
            _unanswered[slot.Index] = null;
        }
        catch (LoginException e) when (e.Why == Failure.NoAnswer)
        {
            _unanswered[slot.Index] = save.Version;
            throw;
        }
        catch (LoginException e) when (e.Why == Failure.Refused)
        {
            _options.Warn($"{slot.Name}: the service does not take this state", e);
            _refused[slot.Index] = save.Version;
        }
    }

    /// <summary>Journeys with crews from here and from the service. What does not fit goes to the earlier saves.</summary>
    private string? WithOthers(string? here, string? there)
    {
        var (crews, lost) = SaveSlots.MergeOthers(_saves!.Text(SaveSlots.Crew), here, there);
        SetAside(lost);
        return crews;
    }

    /// <summary>The same state gets the same version, so that trying again puts nothing there twice.</summary>
    private void SetAside(IEnumerable<string> lost)
    {
        foreach (var file in lost) _saves!.Aside(SaveSlots.Crew, new ServerSave(new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(file))[..16]), SaveSlots.PlayedAt(file), file));
    }

    /// <summary>The address may have been changed on the page of the account.</summary>
    private void Name()
    {
        var (email, _) = _api.Me();
        _named = true;
        if (email == Email || _file.Load() is not { } who) return;
        lock (_gate) _email = email;
        Interlocked.Increment(ref _version);
        try
        {
            _file.Store(who with { Email = email });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _options.Warn("signing in", e);
        }
    }

    /// <summary>From here on the game writes nothing any more; what is still open goes to the service before the other computer plays.</summary>
    private void Yield()
    {
        if (_lost == Failure.SignedOut)
        {
            SessionEnded();
            return;
        }
        if (_lost == Failure.Gone)
        {
            Leave();
            return;
        }
        Set(Stand.Elsewhere);
        try
        {
            UploadAll();
            LetGo();
        }
        catch (LoginException)
        {
            // The other computer gets the turn anyway, and the rest is settled when this one plays again.
        }
    }

    /// <summary>The turn is gone already. The service puts what it still gets under the earlier saves.</summary>
    private void Leave()
    {
        Set(Stand.Elsewhere);
        foreach (var slot in SaveSlots.All)
        {
            try
            {
                if (slot != SaveSlots.Crews) Upload(slot);
            }
            catch (LoginException)
            {
                // As expected.
            }
        }
    }

    private void UploadAll()
    {
        foreach (var slot in SaveSlots.All) Upload(slot);
        UploadAside();
    }

    private void UploadAside()
    {
        while (_saves!.NextAside() is var (slot, save))
        {
            LookAtClock();
            try
            {
                _api.Earlier(slot, save);
            }
            catch (LoginException e) when (e.Why == Failure.Refused)
            {
                // Too large, for example. It would be refused every time.
                _options.Warn($"{slot.Name}: the service does not take a state that lost", e);
            }
            _saves.AsideDone(save.Version);
        }
    }

    /// <summary>Lets others play. If it does not arrive, they only have to wait a little longer.</summary>
    private void LetGo()
    {
        try
        {
            _api.LetGo(_turn);
        }
        catch (LoginException)
        {
            // See above.
        }
    }

    // ---------- Leaving ----------

    private void SignOut()
    {
        var online = Stand == Stand.Playing;
        try
        {
            if (!online) throw new LoginException(Failure.NoAnswer);
            UploadAll();
            if (_saves!.AnythingOpen) throw new LoginException(Failure.Refused);
            // The turn ends with the session.
            _api.SignOut();
        }
        catch (LoginException e) when (e.Why == Failure.Gone)
        {
            Stop(e.Why);
            return;
        }
        catch (LoginException e) when (e.Why != Failure.SignedOut || _saves!.AnythingOpen)
        {
            Set(online ? Stand.Playing : Stand.PlayingOffline, !_saves!.AnythingOpen ? Hint.WouldNotTell : SaveSlots.All.Any(Refused) ? Hint.WouldLoseForGood : Hint.WouldLose);
            return;
        }
        Remove();
    }

    /// <summary>The player knows what is lost.</summary>
    private void Forget()
    {
        try
        {
            _api.SignOut();
        }
        catch (LoginException)
        {
            // The session on the service ends by itself after some time.
        }
        Remove();
    }

    private void Remove()
    {
        var saves = _saves!;
        ForgetSession();
        try
        {
            saves.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _options.Warn("signing out", e);
        }
        Set(Stand.SignedOut);
    }

    private void Close()
    {
        _listener?.Dispose();
        _listener = null;
        if (Stand == Stand.Claiming) Withdraw();
        if (Stand is Stand.Playing or Stand.Yielding)
        {
            try
            {
                UploadAll();
                LetGo();
            }
            catch (LoginException)
            {
                // The note knows what is still open.
            }
        }
        Set(Stand.Closed);
        LetGoOfFolder();
    }

    /// <summary>The game on the other computer does not have to stop for nothing. There is little time for it: the window is closing.</summary>
    private void Withdraw()
    {
        using var limit = new CancellationTokenSource(WithdrawWithin);
        try
        {
            _api.LetGo(_turn, limit.Token);
        }
        catch (LoginException)
        {
            // See LetGo.
        }
    }
}
