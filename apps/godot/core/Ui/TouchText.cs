using System.Text.RegularExpressions;

namespace Echolot.Core.Ui;

/// <summary>What the player has in the hand on a phone or tablet.</summary>
public enum HintWay { Touch, Pad }

/// <summary>
/// The hints of the game name keys ("F  Öffnen", "MAUS  umsehen"). On a touchscreen this puts the symbols of the buttons in their place, and says in
/// words what is done by dragging. The texts themselves stay as they are, because they are the ones of the browser version.
/// </summary>
/// <remarks>
/// A symbol stands in the text as <see cref="Open"/>, name, <see cref="Close"/>; <see cref="RichText.Parse"/> makes a key of it, and Ui/Pen draws it.
/// </remarks>
public sealed partial class TouchText
{
    /// <summary>Begin and end of a symbol in a text. Letters that no font and no text has.</summary>
    public const char Open = '\uE000', Close = '\uE001';
    /// <summary>In a symbol: this stands in front of a word instead of a symbol, the name of a button of a gamepad.</summary>
    public const char Named = '=';
    /// <summary>Between two symbols that are touched one after the other.</summary>
    public const char Then = '+';

    /// <summary>So many texts are remembered. Some contain numbers and are always new.</summary>
    private const int Most = 60;

    private readonly Dictionary<string, string> _known = [];

    public HintWay Way { get; private set; }
    /// <summary>As in <see cref="TouchNames"/>: "flight", "eva", "dive", "head".</summary>
    public string Mode { get; private set; } = "flight";
    public bool LeftHanded { get; private set; }
    /// <summary>What the story waits for. It has a button of its own, even if it lies in the drawer otherwise.</summary>
    public string? Asked { get; private set; }
    /// <summary>Counts up when the same text reads differently from now on.</summary>
    public int Version { get; private set; }

    public void Set(HintWay way, string mode, bool leftHanded, string? asked)
    {
        if (way == Way && mode == Mode && leftHanded == LeftHanded && asked == Asked) return;
        (Way, Mode, LeftHanded, Asked) = (way, mode, leftHanded, asked);
        Forget();
    }

    /// <summary>The language has changed.</summary>
    public void Forget()
    {
        _known.Clear();
        Version++;
    }

    /// <summary>The text for a touchscreen. The same object for the same text until something changes.</summary>
    public string Of(string text)
    {
        if (_known.TryGetValue(text, out var known)) return known;
        if (_known.Count >= Most) _known.Clear();
        return _known[text] = Way == HintWay.Pad ? OnPad(text) : OnTouch(text);
    }

    private string OnTouch(string text)
    {
        var (right, left) = (Loc.L("Rechter Daumen: ", "Right thumb: "), Loc.L("Linker Daumen: ", "Left thumb: "));
        var thumb = LeftHanded ? left : right;
        text = Clear(text);
        text = Forward().Replace(text, m => Sign("stick") + Loc.L(" vor und zurück", " forward and back"));
        text = Walk().Replace(text, Sign("stick") + " ");
        text = Mode == "eva" ? Run().Replace(text, m => Loc.L($"{Sign("stick")} ganz nach außen: laufen", $"{Sign("stick")} all the way out: run")) : text;
        text = Wheel().Replace(text, m => Mode == "head" ? Sign("nearer") + " " : Loc.L("zwei Finger: ", "two fingers: "));
        text = Turn().Replace(text, m => thumb + m.Groups[1].Value.ToLowerInvariant());
        text = MouseFirst().Replace(text, m => m.Groups[1].Value.ToUpperInvariant());
        // What F does is a button with words in the middle of the picture, without a symbol.
        text = Use().Replace(text, m => m.Groups[1].Value);
        text = Capitals(text);
        return Key().Replace(text, m => SignOf(m.Groups[2].Value) is { } sign ? m.Groups[1].Value + sign + " " : m.Value);
    }

    /// <summary>Capital letters at the beginning, behind a dot between two hints and behind the end of a sentence.</summary>
    private static string Capitals(string text) => Capital().Replace(text, m => m.Value.ToUpperInvariant());

