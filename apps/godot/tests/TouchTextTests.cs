using System.Text.Json;
using System.Text.RegularExpressions;
using Echolot.Core;
using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>On a touchscreen no text of the game speaks of keys or of the mouse, in both languages and wherever the player is.</summary>
public partial class TouchTextTests
{
    private static readonly string[] Modes = ["flight", "cruise", "eva", "dive", "head"];

    /// <summary>These files only hold names of keys, or texts that a touchscreen never shows; their pages have checks of their own.</summary>
    private static readonly string[] Elsewhere = ["KeyNames.cs", "Controls.cs", "KeyCodes.cs", "TouchText.cs", "TouchControls.Situation.cs", "GameInput.cs", "CreditsText.cs", "SystemMap.cs", "SettingsPage.cs", "RollScreen.cs"];

    [GeneratedRegex("""\$?"((?:[^"\\]|\\.)*)" """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Literal();

    /// <summary>What only a computer has. "Taste" and "drücken" as well, because a finger does not press keys.</summary>
    [GeneratedRegex(@"(^|\s)[A-ZÄÖÜ0-9]{1,6} {2}\S|\b(\w+tasten?|Tasten?|MAUS|MOUSE|Maus(zeiger|rad)?|[Mm]ouse|Klick\w*|[Cc]lick\w*|WASD|Umschalt|(?<=\w )[Kk]eys?|[Kk]eys?(?= \w)|jemand \d drückt|presses \d)\b|( und | hold )[A-Z]( halten)?$", RegexOptions.ExplicitCapture)]
    private static partial Regex Keyed();

    /// <summary>For a gamepad ("A  halten"), the question for the mouse and the keys of a sensor head: nobody gets to see them who plays with a finger.</summary>
    [GeneratedRegex(@"^A  |und A halten|hold A$|^(Klick|Click|Maus übernehmen|Capture mouse|Mausrad$|Mouse wheel$)")]
    private static partial Regex OnlyElsewhere();

    /// <summary>All texts in the sources of the game that look like one for the player, numbers in place of what is put in.</summary>
    private static IEnumerable<(string Where, string Text)> Texts()
    {
        foreach (var part in (string[])["core", "game"])
        foreach (var file in Directory.EnumerateFiles(Golden.PathOf(part), "*.cs", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(Golden.PathOf(), file).Replace('\\', '/');
            if (name.Contains("/obj/") || name.Contains("/bin/") || name.Contains("/Checks/") || name.Contains("/dev/") || name.Contains("/.godot/") || Elsewhere.Contains(Path.GetFileName(file))) continue;
            var n = 0;
            foreach (var line in File.ReadLines(file))
            {
                n++;
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal) || line.Contains("Regex(") || line.Contains("throw new ")) continue;
                foreach (Match m in Literal().Matches(line)) yield return ($"{name}:{n}", Hole().Replace(m.Groups[1].Value, "9,9"));
            }
        }
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Golden.Web, "src"), "*.json", SearchOption.AllDirectories))
        {
            using var data = JsonDocument.Parse(File.ReadAllBytes(file));
            foreach (var text in Strings(data.RootElement)) yield return (Path.GetFileName(file), text);
        }
    }

    private static IEnumerable<string> Strings(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => [e.GetString()!],
        JsonValueKind.Array => e.EnumerateArray().SelectMany(Strings),
        JsonValueKind.Object => e.EnumerateObject().SelectMany(p => Strings(p.Value)),
        _ => [],
    };

    [GeneratedRegex(@"\b(the|to|and|hold|or|off|on|then|walk|look|pitch|cruise|brake|thrust|map|lamp|lights|climb|Listener|mark|jump|autoland|sonar|autopilot|tap|run|set|keep|take|ping)\b")]
    private static partial Regex English();

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex Hole();

    [Fact]
    public void NoTextSpeaksOfKeys()
    {
        var found = 0;
        var bad = new List<string>();
        var seen = new List<string>();
        foreach (var (where, text) in Texts())
        {
            if (!Keyed().IsMatch(text) || OnlyElsewhere().IsMatch(text)) continue;
            found++;
            var words = new[] { TouchText.Words(text), TouchText.Button(text) };
            foreach (var plain in words) if (Keyed().IsMatch(plain)) bad.Add($"{where}: \"{text}\" → \"{plain}\"");
            Loc.Here = English().IsMatch(text) ? Lang.En : Lang.De;
            foreach (var mode in Modes)
            {
                var hints = new TouchText();
                hints.Set(HintWay.Touch, mode, false, null);
                var says = hints.Of(text);
                if (Keyed().IsMatch(says)) bad.Add($"{where} {mode}: \"{text}\" → \"{says}\"");
                if (mode == "flight") seen.Add($"\n{text}\n   {words[0]}\n   {words[1]}");
                if (!seen.Contains("   " + Show(says))) seen.Add("   " + Show(says));
            }
            Loc.Here = null;
        }
        if (Environment.GetEnvironmentVariable("ECHOLOT_HINTS") is { Length: > 0 } file) File.WriteAllLines(file, seen);
        Assert.True(bad.Count == 0, $"{bad.Count} of {found}\n" + string.Join('\n', bad.Take(60)));
        Assert.True(found > 250, $"only {found} texts with keys, the search does not work");
    }

    [Theory]
    [InlineData("flight", null, "LEER  Abheben, danach T  Reiseflug", "[up] Abheben, danach [cruise] Reiseflug")]
    [InlineData("flight", null, "T  Reiseflug   ·   M  Systemkarte", "[cruise] Reiseflug   ·   [more+map] Systemkarte")]
    [InlineData("eva", null, "WASD  gehen   ·   LEER  springen   ·   L  Lampe", "[stick] gehen   ·   [jump] springen   ·   [more+lights] Lampe")]
    [InlineData("eva", "lights", "L  Helmlampe", "[lights] Helmlampe")]
    [InlineData("eva", null, "SHIFT  laufen   ·   F  Anker setzen", "[stick] ganz nach außen: laufen   ·   Anker setzen")]
    [InlineData("eva", null, "F  halten, beim Schlag loslassen", "Halten, beim Schlag loslassen")]
    [InlineData("eva", null, "Wenn es knarrt: hin und F halten", "Wenn es knarrt: hin und halten")]
    [InlineData("eva", null, "Kein Weg zurück? F  halten: LOT steuert den Anzug zum Schiff.", "Kein Weg zurück? Halte „Von LOT zurückholen lassen“.")]
    [InlineData("eva", null, "R  oder linke Maustaste halten, Trichter in der Bildmitte", "[scan] halten, Trichter in der Bildmitte")]
    [InlineData("flight", null, "MAUS  Nicken und Gieren   ·   Q  oder E  Rollen", "Rechter Daumen: nicken und gieren   ·   [more+rollLeft] oder [more+rollRight] Rollen")]
    [InlineData("flight", "rollRight", "Noch 7 s   ·   Q  oder E  halten, bis die Marke unten liegt", "Noch 7 s   ·   [rollLeft] oder [rollRight] halten, bis die Marke unten liegt")]
    [InlineData("eva", null, "Der Anzug geht selbst   ·   Jede Steuertaste übernimmt", "Der Anzug geht selbst   ·   Der Stick übernimmt")]
    [InlineData("flight", null, "W  vorwärts   ·   S  zurück   ·   X  Bremse", "[stick] vor und zurück   ·   [brake] Bremse")]
    [InlineData("head", null, "MAUS  umsehen   ·   Mausrad  näher", "Rechter Daumen: umsehen   ·   [nearer] näher")]
    [InlineData("head", null, "MAUS  genau in die Mitte. Jeder hält einen anderen.", "Genau in die Mitte. Jeder hält einen anderen.")]
    [InlineData("dive", null, "E  Ping: Sie antworten mit Licht", "[ping] Ping: Sie antworten mit Licht")]
    [InlineData("flight", null, "Du gibst das Steuer ab, sobald jemand 1 drückt. 1  behalten", "Du gibst das Steuer ab, sobald jemand übernimmt. [more+seat1] behalten")]
    [InlineData("eva", null, "Strahl überlastet: Taste loslassen", "Strahl überlastet: loslassen")]
    [InlineData("eva", null, "Unter 2 m/s aufsetzen.", "Unter 2 m/s aufsetzen.")]
    public void KeysBecomeSymbols(string mode, string? asked, string text, string says)
    {
        var hints = new TouchText();
        hints.Set(HintWay.Touch, mode, false, asked);
        Assert.Equal(says, Show(hints.Of(text)));
    }

    [Theory]
    [InlineData("Die Automatik zielt   ·   R  gedrückt halten", "Die Automatik zielt")]
    [InlineData("auf das Eis halten   ·   T  Automatik zielt", "Auf das Eis halten")]
    [InlineData("Q  oder E  halten", "Halten")]
    [InlineData("Einsteigen", "Einsteigen")]
    [InlineData("Seil knarrt", "Seil knarrt")]
    public void ButtonSaysWhatItDoes(string text, string says) => Assert.Equal(says, TouchText.Button(text));

    /// <summary>The note names the button with exactly the words that stand on it.</summary>
    [Fact]
    public void TheWayBackNamesItsButton()
    {
        var source = File.ReadAllText(Golden.PathOf("core/Game/Eva.cs"));
        Loc.Here = Lang.En;
        try
        {
            var hints = new TouchText();
            hints.Set(HintWay.Touch, "eva", false, null);
            Assert.Equal("No way back? Hold “Let LOT bring you back”.", hints.Of("No way back? F  hold: LOT steers the suit to the ship."));
        }
        finally
        {
            Loc.Here = null;
        }
        Assert.Contains("Loc.L(\"Von LOT zurückholen lassen\", \"Let LOT bring you back\")", source);
    }

    [Fact]
    public void AnswersChangeWithTheSituation()
    {
        var hints = new TouchText();
        hints.Set(HintWay.Touch, "eva", false, null);
        var first = hints.Of("MAUS  umsehen");
        Assert.Same(first, hints.Of("MAUS  umsehen"));
        var version = hints.Version;
        hints.Set(HintWay.Touch, "eva", false, null);
        Assert.Equal(version, hints.Version);
        hints.Set(HintWay.Touch, "eva", true, null);
        Assert.NotEqual(version, hints.Version);
        Assert.Equal("Linker Daumen: umsehen", hints.Of("MAUS  umsehen"));
        hints.Set(HintWay.Pad, "eva", true, null);
        Assert.Equal("[=Rechter Stick] umsehen", Show(hints.Of("MAUS  umsehen")));
        Assert.Equal("Die Automatik steuert   ·   Der linke Stick übernimmt", hints.Of("Die Automatik steuert   ·   Jede Steuertaste übernimmt"));
        Assert.Equal("[=A] Einsteigen an der Leiter", Show(hints.Of("F  Einsteigen an der Leiter")));
        Assert.Equal("X  auf das Eis halten", hints.Of("X  auf das Eis halten"));
        Assert.Equal("[=Linker Stick] Schub   ·   [=Rechter Stick gedrückt] Bremse", Show(hints.Of("W  Schub   ·   X  Bremse")));
    }

    [Fact]
    public void SymbolStaysWithItsWord()
    {
        var hints = new TouchText();
        hints.Set(HintWay.Touch, "flight", false, null);
        var pieces = RichText.Parse(hints.Of("T  Reiseflug   ·   M  Systemkarte"));
        Assert.Equal([new(TouchText.Open + "cruise", true), new("Reiseflug   ·   ", false), new(TouchText.Open + "more+map", true), new("Systemkarte", false)], pieces);
        hints.Set(HintWay.Pad, "flight", false, null);
        Assert.Equal([new("View", true), new("Karte", false)], RichText.Parse(hints.Of("M  Karte")));
    }

    private static string Show(string text) => text.Replace(TouchText.Open, '[').Replace(TouchText.Close, ']');
}
