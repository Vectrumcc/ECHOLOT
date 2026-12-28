using System.Text.Json;
using System.Text.Json.Nodes;
using Echolot.Core.Crew;
using Echolot.Core.Story;
using Echolot.Core.Story.Missions;

namespace Echolot.Core.Account;

/// <summary>One kind of save the service keeps.</summary>
/// <param name="Name">On the service.</param>
/// <param name="Key">In both versions of the game.</param>
public sealed record SaveSlot(int Index, string Name, string Key);

/// <summary>What the saves contain, as far as it matters for keeping them the same everywhere. Everything else in them is only passed on.</summary>
public static class SaveSlots
{
    /// <summary>Own journey, newest journey with a crew, up to three more of these.</summary>
    public static readonly SaveSlot Journey = new(0, "journey", SaveGame.Key), Crew = new(1, "crew", CoopSaves.NewestKey), Crews = new(2, "crews", CoopSaves.OthersKey);
    public static readonly IReadOnlyList<SaveSlot> All = [Journey, Crew, Crews];

    private const int MostOthers = 3;
    /// <summary>The same field twice is broken. Without this it would only be noticed later, when somebody reads it.</summary>
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    public static SaveSlot? Of(string key)
    {
        foreach (var slot in All) if (slot.Key == key) return slot;
        return null;
    }

    /// <summary>Null = not the JSON this slot has.</summary>
    public static JsonNode? Parse(SaveSlot slot, string? text)
    {
        try
        {
            var node = string.IsNullOrEmpty(text) ? null : JsonNode.Parse(text, documentOptions: Strict);
            return slot == Crews ? node as JsonArray : node as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A newer version of the game has written this: it must not be overwritten by one that does not understand it.</summary>
    public static bool TooNew(SaveSlot slot, string? text) => Parse(slot, text) switch
    {
        JsonObject o when slot == Journey => NewJourney(o),
        JsonObject o => NewFile(o),
        JsonArray all => all.OfType<JsonObject>().Any(NewFile),
        _ => false,
    };

    private static bool NewFile(JsonObject file) => file["v"].Number() > 1 || (file["save"] is JsonObject save && NewJourney(save));

    /// <summary>Another form, or a mission this game does not have.</summary>
    private static bool NewJourney(JsonObject save) =>
        save["v"].Number() > 1 || (save["v"].Number() == 1 && !save["done"].Flag() && save["step"].Text() is { } step && !MissionList.All.Any(m => m.Id == step));

    /// <summary>
    /// Journeys with crews from two computers: all of them, of the same one the state played last. The newest goes to "crew"; if there are
    /// too many, the ones with the shortest playing time go, as in <see cref="CoopSaves"/>.
    /// </summary>
    /// <param name="texts">"crew" and "crews" from here and from the service; of two equally old states the first counts.</param>
    public static (string? Crew, string? Crews, IReadOnlyList<string> Lost) Merge(params IEnumerable<string?> texts)
    {
        var all = new List<JsonObject>();
        foreach (var text in texts)
        {
            if (string.IsNullOrEmpty(text)) continue;
            JsonNode? node;
            try
            {
                node = JsonNode.Parse(text, documentOptions: Strict);
            }
            catch (JsonException)
            {
                continue;
            }
            foreach (var one in node is JsonArray a ? [.. a] : (JsonNode?[])[node]) if (one is JsonObject o && Id(o) is not null) all.Add(o);
        }
        var kept = all.GroupBy(Id).Select(same => same.MaxBy(At)!).OrderByDescending(At).ToList();
        while (kept.Count > MostOthers + 1) kept.Remove(kept.Skip(1).MinBy(PlayTime)!);
        var lost = all.Where(o => !kept.Exists(k => k == o || JsonNode.DeepEquals(k, o))).Select(o => o.ToJsonString()).Distinct().ToList();
        if (kept.Count == 0) return (null, null, lost);
        // Whatever else stood in the texts is not a journey and stays behind.
        var others = kept.Skip(1).Select(o => o.ToJsonString()).ToList();
        return (kept[0].ToJsonString(), others.Count == 0 ? null : "[" + string.Join(',', others) + "]", lost);
    }

    private static string? Id(JsonObject o) => o["id"].Text();
    private static double At(JsonObject o) => o["at"].Number() ?? 0;
    private static double PlayTime(JsonObject o) => (o["save"] as JsonObject)?["playTime"].Number() ?? 0;

    private static IEnumerable<JsonObject> Files(JsonNode? node) => node switch
    {
        JsonObject o => [o],
        JsonArray a => a.OfType<JsonObject>(),
        _ => [],
    };

    /// <summary>Journeys with a crew before they are stored: their key for the seat stays on this computer, and they carry the time of the service.</summary>
    internal static string Tidy(SaveSlot slot, string text, long now)
    {
        var node = Parse(slot, text);
        foreach (var file in Files(node))
        {
            if (file.ContainsKey("key")) file["key"] = "";
            if (slot == Crew) file["at"] = now;
        }
        return node?.ToJsonString() ?? text;
    }

    /// <summary>The time in journeys with a crew, once it is known how wrong the clock of this computer was.</summary>
    internal static string Correct(SaveSlot slot, string text, long offset, long now)
    {
        var node = Parse(slot, text);
        foreach (var file in Files(node)) file["at"] = Math.Clamp(At(file) + (slot == Crew ? offset : 0), 0, now);
        return node?.ToJsonString() ?? text;
    }

    /// <summary>When this journey was played last, by the clock of whoever saved it.</summary>
    internal static long PlayedAt(string file) => JsonNode.Parse(file) is JsonObject o ? (long)Math.Clamp(At(o), 0, 4e12) : 0;

    /// <summary>The same content, however it is written.</summary>
    internal static bool Same(string? a, string? b)
    {
        if (a == b) return true;
        if (a is null || b is null) return false;
        try
        {
            return JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b));
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return false;
        }
    }
}
