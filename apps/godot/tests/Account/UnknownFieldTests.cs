using System.Text.Json.Nodes;
using Echolot.Core;
using Echolot.Core.Account;
using Echolot.Core.Crew;
using Echolot.Core.Story;
using static Echolot.Tests.Account.AccountBench;

namespace Echolot.Tests.Account;

/// <summary>The same save is played with two versions of the game: what one of them does not know, the other one still needs.</summary>
public class UnknownFieldTests
{
    private static JsonObject Strange() => JsonNode.Parse(Save("m3", 5, ",\"later\":{\"a\":[1,2]},\"crew\":{\"who\":\"mika\",\"names\":{},\"hands\":{},\"shared\":[],\"pets\":1}"))!.AsObject();

    [Fact]
    public void Fields_nobody_knows_survive_loading_and_saving()
    {
        var o = Strange();
        o["ship"]!["paint"] = "red";
        Same(o.ToJsonString(), SaveFile.Parse(o)!.ToJson().ToJsonString());
    }

    [Fact]
    public void A_save_without_strange_fields_gets_none()
    {
        var o = JsonNode.Parse(Save())!.AsObject();
        var file = SaveFile.Parse(o)!;
        Assert.Null(file.Rest);
        Same(o.ToJsonString(), file.ToJson().ToJsonString());
    }

    [Fact]
    public void What_the_game_writes_itself_counts_more()
    {
        var file = SaveFile.Parse(Strange())! with { Stage = "x", Ship = null, Crew = null };
        var o = file.ToJson();
        Assert.Equal("x", (string?)o["stage"]);
        Assert.False(o.ContainsKey("ship"));
        Assert.False(o.ContainsKey("crew"));
        Assert.NotNull(o["later"]);
    }

    [Fact]
    public void Playing_on_keeps_fields_and_entries_this_version_does_not_know()
    {
        var save = JsonNode.Parse(Save("m3", 5, ",\"later\":7"))!.AsObject();
        save["log"] = new JsonArray("ort_ringe", "from_a_later_version");
        var storage = new MemoryStorage { Values = { [SaveGame.Key] = save.ToJsonString() } };
        var bench = new StoryBench(storage);
        _ = bench.Story.ContinueGame();
        for (var i = 0; i < 60; i++) bench.Step();
        bench.Story.Save("test");
        var after = JsonNode.Parse(storage.Values[SaveGame.Key])!;
        Assert.Equal(7, (int)after["later"]!);
        Assert.Equal("test", (string?)after["stage"]);
        Assert.Contains("from_a_later_version", after["log"]!.AsArray().Select(n => (string)n!));
        // A new journey has nothing to do with the old one.
        bench.Story.NewGame();
        bench.Story.Save("test");
        after = JsonNode.Parse(storage.Values[SaveGame.Key])!;
        Assert.Null(after["later"]);
        Assert.Empty(after["log"]!.AsArray());
    }

    [Fact]
    public void Journeys_with_a_crew_keep_them_too()
    {
        var storage = new MemoryStorage();
        storage.Set(CoopSaves.NewestKey, Journey("aaaaaaaa", 5, 100, ",\"mood\":\"good\""));
        var saves = new CoopSaves(storage);
        var file = saves.Load()!;
        // The session builds a file of its own.
        saves.Store(new CoopFile(file.Id, 9, file.Key, file.Save));
        Assert.Equal("good", (string?)JsonNode.Parse(storage.Get(CoopSaves.NewestKey)!)!["mood"]);
        saves.Store(new CoopFile("bbbbbbbb", 10, "k", file.Save));
        Assert.Equal("good", (string?)JsonNode.Parse(storage.Get(CoopSaves.OthersKey)!)![0]!["mood"]);
        Assert.False(JsonNode.Parse(storage.Get(CoopSaves.NewestKey)!)!.AsObject().ContainsKey("mood"));
    }
}
