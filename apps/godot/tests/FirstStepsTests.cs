using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;

namespace Echolot.Tests;

/// <summary>The short hints about the touchscreen: one at a time, when something is needed, and never again once it was done.</summary>
public class FirstStepsTests
{
    private const double Dt = 1 / 30.0;

    private sealed class Bench
    {
        public readonly GameCore G;
        public readonly UiState Ui;
        public readonly TouchControls T;
        public readonly FirstSteps Steps;
        public readonly MemoryStorage Storage = new();

        public Bench()
        {
            G = new GameCore(Storage, 1);
            G.Add(new Flight(G));
            G.Add(new Eva(G));
            Ui = new UiState(G);
            T = new TouchControls(G, Ui);
            G.Input.TouchDevice = true;
            T.Fit(TouchPlan.Of(1280, 720, ScreenShape.Bench(1280, 720, 320, Cutout.Left), 1, false), null);
            Steps = new FirstSteps(G, Ui, T);
            G.SetRef("moon");
            G.Ship.Pos = new DVec3(0, 0, 1737400 + 50000);
            G.Ship.Alt = G.Ship.RadarAlt = 50000;
            G.SetMode("flight");
            Run(0.1);
        }

        public void Run(double seconds)
        {
            for (var t = 0.0; t < seconds; t += Dt)
            {
                Ui.Update(Dt, Dt);
                Ui.Late();
                T.Update(Dt);
                Steps.Update(Dt);
                G.Input.EndFrame();
                G.Input.BeginFrame(Dt);
            }
        }

        /// <summary>Waits until this one is said; false if it is not within so many seconds.</summary>
        public bool Until(string name, double seconds)
        {
            for (var t = 0.0; t < seconds && Steps.Name != name; t += 0.1) Run(0.1);
            return Steps.Name == name;
        }

        public void Finger(double x, double y, double toX, double toY)
        {
            G.Input.Touch.FingerDown(0);
            T.Down(0, x, y);
            T.Move(0, toX, toY);
        }

        public void Lift()
        {
            G.Input.Touch.FingerUp(0);
            T.Up(0);
        }

        /// <summary>Knows everything but this.</summary>
        public void Only(params string[] names)
        {
            foreach (var name in (string[])["talk", "aim", "look", "thrust", "walk", "hold", "free", "run", "scan", "zoom", "call", "more"]) if (!names.Contains(name)) G.Settings.TouchLearned.Add(name);
        }

        public (double X, double Y) Stick => (T.Plan.StickRest.MiddleX, T.Plan.StickRest.MiddleY);
    }

    [Fact]
    public void OneAtATimeAndGoneOnceDone()
    {
        var b = new Bench();
        Assert.Equal("", b.Steps.Text);
        Assert.True(b.Until("aim", 6));
        Assert.Contains("Mit dem rechten Daumen ziehen", b.Steps.Text);
        b.Finger(760, 300, 860, 300);
        b.Run(1.5);
        Assert.Contains("aim", b.G.Settings.TouchLearned);
        b.Run(1);
        Assert.Equal("", b.Steps.Text);
        b.Lift();
        Assert.True(b.Until("thrust", 12));
        Assert.Contains("aim", Settings.Load(b.Storage).TouchLearned);
        // It is never said again.
        b.Finger(b.Stick.X, b.Stick.Y, b.Stick.X, b.Stick.Y - 80);
        b.Run(1);
        b.Lift();
        b.Run(1);
        for (var i = 0; i < 1200; i++)
        {
            b.Run(0.1);
            Assert.True(b.Steps.Name is not ("aim" or "thrust"));
        }
    }

    [Fact]
    public void WhoeverKnowsItIsNotTold()
    {
        var b = new Bench();
        b.Finger(760, 300, 860, 300);
        b.Run(1.5);
        b.Lift();
        Assert.Contains("aim", b.G.Settings.TouchLearned);
        Assert.False(b.Until("aim", 10));
    }

    [Fact]
    public void AStoryHintGoesFirst()
    {
        var b = new Bench();
        b.Only("aim");
        b.Ui.Objective("Umsehen", "MAUS  Nicken und Gieren   ·   Q  oder E  Rollen");
        Assert.False(b.Until("aim", 15));
        b.Ui.Objective("Weiter", "W  Schub");
        Assert.True(b.Until("aim", 6));
    }

    [Fact]
    public void ThrustThatIsHeld()
    {
        var b = new Bench();
        b.Only("hold", "free");
        Assert.False(b.Until("hold", 10));
        b.Finger(b.Stick.X, b.Stick.Y, b.Stick.X, b.Stick.Y - 105);
        Assert.True(b.Until("hold", 5));
        b.T.Move(0, b.Stick.X, b.Stick.Y - 200);
        b.Run(0.2);
        b.Lift();
        b.Run(1);
        Assert.Contains("hold", b.G.Settings.TouchLearned);
        Assert.True(b.Until("free", 12));
        b.Finger(b.Stick.X, b.Stick.Y, b.Stick.X, b.Stick.Y);
        b.Lift();
        b.Run(0.1);
        Assert.Contains("free", b.G.Settings.TouchLearned);
    }

    [Fact]
    public void AboutTheSubtitle()
    {
        var b = new Bench();
        b.Only("talk", "aim");
        b.Ui.Subtitle("lot", "Kurs liegt an.", 30);
        Assert.True(b.Until("talk", 4));
        Assert.True(b.Steps.AboutTalk);
        var skip = b.T.Shown.Single(t => t.Name == "skip").Zone;
        b.Finger(skip.MiddleX, skip.MiddleY, skip.MiddleX, skip.MiddleY);
        b.Run(0.1);
        b.Lift();
        Assert.Contains("talk", b.G.Settings.TouchLearned);
        // Nothing else while somebody speaks.
        b.Ui.Subtitle("lot", "Kurs liegt an.", 30);
        Assert.False(b.Until("aim", 20));
    }

    [Fact]
    public void NobodyIsNagged()
    {
        var b = new Bench();
        b.Only("aim");
        var times = 0;
        var before = "";
        for (var i = 0; i < 4000; i++)
        {
            b.Run(0.1);
            if (b.Steps.Text.Length > 0 && before.Length == 0) times++;
            before = b.Steps.Text;
        }
        Assert.Equal(2, times);
        Assert.Contains("aim", b.G.Settings.TouchLearned);
    }

    [Fact]
    public void NotWhenSwitchedOffAndNotWithAGamepad()
    {
        var b = new Bench();
        b.G.Settings.FirstSteps = false;
        Assert.False(b.Until("aim", 10));
        b.G.Settings.FirstSteps = true;
        Assert.True(b.Until("aim", 6));
        b.G.Input.PadPlugged(true);
        b.Run(0.1);
        Assert.Equal("", b.Steps.Text);
    }

    [Fact]
    public void NotDuringAFilm()
    {
        var b = new Bench();
        b.Ui.Boxed = true;
        b.Run(12);
        Assert.Equal("", b.Steps.Text);
    }

    /// <summary>Leaves no key in the sentences, in both languages, and none is too long for a line or two on a small phone.</summary>
    [Fact]
    public void EveryOneCanBeSaid()
    {
        var b = new Bench();
        var before = Loc.Lang;
        try
        {
            foreach (var lang in (Lang[])[Lang.De, Lang.En])
            {
                Loc.Lang = lang;
                Assert.Equal(12, b.Steps.All().Count());
                foreach (var text in b.Steps.All()) Assert.InRange(text.Length, 8, 76);
            }
        }
        finally
        {
            Loc.Lang = before;
        }
    }
}
