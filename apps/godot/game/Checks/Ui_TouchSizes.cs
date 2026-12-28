using Echolot.Core;
using Echolot.Core.Ui;
using Echolot.Game.Dev;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// Everything the interface can show on phones and tablets, in German and English, with the camera hole left and right: whatever a finger can press is at
/// least 48 dp wide and high and 8 dp away from its neighbours, letters are large enough, everything lies inside of the safe area, and no text lies on
/// another one or on something to press.
/// </summary>
/// <remarks>ECHOLOT_SCREEN=1280x720 looks at one of the screens only: check.sh runs them side by side.</remarks>
public sealed class Ui_TouchSizes : UiPages
{
    /// <summary>In dp. What is said and what can be done right now is larger than the rest.</summary>
    private const float SmallestSide = 48, SmallestText = 12, SmallestSpeech = 15, Apart = 8;

    /// <summary>The sheet with all symbols is for whoever draws them.</summary>
    private static readonly string[] NotInTheGame = ["glyphs"];

    private readonly HashSet<string> _known = [];
    private int _texts, _pages, _parts, _targets;

    protected override async Task Run()
    {
        var before = Loc.Lang;
        var only = System.Environment.GetEnvironmentVariable("ECHOLOT_SCREEN");
        var screens = UiBench.Phones.Where(p => string.IsNullOrEmpty(only) || only == $"{p.Width}x{p.Height}").ToArray();
        Expect(screens.Length > 0, $"there is no screen {only}");
        try
        {
            foreach (var (width, height, dpi) in screens)
            {
                foreach (var hole in (Cutout[])[Cutout.Left, Cutout.Right])
                {
                    foreach (var language in (Lang[])[Lang.De, Lang.En])
                    {
                        Loc.Lang = language;
                        var bench = UiBench.Phone(Root, width, height, dpi, hole);
                        await Visit(bench, HudLab.States.Concat(HudLab.OnlyTouch).Except(NotInTheGame), $"{width} × {height}, hole {hole}, {Loc.Code},");
                        bench.Close();
                        await NextFrame();
                    }
                }
            }
        }
        finally
        {
            Loc.Lang = before;
        }
        GD.Print($"{_pages} pages in {_parts} parts with {_texts} texts and {_targets} things to press looked at");
        Expect(_texts > 3000 * screens.Length && _targets > 2000 * screens.Length, "too little was seen, the check does not work");
    }

    /// <summary>What is scrolled away is looked at as well, part by part. Whatever can be pressed has to be seen completely in one of them.</summary>
    private protected override async Task Look(UiBench bench, string where)
    {
        _pages++;
        await Part(bench, where);
        foreach (var area in Hand.All<ScrollArea>(bench.Ui))
        {
            if (area.Range <= 0 || !UiBench.Shown(area)) continue;
            var (before, step) = (area.At, 0.7f * (area.Size.Y - area.Soft));
            if (step < 1)
            {
                Report(where, $"an area to scroll is only {area.Size.Y} px high, all of it is soft edge");
                continue;
            }
            var hidden = Hand.All<Control>(area.Body).FindAll(c => c.MouseFilter == Control.MouseFilterEnum.Stop);
            for (var at = 0f; ; at += step)
            {
                area.At = at;
                if (area.At != before) await Part(bench, where);
                hidden.RemoveAll(c => Hand.Seen(c).Grow(1).Encloses(c.GetGlobalRect()));
                if (area.At >= area.Range) break;
            }
            foreach (var control in hidden) Report(where, $"{UiBench.NameOf(control)} is nowhere seen completely");
            area.At = before;
        }
    }

    /// <summary>What can be seen right now.</summary>
    private async Task Part(UiBench bench, string where)
    {
        _parts++;
        var texts = bench.Uncovered(await bench.Look());
        var targets = bench.Targets();
        _texts += texts.Count;
        _targets += targets.Count;
        if (texts.Count == 0) Report(where, "nothing to be seen");
        foreach (var problem in bench.Problems(texts)) Report(where, problem);
        foreach (var target in targets) if (target.On is null && UiBench.Hidden(bench.Ui, target.Name) is { } why) Report(where, $"{target.Name} {why}");
        var dp = bench.Ui.Metrics.Dp;
        Letters(texts, dp, bench.Ui.State.Spoken ?? "", where);
        Words(bench.Ui, texts, where);
        Sides(targets, bench.Ui.Metrics.Safe, dp, where);
        TextsOnTargets(texts, targets, where);
    }

