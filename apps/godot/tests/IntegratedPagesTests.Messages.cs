using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Story;
using Echolot.Core.Ui;

namespace Echolot.Tests;

// The messages on display 4: how long each of them can really be read there.
public partial class IntegratedPagesTests
{
    /// <summary>The cockpit as it runs: a page is drawn when its turn has come, and what was drawn stands there until the next time.</summary>
    private sealed class Running(Cabin c)
    {
        private readonly DisplayTurns _turns = CockpitPages.Turns();
        private readonly Dictionary<string, double> _display = [], _glass = [], _least = [];
        private NewsFeed? _feed;
        private string _page = "";

        /// <summary>Largest number of lines that something said over the radio had, while a message was there.</summary>
        public int RadioLines { get; private set; }

        public void Note(string text, string kind = "info")
        {
            _display[text] = _glass[text] = 0;
            _least[text] = Math.Max(5, text.Length / 13.0);
            c.State.Notify(text, kind);
        }

        public void Say(Line line, double seconds) => c.G.Events.Emit("say", new SayStart(line.Id, line.Who, seconds));

        public void Run(double seconds)
        {
            _feed ??= new NewsFeed(c.Pages, _turns);
            for (var t = 0.0; t < seconds; t += Dt)
            {
                _feed.Follow(c.News);
                _turns.Step(Dt);
                if (_turns.Take() == 4)
                {
                    var texts = c.Draw(4);
                    _page = Letters(texts);
                    if (c.News.Messages.FirstOrDefault(m => m.Kind == "radio") is { } radio && c.News.Messages.Count > 1)
                        RadioLines = Math.Max(RadioLines, texts.Count(x => x.Text.Length > 3 && radio.Text.Contains(x.Text.TrimEnd('…', ' '), StringComparison.Ordinal)));
                }
                c.Step(Dt / 2);
                foreach (var text in _least.Keys)
                {
                    if (_page.Contains(Shown(text))) _display[text] += Dt;
                    if (c.State.Notes.Any(n => n.Text == text && n.Glass && !n.Leaving)) _glass[text] += Dt;
                }
            }
        }

        /// <summary>Notes that could not be read for as long as they would have stood over the picture.</summary>
        public IEnumerable<string> TooShort() =>
            from n in _least
            where Math.Max(_display[n.Key], _glass[n.Key]) < n.Value - 0.15
            select $"{_display[n.Key]:0.0} s on the display and {_glass[n.Key]:0.0} s on the glass of {n.Value:0.0} s: {n.Key}";
        public double OnDisplay(string text) => _display[text];
        public double OnGlass(string text) => _glass[text];
        public bool Stands(string text) => _page.Contains(Letters(text));
    }

    private static readonly (string Objective, string Hint)[] Ordinary =
        [("Lande bei der Station Daedalus", "Unter 2 m/s aufsetzen."), ("Land at Daedalus station", "Touch down below 2 m/s.")];

    /// <summary>Somebody speaks right after a note has come, or two of them.</summary>
    [Theory]
    [InlineData("de", 1)]
    [InlineData("en", 1)]
    [InlineData("de", 2)]
    [InlineData("en", 2)]
    public void Messages_AreNotPushedOut_ByAnyLineOfTheRadio(string language, int notes)
    {
        var faults = new List<string>();
        var most = 0;
        foreach (var line in Lines.All.Concat(Lines.OfCrew))
        {
            var c = new Cabin(language);
            var (objective, hint) = Ordinary[language == "de" ? 0 : 1];
            c.State.Objective(objective, hint);
            var running = new Running(c);
            running.Run(0.5);
            running.Note(Loc.L("Mimas: ein Krater, ein Drittel so groß wie der Mond", "Mimas: one crater, a third of the moon wide"), "log");
            if (notes == 2) running.Note(Loc.L("Funkspruch aus Darmstadt · Laufzeit 1 h 12 min", "Radio message from Darmstadt · delay 1 h 12 min"));
            running.Run(0.4);
            running.Say(line, 5);
            running.Run(3);
            running.Say(line, 5);
            running.Run(4);
            faults.AddRange(running.TooShort().Select(f => $"{line.Id}: {f}"));
            most = Math.Max(most, running.RadioLines);
        }
        Assert.True(faults.Count == 0, $"{faults.Count}\n" + string.Join('\n', faults.Take(20)));
        Assert.InRange(most, 1, 3);
    }

    /// <summary>What was said only gets the room that is left, and comes back into it.</summary>
    [Fact]
    public void Radio_GetsTheRoomThatIsLeft()
    {
        var c = new Cabin("de");
        var line = Lines.All.MaxBy(l => l.Text.De.Length)!;
        c.State.Objective(Ordinary[0].Objective, Ordinary[0].Hint);
        var running = new Running(c);
        running.Say(line, 12);
        running.Run(1);
        var alone = Radio();
        Assert.True(running.Stands("FALK · DARMSTADT") || running.Stands("LOT") || running.Stands("MIKA"));
        running.Note("Station Daedalus", "log");
        running.Run(0.5);
        Assert.True(running.Stands("LOGBUCH Station Daedalus"));
        Assert.InRange(Radio(), 1, Math.Min(3, alone - 1));
        // Nothing lies below the note that would belong above it.
        var texts = c.Draw(4);
        var note = texts.Last(t => t.Text == "Station Daedalus");
        Assert.DoesNotContain(texts, t => t.Y < note.Y && t.Text.Length > 8 && line.Text.De.Contains(t.Text));
        for (var i = 0; i < 4; i++) running.Note($"Eine Meldung, die auf der Anzeige sicher zwei Zeilen hat: {(char)('a' + i)}");
        running.Run(0.5);
        Assert.InRange(Radio(), 0, 1);
        Assert.Empty(c.Faults(4));

        int Radio() => c.Draw(4).Count(t => t.Text.Length > 3 && line.Text.De.Contains(t.Text.TrimEnd('…', ' '), StringComparison.Ordinal));
    }

