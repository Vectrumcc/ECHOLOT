using Echolot.Core;
using Echolot.Core.Story;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>Everything that is said in the story takes at most two lines at a time on every phone and tablet, in both languages.</summary>
public sealed class Ui_SubtitlesFit : Check
{
    protected override async Task Run()
    {
        var before = Loc.Lang;
        var pages = 0;
        try
        {
            foreach (var (width, height, dpi) in UiBench.Phones)
            foreach (var language in (Lang[])[Lang.De, Lang.En])
            {
                Loc.Lang = language;
                var bench = UiBench.Phone(Root, width, height, dpi, Cutout.Left);
                bench.Lab.Set("hud");
                bench.Frames(2);
                var part = bench.Ui.Subtitles;
                foreach (var line in Lines.All.Concat(Lines.OfCrew))
                {
                    foreach (var page in RichText.Pages(line.Text, bench.Ui.State.PageLength))
                    {
                        pages++;
                        if (part.LinesOf(page) > 2) Fail($"{width} × {height} {Loc.Code} {line.Id}: {part.LinesOf(page)} lines for \"{page}\"");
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
        GD.Print($"{pages} pages of subtitles looked at");
        Expect(pages > 5000, "too few subtitles were seen, the check does not work");
    }
}
