using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Story;
using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>What the integrated displays show, what counts as new, and for how long it stands on the glass as well.</summary>
[Collection("Language")]
public class CabinNewsTests : IDisposable
{
    private const double Dt = 1 / 30.0;

    public CabinNewsTests() => Loc.Lang = Lang.De;

    public void Dispose() => Loc.Lang = Lang.De;

    /// <summary>A pilot in the cockpit with everything the interface reads.</summary>
    private sealed class Seat
    {
        public readonly GameCore G = new(new MemoryStorage(), 1);
        public readonly Flight Flight;
        public readonly UiState State;
        public readonly Readouts Readouts;
        public readonly HudPlaces Places;
        public readonly CabinNews News;
        public double Power = 1, Width = 1280, Height = 720;
        public bool Shown = true, Leaning;

        public Seat()
        {
            Flight = G.Add(new Flight(G));
            G.SetMode("flight");
            Flight.Cam = "cockpit";
            G.Pipeline.Fade = 1;
            var sources = new HudSources { Power = () => Power };
            State = new UiState(G);
            Readouts = new Readouts(G, sources);
            Places = new HudPlaces(G, sources);
            News = new CabinNews(G, State, Readouts, new IceReadout(G), Places);
            Run(0.5);
        }

        public Seat Run(double seconds)
        {
            for (var t = 0.0; t < seconds - 1e-6; t += Dt) Frame();
            return this;
        }

        public void Frame()
        {
            State.Update(Dt, Dt);
            State.Late();
            Places.Update(Width, Height, 1, false, false);
            Readouts.Update();
            News.Update(Dt, Shown, false, Leaning);
        }

        public void Turn(double yaw) => G.View.Quat = G.Ship.Quat * DQuat.FromAxisAngle(DVec3.UnitY, yaw) * DQuat.FromAxisAngle(DVec3.UnitX, -CabinView.Nod);
    }

    // ---------- Objective ----------

    [Fact]
    public void ANewObjective_StandsOnTheGlassForFiveSeconds_AndLightsItsFrameForFour()
    {
        var s = new Seat();
        Assert.False(s.News.OnGlass(HudItem.Objective));
        Assert.Equal(0, s.News.Frame(4));
        var version = s.News.Version(4);
        s.State.Objective("Fliege zum Mond", "M  Systemkarte");
        s.Frame();
        Assert.Equal(("Fliege zum Mond", "M  Systemkarte"), (s.News.Objective, s.News.Hint));
        Assert.True(s.News.Version(4) > version);
        Assert.Equal((true, 1.0), (s.News.OnGlass(HudItem.Objective), s.News.Frame(4)));
        s.Run(3.9);
        Assert.InRange(s.News.Frame(4), 0.01, 0.99);
        s.Run(0.2);
        Assert.Equal((true, 0.0), (s.News.OnGlass(HudItem.Objective), s.News.Frame(4)));
        s.Run(1);
        Assert.False(s.News.OnGlass(HudItem.Objective));
    }

    [Fact]
    public void AnotherNumber_IsShown_ButIsNotNew()
    {
        var s = new Seat();
        s.State.Objective("Halte 12 s lang still", "Noch 12 s");
        s.Run(6);
        var version = s.News.Version(4);
        s.State.Objective("Halte 9 s lang still", "Noch 9 s");
        s.Frame();
        Assert.Equal("Halte 9 s lang still", s.News.Objective);
        Assert.True(s.News.Version(4) > version);
        Assert.Equal((false, 0.0), (s.News.OnGlass(HudItem.Objective), s.News.Frame(4)));
        // Without an objective for a moment, then the same again.
        s.State.Objective(null, null);
        s.Frame();
        Assert.Null(s.News.Objective);
        s.State.Objective("Halte 9 s lang still", "Noch 9 s");
        s.Frame();
        Assert.False(s.News.OnGlass(HudItem.Objective));
    }