    /// <summary>Whole phrases about keys, in the way in which the other texts write them, or in words.</summary>
    private static string Clear(string text)
    {
        text = MouseOrKey().Replace(text, "R  ");
        text = Pressed().Replace(text, m => m.Value[0] == '1' ? "übernimmt" : "takes over");
        text = AnyKey().Replace(text, m => m.Value[0] == 'E' ? "Tippen" : "Tap");
        text = Steers().Replace(text, m => m.Value[0] == 'J' ? "Der Stick" : "The stick");
        text = Recall().Replace(text, m => m.Value.StartsWith("F  halten", StringComparison.Ordinal) ? "Halte „Von LOT zurückholen lassen“" : "Hold “Let LOT bring you back”");
        text = LetGo().Replace(text, "$1");
        return Lone().Replace(text, m => (m.Groups[3].Success ? " und " : " and ") + m.Groups[2].Value + "  " + (m.Groups[3].Success ? "halten" : "hold"));
    }

    internal static string Sign(string name) => Open + name + Close;

    /// <summary>The symbol of the button that does the same as this key, null = no such key.</summary>
    private string? SignOf(string key)
    {
        if (key is "W" or "S" or "A" or "D") return Sign("stick");
        if (ActionOf(key) is not { } action) return null;
        var symbol = TouchNames.Symbol(action, Mode);
        return Sign(InDrawer(action) ? "more" + Then + symbol : symbol);
    }

    /// <summary>Action of a key as the texts write it; null = none.</summary>
    public static string? ActionOf(string key) => key == "SHIFT" ? "boost" : TouchControls.Keys.GetValueOrDefault(key);

    /// <summary>Behind the button with the three dots, unless the story asks for it (TouchControls.Situation).</summary>
    private bool InDrawer(string action)
    {
        if (action == Asked) return false;
        return action switch
        {
            "map" or "log" or "photo" or "view" or "lights" or "visor" or "receiver" or "horizon" or "decouple" or "group" or "seat1" or "seat2" or "seat3" or "seat4" => true,
            "rollLeft" or "rollRight" => Mode == "flight" && Asked is not ("rollLeft" or "rollRight"),
            _ => false,
        };
    }

