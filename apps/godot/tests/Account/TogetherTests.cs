using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Echolot.Core;
using Echolot.Core.Account;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Story;
using Echolot.Tests.Crew;

namespace Echolot.Tests.Account;

/// <summary>
/// The half of apps/web/tests/together.mjs that is played here: journeys begun in the browser version come over the real login service, go
/// on in this game and back. That script starts the service, writes cases.json and compares what this test writes.
/// </summary>
public sealed class TogetherTests
{
    private const string Variable = "ECHOLOT_TOGETHER";

    /// <summary>Only makes sense when together.mjs calls it.</summary>
    private sealed class FromTheBrowserAttribute : FactAttribute
    {
        public FromTheBrowserAttribute()
        {
            if (Environment.GetEnvironmentVariable(Variable) is null) Skip = "Run node tests/together.mjs in apps/web";
        }
    }

    [FromTheBrowser]
    public void Journeys_FromTheBrowser_GoOnHereAndBack()
    {
        var folder = Environment.GetEnvironmentVariable(Variable)!;
        var plan = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "cases.json")))!;
        var service = new Uri((string)plan["url"]!);
        var results = new ConcurrentDictionary<string, JsonNode>();
        Parallel.ForEach(plan["cases"]!.AsArray(), new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, c =>
        {
            var name = (string)c!["name"]!;
            // Each step is another computer: the second one finds everything on the service only.
            var home = Path.Combine(folder, "pc", Guid.NewGuid().ToString("N"));
            try
            {
                results[name] = Play(c, service, home);
            }
            finally
            {
                if (Directory.Exists(home)) Directory.Delete(home, true);
            }
        });
        File.WriteAllText(Path.Combine(folder, $"godot{(int)plan["step"]!}.json"), new JsonObject(results.Select(r => KeyValuePair.Create(r.Key, (JsonNode?)r.Value))).ToJsonString());
    }

    private static JsonObject Play(JsonNode c, Uri service, string home)
    {
        var errors = new JsonArray();
        var account = new PlayerAccount(new AccountOptions
        {
            Folder = home, Service = service,
            Warn = (what, e) =>
            {
                lock (errors) errors.Add($"{what}: {e?.Message}");
            },
        });
        new SessionFile(home, service).Store(new SignedIn((string)c["godot"]!, (Guid)c["id"]!, "s…@example.com"));
        var thread = new Thread(account.Run);
        thread.Start();
        JsonObject got = [], after = [];
        try
        {
            Reach(account, Stand.Playing);
            got = Saves(account);
            Solo(c, account.Storage);
            if (c["crew"] is not null) WithCrew(c, account.Storage);
        }
        catch (Exception e)
        {
            lock (errors) errors.Add(e.Message);
        }
        after = Saves(account);
        account.Do(Wish.Close);
        if (!thread.Join(20000)) lock (errors) errors.Add("does not close");
        account.Dispose();
        lock (errors) return new JsonObject { ["got"] = got, ["after"] = after, ["errors"] = errors };
    }

    private static void Reach(PlayerAccount account, Stand stand)
    {
        for (var clock = Stopwatch.StartNew(); account.Stand != stand; Thread.Sleep(20))
            Assert.True(clock.Elapsed.TotalSeconds < 30, $"{account.Stand} instead of {stand}");
    }

    private static JsonObject Saves(PlayerAccount account) =>
        new(SaveSlots.All.Select(s => KeyValuePair.Create(s.Name, account.Storage.Get(s.Key) is { } text ? JsonNode.Parse(text) : null)));

    /// <summary>The own journey: this game must understand every field, and play it on.</summary>
    private static void Solo(JsonNode c, IStorage storage)
    {
        var text = storage.Get(SaveGame.Key);
        Assert.True(SaveSlots.Same(text, SaveFile.Parse(JsonNode.Parse(text!)!.AsObject())!.ToJson().ToJsonString()), "reading and writing changes the journey");
        var want = SaveGame.Load(storage)!;
        var bench = new StoryBench(storage, record: false);
        _ = bench.Story.ContinueGame();
        var until = (string?)c["until"];
        if (until is null)
        {
            Assert.True(bench.RunUntil(() => bench.Story.Running || bench.Story.Done, 10), "the story does not go on");
            // Where the journey stands; a stage may be over a few seconds later.
            Assert.Equal(((bool)want["done"]! ? "free" : (string)want["step"]!, (string?)want["stage"]), (bench.Story.Done ? "free" : bench.Story.Step, bench.Story.Stage?.Id));
            for (var i = 0; i < 150; i++) bench.Step();
        }
        else
        {
            bench.Play(new BotOptions { Fresh = false, Choice = (string)c["choice"]!, Until = until == "free/" ? "free" : until });
        }
        Assert.Empty(bench.Warnings);
    }

    /// <summary>The journey with a crew: found in the lobby with everything, and a second player comes along.</summary>
    private static void WithCrew(JsonNode c, IStorage storage)
    {
        var saves = new CoopSaves(storage);
        var journeys = saves.All();
        Assert.Equal(1 + (c["crews"]?.AsArray().Count ?? 0), journeys.Count);
        var newest = (string)c["crew"]!["id"]!;
        Assert.Equal(newest, journeys[0].Id);
        if (!(bool)c["sail"]!) return;

        // The bench keeps the storage of each player in memory: the same saves go there and come back.
        var memory = new MemoryStorage { Values = { [CoopSaves.NewestKey] = storage.Get(CoopSaves.NewestKey)!, [CoopSaves.OthersKey] = storage.Get(CoopSaves.OthersKey)! } };
        var until = (string?)c["crewUntil"];
        var round = new Round(new RoundOptions { Seed = 1, Calm = true });
        string? reached = null;
        round.OnAdd = mate =>
        {
            if (mate.I == 0) mate.G.Events.On<SaveEvent>("save", e =>
            {
                if ($"{e.Step}/{e.Stage}" == until) reached ??= memory.Get(CoopSaves.NewestKey);
            });
        };
        Assert.True(round.Start([new Player { Who = Who.Mika, Name = Table.Names[0], Storage = memory }, new Player { Who = Who.Robin, Name = Table.Names[1], Lang = Lang.En }], CastOff.Crew), "does not cast off: " + round.Cause());
        Assert.Equal(newest, round.Host!.Crew.Session.Id);
        if (until is null) round.Run(5);
        else round.Until(() => reached is not null || round.Fail.Count > 0, 900, "does not get to " + until);
        round.AssertClean();
        storage.Set(CoopSaves.OthersKey, memory.Get(CoopSaves.OthersKey)!);
        storage.Set(CoopSaves.NewestKey, reached ?? memory.Get(CoopSaves.NewestKey)!);
    }
}
