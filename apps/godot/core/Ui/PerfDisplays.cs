using System.Globalization;

namespace Echolot.Core.Ui;

/// <summary>Compares the times with the classic and with the integrated displays, for one scene and one way of measuring (game/Perf.cs).</summary>
/// <param name="kind">"hidden" or "played", see <see cref="Notes"/>.</param>
public sealed class PerfDisplays(string quality, string scene, string kind)
{
    /// <summary>In ms: median and 95 % of the whole frame, medians of processor and graphics card.</summary>
    public readonly record struct Times(double Median, double P95, double Cpu, double Gpu)
    {
        public static Times operator -(Times a, Times b) => new(a.Median - b.Median, a.P95 - b.P95, a.Cpu - b.Cpu, a.Gpu - b.Gpu);
    }

    private const string Option = "--displays";

    private Times? _classic, _integrated;

    /// <summary>Which displays are to be measured, in this order; empty without the option.</summary>
    public static string[] Of(string[] args)
    {
        var i = Array.IndexOf(args, Option);
        if (i < 0) return [];
        var names = i + 1 < args.Length ? args[i + 1].Split(',') : [];
        if (names.Length == 0 || names.Distinct().Count() < names.Length || names.Any(n => n is not ("classic" or "integrated")))
            throw new ArgumentException($"{Option} needs classic, integrated or both: {Option} classic,integrated");
        return names;
    }

    public void Add(string displays, Times times)
    {
        if (displays == "classic") _classic = times;
        else _integrated = times;
    }

    /// <summary>Integrated minus classic; null as long as one of them is missing.</summary>
    public Times? Difference => _classic is { } c && _integrated is { } i ? i - c : null;

    /// <summary>What the slowest computer may pay for the integrated displays, and from where on another way is needed; docs/PLAN_HUD.md, ms.</summary>
    private const double Limit = 0.5, TooMuch = 1;

    /// <summary>The limit counts for the median of the hidden frames at the lowest quality only.</summary>
    public string? Verdict => Difference is not { } d || kind != "hidden" || quality != "niedrig" ? null
        : _classic!.Value.Median <= 0 || _integrated!.Value.Median <= 0 ? "no result: too slow to be measured like this"
        : Math.Round(d.Median, 2) switch
        {
            <= Limit => "within the limit of 0.50 ms",
            <= TooMuch => "above the limit of 0.50 ms",
            _ => "far too much: above 1.00 ms another way is needed",
        };

    /// <summary>The difference as it is printed.</summary>
    public string? Line => Difference is not { } d ? null
        : string.Format(CultureInfo.InvariantCulture, "{0,-8} {1,-18} {2,-7} integrated - classic: median {3:+0.00;-0.00;0.00}, 95 % {4:+0.00;-0.00;0.00}, cpu {5:+0.00;-0.00;0.00}, gpu {6:+0.00;-0.00;0.00} ms{7}",
            quality, scene, kind, d.Median, d.P95, d.Cpu, d.Gpu, Verdict is { } v ? ", " + v : "");

    /// <summary>What the numbers contain and what they do not; the last lines of the result.</summary>
    public static IReadOnlyList<string> Notes =>
    [
        "The number that decides: median in the lines \"hidden\" at quality niedrig. On the slowest computer it may be 0.50 ms more, not above 1.00 ms.",
        "The other numbers help to find out where the time goes:",
        "hidden  Frames that are not shown, as without --displays. The finished displays are in them, but never the drawing of a value that has",
        "        changed: the numbers are too small by that, for both kinds of displays. cpu is the step of the game, gpu the main picture only.",
        "played  Ordinary frames, all of them shown. On foot the ship stands 40 m away, and the figure walks and looks around, so distance and",
        "        instruments change. cpu is everything until Godot begins to draw: game, interface and the drawing of changed values. It is an",
        "        average, because values change in few frames and a median would not show that. gpu is the main picture only here too, because",
        "        Godot does not report the small pictures for cockpit and helmet: made/s says how many of them were made per second, each how long",
        "        the graphics card takes for one, measured afterwards. Every change of an instrument in the helmet makes two of them.",
        "        The time in which Godot hands the frame over is only in median and 95 %. If the system shows every frame in step with the",
        "        screen, these two are the times of the screen, and only cpu and gpu can be compared.",
        "The first of the two kinds may still pay for something that is made once. If in doubt, measure again with --displays integrated,classic.",
    ];
}
