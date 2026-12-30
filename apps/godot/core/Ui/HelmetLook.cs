using Echolot.Core.Maths;

namespace Echolot.Core.Ui;

/// <summary>
/// What mist and golden visor do to the instruments in the helmet. The interface lies above the final picture, where visor.glsl has already
/// drawn both, so the instruments get their share on their own. All values 0…1, at the upper and at the lower edge of the instruments.
/// </summary>
public readonly record struct HelmetLook(double MistTop, double MistBottom, double GoldTop, double GoldBottom)
{
    /// <summary>
    /// Least opacity that mist and flicker together leave. A letter in front of black then still gives 70 % of its light: opacity counts before
    /// the display makes light of the value, so 0.7 would only leave 46 %.
    /// </summary>
    public const double Faintest = 0.86;
    /// <summary>
    /// Colour of the golden visor in the shader, brightened until its red is full, and mixed with a quarter of white. The full colour would take a
    /// third of the light away from warm white letters; this one takes a quarter, or a sixth from the orange ones.
    /// </summary>
    public static readonly DVec3 Tint = new DVec3(0.36, 0.285, 0.165) / 0.36 * 0.75 + new DVec3(0.25, 0.25, 0.25);

    /// <summary>Most mist that the shader draws.</summary>
    private const double Thickest = 0.7;
    /// <summary>A smaller difference cannot be seen, and nothing has to be sent to the graphics card.</summary>
    private const double Step = 1 / 64.0;

    /// <param name="pane">Where the instruments stand.</param>
    /// <param name="fog">Eva.VisorFog.</param>
    /// <param name="gold">Eva.VisorGold.</param>
    public static HelmetLook Of(HelmetPane pane, double fog, double gold) =>
        new(Mist(pane, 0, fog), Mist(pane, 1, fog), Gold(pane, 0, gold), Gold(pane, 1, gold));

    /// <summary>Strength of the letters, with everything that takes some of it.</summary>
    /// <param name="flicker">See <see cref="LowAirFlicker"/>.</param>
    public static double Strength(double mist, double flicker) => Math.Max(Faintest, (1 - 0.12 * mist) * flicker);

    /// <summary>As in the shader, with the middle of its noise.</summary>
    private static double Mist(HelmetPane pane, double part, double fog)
    {
        var (x, y, asp, rim) = pane.Place(part);
        var low = MathX.Smoothstep(0.45, 1.2, -y + Math.Abs(x) * 0.12 / asp) * MathX.Smoothstep(-0.42, -0.02, rim + 0.04);
        return Rounded(Math.Min(fog * low, Thickest) / Thickest);
    }

    /// <summary>The edge of the visor comes down from above. It passes within a fifth of a second, so it is drawn wider here.</summary>
    private static double Gold(HelmetPane pane, double part, double gold)
    {
        if (gold <= 0) return 0;
        var (x, y, asp, _) = pane.Place(part);
        var edge = MathX.Lerp(1.35, -1.5, gold) + 0.10 * x * x / (asp * asp);
        return Rounded(MathX.Smoothstep(-0.06, 0.06, y - edge));
    }

    private static double Rounded(double v) => MathX.Round(v / Step) * Step;
}

/// <summary>
/// The oxygen has become low: the instrument dims three times, softly and never faster than three times per second, and then stays as it
/// is. It never goes out.
/// </summary>
public sealed class LowAirFlicker
{
    private const int Times = 3;
    /// <summary>Seconds from one to the next, how long each lasts, and how long it is quiet afterwards at least.</summary>
    private const double Every = 0.42, Lasts = 0.24, Pause = 10;

    private double _since = Pause;
    private bool _low;

    /// <summary>1 = full.</summary>
    public double Strength { get; private set; } = 1;

    /// <summary>The instrument has just appeared: what is low already does not flicker.</summary>
    public void Reset(bool low)
    {
        (_low, _since, Strength) = (low, Pause, 1);
    }

    /// <param name="real">Real seconds since the last frame.</param>
    public void Follow(double real, bool low)
    {
        _since += real;
        if (low && !_low && _since >= Pause) _since = 0;
        _low = low;
        var n = Math.Floor(_since / Every);
        var part = (_since - n * Every) / Lasts;
        Strength = n >= Times || part >= 1 ? 1 : 1 - (1 - HelmetLook.Faintest) * Math.Sin(Math.PI * part);
    }
}
