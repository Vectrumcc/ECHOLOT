using System.Text.RegularExpressions;
using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Story;
using Echolot.Core.Ui;
using Echolot.Core.World;
using Written = Echolot.Tests.ListeningCanvas.Written;

namespace Echolot.Tests;

/// <summary>The integrated pages of the cockpit: nothing is cut, nothing lies on anything else, and what carries a message is large enough to be read.</summary>
[Collection("Language")]
public partial class IntegratedPagesTests : IDisposable
{
    private const double Dt = 1 / 30.0;
    /// <summary>Smallest letters on displays 0 to 4 and on the receiver, of the objective and of its hint, in units of the page.</summary>
    private const double Smallest = 28, OnReceiver = 70, Objective = 36, Hint = 28;

    public void Dispose() => Loc.Lang = Lang.De;

    /// <summary>The cockpit with everything that leads to its pages.</summary>
    private sealed class Cabin
    {
        public readonly GameCore G = new(new MemoryStorage(), 1);
        public readonly HudSources Sources = new() { Power = () => 1 };
        public readonly ListeningCanvas Canvas = new();
        public readonly CockpitPages Pages;
        public readonly ShipTelemetry Telemetry;
        public readonly UiState State;
        public readonly CabinNews News;
        public readonly Ice Sample = new();
        private readonly Readouts _readouts;
        private readonly IceReadout _ice;
        private readonly HudPlaces _places;

        public Cabin(string language)
        {
            Loc.Lang = Loc.Parse(language, Lang.De);
            G.Add(new Cruise(G));
            G.Add(new Flight(G)).Cam = "cockpit";
            G.SetMode("flight");
            G.Ship.Pos = MathX.LatLonToDir(12, 34) * (G.World.Ref.R + 4e5);
            State = new UiState(G);
            _readouts = new Readouts(G, Sources);
            _places = new HudPlaces(G, Sources);
            _ice = new IceReadout(G);
            News = new CabinNews(G, State, _readouts, _ice, _places);
            Telemetry = new ShipTelemetry(G, new ShipSystems(G));
            Pages = new CockpitPages(Canvas) { News = News };
            Step();
        }

        public void Step(double seconds = 0.4)
        {
            for (var t = 0.0; t < seconds; t += Dt)
            {
                State.Update(Dt, Dt);
                State.Late();
                _places.Update(1280, 720, 1, false, false);
                _readouts.Update();
                _ice.Update(Sample.Label is null ? null : Sample, false, 1280, 720, 16);
                News.Update(Dt, true, false);
                Telemetry.Update(Dt, 0);
                Pages.Step(Dt, Telemetry);
            }
        }

        public List<Written> Draw(int display)
        {
            Canvas.Begin();
            Pages.Draw(display, Telemetry);
            return Canvas.Texts;
        }

        /// <summary>What is wrong with a page: texts that leave it, or that lie on others.</summary>
        public IEnumerable<string> Faults(int display)
        {
            var texts = Draw(display);
            var (width, height) = CockpitPages.Size(display);
            for (var k = 0; k < texts.Count; k++)
            {
                var a = texts[k];
                if (Canvas.Clips[k] is not null || a.Text.Length == 0 || Canvas.Covered(k)) continue;
                if (a.Left < 0 || a.Right > width || a.Y - a.Size / 2 < 0 || a.Y + a.Size / 2 > height) yield return $"display {display}: \"{a.Text}\" leaves the page";
                for (var q = 0; q < k; q++)
                {
                    var b = texts[q];
                    if (Canvas.Clips[q] is not null || b.Text.Length == 0 || Canvas.Covered(q) || Math.Abs(a.Y - b.Y) > (a.Size + b.Size) * 0.36) continue;
                    if (a.Left < b.Right - 1 && b.Left < a.Right - 1) yield return $"display {display}: \"{a.Text}\" lies on \"{b.Text}\"";
                }
            }
        }
    }

