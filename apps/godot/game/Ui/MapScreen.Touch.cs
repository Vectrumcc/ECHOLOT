using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>The map on a touchscreen: a way back at the top left, the texts small and the room for the picture as large as possible.</summary>
public sealed partial class MapScreen
{
    /// <summary>Where the picture has room.</summary>
    private Zone _room;
    private float _titleX, _titleY, _legendY;

    private float TitleSize => M.Low ? 1.5f : 2.1f;

    private void ArrangeTouch()
    {
        _title = new Letters(Style.Big, M.Font(TitleSize));
        _date = new Letters(Style.Text, M.Font(0.92f));
        _legend = new Letters(Style.Text, M.Font(0.9f));
        _hand.Slop = 8 * M.Dp;
        _hand.Free = at => at.X < _panel.Position.X && !(_way.GetRect().HasPoint(at) || (_crumb.Visible && _crumb.GetRect().HasPoint(at)));
        _hand.Tapped = at =>
        {
            if (_map.Tap(at.X, at.Y)) GameUi.SoundOf(this)?.UiSelect();
        };
        _hand.Dragged = by =>
        {
            // The same way of the finger turns as far on every glass.
            var way = by * 1.4f / M.Dp;
            _map.Drag(way.X, way.Y);
        };
        _hand.Pinched = (factor, middle, by) => _map.Pinch(factor, middle.X, middle.Y, by.X, by.Y);
        _hand.LetGo();
        _canvas.Fit(M);
        _panel.Fit(M);
        _way.Fit(M);
        _way.Position = new Vector2(M.Safe.Position.X + 0.5f * M.Edge, M.Safe.Position.Y + 0.5f * M.Edge).Round();
        _titleX = Mathf.Round(_way.Position.X + _way.Size.X + 0.5f * M.Rem);
        _titleY = _way.GetRect().GetCenter().Y - 0.5f * (TitleSize * 1.05f + 1.3f) * M.Rem;
        // Beside the title there is only room for where it leads.
        _crumb.Rename(SystemMap.SunTitle);
        _crumb.Fit(M);
        _level = "";
        _version = -1;
        Follow();
    }

    /// <summary>Explanations in as few lines as possible, and what is left for the picture.</summary>
    private void LayTouch()
    {
        float left = M.Safe.Position.X + M.Edge, right = _panel.Position.X - M.Gap;
        var lines = _map.TouchLegend;
        for (var i = 0; i < lines.Count; i++)
        {
            // A small phone has no room for how to read the picture.
            if (i != 1 || !M.Low) _legendLines.Add(RichText.Layout(lines[i], right - left, _legend, rich: false));
        }
        var line = 0.9f * 1.45f * M.Rem;
        var height = 0f;
        foreach (var part in _legendLines) height += Pen.Height(_legend, part, line, M.Line);
        _legendY = Mathf.Round(M.Safe.End.Y - 0.5f * M.Edge - height);
        var top = _way.GetRect().End.Y;
        _crumb.Position = new Vector2(_titleX + Mathf.Max(_title.Width(_map.Title), _date.Width(_map.Date)) + 1.6f * M.Rem, _way.Position.Y).Round();
        _room = new Zone(left, top, right - left, _legendY - M.Gap - top);
    }

    public override void _Input(InputEvent e)
    {
        if (M.Touch) _hand.Take(e);
    }

    public override void LetGo() => _hand.LetGo();

    private void DrawTouch(CanvasItem on)
    {
        var r = M.Rem;
        Pen.Text(on, _title, _titleX, _title.Baseline(_titleY, TitleSize * 1.05f * r), _map.Title, Style.Ink, Halo.None);
        Pen.Text(on, _date, _titleX, _date.Baseline(_titleY + TitleSize * 1.05f * r, 1.3f * r), _map.Date, Style.Dim, Halo.None);
        var y = _legendY;
        foreach (var part in _legendLines) y = Pen.Lines(on, _legend, part, M.Safe.Position.X + M.Edge, y, 0.9f * 1.45f * r, M.Line, Style.Dim, Halo.None);
    }
}
