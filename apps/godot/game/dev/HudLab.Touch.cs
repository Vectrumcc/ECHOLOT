using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Dev;

/// <summary>States of the touch controls. They are not in the list of all states: without a touchscreen there is nothing to be seen in them.</summary>
public partial class HudLab
{
    private static readonly string[] TouchOnly = [
        "glyphs", "touchfly", "touchheld", "touchauto", "touchland", "touchlanded", "touchdrawer", "touchrun", "touchfloat", "touchsuit", "touchcapsule", "touchask", "touchfilm",
        "touchleft", "touchcalls", "touchlefthead", "logpage", "funkpage", "touchwrite", "touchcode", "stepaim", "stepwalk", "stephold", "steptalk",
    ];

    private void TouchState(string state)
    {
        switch (state)
        {
            case "glyphs":
                AddOver(new GlyphSheet());
                break;
            case "touchfly":
                // Full thrust, held by the stick, a turn by the other thumb.
                Set("hud");
                Frame(0);
                Push(0, 0.1f, -1.7f);
                Finger(1, Aside());
                Finger(1, Aside() + new Vector2(70, -20) * _ui.Metrics.Dp);
                break;
            case "touchwrite" or "touchcode":
                // A finger on a line to write in: the keyboard of the phone takes the lower half.
                Set("togetherhub");
                Choose("crew");
                Frame(0);
                var lines = Checks.Hand.All<TextField>(((Shell)_ui.TopScreen!).Open!);
                Tap(lines[0]);
                lines[0].Input.Put("Johanna");
                if (state == "touchcode") Tap(lines[1]);
                for (var i = 0; i < 5; i++) Frame(0.1);
                AddOver(new LabKeyboardPicture(Keyboard) { ZIndex = 50 });
                break;
            case "stepaim" or "stepwalk" or "stephold" or "steptalk":
                Step(state);
                break;
            case "logpage" or "funkpage":
                // With fingers the logbook begins with its list.
                Set(state == "logpage" ? "log" : "funk");
                Choose(((LogScreen)_ui.TopScreen!).CurrentId);
                break;
            case "touchauto":
                // The autopilot steers: the hint says how to take over.
                Set("hud");
                var guide = new Guide(g);
                Give(guide, nameof(Guide.Auto), true);
                g.Add(guide);
                Ui.Objective(Loc.L("Fliege zum Mond", "Fly to the Moon"), guide.Hint(null)!);
                break;
            case "touchheld":
                Set("hud");
                g.Get<Flight>("flight")!.HeldThrust = 0.7;
                break;
            case "touchland" or "touchleft":
                g.Settings.LeftHanded = state == "touchleft";
                _ui.ApplySettings();
                Landing(g.Get<Flight>("flight")!);
                g.Ship.Alt = g.Ship.RadarAlt = 640;
                Frame(0);
                Push(0, -0.5f, 0.3f);
                PressOn(1, "down");
                break;
            case "touchlanded":
                g.Get<Flight>("flight")!.Cam = "chase";
                g.Ship.Pos = OnMoon(3);
                (g.Ship.Alt, g.Ship.RadarAlt, g.Ship.Landed, g.Ship.Gear, g.Ship.GearTarget) = (3, 0, true, 1, 1);
                Ui.Objective(Loc.L("Steig aus", "Step outside"));
                Ui.Prompt("interact", Loc.L("Aussteigen", "Step outside"), new PromptOpts("F"));
                break;
            case "touchdrawer":
                Set("hud");
                Open("more");
                break;
            case "touchrun":
                Walking();
                Frame(0);
                Push(0, 0.2f, -1.7f);
                PressOn(1, "up");
                break;
            case "touchfloat":
                Walking();
                g.Get<Eva>("eva")!.Grav = 0.01;
                Ui.Prompt("scan", Loc.L("Messen: Eis", "Scan: ice"), new PromptOpts("R", 0.3));
                break;
            case "touchsuit":
                Walking();
                Open("more");
                break;
            case "touchcapsule":
                Diving();
                Ui.Prompt("scan", Loc.L("Messen: Faden", "Scan: thread"), new PromptOpts("R", 0.4));
                break;
            case "touchask":
                Walking();
                Ui.Prompt("wait", Loc.L("Böenfront in 7 s", "Gust front in 7 s"), new PromptOpts(null, 0.3));
                Ui.Prompt("interact", Loc.L("Von LOT zurückholen lassen", "Let LOT bring you back"), new PromptOpts("F", 0.45));
                Ui.Prompt("mission", Loc.L("LEER  Abheben", "LEER  Lift off"));
                Ui.Prompt("machine", Loc.L("Springen!", "Jump!"), new PromptOpts("LEER") { Hot = true });
                Ui.Subtitle("lot", Loc.L("Du wiegst hier ein Sechstel.", "You weigh a sixth here."), 9);
                break;
            case "touchfilm":
                Ui.Letterbox(true);
                Ui.Hud(false);
                Ui.Prompt("tap", Loc.L("F  Mitklopfen", "F  tap along"), new PromptOpts(null, 0.6) { Film = true });
                Ui.Subtitle("lot", Loc.L("Mondorbit. Die Rückseite. Kein Funk zur Erde.", "Lunar orbit. The far side. No radio to Earth."), 20);
                break;
            case "touchcalls":
                Set("crewhud");
                Open("phrase");
                break;
            case "touchlefthead":
                Set("crewhead");
                g.Settings.LeftHanded = true;
                _ui.ApplySettings();
                break;
        }
    }