    private sealed class Ice : IIceDisplay
    {
        public string? Label { get; set; }
        public string Note { get; set; } = "";
        public double Sample { get; set; }
        public double Ring(out DVec3 at)
        {
            at = default;
            return 0;
        }
        public (DVec3 Pos, double R, double Crack)? Grip => null;
    }

    /// <summary>Letters only: line breaks, dots between hints and frames of keys do not count.</summary>
    private static string Letters(string text) => new([.. text.Where(c => !char.IsWhiteSpace(c) && c is not '·')]);

    private static string Letters(IEnumerable<Written> texts) => Letters(string.Concat(texts.Select(t => t.Text)));

    private static string Shown(string text) => Letters(string.Concat(RichText.Parse(text).Select(p => p.Text)));

    // ---------- Display 4 ----------

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void Mission_TheObjectiveIsTheLargest_AndKeysHaveAFrame(string language)
    {
        var c = new Cabin(language);
        c.State.Objective(Loc.L("Fliege zum Mond", "Fly to the Moon"), Loc.L("M  Systemkarte öffnen. LEER  halten.", "M  Open the system map. LEER  hold."));
        c.State.Notify("Station Daedalus", "log");
        c.State.Notify("Kein Weg zurück? F  halten: LOT steuert.");
        c.Step();
        var texts = c.Draw(4);
        var title = texts.Single(t => t.Text == c.State.ObjectiveText);
        Assert.True(title.Bold && title.Size > Objective && texts.All(t => t == title || t.Size < title.Size * 0.8));
        foreach (var key in (string[])["M", KeyNames.InText("LEER"), "F"])
        {
            var cap = Assert.Single(texts, t => t.Text == key);
            Assert.InRange(cap.Size, Hint, 40);
            Assert.Contains(c.Canvas.Strokes, s => s.Path is ["M", double left, double top, "L", double right, _, "L", _, double bottom, ..]
                && left < cap.Left && right > cap.Right && top < cap.Y - cap.Size / 2.2 && bottom > cap.Y + cap.Size / 2.2 && right - left < cap.Width + 30);
        }
        // Newest message first and brighter.
        var (newer, older) = (texts.First(t => t.Text.StartsWith("Kein")), texts.First(t => t.Text == "Station Daedalus"));
        Assert.True(newer.Y < older.Y && newer.Color != older.Color && older.Size > Smallest);
        Assert.Empty(c.Faults(4));
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void Mission_WithoutAnObjective_SaysSo(string language)
    {
        var c = new Cabin(language);
        Assert.Contains(c.Draw(4), t => t.Text == Loc.L("Kein aktiver Auftrag", "No active objective") && t.Size > Objective);
        Assert.Empty(c.Faults(4));
    }

    /// <summary>Whoever is told something over the radio while a long objective stands there still sees who speaks.</summary>
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void Mission_EveryLineOfTheRadio_LeavesRoomForTheObjective(string language)
    {
        var faults = new SortedSet<string>();
        var c = new Cabin(language);
        c.State.Objective(Loc.L("Lande bei der Station Daedalus", "Land at Daedalus station"), Loc.L("Unter 2 m/s aufsetzen.", "Touch down below 2 m/s."));
        foreach (var line in Lines.All)
        {
            c.G.Events.Emit("say", new SayStart(line.Id, line.Who, 5));
            c.Step(0.01);
            faults.UnionWith(c.Faults(4));
            var texts = c.Draw(4);
            Assert.Contains(texts, t => t.Text == CabinNews.Speaker(line.Who));
            Assert.Contains(texts, t => line.Text.ToString()!.StartsWith(t.Text.TrimEnd('…', ' '), StringComparison.Ordinal) && t.Text.Length > 3 && t.Size >= Smallest);
        }
        Assert.True(faults.Count == 0, string.Join('\n', faults.Take(20)));
    }

    // ---------- All texts of the story ----------

    private const string Quoted = """\$?"(?:[^"\\]|\\.)*" """;

    [GeneratedRegex(@"(?<head>[\w.]*\(\s*(?:text\s*\?\?\s*)?)?Loc\.L\(\s*(?<de>" + Quoted + @")\s*,\s*(?<en>" + Quoted + @")\s*\)", RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Pair();

    [GeneratedRegex(@"\{[^{}""]*(?:""[^""]*""[^{}""]*)*\}")]
    private static partial Regex Hole();

    private sealed record StoryText(string File, string Text, bool Title);

    /// <summary>Every text in two languages that stands in the sources of story, crew and game, so that a new one is tested by itself. What is put in counts as eight letters.</summary>
    private static List<StoryText> StoryTexts(string language)
    {
        var all = new List<StoryText>();
        foreach (var part in (string[])["Story", "Crew", "Game"])
        foreach (var file in Directory.EnumerateFiles(Golden.PathOf("core", part), "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(file);
            foreach (Match m in Pair().Matches(source))
            {
                var quoted = m.Groups[language].Value;
                var text = quoted.TrimStart('$')[1..^1].Replace("\\\"", "\"").Replace("\\n", " ").Replace("\\u00a0", "\u00a0");
                if (quoted[0] == '$') text = Hole().Replace(text, "Enceladu");
                all.Add(new StoryText(Path.GetFileName(file), text, m.Groups["head"].Value.TrimEnd().EndsWith("Objective(", StringComparison.Ordinal)));
            }
        }
        return all;
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void Mission_EveryTextOfTheStory_StandsThereWhole(string language)
    {
        var all = StoryTexts(language);
        Assert.True(all.Count > 1200 && all.Count(t => t.Title) > 40, $"only {all.Count} texts and {all.Count(t => t.Title)} objectives, the search does not work");
        var faults = new SortedSet<string>();
        var c = new Cabin(language);
        c.State.Notify("Station Daedalus", "log");
        var longest = all.Where(t => t.Title).MaxBy(t => t.Text.Length)!.Text;
        var auto = Loc.L("   ·   T  Automatik", "   ·   T  autopilot");
        foreach (var file in all.GroupBy(t => t.File))
        {
            // Of the longest texts of its file each could be the hint of any objective there.
            var hint = file.Where(t => !t.Title).MaxBy(t => t.Text.Length)?.Text ?? "";
            foreach (var t in file.DistinctBy(t => t.Text))
            {
                if (t.Text.Length == 0) continue;
                if (t.Title) Look(t.Text, hint + auto, null);
                Look(t.Text, "", null);
                Look(longest, t.Text + auto, null);
            }
        }
        // As a note below an ordinary objective.
        foreach (var t in all.DistinctBy(t => t.Text)) if (t.Text.Length > 0) Look(Loc.L("Lande bei der Station Daedalus", "Land at Daedalus station"), Loc.L("Unter 2 m/s aufsetzen.", "Touch down below 2 m/s."), t.Text);
        foreach (var entry in LogEntries.All.Concat(LogEntries.OfCrew)) Look(Loc.L("Zum Schiff zurück", "Back to the ship"), "", entry.Title.ToString()!);
        Assert.True(faults.Count == 0, $"{faults.Count}\n" + string.Join('\n', faults.Take(25)));

        void Look(string title, string hint, string? note)
        {
            c.State.Objective(title, hint);
            if (note is not null) c.State.Notify(note);
            c.Step(0.01);
            foreach (var fault in c.Faults(4)) faults.Add(fault);
            var texts = c.Draw(4);
            var size = texts.Where(t => t.Bold && Letters(title).Contains(Letters(t.Text)) && t.Size > 32).Select(t => t.Size).DefaultIfEmpty(0).Min();
            if (size < Objective) faults.Add($"objective too small ({size:0.0}): {title}");
            var seen = Letters(texts);
            if (!seen.Contains(Letters(title))) faults.Add($"objective is cut: {title}");
            if (!seen.Contains(Shown(hint))) faults.Add($"hint is cut below \"{title}\": {hint}");
            if (note is not null && !seen.Contains(Shown(note))) faults.Add($"note is cut: {note}");
            // A note that nobody has read yet does not make room for the next one.
            if (note is not null) c.Step(Math.Max(5, note.Length / 13.0) + 0.1);
            foreach (var t in texts) if (t.Size < Hint && t.Text != Loc.L("LOGBUCH", "LOGBOOK") && Shown(hint + note).Contains(Letters(t.Text)) && Letters(t.Text).Length > 6) faults.Add($"too small ({t.Size:0.0}): {t.Text}");
        }
    }

    // ---------- Display 0 ----------

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void Flight_ShowsAllWarnings_WithoutBlinking(string language)
    {
        var c = new Cabin(language);
        Assert.Empty(c.Faults(0));
        foreach (var id in (string[])["AUSSENDRUCK", "TREIBSTOFF", "SINKRATE", "FAHRWERK"])
        {
            c.G.Ship.Warnings.Add(id);
            for (var i = 0; i < 12; i++)
            {
                c.Step(i == 0 ? 0.4 : 0.1);
                Assert.Empty(c.Faults(0));
                var texts = c.Draw(0);
                Assert.Equal(c.G.Ship.Warnings.Count, c.News.Readouts.Warnings.Count);
                foreach (var warning in c.News.Readouts.Warnings)
                {
                    var words = Assert.Single(texts, t => t.Text == warning.Split(": ")[0]);
                    Assert.True(words.Size >= Smallest && !c.Canvas.Covered(texts.IndexOf(words)));
                }
            }
        }
        // Even four of them leave the windows with speed and altitude free.
        c.Draw(0);
        var windows = c.Canvas.Fills.Where(f => f.Color == "000000ff" && f.Path is ["R", double left, double top, double right, double bottom] && right - left < 140 && bottom - top < 50).Select(f => (double)f.Path[4]).ToArray();
        Assert.Equal(2, windows.Length);
        Assert.All(c.Canvas.Fills, f => Assert.False(f.Path is ["R", double left, double top, double right, _] && right - left > 300 && top > 60 && top < windows.Max(), "the warnings lie on a value"));
        Assert.Contains(c.Draw(0), t => t.Text == KeyNames.Of("gear") && t.Size >= Smallest);
        // The values of the tapes and those below stay free.
        Assert.All((string[])["m", "m/s", "V/S"], unit => Assert.Contains(Enumerable.Range(0, c.Canvas.Texts.Count), i => c.Canvas.Texts[i].Text == unit && !c.Canvas.Covered(i)));
    }

    // ---------- Display 1 ----------

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void Navigation_InCruise_IsTheTrip(string language)
    {
        var faults = new SortedSet<string>();
        foreach (var body in Bodies.All)
        {
            if (body.Id is "sun" or "earth") continue;
            var c = new Cabin(language);
            if (!c.G.Get<Cruise>("cruise")!.Start(new TravelTarget(body.Id))) continue;
            Assert.Equal(body.Id, c.News.Destination?.Id);
            for (var i = 0; i < 6; i++)
            {
                c.G.Get<Cruise>("cruise")!.Update(i < 3 ? 0.1 : 3);
                c.Step(0.2);
                if (c.G.Mode != "cruise") break;
                faults.UnionWith(c.Faults(1));
                var texts = c.Draw(1);
                var r = c.News.Readouts;
                foreach (var text in (string[])[r.From.Text, r.To.Text, r.Days.Text, r.Date.Text, r.Left.Text])
                    if (!texts.Any(t => t.Text == text && t.Size >= Smallest)) faults.Add($"\"{text}\" is missing or too small ({texts.FirstOrDefault(t => t.Text == text)?.Size:0.0})");
                Assert.Equal(r.CanSkip, texts.Any(t => t.Text == KeyNames.Of("cruise") && t.Size >= Smallest));
            }
        }
        Assert.True(faults.Count == 0, string.Join('\n', faults.Take(20)));
    }

    // ---------- Display 3 ----------

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void Surface_HasTheSampleOnlyWhileItIsCollected(string language)
    {
        var c = new Cabin(language);
        var before = c.Draw(3).Select(t => t.Text).ToArray();
        c.Sample.Label = Loc.L("Probe 43 %", "Sample 43%");
        c.Sample.Note = Loc.L("Ein Brocken zieht vorbei", "A chunk drifts past");
        c.Sample.Sample = 0.43;
        c.Step();
        var texts = c.Draw(3);
        Assert.True(texts.Single(t => t.Text == c.Sample.Label).Size >= 36);
        Assert.True(texts.Single(t => t.Text == c.Sample.Note).Size >= Smallest);
        Assert.Empty(c.Faults(3));
        c.Sample.Label = null;
        c.Step();
        Assert.Equal(before.Length, c.Draw(3).Count);
    }

    // ---------- Display 5 ----------

    /// <summary>All words that reception, own posts and setting up a post can say.</summary>
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void Receiver_WordsAreLarge(string language)
    {
        var faults = new SortedSet<string>();
        var c = new Cabin(language);
        string? word = null;
        var level = 0.0;
        var wave = new float[96];
        c.Sources.Listener = new ListenerSource { Shown = () => true, Level = () => level, Wave = wave };
        c.Sources.Sending = () => word;
        foreach (var l in (double[])[0, 0.4, 1])
        {
            level = l;
            Look(c.News.Readouts);
        }
        level = 0;
        wave[3] = 1;
        Look(c.News.Readouts);
        foreach (var text in StoryTexts(language).Where(t => t.File is "PostGround.cs" or "PostSession.cs" || (t.File == "Posts.cs" && (t.Text.EndsWith("sendet") || t.Text.EndsWith("live")))).Select(t => t.Text))
        {
            word = text;
            Look(c.News.Readouts);
        }
        Assert.True(faults.Count == 0, string.Join('\n', faults.Take(20)));
        c.Sources.Listener = null;
        c.Step();
        Assert.Empty(c.Faults(5));
        Assert.All(c.Draw(5), t => Assert.True(t.Size >= OnReceiver));

        void Look(Readouts r)
        {
            c.Step();
            faults.UnionWith(c.Faults(5));
            var texts = c.Draw(5);
            if (!Letters(texts).Contains(Letters(r.Reception.Text))) faults.Add($"\"{r.Reception.Text}\" is cut");
            foreach (var t in texts) if (t.Size < OnReceiver) faults.Add($"\"{t.Text}\" is too small: {t.Size:0.0}");
        }
    }

    // ---------- Frame and rhythm ----------

    [Fact]
    public void SomethingNew_LightsAThinFrame_AndOnlyThere()
    {
        var c = new Cabin("de");
        Assert.All(Enumerable.Range(0, CockpitPages.Count), i => Assert.False(Lit(i)));
        c.State.Objective("Fliege zum Mond", "");
        c.Step(0.1);
        Assert.Equal([4], Enumerable.Range(0, CockpitPages.Count).Where(Lit));
        c.Step(4.1);
        Assert.DoesNotContain(Enumerable.Range(0, CockpitPages.Count), Lit);

        bool Lit(int display)
        {
            c.Draw(display);
            var (width, height) = CockpitPages.Size(display);
            return c.Canvas.Strokes.Any(s => s.Path is ["M", double left, double top, "L", double right, _, "L", _, double bottom, ..] && right - left > width * 0.93 && bottom - top > height * 0.93);
        }
    }

    [Fact]
    public void WithoutNews_ThePagesAreTheOldOnes()
    {
        var c = new Cabin("de");
        c.State.Objective("Fliege zum Mond", "");
        c.G.Ship.Warnings.Add("FAHRWERK");
        c.Step();
        c.Pages.News = null;
        var old = new CockpitPages(c.Canvas);
        old.Step(Dt, c.Telemetry);
        for (var i = 0; i < CockpitPages.Count; i++) Assert.DoesNotContain(c.Draw(i), t => t.Text.Contains("Fahrwerk ausfahren") || t.Text == "Fliege zum Mond");
    }
}
