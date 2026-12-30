using Echolot.Core;
using Echolot.Core.Story;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// Everything that is said in the story takes at most two lines at a time on every phone and tablet, and on the windscreen of the cockpit with every field
/// of view, in both languages.
/// </summary>
public sealed class Ui_SubtitlesFit : Check
{
    /// <summary>Windows on a desk: usual, large, narrow and very wide.</summary>
    public static readonly (int Width, int Height)[] Windows = [(1280, 720), (1920, 1080), (1024, 768), (3440, 1440)];

    protected override async Task Run()
    {
        var before = Loc.Lang;
        int pages = 0, glass = 0;
        try
        {
            foreach (var (width, height, dpi) in UiBench.Phones)
            foreach (var language in (Lang[])[Lang.De, Lang.En])
            {
                Loc.Lang = language;
                var bench = UiBench.Phone(Root, width, height, dpi, Cutout.Left);
                bench.Lab.Set("hud");
                bench.Frames(2);
                pages += Read(bench, $"{width} × {height}");
                bench.Close();
                await NextFrame();
            }
            foreach (var (width, height) in Windows)
            foreach (var fov in (double[])[50, 62, 90])
            foreach (var language in (Lang[])[Lang.De, Lang.En])
            {
                Loc.Lang = language;
                var bench = new UiBench(Root, width, height);
                (bench.Lab.Displays, bench.Lab.Fov) = ("integrated", fov);
                bench.Lab.Set("cabinasking");
                bench.Frames(4);
                var where = FormattableString.Invariant($"windscreen {width} × {height}, {fov}°");
                Expect(bench.Ui.Glass.On, $"{where}: the subtitle does not stand on the windscreen");
                Expect(bench.Ui.State.PageLength >= 58, $"{where}: only {bench.Ui.State.PageLength} letters on a page");
                glass += Read(bench, where);
                bench.Close();
                await NextFrame();
            }
        }
        finally
        {
            Loc.Lang = before;
        }
        GD.Print($"{pages} pages of subtitles looked at, and {glass} on the windscreen");
        Expect(pages > 5000 && glass > 8000, "too few subtitles were seen, the check does not work");
    }

    /// <summary>Everything that is said, as this window divides it.</summary>
    private int Read(UiBench bench, string where)
    {
        var pages = 0;
        var part = bench.Ui.Subtitles;
        foreach (var line in Lines.All.Concat(Lines.OfCrew))
        {
            foreach (var page in RichText.Pages(line.Text, bench.Ui.State.PageLength))
            {
                pages++;
                if (part.LinesOf(page) > 2) Fail($"{where} {Loc.Code} {line.Id}: {part.LinesOf(page)} lines for \"{page}\"");
            }
        }
        return pages;
    }
}
