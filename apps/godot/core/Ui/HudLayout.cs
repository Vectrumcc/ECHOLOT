namespace Echolot.Core.Ui;

/// <summary>Sizes and places of src/ui/style.css that depend on the window or on what else is on the screen.</summary>
public static class HudLayout
{
    /// <summary>The unit of all sizes: font-size of the root element.</summary>
    public static double Rem(double width, double height) => Math.Clamp(6 + Math.Min(0.0078 * width, 0.0139 * height), 14, 44);

    /// <summary>Smallest text on a touchscreen, dp.</summary>
    public const double SmallestText = 12;
    /// <summary>Smallest size of what is said and of what can be done right now, dp.</summary>
    public const double SmallestSpeech = 15;

    /// <summary>
    /// The unit on a touchscreen follows the hand and not the pixels: 13 dp on a phone, up to 18 on a large tablet. If a system reports
    /// a density that does not fit its screen, there are still 27 lines.
    /// </summary>
    /// <param name="dp">Pixels per dp, 1/160 inch.</param>
    public static double TouchRem(double width, double height, double dp)
    {
        var side = Math.Min(width / 1.6, height) / dp;
        return Math.Min(Math.Clamp(9.7 + 0.00909 * side, 12.6, 18) * dp, Math.Min(width / 1.6, height) / 27);
    }

    /// <summary>Size of letters in px. dp = 0 without a touchscreen: then there is no lower limit.</summary>
    public static int FontSize(double size, double rem, double dp, double smallest = SmallestText) => Math.Max(1, (int)Math.Round(dp > 0 ? Math.Max(size * rem, smallest * dp) : size * rem));

    /// <summary>Distance of the displays from the edge of the picture.</summary>
    public static double Edge(double width, double rem) => (width <= 1080 ? 1.4 : 2) * rem;

    /// <summary>Widest line of a subtitle: between the instruments on both sides.</summary>
    public static double SubtitleWidth(double width, double rem) => Math.Max(22 * rem, Math.Min(width - 41 * rem, 44 * rem));

    /// <summary>Letters that fit on one page (two lines) of a subtitle.</summary>
    public static int PageLength(double width, double rem) => (int)Math.Min(104, Math.Max(44, Math.Floor(SubtitleWidth(width, rem) / (rem * 1.32 * 0.5) * 2 * 0.9)));

    /// <summary>Width of a subtitle on the windscreen: what is free between the frames and beside the receiver, but enough for a sentence and not wider than elsewhere.</summary>
    public static double GlassWidth(double free, double rem) => Math.Clamp(free, 23.5 * rem, 44 * rem);

    /// <summary>Letters that fit on one page of a subtitle on the windscreen. A little less than elsewhere: in shorter lines a long word leaves more room unused.</summary>
    public static int GlassPageLength(double line, double rem) => (int)Math.Clamp(Math.Floor(line / (rem * 1.32 * 0.5) * 2 * 0.83), 44, 104);

    /// <summary>The same on a touchscreen, for lines of this width and letters of this size in px. A little less, so that long words do not need a third line.</summary>
    public static int TouchPageLength(double line, double letter) => (int)Math.Clamp(Math.Floor(line / (letter * 0.5) * 2 * 0.82), 40, 104);

    /// <summary>Height of the lower edge of the subtitles above the bottom of the picture.</summary>
    public static double SubtitleBottom(double height, double rem, bool boxed, bool cruise, bool landing) =>
        boxed ? 0.12 * height : cruise ? 9.4 * rem : landing ? 14.2 * rem : 2.6 * rem;

    /// <summary>
    /// The same for the column of prompts. While landing the subtitle stands higher, and the prompts go above it; in the browser
    /// version they lie on top of each other.
    /// </summary>
    /// <param name="duel">Fight with a prospector: the prompts stand lower, so that the ground in front of the feet stays free.</param>
    public static double PromptBottom(double height, double rem, bool boxed, bool landing, bool talking, bool duel = false) =>
        duel && talking ? 0.21 * height : boxed ? 0.3 * height : landing ? Math.Max(0.38 * height, talking ? 22.4 * rem : 0) : duel ? 0.09 * height : talking ? Math.Max(0.31 * height, 10.8 * rem) : 0.24 * height;

    public static double TitleBottom(double height, bool talking) => (talking ? 0.38 : 0.32) * height;
}
