using Echolot.Core.Maths;
using Echolot.Core.Ui;

namespace Echolot.Core.Game;

// The integrated displays: what else stands on them than in the browser version, except for display 4 (CockpitPages.MissionNews.cs).
public sealed partial class CockpitPages
{
    /// <summary>Letters that carry a message, and those of the receiver, which is small and far away. In units of the page.</summary>
    private const double MessageSize = 30, ReceptionSize = 76;
    private static readonly Rgba Soft = Rgba.Hex("cfc8b8"), Panel = Rgba.Hex("0a0808"), OnRed = Rgba.Hex("fff4ea");

    /// <summary>Something new stands here: a thin frame that fades out.</summary>
    private void LitFrame(double width, double height, double level)
    {
        c.StrokeStyle = Ink.Accent with { A = (float)level };
        c.LineWidth = 4;
        c.StrokeRect(3, 3, width - 6, height - 6);
    }

    /// <summary>A key as in the texts of the game: its name in a thin frame.</summary>
    private void KeyCap(string name, double x, double y, double size, Rgba color)
    {
        var width = Measure(name, size) + 2 * CapSpace;
        c.StrokeStyle = color with { A = 0.75f };
        c.LineWidth = 2;
        c.StrokeRect(x, y - size * 0.51, width, size * 1.02);
        Text(name, x + CapSpace, y, size, color);
    }

    private const double CapSpace = 8;

    // ---------- Display 0: warnings ----------

    private readonly List<(string Text, string Key)> _warnings = [];
    private int _warningVersion = -1;

    /// <summary>All warnings below the values of speed and altitude: even four of them cover none of these.</summary>
    private void WarningPanel(Readouts r, double cx)
    {
        if (r.WarningVersion != _warningVersion)
        {
            _warningVersion = r.WarningVersion;
            _warnings.Clear();
            foreach (var text in r.Warnings)
            {
                var cut = text.LastIndexOf(": ", StringComparison.Ordinal);
                _warnings.Add(cut < 0 ? (text, "") : (text[..cut], text[(cut + 2)..]));
            }
        }
        if (_warnings.Count == 0) return;
        const double row = 36, bottom = 402, bar = 10, space = 16;
        var width = 0.0;
        foreach (var (text, key) in _warnings) width = Math.Max(width, Wide(text, key));
        width += bar + 2 * space;
        double x = cx - width / 2, top = bottom - _warnings.Count * row - 5;
        Box(x, top, width, bottom - top, Ink.Red, Panel);
        c.FillStyle = Ink.Red;
        c.FillRect(x, top, bar, bottom - top);
        for (var i = 0; i < _warnings.Count; i++)
        {
            var (text, key) = _warnings[i];
            var y = top + 2.5 + (i + 0.5) * row;
            Text(text, x + bar + space, y, MessageSize, OnRed, TextAlign.Left, true);
            if (key.Length > 0) KeyCap(key, x + bar + space + Measure(text, MessageSize, true) + 14, y, MessageSize, OnRed);
        }

        double Wide(string text, string key) => Measure(text, MessageSize, true) + (key.Length > 0 ? 14 + Measure(key, MessageSize) + 2 * CapSpace : 0);
    }

    // ---------- Display 1: cruise ----------

    private void TripPage(ShipTelemetry t, Readouts r, World.BodyDef to)
    {
        Head(Loc.L("REISEFLUG", "CRUISE"), $"×{DisplayNumbers.Thousands(t.TimeWarp)}", Ink.Accent);
        const double x0 = 24, x1 = 536, y = 138, R = 44;
        Fit(r.From.Text, x0, 84, 34, 270, Ink.Dim);
        Fit(r.To.Text, W - 24, 84, 40, 300, Ink.Accent, TextAlign.Right, true);
        // The way: what has been done is drawn, the rest is a faint line to the disc of the destination.
        var done = x0 + (x1 - x0 - 10) * r.Way.Value;
        Line([done, y + 42, x1, y + 42], Ink.Line);
        Line([x0, y + 42, done, y + 42], Ink.Accent, 4);
        Dot(x0, y + 42, 6, Ink.Accent);
        var color = to.Id == "earth" ? EarthColor : to.Albedo;
        c.FillDisc(W - 24 - R - R * 0.35, y + 42 - R * 0.4, R * 0.1, Planet(color, 0.32), W - 24 - R, y + 42, R, Planet(color, 0.05));
        Ring(W - 24 - R, y + 42, R, Ink.Dim, 2);
        Shape([done + 14, y + 42, done - 9, y + 32, done - 9, y + 52], Ink.White);

        Fit(r.Days.Text, x0, 278, 50, W - 48, Ink.White, TextAlign.Left, true);
        Line([0, 322, W, 322], Ink.Faint);
        Text(Loc.L("DATUM", "DATE"), x0, 346, 19, Ink.Dim);
        Fit(r.Date.Text, x0, 380, MessageSize + 1, 258);
        Line([292, 322, 292, 410], Ink.Faint);
        Text(Loc.L("STRECKE", "DISTANCE"), 308, 346, 19, Ink.Dim);
        Fit(r.Left.Text, 308, 380, MessageSize + 1, W - 308 - 10);
        Line([0, 410, W, 410], Ink.Faint);
        if (r.CanSkip)
        {
            var key = KeyNames.Of("cruise");
            KeyCap(key, x0, 452, MessageSize + 1, Ink.White);
            Text(Loc.L("Vorspulen", "Fast forward"), x0 + Measure(key, MessageSize + 1) + 2 * CapSpace + 14, 452, MessageSize + 1, Soft);
        }
        var (speed, unit) = DisplayNumbers.Speed(t.Speed);
        Text(unit, W - 24, 454, 19, Ink.Dim, TextAlign.Right);
        Text(speed, W - 32 - Measure(unit, 19), 452, MessageSize + 1, Ink.White, TextAlign.Right);
    }

