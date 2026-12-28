using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// The buttons of the touchscreen. Two of these share them: a quiet one for what is always there, which fades back while nobody touches anything, and
/// a clear one for what is offered or asked for at the moment.
/// </summary>
public sealed partial class TouchPart(TouchControls controls, bool clear) : Part
{
    private readonly Dictionary<TouchTarget, (string Word, float Width, List<FlowLine> Lines)> _broken = [];
    private Letters _word = null!, _small = null!, _entry = null!;
    private int _version = -1;

    /// <summary>Font of the buttons with words; the layout measures with it.</summary>
    public static Letters Words(in Metrics m) => new(Style.Medium, m.Speech(1));

    protected override float FadeIn => 0.15f;

    protected override void Arrange()
    {
        _word = Words(M);
        _entry = new Letters(Style.Text, Mathf.Max(1, Mathf.RoundToInt(14 * M.Dp)));
        _small = new Letters(Style.Medium, Mathf.Max(1, Mathf.CeilToInt(12 * M.Dp)));
        _broken.Clear();
        _version = -1;
    }

    /// <param name="on">There is something to touch at all.</param>
    /// <param name="alpha">How clearly it stands there.</param>
    public void Refresh(bool on, float alpha)
    {
        On = on;
        if (!On) return;
        if (SelfModulate.A != alpha) SelfModulate = new Color(1, 1, 1, alpha);
        if (_version == controls.Version) return;
        _version = controls.Version;
        QueueRedraw();
    }

    internal bool Draws(TouchTarget t) => Clear(t) == clear;
    private static bool Clear(TouchTarget t) => t.Hot || t.Spot is TouchSpot.Action or TouchSpot.Wide or TouchSpot.Drawer or TouchSpot.Call;

    public override void _Draw()
    {
        if (clear && controls.Panel.W > 0)
        {
            var panel = Box(controls.Panel);
            // Not to be seen through like other boxes: there are displays below it.
            DrawRect(panel, new Color(Style.Shade, 1));
            Pen.Frame(this, panel, Style.Hair, M.Line);
        }
        foreach (var t in controls.Shown)
        {
            if (Clear(t) != clear) continue;
            switch (t.Spot)
            {
                case TouchSpot.Subtitle:
                    if (!t.Down) break;
                    var said = Box(t.Zone);
                    DrawRect(said, new Color(Style.Ink, 0.06f));
                    // Until the conversation is skipped.
                    if (t.Progress is { } held) DrawRect(new Rect2(said.Position.X, said.End.Y - 2 * M.Dp, said.Size.X * (float)held, 2 * M.Dp), Style.Sig);
                    break;
                case TouchSpot.Cell or TouchSpot.Corner:
                    DrawCell(t);
                    break;
                case TouchSpot.Drawer when t.Zone.W < 1.6 * t.Zone.H:
                    DrawCell(t);
                    break;
                default:
                    if (t.Kind == TouchKind.Text) DrawText(t);
                    else DrawWords(t);
                    break;
            }
        }
    }

    private static Rect2 Box(in Zone z)
    {
        var from = new Vector2((float)z.X, (float)z.Y).Round();
        return new Rect2(from, new Vector2((float)z.Right, (float)z.Bottom).Round() - from);
    }

    private static Color InkOf(TouchTarget t) => new(t.Hot ? Style.GoalInk : Style.Ink, t.Enabled ? 1 : 0.4f);

    /// <summary>Ground and frame: thin, and dark enough that the symbol can be read in front of snow.</summary>
    private void DrawFrame(TouchTarget t, Rect2 box)
    {
        DrawRect(box, new Color(Style.Shade, t.Spot is TouchSpot.Drawer or TouchSpot.Call ? 0 : 0.42f));
        if (t.Shine > 0 || t.Down) DrawRect(box, new Color(t.Hot ? Style.Sig : Style.Ink, 0.24f * (t.Down ? 1 : (float)t.Shine)));
        if (t.Progress is > 0 and var p) DrawRect(new Rect2(box.Position, new Vector2(box.Size.X * (float)p, box.Size.Y)), new Color(Style.Ink, 0.2f));
        var line = Mathf.Max(1, Mathf.Round(M.Dp));
        Pen.Frame(this, box, t.Hot ? Style.Sig : t.Down ? Style.Ink : t.Lit ? Style.Dim : t.Spot == TouchSpot.Drawer ? Style.Hair : Style.Faint, line);
        // Switched on: a bar at its foot.
        if (t.Lit) DrawRect(new Rect2(box.Position.X, box.End.Y - 3 * line, box.Size.X, 3 * line), Style.Ink);
    }