    /// <summary>For a button: only what it does itself, without the hints for others, and with a capital letter.</summary>
    public static string Button(string text)
    {
        text = Wheel().Replace(Either().Replace(Clear(text), "$1"), "");
        var word = "";
        foreach (var part in text.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Length > 0 && Key().IsMatch(part)) continue;
            word += (word.Length > 0 ? " · " : "") + Key().Replace(part, "$1");
        }
        return Capitals(word);
    }

    /// <summary>Without any symbols, for the screens in the cockpit, which are part of the ship.</summary>
    public static string Words(string text)
    {
        text = Clear(text);
        text = MouseFirst().Replace(text, m => m.Groups[1].Value);
        text = Wheel().Replace(text, "");
        text = Walk().Replace(text, "");
        text = Either().Replace(text, "$1");
        text = Key().Replace(text, m => ActionOf(m.Groups[2].Value) is null && m.Groups[2].Value is not ("W" or "S") ? m.Value : m.Groups[1].Value);
        return Capitals(text);
    }

    // ---------- Gamepad ----------

    private static string OnPad(string text)
    {
        text = MouseOrKey().Replace(text, "R  ");
        text = Steers().Replace(text, m => m.Value[0] == 'J' ? "Der linke Stick" : "The left stick");
        text = Walk().Replace(text, Pad(Loc.L("Linker Stick", "Left stick")) + " ");
        text = Wheel().Replace(text, Pad(Loc.L("Linker Stick", "Left stick")) + " ");
        text = MouseFirst().Replace(text, m => Pad(Loc.L("Rechter Stick", "Right stick")) + " " + m.Groups[1].Value);
        // These speak of the gamepad already.
        if (OfPad().IsMatch(text)) return text;
        return Key().Replace(text, m => PadName(m.Groups[2].Value) is { } name ? m.Groups[1].Value + Pad(name) + " " : m.Value);
    }

    private static string Pad(string name) => Open.ToString() + Named + name + Close;

    /// <summary>The names are the ones of the page about the controls.</summary>
    private static string? PadName(string key) => key switch
    {
        "F" => "A",
        "R" => "X",
        "V" => "Y",
        "LEER" => "RT",
        "C" => "LT",
        "Q" => "LB",
        "E" => "RB",
        "W" or "S" => Loc.L("Linker Stick", "Left stick"),
        "SHIFT" => Loc.L("Linker Stick gedrückt", "Left stick pressed"),
        "X" or "K" => Loc.L("Rechter Stick gedrückt", "Right stick pressed"),
        "L" => Loc.L("Steuerkreuz hoch", "D-pad up"),
        "G" => Loc.L("Steuerkreuz runter", "D-pad down"),
        "N" => Loc.L("Steuerkreuz links", "D-pad left"),
        "T" or "B" or "1" or "2" or "3" or "4" => Loc.L("Steuerkreuz rechts", "D-pad right"),
        "M" => "View",
        _ => null,
    };

    // ---------- What the texts look like ----------

    [GeneratedRegex(@"(^|\s)([A-ZÄÖÜ0-9]{1,6}) {2}(?=\S)")]
    private static partial Regex Key();

    /// <summary>"hin und F halten", "go there and hold F": the only keys without two spaces after them.</summary>
    [GeneratedRegex(@"( und | and hold )([A-Z])( halten)?$")]
    private static partial Regex Lone();

    [GeneratedRegex(@"\bR  (?:oder linke Maustaste|or left mouse button:) ")]
    private static partial Regex MouseOrKey();

    [GeneratedRegex(@"\bW  (?:vorwärts|forward)\s+·\s+S  (?:zurück|back)\b")]
    private static partial Regex Forward();

    [GeneratedRegex(@"(^|\s)F  ")]
    private static partial Regex Use();

    [GeneratedRegex(@"\bWASD  ")]
    private static partial Regex Walk();

    [GeneratedRegex(@"\bSHIFT  (?:laufen|run)\b")]
    private static partial Regex Run();

    [GeneratedRegex(@"\b(?:Mausrad|Mouse wheel)  ")]
    private static partial Regex Wheel();

    [GeneratedRegex(@"\b(?:MAUS|MOUSE)  (Nicken und Gieren|umsehen|pitch and yaw|look around)\b")]
    private static partial Regex Turn();

    [GeneratedRegex(@"\b(?:MAUS|MOUSE)  (\w)")]
    private static partial Regex MouseFirst();

    [GeneratedRegex(@"(?<=sobald jemand )1 drückt|(?<=as soon as someone )presses 1")]
    private static partial Regex Pressed();

    /// <summary>What to hold is the button with these words (Eva): it is there for as long as the ship is out of reach.</summary>
    [GeneratedRegex("F  halten: LOT steuert den Anzug zum Schiff|F  hold: LOT steers the suit to the ship")]
    private static partial Regex Recall();

    /// <summary>How to take over from the autopilot.</summary>
    [GeneratedRegex("Jede Steuertaste(?= übernimmt)|Any control key(?= takes over)")]
    private static partial Regex Steers();

    [GeneratedRegex(@"Eine Taste drücken|Press any key")]
    private static partial Regex AnyKey();

    [GeneratedRegex(@"(?:Taste )?(loslassen|let go)(?: of the key)?$")]
    private static partial Regex LetGo();

    [GeneratedRegex(@"\b[A-Z]+  (?:oder|or) [A-Z]  (\w+(?: \w+)?)")]
    private static partial Regex Either();

    [GeneratedRegex(@"(?:^|(?<=·\s+)|(?<=[.!?] ))\p{Ll}")]
    private static partial Regex Capital();

    [GeneratedRegex(@"\bA  (?:am |hold|halten|gedrückt|keep)|\bX  (?:auf das Eis|hold|gedrückt)|Steuerkreuz|D-pad")]
    private static partial Regex OfPad();
}
