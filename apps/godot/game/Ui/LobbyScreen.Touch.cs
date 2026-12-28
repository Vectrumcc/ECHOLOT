using Echolot.Core.Crew;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// The lobby on a touchscreen: way back, heading and code in one row, below it the seats on the left of the line, cards and journey on its right. The
/// way back asks and leaves the ship, so it needs no button of its own.
/// </summary>
public sealed partial class LobbyScreen
{
    private void ArrangeTouch()
    {
        var safe = M.Safe;
        float r = M.Rem, left = safe.Position.X + M.Edge, bottom = safe.End.Y - 0.5f * M.Edge;
        _leave.Visible = false;
        _way.Visible = true;
        _way.Fit(M);
        _way.Position = new Vector2(safe.Position.X + 0.5f * M.Edge, safe.Position.Y + 0.5f * M.Edge).Round();
        var head = _way.GetRect();
        float wide = Mathf.Clamp(0.35f * safe.Size.X, 14.6f * r, 22 * r), lot = Mathf.Round(left + wide);
        _back.Fit(M, lot, head.End.Y);
        _texts.Fit(M);
        ArrangeHead(head, safe.End.X - M.Edge);
        var top = head.End.Y + 0.6f * r;
        // Cards scroll up to 0.4 rem above this (ArrangeRight), and then the button for the code must still be apart from them.
        var cards = Mathf.Max(top, _copyCode.Position.Y + _copyCode.Size.Y + 0.4f * r + M.Gap + 1);
        float x = lot + 1.8f * r, width = Mathf.Min(56 * r, safe.End.X - M.Edge - x);
        if (Stopped)
        {
            ArrangeOver(x, Mathf.Min(38 * r, width));
        }
        else
        {
            var y = top;
            foreach (var seat in _seats)
            {
                seat.Fit(M, wide);
                seat.Position = new Vector2(left, y).Round();
                y += seat.Size.Y + M.Gap;
            }
            // How the others get here reaches down as far as there is room, and scrolls.
            LayHelp(lot - 1.6f * r, Mathf.Min(30 * r, wide - 1.6f * r), y + 0.4f * r, safe.End.Y);
            ArrangeRight(x, width, cards, bottom);
        }
        _texts.QueueRedraw();
    }

    /// <summary>Heading beside the way back; ship, code and the button that copies it at the right edge.</summary>
    private void ArrangeHead(Rect2 row, float right)
    {
        var r = M.Rem;
        var code = new Letters(Style.Mono, M.Font(M.Tiny ? 1.6f : 2.1f));
        var word = new Letters(Style.Text, M.Font(1));
        _copyCode.Fit(M);
        _copyCode.Position = new Vector2(right - _copyCode.Size.X, row.GetCenter().Y - _copyCode.Size.Y / 2).Round();
        float gap = 0.8f * r, spacing = 0.1f * code.Size, x = _copyCode.Position.X - gap;
        x -= _model.Code.Sum(c => code.Width(c.ToString()) + spacing) - spacing;
        _texts.Add(code, _model.Code, x, row.Position.Y, row.Size.Y, Style.Ink, spacing);
        x -= gap + word.Width(CrewTexts.Ship);
        _texts.Add(word, CrewTexts.Ship, x, row.Position.Y, row.Size.Y, Style.Dim);
        // As large as on the other pages, or as there is room.
        float from = row.End.X + 0.5f * r, size = 2.7f;
        var title = new Letters(Style.Big, M.Font(size));
        while (size > 1.4f && title.Width(LobbyModel.Title) > x - gap - from) title = new Letters(Style.Big, M.Font(size -= 0.1f));
        _texts.Add(title, LobbyModel.Title, from, row.Position.Y, row.Size.Y, Style.Ink);
    }
}