    private void DrawSymbol(TouchTarget t, Vector2 middle, float size)
    {
        var line = 1.5f * M.Dp;
        TouchGlyphs.Draw(this, t.Symbol, middle, size, new Color(0, 0, 0, 0.3f), 2.6f * line);
        TouchGlyphs.Draw(this, t.Symbol, middle, size, InkOf(t), line);
    }

    /// <summary>A square: the symbol, and a short word below it.</summary>
    private void DrawCell(TouchTarget t)
    {
        var box = Box(t.Zone);
        DrawFrame(t, box);
        var middle = box.GetCenter();
        var word = t.Word.Length > 0 && _small.Width(t.Word) <= box.Size.X - 2 * M.Dp;
        if (!word)
        {
            DrawSymbol(t, middle, 0.44f * box.Size.Y);
            return;
        }
        DrawSymbol(t, middle - new Vector2(0, 8 * M.Dp), 0.36f * box.Size.Y);
        Pen.Text(this, _small, Mathf.Round(middle.X - _small.Width(t.Word) / 2), Mathf.Round(box.End.Y - 7 * M.Dp), t.Word, new Color(InkOf(t), t.Enabled ? 0.92f : 0.4f), Halo.Hud);
    }

    private List<FlowLine> Lines(TouchTarget t, Letters font, float width)
    {
        if (_broken.TryGetValue(t, out var known) && known.Word == t.Word && known.Width == width) return known.Lines;
        var lines = RichText.Layout(t.Word, width, font, rich: false, balanced: true);
        _broken[t] = (t.Word, width, lines);
        return lines;
    }

    /// <summary>A button that says what it does, with its symbol in front if it has one.</summary>
    private void DrawWords(TouchTarget t)
    {
        var box = Box(t.Zone);
        DrawFrame(t, box);
        var entry = t.Spot is TouchSpot.Drawer or TouchSpot.Call;
        var font = entry || t.Spot == TouchSpot.Wide ? _entry : _word;
        float dp = M.Dp, left = box.Position.X + (entry || t.Spot == TouchSpot.Wide ? 10 : 14) * dp, right = box.End.X - 8 * dp;
        if (t.Word.Length == 0)
        {
            DrawSymbol(t, box.GetCenter(), 22 * dp);
            return;
        }
        var ink = InkOf(t);
        if (t.Symbol.Length > 0)
        {
            DrawSymbol(t, new Vector2(left + 10 * dp, box.GetCenter().Y), 20 * dp);
            left += 28 * dp;
        }
        var lines = Lines(t, font, right - left);
        var height = 1.18f * font.Size;
        // Two lines at the most: more would not be read in a moment either.
        var count = Mathf.Min(2, lines.Count);
        var top = box.GetCenter().Y - count * height / 2;
        for (var i = 0; i < count; i++)
        {
            var text = lines[i].Runs.Count > 0 ? lines[i].Runs[0].Text : "";
            if (i == count - 1 && lines.Count > count) text = font.Fitting(text + " …", right - left);
            var x = entry || t.Symbol.Length > 0 ? left : box.GetCenter().X - font.Width(text) / 2;
            Pen.Text(this, font, Mathf.Round(x), font.Baseline(top + i * height, height), text, ink, Halo.Hud);
        }
    }

    /// <summary>Only said: no frame, the progress as a thin line below it.</summary>
    private void DrawText(TouchTarget t)
    {
        var box = Box(t.Zone);
        var dp = M.Dp;
        var lines = Lines(t, _word, box.Size.X);
        var height = 22 * dp;
        var width = Pen.Width(lines);
        var middle = box.GetCenter().X;
        Pen.Shadow(this, Pen.Spot, middle - width / 2 - 40 * dp, box.Position.Y - 14 * dp, middle + width / 2 + 40 * dp, box.End.Y + 14 * dp);
        Pen.Lines(this, _word, lines, middle, box.Position.Y, height, M.Line, t.Hot ? Style.Sig : Style.Ink, align: 0.5f);
        if (t.Progress is not { } p) return;
        var bar = new Rect2(Mathf.Round(middle - 60 * dp), Mathf.Round(box.End.Y - 3 * dp), 120 * dp, Mathf.Max(1, Mathf.Round(2 * dp)));
        DrawRect(bar, Style.Faint);
        DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * (float)p, bar.Size.Y)), Style.Sig);
    }
}

