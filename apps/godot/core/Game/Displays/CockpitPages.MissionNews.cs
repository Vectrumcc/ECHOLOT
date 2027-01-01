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
        public int Messages;
        public Lang Lang;
        public bool Tall;
        public double TitleSize, Top, End, Separator;
        public List<FlowLine> TitleLines = [], HintLines = [];
        public readonly List<Entry> Entries = [];
        /// <summary>Messages that stood there before: they do not have to make room.</summary>
        public CabinMessage[] Standing = [];
    }

    private MissionLayout? _mission;

    private MissionLayout Arrange(CabinNews news)
    {
        if (_mission is { } known && known.Messages == news.MessageVersion && known.Lang == Loc.Lang && known.Title == news.Objective && known.Hint == news.Hint) return known;
        var m = new MissionLayout { Title = news.Objective, Hint = news.Hint, Messages = news.MessageVersion, Lang = Loc.Lang, Standing = [.. news.Messages.Where(x => x.Whole)] };
        var title = news.Objective ?? Loc.L("Kein aktiver Auftrag", "No active objective");
        var hint = news.Objective is null ? Loc.L("Freies Erkunden", "Free exploration") : news.Hint;
        m.HintLines = Tidy(RichText.Layout(hint, TextWidth, new PageLetters(this, MessageSize, false)));
        Fill(LargeTitle, true);
        if (m.End > MessagesTop - 14) Fill(SmallTitle, true);
        // First the clocks make room for the messages, then the messages for the objective.
        if (m.End > MessagesTop + 40) Fill(SmallTitle, false);
        m.Separator = Math.Max(m.Tall ? MessagesTop : 0, m.End + 14);
        // Messages that need more room begin higher up, and in the end they take that of the clocks as well.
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

    /// <summary>
    /// Chooses the messages that there is room for. A note stands there whole, and until it has been read: first those that already
    /// stand there, then those that wait, the oldest first, then the old ones. What was said gets the room that they leave.
    /// </summary>
    /// <returns>All notes that nobody has read yet stand there, and the newest in any case.</returns>
    private bool Messages(MissionLayout m, CabinNews news)
    {
        var letters = new PageLetters(this, MessageSize, false);
        var all = news.Messages;
        var chosen = new List<FlowLine>?[all.Count];
        double top = m.Separator + 12, left = PageEnd - top;
        var complete = true;
        int newest = -1, notes = 0;
        for (var i = all.Count - 1; i >= 0; i--) if (all[i].Line is null) newest = i;
        foreach (var message in all) message.Whole = message.NoRoom = false;
        for (var i = 0; i < all.Count; i++) if (all[i].Pending && m.Standing.Contains(all[i])) Choose(i);
        for (var i = all.Count - 1; i >= 0; i--)
        {
            if (!all[i].Pending || chosen[i] is not null || Choose(i)) continue;
            complete = false;
            all[i].NoRoom = Lines(i).Count > (int)((PageEnd - top - Caption(i)) / MessageLine);
        }
        if (newest >= 0 && chosen[newest] is null && !Choose(newest))
        {
            complete = false;
            if (notes == 0 && Room(newest) is > 0 and var room) Take(newest, Shorten(all[newest].Text, room, letters, true));
        }
        // Below them the old ones, without a gap.
        for (var i = 0; i < all.Count; i++) if (all[i].Line is null && !all[i].Pending && chosen[i] is null && !Choose(i)) break;
        // The subtitle has the whole sentence.
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].Line is null || Room(i) is not (> 0 and var room)) continue;
            var lines = Lines(i);
            Take(i, lines.Count <= room ? lines : Shorten(all[i].Text, room, letters, false));
        }

        m.Entries.Clear();
        for (var radio = 0; radio < 2; radio++)
        {
            for (var i = 0; i < all.Count; i++)
            {
                if (chosen[i] is not { } lines || all[i].Line is null != (radio == 0)) continue;
                var caption = Caption(i);
                m.Entries.Add(new Entry(all[i], lines, top, top + caption));
                top += Height(i, lines.Count);
            }
        }
        return complete;

        double Caption(int i) => all[i].Kind is "log" or "radio" ? CaptionLine : 0;
        double Height(int i, int lines) => Caption(i) + lines * MessageLine + 10;
        int Room(int i) => (int)((left - Caption(i)) / MessageLine);
        List<FlowLine> Lines(int i) => RichText.Layout(all[i].Text, TextWidth, letters, rich: all[i].Line is null);

        bool Choose(int i)
        {
            var lines = Lines(i);
            if (lines.Count > Room(i)) return false;
            Take(i, lines);
            all[i].Whole = true;
            return true;
        }

        void Take(int i, List<FlowLine> lines)
        {
            chosen[i] = lines;
            left -= Height(i, lines.Count);
            if (all[i].Line is null) notes++;
        }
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
