using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Dev;

/// <summary>States of the touch controls. They are not in the list of all states: without a touchscreen there is nothing to be seen in them.</summary>
public partial class HudLab
{
    private static readonly string[] TouchOnly = ["glyphs"];

    private void TouchState(string state)
    {
        switch (state)
        {
            case "glyphs":
                AddOver(new GlyphSheet());
                break;
        }
    }

    private void AddOver(Part part)
    {
        _back.AddChild(part);
        part.Fit(_ui.Metrics);
        part.On = true;
        part.Tick(1);
        g.Ui!.Hud(false);
    }

    /// <summary>All symbols: large in the frame of a button, small as in a hint.</summary>
    private sealed partial class GlyphSheet : Part
    {
        public override void _Draw()
        {
            var word = new Letters(Style.Text, M.Font(0.1f));
            var safe = M.Safe.Grow(-4 * M.Dp);
            float side = M.Target, across = 1.3f * side, down = side + 16 * M.Dp;
            var row = Mathf.FloorToInt(safe.Size.X / across);
            var i = 0;
            foreach (var name in TouchGlyphs.Names)
            {
                var at = safe.Position + new Vector2(i % row * across, i / row * down);
                var box = new Rect2(at.Round(), new Vector2(side, side));
                Pen.Frame(this, box, Style.Faint, M.Line);
                TouchGlyphs.Draw(this, name, box.GetCenter(), 0.46f * side, Style.Ink, 1.5f * M.Dp);
                TouchGlyphs.Draw(this, name, at + new Vector2(6 * M.Dp, side + 7 * M.Dp), 11 * M.Dp, Style.DimHud, M.Dp);
                Pen.Text(this, word, at.X + 15 * M.Dp, at.Y + side + 11 * M.Dp, word.Fitting(name, across - 16 * M.Dp), Style.DimHud, Halo.None);
                i++;
            }
        }
    }
}
