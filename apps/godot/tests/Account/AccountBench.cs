using System.Net;
using System.Text.Json.Nodes;
using Echolot.Core;
using Echolot.Core.Account;
using Echolot.Core.Crew;

namespace Echolot.Tests.Account;

/// <summary>One computer: a folder, a clock that may be wrong, and the game that runs on it.</summary>
internal sealed class Computer(AccountBench bench, string folder) : IDisposable
{
    public string Folder => folder;
    /// <summary>How much the clock of this computer is wrong, in ms.</summary>
    public long Wrong { get; set; }
    public List<string> Warnings { get; } = [];
    public PlayerAccount Account { get; private set; } = null!;
    public IAccount I => Account;
    public IStorage Storage => Account.Storage;
    private long _due;

    /// <summary>Whatever ran here before has ended.</summary>
    public Computer Start()
    {
        Account?.LetGoOfFolder();
        Account = new PlayerAccount(new AccountOptions
        {
            Folder = folder, Service = FakeService.Address, Handler = bench.Service, Wall = () => bench.Service.Now + Wrong, Ticks = () => bench.Ticks,
            Warn = (what, e) =>
            {
                lock (Warnings) Warnings.Add($"{what}: {e?.Message}");
            },
        });
        _due = 0;
        return this;
    }

    /// <summary>The program is gone from one moment to the next.</summary>
    public void Crash()
    {
        // The system does that.
        Account.LetGoOfFolder();
        Account = null!;
    }

    public void Do(Wish wish)
    {
        Account.Do(wish);
        _due = 0;
        bench.Run(0);
    }

    public string? Journey
    {
        get => Storage.Get(SaveGame.Key);
        set
        {
            if (value is null) Storage.Remove(SaveGame.Key);
            else Storage.Set(SaveGame.Key, value);
            _due = Math.Min(_due, bench.Ticks);
        }
    }

    public void Set(SaveSlot slot, string value)
    {
        Storage.Set(slot.Key, value);
        _due = 0;
    }

    internal void Go()
    {
        if (Account is null) return;
        for (var i = 0; _due <= bench.Ticks; i++)
        {
            Assert.True(i < 50, "it never rests: " + Account.Stand);
            var wait = Account.Step();
            _due = wait == int.MaxValue ? long.MaxValue : wait == 0 ? 0 : bench.Ticks + wait;
        }
    }

    /// <summary>Whatever the thread was waiting for has happened.</summary>
    public void Wake() => _due = 0;

    public string File(string name) => Path.Combine(folder, name);
    public string SaveFolder(FakeService.Player who) => Path.Combine(folder, "accounts", who.Id.ToString());
    public string SaveFile(FakeService.Player who, SaveSlot slot) => Path.Combine(SaveFolder(who), slot.Key + ".json");

    public void Dispose() => Account?.Dispose();
}

/// <summary>A service, computers, and a time that only goes on when the test says so.</summary>
internal sealed class AccountBench : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("echolot-account-").FullName;
    private readonly List<Computer> _computers = [];
    private static readonly HttpClient Browser = new();

    public FakeService Service { get; } = new();
    public FakeService.Player Jo { get; } = new("j…@example.com");
    public long Ticks { get; private set; } = 1000;

    public Computer Computer(bool start = true)
    {
        var c = new Computer(this, Path.Combine(_folder, "pc" + _computers.Count));
        _computers.Add(c);
        return start ? c.Start() : c;
    }

    /// <summary>The game is started once more on the same computer.</summary>
    public Computer Second(Computer c)
    {
        var second = new Computer(this, c.Folder);
        _computers.Add(second);
        return second.Start();
    }

    /// <summary>A computer on which this player already plays.</summary>
    public Computer Playing(FakeService.Player? who = null)
    {
        var c = Computer(false);
        SignedIn(c, who ?? Jo);
        c.Start();
        Run(1000);
        Assert.Equal(Stand.Playing, c.Account.Stand);
        return c;
    }

    public void SignedIn(Computer c, FakeService.Player who) =>
        new SessionFile(c.Folder, FakeService.Address).Store(new SignedIn(Service.Session(who), who.Id, who.Email));

    public void Run(long ms)
    {
        for (var end = Ticks + ms;;)
        {
            foreach (var c in _computers) c.Go();
            if (Ticks >= end) return;
            var step = Math.Min(100, end - Ticks);
            Ticks += step;
            Service.Now += step;
        }
    }

    /// <summary>Time passes without this program noticing: the computer sleeps, or the program does not run.</summary>
    public void Skip(long ms)
    {
        Ticks += ms;
        Service.Now += ms;
    }

    /// <summary>What a browser does with the way back.</summary>
    public static async Task<(HttpStatusCode Status, string Body)> Visit(string address, Action<HttpRequestMessage>? change = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        change?.Invoke(request);
        using var answer = await Browser.SendAsync(request);
        return (answer.StatusCode, await answer.Content.ReadAsStringAsync());
    }

    public static string Save(string step = "m2", double playTime = 100, string extra = "") =>
        $$"""{"v":1,"step":"{{step}}","title":"t","date":"2187-01-01","done":false,"flags":{},"log":[],"scanned":[],"heard":[],"jd":2519897.5,"playTime":{{playTime.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"receiver":false,"ship":{"ref":"earth","pos":[7000000,0,0],"quat":[0,0,0,1],"fuel":1,"gear":0,"landed":false,"lights":false}{{extra}}}""";

    public static string Journey(string id, long at, double playTime = 100, string extra = "") => $$"""{"v":1,"id":"{{id}}","at":{{at}},"key":"k","save":{{Save("m3", playTime)}}{{extra}}}""";

    public static IEnumerable<string> Ids(string? text) => text is null ? [] : JsonNode.Parse(text) switch
    {
        JsonArray a => a.Select(f => (string)f!["id"]!),
        JsonNode one => [(string)one["id"]!],
        _ => [],
    };

    public static void Same(string? expected, string? actual) => Assert.True(SaveSlots.Same(expected, actual), $"{expected}\n{actual}");

    public void Dispose()
    {
        foreach (var c in _computers) c.Dispose();
        Service.Dispose();
        Directory.Delete(_folder, true);
    }
}
