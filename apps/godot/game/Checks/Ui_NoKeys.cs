using System.Text.RegularExpressions;
using Echolot.Core;
using Echolot.Core.Ui;
using Echolot.Game.Dev;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>On a touchscreen no screen and no display names a key or the mouse. The texts themselves are looked at in TouchTextTests.</summary>
public sealed partial class Ui_NoKeys : Check
{
    [GeneratedRegex(@"^([A-Z]|Esc|Enter|Eingabe|Tab|Space|Shift|View|RT|LT)$|(^|\s)[A-ZÄÖÜ]{1,6} {2}\S|\b(\w+tasten?|Tasten?|MAUS|MOUSE|Maus\w*|[Mm]ouse|Klick\w*|[Cc]lick\w*|WASD|Umschalt|[Kk]eys?|Gamepad)\b|\b([Hh]alte|[Hh]old|[Dd]rücke|[Pp]ress) [A-Z]\b")]
    private static partial Regex Keyed();

    [GeneratedRegex("\uE000([^\uE001]+)\uE001")]
    private static partial Regex Symbol();

    /// <summary>Whatever key a text names: the symbol that takes its place can be drawn.</summary>
    private void Symbols()
    {
        var seen = new HashSet<string>();
        foreach (var mode in (string[])["flight", "cruise", "eva", "dive", "head", "photo", ""])
        {
            var text = new TouchText();
            text.Set(HintWay.Touch, mode, false, "");
            foreach (var key in Enumerable.Range('A', 26).Select(c => ((char)c).ToString()).Concat(["WASD", "SHIFT", "LEER", "SPACE", "STRG", "CTRL", "TAB", "ENTER", "ESC", "PFEILTASTEN", "F1", "RAD"]))
            {
                foreach (Match m in Symbol().Matches(text.Of(key + "  x"))) seen.UnionWith(m.Groups[1].Value.Split('+'));
            }
        }
        Expect(seen.Count > 10, $"only {seen.Count} symbols were found");
        foreach (var name in seen) Expect(name[0] == '=' || TouchGlyphs.Names.Contains(name), $"there is no symbol \"{name}\"");
    }

    protected override async Task Run()
    {
        Symbols();
        var before = Loc.Lang;
        var texts = 0;
        try
        {
            // A tablet has room for more: the whole list of the crew, for example.
            foreach (var (width, height, dpi) in ((int, int, int)[])[(1280, 720, 320), (2560, 1600, 320)])
            foreach (var language in (Lang[])[Lang.De, Lang.En])
            {
                Loc.Lang = language;
                var bench = UiBench.Phone(Root, width, height, dpi, Cutout.Left);
                foreach (var state in HudLab.States.Concat(HudLab.OnlyTouch))
                {
                    bench.Lab.Set(state);
                    bench.Frames(60);
                    foreach (var t in await bench.Look())
                    {
                        texts++;
                        // ECHOLOT and the code of a crew are written letter by letter.
                        if (t.Text.Length == 1 && t.Owner.GetType().Name is "MarkBlock" or "Shell" or "TextLayer") continue;
                        // Also the name of a button.
                        if (t.Text == "View" && t.Owner is TouchPart) continue;
                        // The key of a place on board is a digit.
                        var digit = t.Owner is CrewStripPart && t.Text.Length == 1 && char.IsDigit(t.Text[0]);
                        if (digit || Keyed().IsMatch(t.Text)) Fail($"{width} × {height} {Loc.Code} {state}: \"{t.Text}\" ({t.Owner.GetType().Name})");
                    }
                }
                bench.Close();
                await NextFrame();
            }
        }
        finally
        {
            Loc.Lang = before;
        }
        GD.Print($"{texts} texts looked at");
        Expect(texts > 3000, "too few texts were seen, the check does not work");
    }
}