    /// <summary>The same thing on many pages is told once for each screen.</summary>
    private void Report(string where, string problem)
    {
        var screen = where[..where.IndexOf(',')];
        if (_known.Add($"{screen} {problem}")) Fail($"{where}: {problem}");
    }

    private void Letters(List<UiBench.Seen> texts, float dp, string spoken, string where)
    {
        foreach (var t in texts)
        {
            // The name of who speaks and the number of the page are only labels beside what is said.
            var said = t.Owner is PromptsPart || (t.Owner is SubtitlePart && spoken.Contains(t.Text.Trim()));
            var least = said ? SmallestSpeech : SmallestText;
            // Half a pixel of rounding.
            if (t.Font + 0.5f < least * dp) Report(where, $"\"{t.Text}\" is only {t.Font / dp:0.0} dp high instead of {least} ({t.Owner.GetType().Name})");
        }
    }

    /// <summary>A word that is too long for its small button is left out: then only the symbol says what the button does.</summary>
    private void Words(GameUi ui, List<UiBench.Seen> texts, string where)
    {
        if (!ui.Touch.Playing) return;
        foreach (var t in ui.Touch.Shown)
            if (t.Spot == TouchSpot.Cell && t.Word.Length > 0 && !texts.Exists(s => s.Owner is TouchPart && s.Text == t.Word)) Report(where, $"\"{t.Word}\" does not fit on its button");
    }

    private void Sides(List<UiBench.Target> targets, Rect2 safe, float dp, string where)
    {
        for (var i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            var least = SmallestSide * dp - 1;
            if (t.Box.Size.X < least || t.Box.Size.Y < least) Report(where, $"{t.Name} is only {t.Box.Size.X / dp:0} × {t.Box.Size.Y / dp:0} dp");
            if (!safe.Grow(1).Encloses(t.Seen)) Report(where, $"{t.Name} at {t.Seen} lies outside of the safe area {safe}");
            for (var k = 0; k < i; k++)
            {
                var both = t.Seen.Intersection(targets[k].Seen);
                if (both.Size.X > 1 && both.Size.Y > 1) Report(where, $"{t.Name} lies over {targets[k].Name}");
                else if (t.Seen.Grow(0.5f * (Apart * dp - 1)).Intersects(targets[k].Seen.Grow(0.5f * (Apart * dp - 1)))) Report(where, $"{t.Name} is closer than {Apart} dp to {targets[k].Name}");
            }
        }
    }

    private void TextsOnTargets(List<UiBench.Seen> texts, List<UiBench.Target> targets, string where)
    {
        foreach (var text in texts)
        {
            // Names of bodies and of places outside belong to the picture and move with it.
            if (text.Owner is MapCanvas or MarkerNode or TagNode) continue;
            var box = UiBench.AreaOf(text.Owner) is { } area ? text.Box.Intersection(area.GetGlobalRect()) : text.Box;
            if (box.Size.Y < 0.5f * text.Box.Size.Y) continue;
            foreach (var target in targets)
            {
                if (Belongs(text, box, target)) continue;
                var both = box.Intersection(target.Seen);
                if (both.Size.X > 1.5f && both.Size.Y > 0.12f * box.Size.Y) Report(where, $"\"{text.Text}\" ({text.Owner.GetType().Name}) lies on {target.Name}");
            }
        }
    }

    /// <summary>A text on its own button, and what is said on the place that cuts it short.</summary>
    private static bool Belongs(in UiBench.Seen text, Rect2 box, in UiBench.Target target) => text.Owner switch
    {
        TouchPart => target.Seen.Grow(1).Encloses(box),
        // How far the thumb pushes, beside it.
        TouchStickPart when target.Name == "stick" => true,
        SubtitlePart when target.Name == "skip" => true,
        // The name of a slider stands in the room that belongs to it.
        PhotoBar when target.On is Echolot.Game.Ui.Slider => true,
        _ => target.On is not null && (target.On == text.Owner || target.On.IsAncestorOf(text.Owner)),
    };
}