    /// <summary>The way to the ground has one objective and many hints: another key to press must be seen, a changing number must not light up all the time.</summary>
    [Theory]
    [InlineData("Zum Marker sinken   ·   B  Landeautomatik", "G  Fahrwerk ausfahren   ·   B  Landeautomatik", true, true)]
    [InlineData("G  Fahrwerk ausfahren   ·   B  Landeautomatik", "Zum Marker sinken   ·   B  Landeautomatik", true, false)]
    [InlineData("Zum Marker sinken", "Unter 2 m/s aufsetzen", true, false)]
    [InlineData("", "Unter 2 m/s aufsetzen", true, false)]
    [InlineData("LEER  halten: noch 12 s", "LEER  halten: noch 9 s", false, false)]
    [InlineData("Noch 1,2 km bis zum Rand", "Noch 940 m bis zum Rand", false, false)]
    [InlineData("Noch 1 min 5 s", "Noch 58 s", false, false)]
    [InlineData("T  Reiseflug starten", "", false, false)]
    public void AnotherHint_IsNewIfItsWordsAre_AndOnTheGlassWithAKeyThatWasNotThere(string before, string after, bool lit, bool glass)
    {
        var s = new Seat();
        s.State.Objective("Landen: Daedalus", before);
        s.Run(6);
        Assert.Equal((false, 0.0), (s.News.OnGlass(HudItem.Objective), s.News.Frame(4)));
        var version = s.News.Version(4);
        s.State.Objective("Landen: Daedalus", after);
        s.Frame();
        Assert.True(s.News.Version(4) > version);
        Assert.Equal((glass, lit ? 1.0 : 0), (s.News.OnGlass(HudItem.Objective), s.News.Frame(4)));
        s.Run(6);
        s.State.Objective("Landen: Daedalus", after + "");
        s.Frame();
        Assert.Equal((false, 0.0), (s.News.OnGlass(HudItem.Objective), s.News.Frame(4)));
    }

    [Fact]
    public void AnotherHint_StandsOnTheGlass_WithTheHeadTurnedAway()
    {
        var s = new Seat();
        s.State.Objective("Landen: Daedalus", "Zum Marker sinken");
        s.Run(6);
        s.Turn(-1.2);
        s.State.Objective("Landen: Daedalus", "Unter 2 m/s aufsetzen");
        s.Frame();
        Assert.True(s.News.OnGlass(HudItem.Objective));
    }

    [Fact]
    public void TheFrame_FadesOutInFewSteps()
    {
        var s = new Seat();
        s.State.Objective("Fliege zum Mond", "");
        s.Frame();
        var version = s.News.Version(4);
        var last = 1.0;
        for (var i = 0; i < 150; i++)
        {
            s.Frame();
            Assert.True(s.News.Frame(4) <= last, "it blinks");
            last = s.News.Frame(4);
        }
        Assert.Equal(0, last);
        Assert.InRange(s.News.Version(4) - version, 2, 4);
    }

    /// <summary>What came while nobody could see the cockpit is there on return, with its frame; on the glass it has already been.</summary>
    [Theory]
    [InlineData("outside")]
    [InlineData("on foot")]
    [InlineData("menu")]
    public void WhatCameMeanwhile_IsThereOnReturn(string where)
    {
        var s = new Seat();
        var menu = new Page();
        if (where == "outside") s.Flight.Cam = "chase";
        if (where == "on foot") s.G.SetMode("eva");
        if (where == "menu") s.State.Push(menu);
        s.Run(0.2);
        s.State.Objective("Fliege zum Mond", "");
        s.State.Notify("Antenne steht");
        s.Run(12);
        Assert.Equal(1, s.News.Frame(4));
        s.Flight.Cam = "cockpit";
        s.G.SetMode("flight");
        s.State.Pop(menu);
        s.Run(0.2);
        Assert.Equal("Fliege zum Mond", s.News.Objective);
        Assert.Equal("Antenne steht", s.News.Messages[0].Text);
        Assert.Equal((1.0, false), (s.News.Frame(4), s.News.OnGlass(HudItem.Objective)));
        s.Run(4);
        Assert.Equal(0, s.News.Frame(4));
    }

    private sealed class Page : IScreen
    {
        public bool Pauses => false;
        public bool KeepHud => true;
    }

    /// <summary>Lightning takes the power for a few seconds: everything is flat, and afterwards nothing has become new by that.</summary>
    [Fact]
    public void NothingIsNew_OnlyBecauseThePowerIsBack()
    {
        var s = new Seat();
        s.State.Objective("Unter die Wolken sinken", "S  sinken");
        s.State.Notify("Antenne steht");
        s.G.Ship.Warnings.Add("SINKRATE");
        s.Run(12);
        s.Power = 0;
        s.Run(3);
        Assert.Equal(HudPlace.Flat, s.Places.Of(HudItem.Objective));
        s.Power = 1;
        s.Run(0.3);
        Assert.Equal(HudPlace.Display, s.Places.Of(HudItem.Objective));
        foreach (var item in (HudItem[])[HudItem.Objective, HudItem.Notes, HudItem.Warnings]) Assert.False(s.News.OnGlass(item), $"{item}");
        Assert.Equal((0.0, 0.0), (s.News.Frame(0), s.News.Frame(4)));
    }

