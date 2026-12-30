using Echolot.Core.Maths;
using Echolot.Core.Ui;

namespace Echolot.Core.Game;

// The integrated display 4: the objective is the largest thing on it, below stands what has come in.
public sealed partial class CockpitPages
{
    /// <summary>Sizes of the objective: large if it leaves room for the rest, never below the second one.</summary>
    private const double LargeTitle = 45, SmallTitle = 39;
    private const double TextX = 34, TextWidth = W - TextX - 14, HintLine = 37, MessageLine = 36, CaptionLine = 27;
    /// <summary>Where the messages begin as long as the objective leaves them this much, and where they end.</summary>
    private const double MessagesTop = 292, PageEnd = 486;

    /// <summary>Widths for the line breaks of <see cref="RichText"/>.</summary>
    private sealed class PageLetters(CockpitPages pages, double size, bool bold) : ITextMeasure
    {
        public double Text(string text) => pages.Measure(text, size, bold);
        public double Key(string name) => pages.Measure(name, size) + 2 * CapSpace;
    }

    private sealed record Entry(CabinMessage Message, List<FlowLine> Lines, double Y, double TextY);

    /// <summary>The page as it was broken into lines; anew only when a text has changed.</summary>
    private sealed class MissionLayout
    {
        public string? Title;
        public string Hint = "";
        public CabinMessage? Newest;
        public int Count;
        public Lang Lang;
        public bool Tall;
        public double TitleSize, Top, End, Separator;
        public List<FlowLine> TitleLines = [], HintLines = [];
        public readonly List<Entry> Entries = [];
    }

    private MissionLayout? _mission;

    private MissionLayout Arrange(CabinNews news)
    {
        var newest = news.Messages.Count > 0 ? news.Messages[0] : null;
        if (_mission is { } known && ReferenceEquals(known.Newest, newest) && known.Count == news.Messages.Count && known.Lang == Loc.Lang
            && known.Title == news.Objective && known.Hint == news.Hint) return known;
        var m = new MissionLayout { Title = news.Objective, Hint = news.Hint, Newest = newest, Count = news.Messages.Count, Lang = Loc.Lang };
        var title = news.Objective ?? Loc.L("Kein aktiver Auftrag", "No active objective");
        var hint = news.Objective is null ? Loc.L("Freies Erkunden", "Free exploration") : news.Hint;
        m.HintLines = Tidy(RichText.Layout(hint, TextWidth, new PageLetters(this, MessageSize, false)));
        Fill(LargeTitle, true);
        if (m.End > MessagesTop - 14) Fill(SmallTitle, true);
        // First the clocks make room for the messages, then the messages for the objective.
        if (m.End > MessagesTop + 40) Fill(SmallTitle, false);
        m.Separator = Math.Max(m.Tall ? MessagesTop : 0, m.End + 14);
        // A long message begins higher up, and in the end it takes the room of the clocks as well.
        if (!Messages(m, news))
        {
            m.Separator = m.End + 14;
            if (!Messages(m, news) && m.Tall)
            {
                Fill(SmallTitle, false);
                m.Separator = m.End + 14;
                Messages(m, news);
            }
        }
        return _mission = m;

        void Fill(double size, bool tall)
        {
            (m.TitleSize, m.Tall, m.Top) = (size, tall, tall ? 104 : 54);
            m.TitleLines = RichText.Layout(title, TextWidth, new PageLetters(this, size, true), rich: false, balanced: true);
            m.End = m.Top + m.TitleLines.Count * size * 1.14 + (m.HintLines.Count > 0 ? 8 + m.HintLines.Count * HintLine : 0);
        }
    }

