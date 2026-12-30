using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>Colours and fonts of src/ui/style.css.</summary>
public static class Style
{
    public static readonly Color Ink = new("ede6d6");
    /// <summary>Signal orange.</summary>
    public static readonly Color Sig = new("ff7a33");
    /// <summary>Everything about hearing.</summary>
    public static readonly Color Ear = new("8fb7c9");
    /// <summary>Secondary text over the picture, and in menus.</summary>
    public static readonly Color DimHud = new(Ink, 0.84f), Dim = new(Ink, 0.68f);
    public static readonly Color Faint = new(Ink, 0.34f), Hair = new(Ink, 0.16f);
    public static readonly Color GoalInk = new("ffa877");
    /// <summary>Background of keys and notes; Band lies behind texts in the picture.</summary>
    public static readonly Color Shade = new(3 / 255f, 4 / 255f, 5 / 255f, 0.8f), Band = new(3 / 255f, 4 / 255f, 5 / 255f, 0.62f);

    /// <summary>In the frame of a key on the windscreen.</summary>
    public static readonly Color KeyGlass = new(3 / 255f, 4 / 255f, 5 / 255f, 0.42f);

    public static readonly Font Text = Load("barlow-latin-400-normal");
    public static readonly Font Medium = Load("barlow-latin-500-normal");
    public static readonly Font Big = Load("barlow-condensed-latin-300-normal");
    public static readonly Font Mono = Load("b612-mono-latin-400-normal");

    private static Font Load(string name)
    {
        var path = $"res://assets/fonts/{name}.woff2";
        if (ResourceLoader.Exists(path))
        {
            var font = Render.Assets.Keep<FontFile>(path);
            // By itself Godot moves letters above 20 px by whole pixels only: lines would become longer than in the browser.
            font.SubpixelPositioning = TextServer.SubpixelPositioning.OneQuarter;
            return font;
        }
        GD.PushError($"Font missing: {path}. Run apps/godot/tools/assets.mjs and import the project.");
        return ThemeDB.FallbackFont;
    }
}

/// <summary>Size of the window and the unit of all sizes, 1 rem of the style sheet.</summary>
/// <param name="Shape">The touchscreen, or None: then all sizes are those of the browser version.</param>
public readonly record struct Metrics(float Width, float Height, float Rem, ScreenShape Shape = default)
{
    public static Metrics Of(Vector2 size, ScreenShape shape = default) =>
        new(size.X, size.Y, (float)(shape.Touch ? HudLayout.TouchRem(size.X, size.Y, shape.Dp) : HudLayout.Rem(size.X, size.Y)), shape);

    /// <summary>Everything is as large as fingers and a small screen need it, and stays inside of <see cref="Safe"/>.</summary>
    public bool Touch => Shape.Touch;
    /// <summary>1/160 inch in px; 0 without a touchscreen.</summary>
    public float Dp => (float)Shape.Dp;
    /// <summary>Smallest side of anything that can be touched, px.</summary>
    public float Target => Mathf.Ceil(48 * Dp);
    /// <summary>Smallest distance between two things that can be touched, px.</summary>
    public float Gap => Mathf.Ceil(8 * Dp);
    /// <summary>The size of something that can be pressed, large enough for a finger.</summary>
    public Vector2 Reach(Vector2 size) => Touch ? new Vector2(Mathf.Max(size.X, Target), Mathf.Max(size.Y, Target)) : size;

    // The limits of the style sheet for small windows. With fingers the letters grow and not the window, so the room is counted in rem.
    /// <summary>Little room to the side: one column instead of two.</summary>
    public bool Narrow => Touch ? Width < 70 * Rem : Width <= 1080;
    /// <summary>Very little room to the side.</summary>
    public bool Tiny => Touch ? Width < 60 * Rem : Width <= 900;
    /// <summary>Little room in height.</summary>
    public bool Low => Touch ? Height < 44 * Rem : Height <= 620;

    /// <summary>The part of the picture without the camera hole and the bar for gestures; without a touchscreen all of it.</summary>
    public Rect2 Safe => new((float)Shape.Left, (float)Shape.Top, Width - (float)(Shape.Left + Shape.Right), Height - (float)(Shape.Top + Shape.Bottom));

    /// <summary>Distance of the displays from the edge of the picture.</summary>
    public float Edge => Touch ? Mathf.Round(16 * Dp) : (float)HudLayout.Edge(Width, Rem);
    /// <summary>A thin line: whole pixels, at least one.</summary>
    public float Line => Mathf.Floor(Mathf.Max(1, Rem / 16));
    /// <summary>Font size in px of what is said and of what can be done right now: at least 15 dp on a touchscreen.</summary>
    public int Speech(float rem) => Touch ? HudLayout.FontSize(rem, Rem, Dp, HudLayout.SmallestSpeech) : Font(rem);
    /// <summary>Font size in px.</summary>
    public int Font(float rem) => Touch ? HudLayout.FontSize(rem, Rem, Dp) : Mathf.Max(1, Mathf.RoundToInt(rem * Rem));
}

internal static class Zones
{
    public static Rect2 Rect(this in Zone z) => new((float)z.X, (float)z.Y, (float)z.W, (float)z.H);
}