/// <summary>The stick, and the place from which the view turns.</summary>
public sealed partial class TouchStickPart(TouchControls controls) : Part
{
    private (bool On, bool Down, bool Far, bool Holding, float X0, float Y0, float X, float Y, int Thrust, (bool, bool, double, double, double, double) View) _seen;
    private Letters _small = null!;

    protected override float FadeIn => 0.15f;

    protected override void Arrange()
    {
        _small = new Letters(Style.Medium, Mathf.Max(1, Mathf.CeilToInt(12 * M.Dp)));
        _seen = default;
    }

    public void Refresh(bool on, float alpha)
    {
        On = on;
        if (!On) return;
        if (SelfModulate.A != alpha) SelfModulate = new Color(1, 1, 1, alpha);
        var s = controls.Stick;
        var now = (controls.StickOn, s.Down, s.Far, controls.Holding, (float)s.X0, (float)s.Y0, (float)s.X, (float)s.Y, (int)Math.Round(controls.HeldThrust * 100), controls.View);
        if (now == _seen) return;
        _seen = now;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (controls.StickOn) DrawStick();
        if (!controls.View.On || !controls.View.Rate) return;
        // Where the finger came down: the farther away, the faster it turns.
        var view = controls.View;
        Vector2 from = new((float)view.X0, (float)view.Y0), to = new((float)view.X, (float)view.Y);
        var way = to - from;
        DrawArc(from, 9 * M.Dp, 0, Mathf.Tau, 32, Style.Faint, M.Dp, true);
        if (way.Length() < 12 * M.Dp) return;
        DrawLine(from + way.Normalized() * 9 * M.Dp, from + way.LimitLength(80 * M.Dp), Style.Faint, M.Dp, true);
    }

    private void DrawStick()
    {
        var s = controls.Stick;
        var dp = M.Dp;
        var rest = controls.Plan.StickRest;
        var middle = s.Down ? new Vector2((float)s.X0, (float)s.Y0) : new Vector2((float)rest.MiddleX, (float)rest.MiddleY);
        var r = s.Down ? (float)s.R : (float)Math.Min(rest.W, rest.H) / 2 - dp;
        var ring = s.Down ? Style.Dim : Style.Faint;
        DrawCircle(middle, r, new Color(Style.Shade, s.Down ? 0.2f : 0.3f), true, -1, true);
        DrawArc(middle, r, 0, Mathf.Tau, 64, ring, dp, true);
        for (var i = 0; i < 4; i++)
        {
            var way = Vector2.Up.Rotated(i * Mathf.Pi / 2);
            DrawLine(middle + way * (r - 6 * dp), middle + way * r, ring, 1.5f * dp, true);
        }
        var held = controls.HeldThrust;
        if (held > 0 || controls.Holding)
        {
            // Thrust that goes on by itself: how much of the rim is orange.
            var part = controls.Holding ? 1 : (float)held;
            DrawArc(middle, r, Mathf.Pi / 2, Mathf.Pi / 2 + Mathf.Tau * part, 64, Style.Sig, 2.5f * dp, true);
        }
        if (s.Down)
        {
            var knob = middle + new Vector2((float)s.Tilt.X, -(float)s.Tilt.Y) * r;
            DrawLine(middle, knob, Style.Faint, dp, true);
            DrawCircle(knob, 11 * dp, new Color(Style.Ink, 0.9f), false, 1.5f * dp, true);
            // Beyond the rim it runs, or holds the thrust when the thumb is lifted; in the capsule nothing.
            // Only for a thumb that is on its way there: other displays stand above the stick.
            if (Rim.Length == 0 || s.Tilt.Y < 0.6) return;
            var over = middle - new Vector2(0, 1.45f * r + 6 * dp);
            var on = controls.Holding || (Rim == "run" && s.Far);
            TouchGlyphs.Draw(this, Rim, over, 18 * dp, on ? Style.Sig : Style.Faint, 1.5f * dp);
            return;
        }
        if (held <= 0)
        {
            DrawCircle(middle, 11 * dp, Style.Faint, false, 1.5f * dp, true);
            return;
        }
        TouchGlyphs.Draw(this, "lock", middle - new Vector2(0, 7 * dp), 18 * dp, Style.GoalInk, 1.5f * dp);
        var word = $"{Math.Round(held * 100):F0} %";
        Pen.Text(this, _small, Mathf.Round(middle.X - _small.Width(word) / 2), Mathf.Round(middle.Y + 18 * dp), word, Style.Ink);
    }

    /// <summary>Symbol of what pushing beyond the rim does: "run", "lock", or nothing.</summary>
    public string Rim { get; set; } = "";
}