    public static TheoryData<string, string, string> LongObjectives() => new()
    {
        { "de", Ordinary[0].Objective, Ordinary[0].Hint },
        { "de", "Höhe halten: 51 bis 55 km", "LEER  steigen   ·   C  sinken   ·   A D  drehen   ·   B  Landeautomatik   ·   M  Systemkarte" },
        { "de", "Bringe die Proben von der Spalte zum Schiff zurück, bevor das Eis über dem Riss nachgibt", "Folge den Stangen. Der Weg am Rand ist länger, aber dort trägt das Eis.   ·   F  halten: Probe aufheben" },
        { "en", "Bring the samples from the crevasse back to the ship before the ice above the rift gives way", "Follow the poles. The way along the edge is longer, but the ice holds there.   ·   F  hold: pick up a sample" },
    };

    /// <summary>Four at once are more than the display holds: they stand there one after the other.</summary>
    [Theory]
    [MemberData(nameof(LongObjectives))]
    public void Messages_ThatComeAtOnce_AreAllReadable(string language, string objective, string hint)
    {
        var c = new Cabin(language);
        c.State.Objective(objective, hint);
        var running = new Running(c);
        running.Run(0.5);
        running.Note("Station Daedalus", "log");
        running.Note("Funkspruch aus Darmstadt · Laufzeit 1 h 12 min");
        running.Note("Eine längere Meldung, wie sie im Spiel selten vorkommt: Der Empfänger braucht freie Sicht zum Himmel, sonst hört er nur das Schiff.");
        running.Note("Antenne steht");
        running.Run(1);
        running.Note("Der Zuhörer ist wieder da", "log");
        running.Say(Lines.All[0], 6);
        running.Run(40);
        Assert.Equal([], running.TooShort());
        Assert.Empty(c.Faults(4));
        Assert.InRange(c.News.Messages.Count(m => m.Kind != "radio"), 1, 5);
    }

    [Fact]
    public void NineAtOnce_AreAllReadable()
    {
        var c = new Cabin("de");
        c.State.Objective(Ordinary[0].Objective, "");
        var running = new Running(c);
        running.Run(0.5);
        for (var i = 0; i < 9; i++) running.Note($"Meldung {(char)('a' + i)}");
        running.Run(30);
        Assert.Equal([], running.TooShort());
        Assert.Equal(5, c.News.Messages.Count);
    }

    /// <summary>A note that had to wait is as new when its turn comes as one that has just come.</summary>
    [Fact]
    public void ANoteThatHadToWait_LightsTheFrame()
    {
        var c = new Cabin("de");
        c.State.Objective(Ordinary[0].Objective, Ordinary[0].Hint);
        var running = new Running(c);
        running.Run(0.5);
        for (var i = 0; i < 3; i++) running.Note($"Eine Meldung, die auf der Anzeige sicher drei ganze Zeilen hat, damit nicht alle dorthin passen: {(char)('a' + i)}");
        var lit = false;
        for (var i = 0; i < 400 && !(lit = i > 150 && c.News.Frame(4) == 1); i++) running.Run(0.03);
        Assert.True(lit, "it only stands there");
        running.Run(20);
        Assert.Equal([], running.TooShort());
        Assert.Equal(0, c.News.Frame(4));
    }

    /// <summary>No room on the display at all: over the picture for its time, and the frame does not wait for it.</summary>
    [Fact]
    public void MessageWithoutRoom_GoesToTheGlass()
    {
        var c = new Cabin("de");
        c.State.Objective(Ordinary[0].Objective, "");
        var running = new Running(c);
        running.Run(0.5);
        const string note = "Eine lange Meldung, wie sie im Spiel selten vorkommt: Der Empfänger braucht freie Sicht zum Himmel, sonst hört er nur das Schiff, und dafür müsst ihr mindestens hundert Meter weit weg von allem, was Strom hat.";
        running.Note(note);
        running.Run(2);
        Assert.Equal(0, running.OnGlass(note));
        // Now an objective comes that needs the whole page.
        c.State.Objective("Bringe die Proben von der Spalte zum Schiff zurück, bevor das Eis über dem Riss nachgibt",
            "Folge den Stangen. Der Weg am Rand ist länger, aber dort trägt das Eis. Wer daneben tritt, bricht ein und muss warten, bis die anderen ihn finden.   ·   F  halten: Probe aufheben");
        running.Run(20);
        Assert.InRange(running.OnGlass(note), Math.Max(5, note.Length / 13.0) - 0.15, 20);
        Assert.False(c.News.OnGlass(HudItem.Notes));
        Assert.Equal([], running.TooShort());
    }

    /// <summary>The same words again: read once more, for as long.</summary>
    [Fact]
    public void TheSameNoteAgain_StandsThereAgain()
    {
        var c = new Cabin("de");
        c.State.Objective(Ordinary[0].Objective, "");
        var running = new Running(c);
        running.Run(0.5);
        running.Note("Landeautomatik aus");
        running.Run(4.5);
        for (var i = 0; i < 5; i++) running.Note($"Eine Meldung, die auf der Anzeige sicher zwei Zeilen hat: {(char)('a' + i)}");
        running.Note("Landeautomatik aus");
        running.Run(30);
        Assert.Equal([], running.TooShort());
    }
}
