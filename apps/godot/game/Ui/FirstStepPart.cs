using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>A short line about the touchscreen: where the subtitles stand while nobody speaks, or above one if it is about that.</summary>
public sealed partial class FirstStepPart : Part
{
    private Letters _text = null!;
    private string _said = "";
    private List<FlowLine> _lines = [];

    protected override void Arrange()
    {
        _text = new Letters(Style.Text, M.Speech(1.08f));
        Break();
    }

    private void Break() => _lines = M.Touch ? RichText.Layout(_said, (float)P.Subtitle.W - 2 * M.Rem, _text, balanced: true) : [];

    private float LineHeight => 1.45f * 1.08f * M.Rem;
    private float Tall => _lines.Count * LineHeight + 0.6f * M.Rem;

    /// <param name="spoken">What is being said lies here.</param>
    /// <param name="taken">Buttons are where the line would stand above it.</param>
    public void Refresh(FirstSteps steps, in Zone spoken, bool taken)
    {
        On = steps.Text.Length > 0 && !(steps.AboutTalk && (taken || spoken.H <= 0));
        if (!On) return;
        if (steps.Text != _said)
        {
            _said = steps.Text;
            Break();
            QueueRedraw();
        }
        MoveTo((float)P.Subtitle.MiddleX, steps.AboutTalk ? (float)spoken.Y - 0.4f * M.Rem : (float)P.Subtitle.Bottom);
    }

    public override void _Draw()
    {
        var width = Pen.Width(_lines) + 5 * M.Rem;
        Pen.Band(this, new Rect2(Mathf.Round(-width / 2), Mathf.Round(-Tall), width, Mathf.Round(Tall)), 0.2f);
        Pen.Lines(this, _text, _lines, 0, Mathf.Round(-Tall + 0.3f * M.Rem), LineHeight, M.Line, Style.Dim, Halo.Subtitle, 0.5f);
    }
}
