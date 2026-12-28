using Echolot.Core;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// While playing on a touchscreen: no display lies on another one, on a control or beyond the safe area, nothing is too small to be read, and the
/// readings one cannot do without are there on the smallest phone too.
/// </summary>
public sealed class Ui_Displays : Check
{
    private static readonly string[] States =
    [
        "hud", "white", "aid", "eva", "cruise", "lone", "markers", "touchland", "dark", "dive", "fight", "ice", "icein", "title",
        "crewhud", "crewhead", "crewcruise", "crewice", "crewflash", "crewout", "crewdown",
    ];

    /// <summary>What has to be there, in German.</summary>
    private static readonly Dictionary<string, string[]> Needed = new()
    {
        ["hud"] = ["Tempo", "Höhe", "Sinken", "Horcher", "Fliege zum Mond", "Mond"],
        ["white"] = ["Tempo", "Höhe", "Sinken", "Horcher", "Treibstoff unter 20 %", "Sinkrate zu hoch"],
        ["aid"] = ["Tempo", "Über Grund", "Sinken", "Drift", "Hang", "Kormoran"],
        ["eva"] = ["Sauerstoff", "Kormoran", "Horcher"],
        ["cruise"] = ["Erde", "Jupiter"],
        ["dive"] = ["Tiefe", "Fahrt", "Horcher"],
        ["icein"] = ["Tempo", "Höhe"],
        ["crewhead"] = ["429 km"],
    };

    private int _texts;
    private readonly HashSet<string> _known = [];

    protected override async Task Run()
    {
        var before = Loc.Lang;
        try
        {
            foreach (var (width, height, dpi) in UiBench.Phones)
            foreach (var language in (Lang[])[Lang.De, Lang.En])
            foreach (var hole in (Cutout[])[Cutout.Left, Cutout.Right])
            {
                Loc.Lang = language;
                var bench = UiBench.Phone(Root, width, height, dpi, hole);
                foreach (var left in (bool[])[false, true])
                {
                    foreach (var state in States) await State(bench, state, left, $"{width}x{height} {Loc.Code} hole {hole}{(left ? " left-handed" : "")} {state}");
                }
                bench.Close();
                await NextFrame();
            }
        }
        finally
        {
            Loc.Lang = before;
        }
        GD.Print($"{_texts} texts looked at");
        Expect(_texts > 5000, "too few texts were seen, the check does not work");
    }

    private async Task State(UiBench bench, string state, bool left, string where)
    {
        bench.Lab.Set(state);
        bench.Lab.Game.Settings.LeftHanded = left;
        bench.Ui.ApplySettings();
        bench.Frames(60);
        var ui = bench.Ui;
        var m = ui.Metrics;
        var texts = await bench.Look();
        _texts += texts.Count;
        void Bad(string what)
        {
            if (_known.Add($"{where}: {what}")) Fail($"{where}: {what}");
        }
        foreach (var problem in bench.Problems(texts)) Bad(problem);
        var zones = new (string Name, Rect2 Box)[] { ("corner", ui.Plan.Corner.Rect()), ("buttons", ui.Plan.Buttons.Rect()), ("stick", ui.Plan.StickRest.Rect()), ("actions", ui.Plan.Actions.Rect()) };
        foreach (var t in texts)
        {
            // Names of places in the picture may lie anywhere in it; held at its edge they have to stand free.
            var marker = t.Owner as MarkerNode;
            if (marker is not null && !m.Safe.Grow(1).Encloses(t.Box)) Bad($"the name \"{t.Text}\" at {t.Box} is not inside {m.Safe}");
            if (marker is { View.Edge: MarkerEdge.None } || t.Owner is TagNode) continue;
            // The controls themselves are looked at in Ui_TouchSizes.
            if (t.Owner is TouchPart or TouchStickPart) continue;
            if (!m.Safe.Grow(1).Encloses(t.Box)) Bad($"\"{t.Text}\" at {t.Box} is not inside {m.Safe}");
            foreach (var (name, zone) in zones)
            {
                if (name == "actions" && ui.State.Prompts.Count == 0 && t.Owner is not SubtitlePart) continue;
                var both = t.Box.Intersection(zone);
                if (both.Size.X > 1.5f && both.Size.Y > 0.15f * t.Box.Size.Y) Bad($"\"{t.Text}\" lies on {name} ({t.Owner.GetType().Name})");
            }
            if (marker is null) continue;
            // Between the goal and the readings it would look like one more reading.
            var row = new Rect2((float)ui.Plan.Goal.X, (float)ui.Plan.Strip.Y, (float)(ui.Plan.Corner.Right - ui.Plan.Goal.X), (float)ui.Plan.Strip.H);
            if (t.Box.Intersects(row) && texts.Any(o => o.Owner is StripPart)) Bad($"the marker \"{t.Text}\" stands in the row of the readings");
            foreach (var other in texts)
            {
                if (other.Owner == t.Owner || other.Owner is TagNode) continue;
                var both = t.Box.Intersection(other.Box);
                if (both.Size.X > 2 && both.Size.Y > 0.15f * t.Box.Size.Y) Bad($"the marker \"{t.Text}\" lies on \"{other.Text}\" ({other.Owner.GetType().Name})");
            }
        }
        if (Loc.En || !Needed.TryGetValue(state, out var needed)) return;
        foreach (var word in needed) if (!texts.Any(t => t.Text.Contains(word, StringComparison.Ordinal))) Bad($"\"{word}\" is missing");
    }
}
