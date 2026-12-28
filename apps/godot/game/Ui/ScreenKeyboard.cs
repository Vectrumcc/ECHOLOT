using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>The keyboard on the glass of a phone. The test bench has one of its own.</summary>
public interface IGlassKeyboard
{
    /// <summary>Opens it, or tells it another text.</summary>
    /// <param name="text">What stands in the line: it takes letters away only as long as it knows of some.</param>
    void Show(string text, int most);
    void Hide();
    /// <summary>How much of the picture it covers at the bottom, 0…1; 0 = not there, or not yet.</summary>
    float Share { get; }
}

/// <summary>The one of the system. What is written on it arrives as key events, as from any other keyboard.</summary>
public sealed class SystemKeyboard : IGlassKeyboard
{
    public static bool Exists => DisplayServer.HasFeature(DisplayServer.Feature.VirtualKeyboard);

    public void Show(string text, int most) => DisplayServer.VirtualKeyboardShow(text, null, DisplayServer.VirtualKeyboardType.Default, most);
    public void Hide() => DisplayServer.VirtualKeyboardHide();
    public float Share => DisplayServer.VirtualKeyboardGetHeight() / (float)Mathf.Max(1, DisplayServer.WindowGetSize().Y);
}

/// <summary>
/// Opens the keyboard on the glass while a finger has chosen a line to write in, and closes it again. Whoever plays with a gamepad or a real keyboard
/// does not get to see it.
/// </summary>
internal sealed class Writing(IGlassKeyboard keyboard)
{
    private TextField? _field;
    private int _asked;
    private bool _open, _seen;

    /// <summary>So much of the picture is covered, 0…1.</summary>
    public float Share { get; private set; }

    /// <summary>Once per frame.</summary>
    /// <param name="field">The line that is written in, or null.</param>
    /// <returns>True if somebody has closed the keyboard: then writing is over.</returns>
    public bool Follow(TextField? field)
    {
        // A line that was marked in another way does not bring it: whoever wants to write taps.
        if (field is null || !Tap.ByFinger || (!_open && field.Asked == 0))
        {
            if (_open) keyboard.Hide();
            (_open, _seen, _field, Share) = (false, false, null, 0);
            return false;
        }
        if (!_open || field != _field || field.Asked != _asked)
        {
            (_open, _seen, _field, _asked, field.Strange) = (true, false, field, field.Asked, true);
        }
        if (field.Strange)
        {
            // The keyboard has to know the same text, or it would take the wrong letters away.
            field.Strange = false;
            keyboard.Show(field.Input.Text, field.Input.Max);
        }
        Share = Mathf.Clamp(keyboard.Share, 0, 1);
        if (Share > 0) _seen = true;
        else if (_seen) return true;
        return false;
    }
}