    private static readonly double[] EarthColor = [0.2, 0.34, 0.56];

    // ---------- Display 3: sample ----------

    /// <summary>In place of the numbers for landing, as long as there is ice to collect.</summary>
    private void SamplePanel(IceReadout ice)
    {
        Line([0, 306, W, 306], Ink.Faint);
        Fit(ice.Label, 16, 346, 44, 608, Ink.White, TextAlign.Left, true);
        Box(16, 384, 608, 26, Ink.Line, Ink.Well);
        c.FillStyle = Ink.Ok;
        c.FillRect(19, 387, 602 * MathX.Saturate(ice.Sample), 20);
        if (ice.Note.Length > 0) Fit(ice.Note, 16, 450, 32, 608, Ink.Warn);
    }

    // ---------- Display 5: reception ----------

    private readonly List<string> _reception = [];
    private string? _receptionText;

    private void ReceptionPage(ShipTelemetry t, CabinNews news)
    {
        const double w = ReceiverW, h = ReceiverH, waves = 212, middle = 106;
        c.FillStyle = Rgba.Hex("04090c");
        c.FillRect(0, 0, w, h);
        for (var x = 1; x < 10; x++) Line([x * 64, 0, x * 64, waves], x == 5 ? ReceiverAxis : ReceiverGrid);
        for (var y = 1; y < 4; y++) Line([0, y * 53, w, y * 53], y == 2 ? ReceiverAxis : ReceiverGrid);
        var heard = news.Readouts.ListenerOn;
        if (t.Signal is { Length: > 2 } signal && (heard || news.ReceiverOn))
        {
            c.BeginPath();
            for (var i = 0; i < signal.Length; i++) c.LineTo((double)i / (signal.Length - 1) * w, middle - MathX.Clamp(signal[i], -1.05, 1.05) * 94);
            c.StrokeStyle = Ink.Cool;
            c.GlobalAlpha = 0.14;
            c.LineWidth = 13;
            c.Stroke();
            c.GlobalAlpha = 1;
            c.LineWidth = 5;
            c.Stroke();
        }
        else
        {
            Line([0, middle, w, middle], ReceiverLabel, 3);
        }
        Line([0, waves + 2, w, waves + 2], ReceiverFrame, 3);

        var word = heard ? news.Readouts.Reception.Text : news.ReceiverOn ? Loc.L("kein Signal", "no signal") : Loc.L("Empfänger aus", "Receiver off");
        BreakReception(word);
        var ink = heard ? Ink.Cool : ReceiverLabel with { A = 0.6f };
        if (_reception.Count > 1)
        {
            for (var i = 0; i < _reception.Count; i++) Fit(_reception[i], 16, 264 + i * 80, ReceptionSize, w - 32, ink, TextAlign.Left, true);
            return;
        }
        Fit(word, 16, 268, ReceptionSize, w - 32, ink, TextAlign.Left, true);
        var level = MathX.Clamp(t.SignalStrength, 0, 1);
        for (var i = 0; i < 16; i++)
        {
            c.FillStyle = heard && i < level * 16 ? Ink.Cool : ReceiverOff;
            c.FillRect(16 + i * 29, 328, 22, 44);
        }
        const double X = 566, Y = 350, R = 40;
        c.StrokeStyle = ReceiverFrame;
        c.LineWidth = 4;
        c.BeginPath();
        c.Arc(X, Y, R, 0, Tau);
        c.MoveTo(X - R, Y);
        c.LineTo(X + R, Y);
        c.MoveTo(X, Y - R);
        c.LineTo(X, Y + R);
        c.Stroke();
        if (!heard || t.SignalBearing is not { } d) return;
        double m = Math.Min(1, MathX.Hypot(d.Az, d.El) / 0.8), q = Math.Atan2(d.Az, d.El);
        Dot(X + Math.Sin(q) * m * R, Y - Math.Cos(q) * m * R, 11, Ink.Accent);
    }

    /// <summary>A long word of the reception takes two lines; its letters must not become smaller.</summary>
    private void BreakReception(string text)
    {
        if (ReferenceEquals(text, _receptionText)) return;
        _receptionText = text;
        _reception.Clear();
        // A little less than the usual size is still large enough.
        if (Measure(text, 71, true) > ReceiverW - 32) _reception.AddRange(Wrap(text, ReceiverW - 32, 71, 2, true));
        else _reception.Add(text);
    }
}