    /// <summary>The dots between the parts of a hint are not needed where a line begins or ends.</summary>
    private List<FlowLine> Tidy(List<FlowLine> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var runs = lines[i].Runs.ToList();
            if (i > 0 && !runs[0].Key && runs[0].Text.StartsWith('·'))
            {
                var rest = runs[0].Text[1..].TrimStart(' ');
                var by = rest.Length > 0 ? runs[0].Width - Measure(rest, MessageSize) : runs.Count > 1 ? runs[1].X : 0;
                runs = [.. runs.Skip(rest.Length > 0 ? 0 : 1).Select(r => r with { X = r.X - by })];
                if (rest.Length > 0) runs[0] = runs[0] with { Text = rest, X = 0, Width = Measure(rest, MessageSize) };
            }
            if (i < lines.Count - 1 && runs.Count > 0 && !runs[^1].Key && runs[^1].Text.EndsWith('·')) runs[^1] = runs[^1] with { Text = runs[^1].Text.TrimEnd('·', ' ') };
            lines[i] = lines[i] with { Runs = runs };
        }
        return lines;
    }

    /// <summary>As many messages as there is room for, the newest first. A note stands there whole; what was said may be shortened.</summary>
    /// <returns>False if the newest one was a note and had to be shortened.</returns>
    private bool Messages(MissionLayout m, CabinNews news)
    {
        m.Entries.Clear();
        var whole = true;
        var letters = new PageLetters(this, MessageSize, false);
        var y = m.Separator + 12;
        foreach (var message in news.Messages)
        {
            var caption = message.Kind is "log" or "radio" ? CaptionLine : 0;
            var room = (int)((PageEnd - y - caption) / MessageLine);
            if (room < 1) return whole && m.Entries.Count > 0;
            // The subtitle has the whole sentence: the notes below should not be pushed out by it.
            if (message.Kind == "radio" && news.Messages.Count > 1) room = Math.Min(room, 3);
            var lines = RichText.Layout(message.Text, TextWidth, letters, rich: message.Kind != "radio");
            if (lines.Count > room)
            {
                // The newest one is shown in any case; below it only what still fits.
                if (message.Kind != "radio" && m.Entries.Count > 0) return whole;
                whole = message.Kind == "radio";
                lines = Shorten(message.Text, room, letters, message.Kind != "radio");
            }
            m.Entries.Add(new Entry(message, lines, y, y + caption));
            y += caption + lines.Count * MessageLine + 10;
        }
        return whole;
    }

    private static List<FlowLine> Shorten(string text, int most, ITextMeasure letters, bool rich)
    {
        while (true)
        {
            var cut = text.LastIndexOf(' ');
            if (cut < 0) return RichText.Layout(text, TextWidth, letters, rich);
            text = text[..cut].TrimEnd();
            var lines = RichText.Layout(text + " …", TextWidth, letters, rich);
            if (lines.Count <= most) return lines;
        }
    }

    private void MissionNewsPage(ShipTelemetry t, CabinNews news)
    {
        var m = Arrange(news);
        Clocks(t, m.Tall);

        // Objective
        c.FillStyle = news.Objective is null ? Ink.Line : Ink.Accent;
        c.FillRect(14, m.Top + 2, 5, m.End - m.Top - 6);
        var y = m.Top;
        Flow(m.TitleLines, y, m.TitleSize, m.TitleSize * 1.14, Ink.White, true);
        y += m.TitleLines.Count * m.TitleSize * 1.14 + 8;
        Flow(m.HintLines, y, MessageSize, HintLine, Soft);

        // Messages
        if (m.Separator > PageEnd - MessageLine) return;
        Line([0, m.Separator, W, m.Separator], Ink.Faint);
        if (m.Entries.Count == 0 && news.Messages.Count == 0) Text(Loc.L("KEINE NACHRICHT", "NO MESSAGE"), TextX, m.Separator + 30, 20, Ink.Line);
        for (var i = 0; i < m.Entries.Count; i++)
        {
            var e = m.Entries[i];
            if (e.Message.Kind == "radio") Text(e.Message.Who, TextX, e.Y + 12, 19, Ink.Warn);
            else if (e.Message.Kind == "log") Text(Loc.L("LOGBUCH", "LOGBOOK"), TextX, e.Y + 12, 19, Ink.Dim);
            c.FillStyle = e.Message.Kind == "warn" ? Ink.Accent : i == 0 ? Soft : Ink.Line;
            c.FillRect(14, e.TextY + MessageLine / 2 - 3, 6, 6);
            Flow(e.Lines, e.TextY, MessageSize, MessageLine, i == 0 ? Ink.White : Ink.Dim);
        }
    }

    /// <summary>Lines of text with their keys; y is the upper edge of the first one.</summary>
    private void Flow(List<FlowLine> lines, double y, double size, double height, Rgba color, bool bold = false)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            foreach (var run in lines[i].Runs)
            {
                if (run.Key) KeyCap(run.Text, TextX + run.X, y + (i + 0.5) * height, size, color);
                else Text(run.Text, TextX + run.X, y + (i + 0.5) * height, size, color, TextAlign.Left, bold);
            }
        }
    }

    /// <summary>Date, light time and pulse: two rows, or only one if the objective is long.</summary>
    private void Clocks(ShipTelemetry t, bool tall)
    {
        var day = $"{Loc.L("TAG", "DAY")} {t.MissionDay}";
        Text(day, 14, 21, 21);
        var after = 14 + Measure(day, 21) + 26;
        var delay = t.LightDelay < 1 ? "<1 s" : t.LightDelay < 90 ? DisplayNumbers.Number(t.LightDelay, 1) + " s" : DisplayNumbers.Duration(t.LightDelay) + (t.LightDelay >= 3600 ? "" : " min");
        Text(delay, W - 14, 21, 21, Ink.White, TextAlign.Right);
        var before = W - 14 - Measure(delay, 21) - 10;
        var radio = Loc.L("FUNK", "RADIO");
        Text(radio, before, 21, 19, Ink.Dim, TextAlign.Right);
        before -= Measure(radio, 19) + 18;
        var pulse = DisplayNumbers.Number(t.HeartRate);
        if (!tall)
        {
            Text(pulse, before, 21, 21, Ink.White, TextAlign.Right);
            before -= Measure(pulse, 21) + 10;
            var word = Loc.L("PULS", "PULSE");
            Text(word, before, 21, 19, Ink.Dim, TextAlign.Right);
            before -= Measure(word, 19) + 18;
        }
        Fit(t.MissionDate.ToUpperInvariant(), after, 21, 21, before - after, Ink.Dim);
        Line([0, 40, W, 40], Ink.Faint);
        if (!tall) return;

        // The light on its way to Earth
        const double x0 = 22, x1 = 392, y = 64;
        c.SetLineDash(4, 8);
        Line([x0, y, x1, y], Ink.Line);
        c.SetLineDash();
        Dot(x0, y, 8, Ink.Sky);
        Shape([x1 + 11, y, x1 - 6, y - 7, x1 - 6, y + 7], Ink.Accent);
        Dot(x1 - (x1 - x0) * (_time / 6 % 1), y, 4, Ink.White);
        Pulse(430, 74, 1.5, 0.62);
        Text(pulse, W - 14, y + 1, 30, Ink.White, TextAlign.Right, true);
        Line([0, 88, W, 88], Ink.Faint);
    }

    /// <summary>The line of the pulse, as on the page of the browser version.</summary>
    private void Pulse(double x, double y, double wide, double high)
    {
        c.BeginPath();
        for (var i = 0; i <= 92; i++)
        {
            var q = (_beat - (92 - i) / 46.0) % 1;
            var u = q < 0 ? q + 1 : q;
            var wave = 5 * Bump(u, 0.18, 0.03) - 7 * Bump(u, 0.275, 0.01) + 34 * Bump(u, 0.3, 0.013) - 11 * Bump(u, 0.33, 0.013) + 8 * Bump(u, 0.52, 0.05);
            c.LineTo(x + i * wide, y - wave * high);
        }
        c.StrokeStyle = Ink.Ok;
        c.LineWidth = 3;
        c.Stroke();

        static double Bump(double at, double middle, double width) => Math.Exp(-((at - middle) / width) * ((at - middle) / width));
    }
}
