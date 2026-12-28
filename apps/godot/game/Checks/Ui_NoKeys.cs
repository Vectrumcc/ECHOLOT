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
    [GeneratedRegex(@"^([A-Z]|Esc|Enter|Eingabe|Tab|Space|Shift|View|RT|LT)$|(^|\s)[A-ZÄÖÜ]{1,6} {2}\S|\b(Taste|Tasten|MAUS|MOUSE|Maus\w*|[Mm]ouse|Klick\w*|[Cc]lick\w*|Leertaste|WASD|Umschalt|Pfeiltasten?|[Aa]rrow keys?|any key|Gamepad)\b")]
    private static partial Regex Keyed();

    protected override async Task Run()
    {
        var before = Loc.Lang;
        var texts = 0;
        try
        {
            foreach (var language in (Lang[])[Lang.De, Lang.En])
            {
                Loc.Lang = language;
                var bench = UiBench.Phone(Root, 1280, 720, 320, Cutout.Left);
                foreach (var state in HudLab.States.Concat(HudLab.OnlyTouch))
                {
                    bench.Lab.Set(state);
                    bench.Frames(60);
                    foreach (var t in await bench.Look())
                    {
                        texts++;
                        // ECHOLOT and the code of a crew are written letter by letter.
                        if (t.Text.Length == 1 && t.Owner.GetType().Name is "MarkBlock" or "Shell" or "TextLayer") continue;
                        if (Keyed().IsMatch(t.Text)) Fail($"{Loc.Code} {state}: \"{t.Text}\" ({t.Owner.GetType().Name})");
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
        Expect(texts > 1500, "too few texts were seen, the check does not work");
    }
}