    // ---------- Messages ----------

    [Theory]
    [InlineData("Station Daedalus", "log", false)]
    [InlineData("Funkspruch aus Darmstadt", "info", false)]
    [InlineData("Harter Aufprall droht", "warn", true)]
    [InlineData("Kein Weg zurück? F  halten: LOT steuert.", "info", true)]
    public void OnlyNotesThatMatterNow_StandOnTheGlassToo(string text, string kind, bool glass)
    {
        var s = new Seat();
        s.State.Notify(text, kind);
        s.Frame();
        Assert.Equal((text, kind), (s.News.Messages[0].Text, s.News.Messages[0].Kind));
        Assert.Equal((glass, 1.0), (s.News.OnGlass(HudItem.Notes), s.News.Frame(4)));
        s.Run(6);
        Assert.False(s.News.OnGlass(HudItem.Notes));
        Assert.Equal(text, s.News.Messages[0].Text);
    }

    [Fact]
    public void WithTheHeadTurnedAway_EveryNoteStandsOnTheGlass_AndStaysItsTime()
    {
        var s = new Seat();
        s.Turn(-1.2);
        s.State.Notify("Station Daedalus", "log");
        s.Frame();
        Assert.True(s.News.OnGlass(HudItem.Notes));
        s.Turn(0);
        s.Run(4);
        Assert.True(s.News.OnGlass(HudItem.Notes));
        s.Run(2);
        Assert.False(s.News.OnGlass(HudItem.Notes));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0.6, 0, false)] // to the left: that is where it stands
    [InlineData(-0.08, 0, false)]
    [InlineData(-0.5, 0, true)]
    [InlineData(-2, 0, true)]
    [InlineData(2.4, 0, true)] // over the left shoulder
    [InlineData(0, 0.9, true)] // up
    [InlineData(0, 0.1, false)]
    public void TurnedAway_MeansMuchFurtherThanAtRest(double yaw, double pitch, bool away)
    {
        var head = DQuat.FromAxisAngle(DVec3.UnitY, yaw) * DQuat.FromAxisAngle(DVec3.UnitX, pitch - CabinView.Nod);
        Assert.Equal(away, CabinNews.Away(head, new CabinView(1280, 720, 62, default), 4));
    }

    [Fact]
    public void NoteThatWasOverThePicture_StaysThereForItsTime()
    {
        var s = new Seat();
        s.Flight.Cam = "chase";
        s.Frame();
        s.State.Notify("Antenne steht");
        s.Frame();
        s.Flight.Cam = "cockpit";
        s.Run(1);
        Assert.True(s.News.OnGlass(HudItem.Notes));
        s.Run(6);
        Assert.False(s.News.OnGlass(HudItem.Notes));
    }

    /// <summary>Leaned in no note stands over the picture. What had no room on its display either is there afterwards, for its whole time.</summary>
    [Theory]
    [InlineData(62)]
    [InlineData(90)] // at rest nothing can be read on the displays
    public void NoteThatCameWhileLeaningIn_IsNotLost(double fov)
    {
        var s = new Seat();
        s.G.Settings.Fov = fov;
        s.Leaning = true;
        s.Run(1);
        s.State.Notify("Antenne steht");
        s.Frame();
        var note = s.News.Messages[0];
        note.NoRoom = true;
        s.Run(20);
        Assert.True(note.Pending);
        s.Leaning = false;
        s.Run(1);
        Assert.Contains(s.State.Notes, n => n.Text == "Antenne steht");
        s.Run(8);
        Assert.False(note.Pending);
        Assert.DoesNotContain(s.State.Notes, n => n.Text == "Antenne steht");
        // Read on the display while leaning in, it does not come again.
        s.Leaning = true;
        s.State.Notify("Funkspruch");
        s.Frame();
        s.News.Messages[0].Whole = true;
        s.Run(20);
        s.Leaning = false;
        s.Run(1);
        Assert.DoesNotContain(s.State.Notes, n => n.Text == "Funkspruch");
    }

    /// <summary>Somebody leans in for a moment to read what is new. A display that can be read at rest too keeps it for itself.</summary>
    [Theory]
    [InlineData(62, false)]
    [InlineData(90, true)]
    public void ShortLean_BringsNoNoteOverThePicture_ThatItsDisplayHas(double fov, bool flat)
    {
        var s = new Seat();
        s.G.Settings.Fov = fov;
        s.Run(1);
        s.State.Notify("Antenne steht");
        s.Frame();
        s.News.Messages[0].Whole = true;
        s.Leaning = true;
        s.Run(1);
        s.Leaning = false;
        s.Run(0.5);
        Assert.Equal(flat, s.News.OnGlass(HudItem.Notes));
    }

    /// <summary>What had no room on the display gets its whole time, even if a little of it is left.</summary>
    [Theory]
    [InlineData(62)]
    [InlineData(90)]
    public void NoteWithoutRoom_HasItsWholeTimeAfterLeaningIn(double fov)
    {
        var s = new Seat();
        s.G.Settings.Fov = fov;
        s.Run(1);
        s.State.Notify("Antenne steht");
        s.Frame();
        var note = s.News.Messages[0];
        note.NoRoom = true;
        s.Leaning = true;
        s.Run(note.Needed - 0.5);
        s.Leaning = false;
        s.Run(note.Needed - 1);
        Assert.True(note.Pending);
        Assert.Contains(s.State.Notes, n => n.Text == "Antenne steht");
    }

    [Fact]
    public void NoMessageIsLost_WhenManyComeAtOnce_AndTheNewestIsTheFirst()
    {
        var s = new Seat();
        for (var i = 0; i < 9; i++) s.State.Notify($"Meldung {(char)('a' + i)}");
        s.Frame();
        // None is taken away before somebody had time to read it.
        Assert.Equal("ihgfedcba", string.Concat(s.News.Messages.Select(m => m.Text[^1])));
        s.Run(8);
        s.State.Notify("Meldung g");
        s.Frame();
        Assert.Equal("gihfedcba", string.Concat(s.News.Messages.Select(m => m.Text[^1])));
        // Without power they stand over the picture; then five are enough.
        s.Power = 0;
        for (var i = 0; i < 3; i++) s.State.Notify($"Neue {(char)('x' + i)}");
        s.Run(6);
        Assert.Equal(["Neue z", "Neue y", "Neue x"], s.News.Messages.Take(3).Select(m => m.Text));
        Assert.All(s.News.Messages.Take(3), m => Assert.False(m.Pending));
    }

    /// <summary>While it still stands over the picture the same text only stays longer; on a display it is new.</summary>
    [Fact]
    public void TheSameNoteAgain_IsNew()
    {
        var s = new Seat();
        s.State.Notify("Landeautomatik aus");
        s.State.Notify("Antenne steht");
        s.Run(4.5);
        Assert.Equal(0, s.News.Frame(4));
        s.State.Notify("Landeautomatik aus");
        s.Frame();
        Assert.Equal(1, s.News.Frame(4));
        Assert.Equal(["Landeautomatik aus", "Antenne steht"], s.News.Messages.Select(m => m.Text));
        Assert.Equal(2, s.State.Notes.Count);
        // With the head turned away it goes on the glass this time.
        s.Run(4.5);
        s.Turn(-1.2);
        var version = s.State.NoteVersion;
        s.State.Notify("Landeautomatik aus");
        s.Frame();
        Assert.True(s.News.OnGlass(HudItem.Notes) && s.State.NoteVersion > version);
    }

    // ---------- Language ----------

    /// <summary>The same things in other words: nothing is new by that, and only what the logbook has is left out.</summary>
    [Fact]
    public void AnotherLanguage_LightsNothing()
    {
        var s = new Seat();
        s.State.Objective("Fliege zum Mond", "M  Systemkarte öffnen");
        s.G.Ship.Warnings.Add("FAHRWERK");
        s.Power = 0;
        s.State.Notify("Antenne steht");
        s.Run(6);
        s.Power = 1;
        s.State.Notify("Station Daedalus", "log");
        s.Frame();
        s.G.Events.Emit("say", new SayStart("m0_02", "falk", 8));
        s.Run(4.5);
        var version = s.News.Version(4);
        var radio = s.News.Messages[0];
        Assert.Equal(("radio", Lines.Find("m0_02")!.Text.De), (radio.Kind, radio.Text));
        Loc.Lang = Lang.En;
        s.Readouts.Relabel();
        s.Frame();
        s.State.Objective("Fly to the Moon", "M  Open the system map");
        s.Run(0.5);
        Assert.True(s.News.Version(4) > version);
        Assert.Equal((0.0, 0.0), (s.News.Frame(0), s.News.Frame(4)));
        foreach (var item in (HudItem[])[HudItem.Objective, HudItem.Warnings, HudItem.Notes]) Assert.False(s.News.OnGlass(item), $"{item}");
        // What nobody could read yet stays, old notes exist only in the old words.
        Assert.Equal([Lines.Find("m0_02")!.Text.En, "Station Daedalus"], s.News.Messages.Select(m => m.Text));
        // The next objective is new again.
        s.State.Objective("Land at Daedalus", "");
        s.Frame();
        Assert.Equal((true, 1.0), (s.News.OnGlass(HudItem.Objective), s.News.Frame(4)));
    }

    [Fact]
    public void AfterAnotherLanguage_ALaterObjective_IsNew()
    {
        var s = new Seat();
        s.State.Objective("Fliege zum Mond", "");
        s.Run(6);
        Loc.Lang = Lang.En;
        s.Run(10);
        s.State.Objective("Land at Daedalus", "");
        s.Frame();
        Assert.Equal((true, 1.0), (s.News.OnGlass(HudItem.Objective), s.News.Frame(4)));
    }

    [Fact]
    public void OfTheRadio_OnlyTheLastSentenceIsKept_AndItLightsNothing()
    {
        var s = new Seat();
        s.State.Notify("Antenne steht");
        s.Run(6);
        s.G.Events.Emit("say", new SayStart("m0_02", "falk", 8));
        s.G.Events.Emit("say", new SayStart("m0_03", "lot", 8));
        s.Frame();
        Assert.Equal(["radio", "info"], s.News.Messages.Select(m => m.Kind));
        Assert.Equal(0, s.News.Frame(4));
    }

    // ---------- Warnings ----------

    [Fact]
    public void ANewWarning_LightsTheFlightDisplay_AndStandsOnTheGlass()
    {
        var s = new Seat();
        s.G.Ship.Warnings.Add("TREIBSTOFF");
        s.Run(0.3);
        Assert.Equal((true, 1.0, 0.0), (s.News.OnGlass(HudItem.Warnings), s.News.Frame(0), s.News.Frame(4)));
        s.Run(5);
        Assert.Equal((false, 0.0), (s.News.OnGlass(HudItem.Warnings), s.News.Frame(0)));
        // A second one: new again.
        s.G.Ship.Warnings.Add("FAHRWERK");
        s.Run(0.3);
        Assert.Equal((true, 1.0), (s.News.OnGlass(HudItem.Warnings), s.News.Frame(0)));
        s.Run(6);
        // One that comes and goes is not new each time.
        for (var i = 0; i < 5; i++)
        {
            s.G.Ship.Warnings.Remove("FAHRWERK");
            s.Run(1);
            s.G.Ship.Warnings.Add("FAHRWERK");
            s.Run(1);
            Assert.False(s.News.OnGlass(HudItem.Warnings));
        }
        s.G.Ship.Warnings.Clear();
        s.Run(12);
        s.G.Ship.Warnings.Add("FAHRWERK");
        s.Run(0.3);
        Assert.True(s.News.OnGlass(HudItem.Warnings));
    }

    /// <summary>While a scene hides the interface, the time on the glass does not run.</summary>
    [Fact]
    public void WhatNobodyCouldSee_StillHasItsTime()
    {
        var s = new Seat { Shown = false };
        s.State.Objective("Fliege zum Mond", "");
        s.Run(20);
        s.Shown = true;
        Assert.True(s.News.OnGlass(HudItem.Objective));
        s.Run(5.1);
        Assert.False(s.News.OnGlass(HudItem.Objective));
    }

    /// <summary>Behind a black picture neither the frame of a display nor the time on the glass runs out.</summary>
    [Fact]
    public void WhileThePictureIsBlack_NothingRunsOut()
    {
        var s = new Seat();
        s.G.Pipeline.Fade = 0;
        s.State.Objective("Fliege zum Mond", "");
        s.State.Notify("Antenne steht");
        s.G.Ship.Warnings.Add("FAHRWERK");
        s.Run(20);
        Assert.Equal((1.0, 1.0), (s.News.Frame(0), s.News.Frame(4)));
        Assert.True(s.News.Messages[0].Pending);
        Assert.True(s.News.OnGlass(HudItem.Objective) && s.News.OnGlass(HudItem.Warnings));
        s.G.Pipeline.Fade = 1;
        s.Run(4.5);
        Assert.True(s.News.OnGlass(HudItem.Objective) && s.News.OnGlass(HudItem.Warnings));
        s.Run(0.6);
        Assert.False(s.News.OnGlass(HudItem.Objective) || s.News.OnGlass(HudItem.Warnings));
        Assert.Equal((0.0, 0.0), (s.News.Frame(0), s.News.Frame(4)));
    }

    /// <summary>Without any room on the page the notes take turns over the picture, instead of pushing each other away for ever.</summary>
    [Theory]
    [InlineData(5, false)]
    [InlineData(9, false)]
    [InlineData(4, true)]
    public void ManyNotesWithoutRoom_TakeTurnsOverThePicture(int count, bool crew)
    {
        var s = new Seat();
        if (crew) _ = new Crew.FakeCrew(s.G, me: 0);
        for (var i = 0; i < count; i++) s.State.Notify($"Meldung {(char)('A' + i)}");
        for (var t = 0.0; t < 60; t += Dt)
        {
            foreach (var m in s.News.Messages) (m.Whole, m.NoRoom) = (false, true);
            s.Frame();
        }
        Assert.DoesNotContain(s.News.Messages, m => m.Pending);
        var before = s.State.NoteVersion;
        s.Run(5);
        Assert.Equal(before, s.State.NoteVersion);
        // Each came, was put on the glass, and went.
        Assert.InRange(before, count, count * 5);
    }

    /// <summary>A note that had to wait comes on the glass when it is its turn and nobody looks at the display.</summary>
    [Fact]
    public void ANoteThatHadToWait_ComesOnTheGlassForAHeadThatIsTurnedAway()
    {
        var s = new Seat();
        s.State.Notify("Antenne steht");
        s.Run(8);
        Assert.False(s.News.OnGlass(HudItem.Notes));
        s.Turn(-1.2);
        s.Frame();
        foreach (var m in s.News.Messages) m.Whole = true;
        s.Frame();
        Assert.True(s.News.OnGlass(HudItem.Notes));
    }

    /// <summary>What nobody could read for two minutes is no news any more: newer notes go first.</summary>
    [Fact]
    public void AnOldNote_StopsBeingNews()
    {
        var s = new Seat();
        s.State.Notify("Antenne steht");
        s.Run(100);
        Assert.True(s.News.Messages[0].Pending);
        s.Run(30);
        Assert.False(s.News.Messages[0].Pending);
    }

    [Fact]
    public void Update_AllocatesNothing()
    {
        var s = new Seat();
        s.State.Objective("Fliege zum Mond", "M  Systemkarte");
        s.State.Notify("Antenne steht");
        s.G.Ship.Warnings.Add("FAHRWERK");
        s.Run(1);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 200; i++) s.News.Update(Dt, true, false);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>A companion who sees the mission display has the news there, like the pilot; who does not see it has everything over the picture.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Companion_HasTheNewsWhereTheyCanBeRead(int slot, bool display)
    {
        var s = new Seat();
        var crew = new Crew.FakeCrew(s.G, 3, slot);
        Assert.Equal(slot, crew.Cabin.Seat(slot));
        (s.Width, s.Height) = (2560, 1440);
        s.Run(0.2);
        Assert.Equal(display ? HudPlace.Display : HudPlace.Flat, s.Places.Of(HudItem.Notes));
        s.State.Notify("Station Daedalus", "log");
        s.State.Objective("Fliege zum Mond", "");
        s.Run(5.2);
        Assert.Equal((!display, false), (s.News.OnGlass(HudItem.Notes), s.News.OnGlass(HudItem.Objective)));
        Assert.Equal(("Station Daedalus", "Fliege zum Mond"), (s.News.Messages[0].Text, s.News.Objective));
    }

    [Fact]
    public void ClassicOrTouch_KeepsTheOldPages()
    {
        var s = new Seat();
        Assert.True(s.News.Integrated);
        s.G.Settings.Displays = "classic";
        s.Frame();
        Assert.False(s.News.Integrated);
        s.G.Settings.Displays = "integrated";
        s.News.Update(Dt, true, touch: true);
        Assert.False(s.News.Integrated);
    }
}
