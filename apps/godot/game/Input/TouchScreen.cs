using Echolot.Core.Game;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game;

/// <summary>What the system says about the touchscreen.</summary>
public static class TouchScreen
{
    /// <summary>A phone or tablet. "--touch" after "--" makes the same of a computer, to try things out.</summary>
    public static bool Phone { get; } = OS.HasFeature("mobile") || Array.IndexOf(OS.GetCmdlineUserArgs(), "--touch") >= 0;

    /// <summary>Allocates nothing: it is asked twice a second.</summary>
    public static ScreenShape Read(GameInput input, Vector2 window)
    {
        if (!input.TouchDevice && !input.OnTouch) return ScreenShape.None;
        double dpi = DisplayServer.ScreenGetDpi();
        if (!OS.HasFeature("mobile")) return ScreenShape.Of(window.X, window.Y, dpi, 0, 0, window.X, window.Y) with { Bottom = 0 };
        var safe = DisplayServer.GetDisplaySafeArea();
        return ScreenShape.Of(window.X, window.Y, dpi, safe.Position.X, safe.Position.Y, safe.Size.X, safe.Size.Y);
    }
}