    /// <summary>A place where the other thumb turns the view.</summary>
    private Vector2 Aside() => new((_ui.Touch.Plan.LeftHanded ? 0.42f : 0.6f) * _ui.Metrics.Width, 0.36f * _ui.Metrics.Height);

    /// <summary>A thumb on the stick, pushed by so many radii.</summary>
    private void Push(int finger, float x, float y)
    {
        var rest = _ui.Touch.Plan.StickRest;
        var from = new Vector2((float)rest.MiddleX, (float)rest.MiddleY - 20 * _ui.Metrics.Dp);
        Finger(finger, from);
        Finger(finger, from + new Vector2(x, y) * (float)_ui.Touch.Stick.R);
    }

    private void PressOn(int finger, string name)
    {
        foreach (var t in _ui.Touch.Shown)
        {
            if (t.Name != name) continue;
            Finger(finger, new Vector2((float)t.Zone.MiddleX, (float)t.Zone.MiddleY));
            return;
        }
        GD.PushError("no control " + name);
    }

    /// <summary>A tap on a button that opens something.</summary>
    private void Open(string name)
    {
        Frame(0.01);
        PressOn(0, name);
        Lift(0);
    }

    /// <summary>A hint for whoever plays for the first time, as soon as it comes.</summary>
    private void Step(string state)
    {
        if (state == "stepwalk") Walking();
        else Set("hud");
        g.Settings.FirstSteps = true;
        Ui.Prompt("t", null);
        Ui.Objective(Loc.L("Fliege zum Mond", "Fly to the Moon"));
        if (state == "steptalk") Ui.Subtitle("falk", Loc.L("Kurz die Lage. Seit elf Tagen hört unser Teleskop auf der Mondrückseite etwas.", "Here is where we stand. For eleven days our telescope on the far side of the Moon has been hearing something."), 30);
        else Ui.Subtitle("", "", 0);
        // Whoever knows the rest already.
        if (state is "stepwalk" or "stephold") foreach (var name in (string[])["aim", "look", "scan", "zoom"]) g.Settings.TouchLearned.Add(name);
        Frame(0);
        if (state == "stephold") Push(0, 0, -1.2f);
        for (var i = 0; i < 200 && _ui.FirstSteps.Text.Length == 0; i++) Frame(0.1);
        for (var i = 0; i < 5; i++) Frame(0.1);
        if (_ui.FirstSteps.Text.Length == 0) GD.PushError("no hint in " + state);
    }

    /// <summary>What the bench has instead of the keyboard of a phone.</summary>
    internal LabKeyboard Keyboard { get; } = new();

    private void Tap(Control on)
    {
        var area = ScrollArea.Around(on);
        area?.Reveal(area.Range, area.Range);
        Finger(0, Checks.Hand.Middle(on));
        Frame(0);
        Lift(0);
        Frame(0);
    }

    private void AddOver(Part part)
    {
        _back.AddChild(part);
        part.Fit(_ui.Metrics);
        part.On = true;
        part.Tick(1);
        g.Ui!.Hud(false);
        // Nobody plays: no controls below it.
        g.SetMode("menu");
    }

    /// <summary>All symbols: large in the frame of a button, small as in a hint.</summary>
    private sealed partial class GlyphSheet : Part
    {
        public override void _Draw()
        {
            var word = new Letters(Style.Text, M.Font(0.1f));
            var safe = M.Safe.Grow(-4 * M.Dp);
            float side = M.Target, across = 1.3f * side, down = side + 16 * M.Dp;
            var row = Mathf.FloorToInt(safe.Size.X / across);
            var i = 0;
            foreach (var name in TouchGlyphs.Names)
            {
                var at = safe.Position + new Vector2(i % row * across, i / row * down);
                var box = new Rect2(at.Round(), new Vector2(side, side));
                Pen.Frame(this, box, Style.Faint, M.Line);
                TouchGlyphs.Draw(this, name, box.GetCenter(), 0.46f * side, Style.Ink, 1.5f * M.Dp);
                TouchGlyphs.Draw(this, name, at + new Vector2(6 * M.Dp, side + 7 * M.Dp), 11 * M.Dp, Style.DimHud, M.Dp);
                Pen.Text(this, word, at.X + 15 * M.Dp, at.Y + side + 11 * M.Dp, word.Fitting(name, across - 16 * M.Dp), Style.DimHud, Halo.None);
                i++;
            }
        }
    }
}
