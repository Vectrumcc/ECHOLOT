using System.Globalization;

namespace Echolot.Core.Ui;

/// <summary>Compares the frame times with the classic and with the integrated displays, for one scene (game/Perf.cs).</summary>
public sealed class PerfDisplays(string quality, string scene)
{
    private const string Option = "--displays";

    private (double Frame, double Gpu)? _classic, _integrated;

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

    /// <summary>Medians in ms.</summary>
    public void Add(string displays, double frame, double gpu)
    {
        if (displays == "classic") _classic = (frame, gpu);
        else _integrated = (frame, gpu);
    }

    /// <summary>Integrated minus classic in ms; null as long as one of them is missing.</summary>
    public (double Frame, double Gpu)? Difference => _classic is { } c && _integrated is { } i ? (i.Frame - c.Frame, i.Gpu - c.Gpu) : null;

    /// <summary>The difference as it is printed.</summary>
    public string? Line => Difference is not { } d ? null
        : string.Format(CultureInfo.InvariantCulture, "{0,-8} {1,-18} integrated - classic: median {2:+0.00;-0.00;0.00} ms, gpu {3:+0.00;-0.00;0.00} ms", quality, scene, d.Frame, d.Gpu);
}
