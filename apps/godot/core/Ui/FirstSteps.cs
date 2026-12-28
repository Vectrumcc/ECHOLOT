using System.Text.RegularExpressions;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.World;

namespace Echolot.Core.Ui;

/// <summary>
/// Teaches the touchscreen while playing: one short line at a time, when something could be used for the first time and nobody has done so yet.
/// Whoever has done it once never reads about it again; the names are kept in <see cref="Settings.TouchLearned"/>.
/// </summary>
/// <remarks>The hints of the story go first. If one of them explains the same, nothing is said here.</remarks>
public sealed partial class FirstSteps
{
    /// <summary>So long a line stays, s; unnoticed so often, it is not needed. In between it rests.</summary>
    private const double Stay = 9, Rest = 75;
    private const int Often = 2;
    /// <summary>Time between two lines, and how long one stays after it was followed, s.</summary>
    private const double Between = 5, After = 0.8;

    private sealed record Step(string Name, Func<string> Text, Func<bool> Needed, Func<bool> Doing)
    {
        /// <summary>Needed for so long before anything is said, s.</summary>
        public double Wait { get; init; }
        /// <summary>Done for so long, it is understood, s.</summary>
        public double Enough { get; init; }
        /// <summary>Finds the key in hints of the story that explain the same.</summary>
        public Regex? InStory { get; init; }

        public double Waiting, Done, Shown, Resting;
        public int Times;
    }

    private readonly GameCore g;
    private readonly UiState _ui;
    private readonly TouchControls _touch;
    private readonly Step[] _steps;
    private Step? _now;
    private double _pause, _leaving;
    private bool _held;

    public FirstSteps(GameCore game, UiState ui, TouchControls touch)
    {
        (g, _ui, _touch) = (game, ui, touch);
        _steps =
        [
            new("talk", TalkText, () => _ui.SubtitleShown, () => Pressed("skip")) { Wait = 1.5 },
            new("aim", AimText, () => _touch.TurnsByDistance, () => _touch.View is { On: true, Rate: true }) { Wait = 4, Enough = 1.2, InStory = Mouse() },
            new("look", LookText, () => _touch.TurnsWithFinger && g.Mode is "eva" or "cruise", () => _touch.View is { On: true, Rate: false }) { Wait = 4, Enough = 0.6, InStory = Mouse() },
            new("thrust", ThrustText, () => Flying, () => Flying && Push > 0.4) { Wait = 8, Enough = 0.5, InStory = Ahead() },
            new("walk", WalkText, () => Walking, () => Walking && Push > 0.4) { Wait = 5, Enough = 0.5, InStory = Walk() },
            new("hold", HoldText, () => Flying && _touch.Stick.Tilt.Y > 0.9 && !_touch.Holding, () => _touch.HeldThrust > 0) { Wait = 3 },
            new("free", FreeText, () => _touch.HeldThrust > 0, () => _held && _touch.HeldThrust <= 0 && _touch.Idle < 0.3) { Wait = 5 },
            new("run", RunText, () => Walking && Push > 0.9 && !_touch.Stick.Far, () => Walking && _touch.Stick.Far) { Wait = 4, InStory = Run() },
            new("scan", ScanText, () => Shows("scan"), () => Pressed("scan")) { Wait = 2, Enough = 1, InStory = Beam() },
            new("zoom", ZoomText, () => _touch.Zooms && g.Mode != "cruise", () => g.Input.Wheel != 0 && g.Input.Touch.Fingers >= 2) { Wait = 10 },
            new("call", CallText, () => Shows("phrase"), () => _touch.CallsOpen) { Wait = 20 },
            new("more", MoreText, () => Shows("more"), () => _touch.DrawerOpen) { Wait = 30 },
        ];
    }

    /// <summary>The line now, with symbols as in <see cref="TouchText"/>; empty = nothing to say.</summary>
    public string Text { get; private set; } = "";
    /// <summary>It is about what is being said, and stands above it.</summary>
    public bool AboutTalk => _now?.Name == "talk";
    /// <summary>Which one it is, for tests.</summary>
    public string? Name => _now?.Name;

    /// <summary>Every line there is, for checks.</summary>
    public IEnumerable<string> All() => _steps.Select(s => s.Text());

    private bool Flying => _touch.StickOn && g.Mode == "flight";
    private bool Walking => _touch.StickOn && g.Mode == "eva";

    /// <summary>How far the stick is pushed, 0…1.</summary>
    private double Push
    {
        get
        {
            if (!_touch.Stick.Down) return 0;
            var (x, y) = _touch.Stick.Tilt;
            return Math.Sqrt(x * x + y * y);
        }
    }

    private bool Shows(string action)
    {
        for (var i = 0; i < _touch.Shown.Count; i++) if (_touch.Shown[i].Action == action) return true;
        return false;
    }

    private bool Pressed(string action)
    {
        for (var i = 0; i < _touch.Shown.Count; i++) if (_touch.Shown[i].Action == action && _touch.Shown[i].Down) return true;
        return false;
    }

    /// <summary>Something is more important right now.</summary>
    private bool Busy
    {
        get
        {
            if (!_ui.HudShown || _ui.Boxed || _ui.TitleShown || _touch.DrawerOpen || _touch.CallsOpen || g.Get<Scan>("scan")?.Fight == true) return true;
            for (var i = 0; i < _ui.Prompts.Count; i++) if (_ui.Prompts[i].Hot) return true;
            return false;
        }
    }

