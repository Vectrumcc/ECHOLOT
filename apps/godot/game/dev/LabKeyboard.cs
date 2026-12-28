using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Dev;

/// <summary>Stands in for the keyboard of a phone: as high as one is when the phone lies on its side.</summary>
internal sealed class LabKeyboard : IGlassKeyboard
{
    /// <summary>Every text it was opened with.</summary>
    public List<string> Shown { get; } = [];
    public bool Open { get; set; }
    public float Share => Open ? 0.52f : 0;

    public void Show(string text, int most)
    {
        Shown.Add(text);
        Open = true;
    }

    public void Hide() => Open = false;
}

/// <summary>Where it would lie.</summary>
internal sealed partial class LabKeyboardPicture(LabKeyboard keyboard) : Part
{
    private const string Keys = "qwertzuiopasdfghjklyxcvbnm";

    protected override void Arrange()
    {
    }

    public override void _Draw()
    {
        var top = M.Height * (1 - keyboard.Share);
        DrawRect(new Rect2(0, top, M.Width, M.Height - top), new Color("26282b"));
        var font = new Letters(Style.Text, M.Font(1.2f));
        float wide = M.Safe.Size.X / 10, high = (M.Height - top) / 4;
        for (int i = 0, row = 0, column = 0; i < Keys.Length; i++, column++)
        {
            if (i is 10 or 19) (row, column) = (row + 1, 0);
            var x = M.Safe.Position.X + (column + 0.5f + 0.5f * row) * wide;
            Pen.Text(this, font, Mathf.Round(x - font.Width(Keys[i].ToString()) / 2), font.Baseline(top + row * high, high), Keys[i].ToString(), Style.Dim, Halo.None);
        }
    }
}
