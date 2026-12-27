using Echolot.Core;
using Echolot.Core.Ui;
using Echolot.Game.Dev;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// Every screen of the interface in German and English in sizes of the window from a small laptop to 4K and very wide: no text is cut off, leaves its button or
/// lies over another one. Pages longer than the window can be scrolled to their end. Goes through all bodies of the map and
/// all pages of the logbook as well. The same for touchscreens is part of <see cref="Ui_TouchSizes"/>.
/// </summary>
public sealed class Ui_AllTextsFit : UiPages
{
    private static readonly (int Width, int Height)[] Sizes = [(1280, 720), (1920, 1080), (2560, 1080), (3840, 2160), (5120, 1440)];

    private int _texts, _pages;
    private readonly HashSet<string> _known = [];

    protected override async Task Run()
    {
        var before = Loc.Lang;
        try
        {
            foreach (var (width, height) in Sizes)
            {
                foreach (var language in (Lang[])[Lang.De, Lang.En])
                {
                    Loc.Lang = language;
                    var bench = new UiBench(Root, width, height);
                    var where = $"{width} × {height} {Loc.Code}";
                    await Visit(bench, HudLab.States, where);
                    bench.Close();
                    await NextFrame();
                }
            }
        }
        finally
        {
            Loc.Lang = before;
        }
        GD.Print($"{_pages} pages with {_texts} texts looked at");
        Expect(_texts > 5000, "too few texts were seen, the check does not work");
    }

    private protected override async Task Look(UiBench bench, string where)
    {
        var texts = await bench.Look();
        _pages++;
        _texts += texts.Count;
        if (texts.Count == 0) Fail(where + ": nothing to be seen");
        foreach (var problem in bench.Problems(texts)) if (_known.Add($"{where} {problem}")) Fail($"{where}: {problem}");
    }
}