    /// <summary>After the controls, once per frame.</summary>
    /// <param name="real">Seconds.</param>
    public void Update(double real)
    {
        if (!g.Settings.FirstSteps || !_touch.Playing)
        {
            Hide();
            return;
        }
        _pause -= real;
        var busy = Busy;
        foreach (var step in _steps) Watch(step, real, busy);
        _held = _touch.HeldThrust > 0;
        if (_now is not null) Go(real, busy);
        else if (!busy && _pause <= 0) Next();
    }

    private void Watch(Step step, double real, bool busy)
    {
        if (g.Settings.TouchLearned.Contains(step.Name)) return;
        if (step.Doing())
        {
            step.Done += real;
            if (step.Done >= step.Enough) Learned(step);
        }
        step.Resting -= real;
        step.Waiting = !busy && step.Needed() && !Told(step) ? step.Waiting + real : 0;
    }

    /// <summary>The story explains it at this moment.</summary>
    private bool Told(Step step) => step.InStory?.IsMatch(_ui.ObjectiveHint) == true;

    private void Learned(Step step)
    {
        g.Settings.TouchLearned.Add(step.Name);
        g.Settings.Store(g.Storage);
        // If somebody asks for the hints again, they begin anew.
        (step.Waiting, step.Done, step.Shown, step.Resting, step.Times) = (0, 0, 0, 0, 0);
        if (step == _now) _leaving = After;
    }

    private void Next()
    {
        foreach (var step in _steps)
        {
            if (step.Waiting < step.Wait || step.Waiting <= 0 || step.Resting > 0 || (step.Name != "talk" && _ui.SubtitleShown)) continue;
            _now = step;
            _leaving = 0;
            Text = step.Text();
            return;
        }
    }

    private void Go(double real, bool busy)
    {
        var step = _now!;
        if (_leaving > 0)
        {
            _leaving -= real;
            if (_leaving <= 0 || busy) Hide();
            return;
        }
        if (busy || step.Waiting <= 0 || (step.Name != "talk" && _ui.SubtitleShown))
        {
            Hide();
            return;
        }
        step.Shown += real;
        if (step.Shown < Stay) return;
        step.Shown = 0;
        step.Resting = Rest;
        if (++step.Times >= Often) Learned(step);
        Hide();
    }

    private void Hide()
    {
        if (_now is null) return;
        _now = null;
        _leaving = 0;
        Text = "";
        _pause = Between;
    }

    // ---------- The lines ----------

    private static string Sign(string name) => TouchText.Sign(name) + " ";
    /// <summary>The thumb that steers, and the one that looks.</summary>
    private string Steering => g.Settings.LeftHanded ? Loc.L("rechten Daumen", "right thumb") : Loc.L("linken Daumen", "left thumb");
    private string Looking => g.Settings.LeftHanded ? Loc.L("linken Daumen", "left thumb") : Loc.L("rechten Daumen", "right thumb");

    private string TalkText() => g.Crew is null ? Loc.L("Den Text antippen: weiter · halten: ganzes Gespräch überspringen", "Tap the text: next · hold: skip the whole conversation")
        : Loc.L("Den Text antippen: weiter", "Tap the text: next");
    private string AimText() => Sign("look") + Loc.L($"Mit dem {Looking} ziehen und halten: Die Nase dreht weiter", $"Drag with your {Looking} and hold: the nose keeps turning");
    private string LookText() => Sign("look") + Loc.L($"Mit dem {Looking} ziehen: umsehen", $"Drag with your {Looking}: look around");
    private string ThrustText() => Sign("stick") + Loc.L($"Mit dem {Steering} schieben: Schub", $"Push with your {Steering}: thrust");
    private string WalkText() => Sign("stick") + Loc.L($"Mit dem {Steering} schieben: gehen", $"Push with your {Steering}: walk");
    private static string HoldText() => Sign("lock") + Loc.L("Noch weiter schieben und loslassen: Der Schub bleibt", "Push even farther and let go: the thrust stays");
    private string FreeText() => Sign("stick") + Loc.L($"Mit dem {Steering} kurz antippen: Der Schub endet", $"Tap briefly with your {Steering}: the thrust ends");
    private static string RunText() => Sign("run") + Loc.L("Noch weiter schieben: laufen", "Push even farther: run");
    private static string ScanText() => Sign("scan") + Loc.L("Halten, bis es erfasst ist", "Hold until it is scanned");
    private static string ZoomText() => Sign("nearer") + Loc.L("Zwei Finger: näher und weiter weg", "Two fingers: closer and farther away");
    private static string CallText() => Sign("phrase") + Loc.L("Den anderen etwas zurufen", "Call something to the others");
    private static string MoreText() => Sign("more") + Loc.L("Karte, Logbuch und alles Übrige", "Map, logbook and everything else");

    // ---------- Keys in the hints of the story ----------

    [GeneratedRegex(@"\b(MAUS|MOUSE)  ")]
    private static partial Regex Mouse();

    [GeneratedRegex(@"\bW  ")]
    private static partial Regex Ahead();

    [GeneratedRegex(@"\bWASD  ")]
    private static partial Regex Walk();

    [GeneratedRegex(@"\bSHIFT  ")]
    private static partial Regex Run();

    [GeneratedRegex(@"\bR  ")]
    private static partial Regex Beam();
}
