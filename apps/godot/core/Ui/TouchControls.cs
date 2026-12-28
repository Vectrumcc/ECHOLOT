using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Story;

namespace Echolot.Core.Ui;

/// <summary>What the hand should feel.</summary>
public enum TouchFeel { Press, Done }

/// <summary>
/// The touchscreen while playing: which finger owns what, and which controls are there in which situation. It reports to <see cref="GameInput.Touch"/>;
/// Ui/TouchPart draws <see cref="Shown"/>.
/// </summary>
/// <remarks>
/// A finger belongs to what it touched first until it is lifted. If that is no longer there, if a menu opens or the window loses the focus, its action
/// is let go and the finger belongs to nothing. The situation is decided once per frame after all other systems (TouchControls.Situation.cs), so a
/// finger always meets what was last to be seen.
/// </remarks>
public sealed partial class TouchControls
{
    /// <summary>Of these fingers the numbers are known; more nobody needs.</summary>
    private const int MostFingers = 10;
    /// <summary>The view on foot turns with the finger: rad per dp.</summary>
    private const double Follow = 0.0058;
    /// <summary>In ship and capsule the distance from where the finger came down is the rate: from here on, and at most, dp.</summary>
    private const double RateFrom = 9, RateFull = 80;
    /// <summary>The same beginning at a button, where a pressing thumb rolls a little, dp.</summary>
    private const double RateFromButton = 18;
    /// <summary>A step of the mouse wheel is a tenth of the distance.</summary>
    private const double PinchStep = 0.12;
    /// <summary>Thrust that is held goes back so fast while the stick is pulled, 1/s.</summary>
    private const double PullBack = 0.9;
    /// <summary>A shorter touch of the stick, s, ends the held thrust.</summary>
    private const double Short = 0.25;

    private enum Owner { Nobody, Stick, View, Target, Calls }

    private struct Finger
    {
        public Owner Owner;
        public TouchTarget? Target;
        public double X0, Y0, X, Y, Since;
    }

    private readonly GameCore g;
    private readonly UiState _ui;
    private readonly Finger[] _fingers = new Finger[MostFingers];
    private int _releases;
    private double _clock, _pinch;
    private bool _pulled;

    public TouchControls(GameCore game, UiState ui)
    {
        g = game;
        _ui = ui;
        Build();
    }

    private TouchState Out => g.Input.Touch;
    private Flight? Flight => g.Get<Flight>("flight");

    public TouchPlan Plan { get; private set; }
    public TouchStick Stick { get; } = new();
    /// <summary>The stick does something now.</summary>
    public bool StickOn { get; private set; }
    /// <summary>The thumb on the stick would hold the thrust if it were lifted now.</summary>
    public bool Holding { get; private set; }
    /// <summary>Thrust that goes on by itself, 0…1.</summary>
    public double HeldThrust => StickOn && g.Mode == "flight" ? Flight?.HeldThrust ?? 0 : 0;
    /// <summary>The finger that turns the view, and whether the distance from (X0, Y0) is the rate.</summary>
    public (bool On, bool Rate, double X0, double Y0, double X, double Y) View { get; private set; }

    /// <summary>Everything that can be seen and touched now, except for stick and view.</summary>
    public IReadOnlyList<TouchTarget> Shown => _shown;
    /// <summary>Counts up when one of them looks different.</summary>
    public int Version { get; private set; }
    /// <summary>Seconds since the last touch.</summary>
    public double Idle { get; private set; }

    /// <summary>For the vibration.</summary>
    public Action<TouchFeel>? Feel { get; set; }

    /// <param name="words">Measures the words of the buttons with text, null = guess (tests).</param>
    public void Fit(in TouchPlan plan, ITextMeasure? words)
    {
        Plan = plan;
        _words = words;
        foreach (var t in _all) t.Measured = null;
        LetGo();
        Version++;
    }

    // ---------- Fingers ----------

    /// <summary>A finger comes down.</summary>
    public void Down(int finger, double x, double y)
    {
        Fresh();
        if (finger is < 0 or >= MostFingers) return;
        if (_fingers[finger].Owner != Owner.Nobody) Up(finger, false);
        Idle = 0;
        ref var f = ref _fingers[finger];
        f = new Finger { X0 = x, Y0 = y, X = x, Y = y, Since = _clock };
        if (!Playing) return;
        if (Hit(x, y) is { } target)
        {
            if (!target.Enabled) return;
            f.Owner = Owner.Target;
            f.Target = target;
            Press(target);
            // The finger may slide from here to one of the calls.
            if (target == _phrase && CallsOpen) f.Owner = Owner.Calls;
            return;
        }
        if (CallsOpen || DrawerOpen)
        {
            // Beside it: closed, and nothing else happens. The stick goes on.
            var outside = !Panel.Holds(x, y);
            if (outside) CloseAll();
            if (!outside || !Plan.Stick.Holds(x, y)) return;
        }
        if (StickOn && !Stick.Down && Plan.Stick.Holds(x, y))
        {
            f.Owner = Owner.Stick;
            Stick.Begin(x, y, Plan, g.Settings.TouchSize);
            return;
        }
        if (_look == Look.None) return;
        f.Owner = Owner.View;
        BeginView();
    }

    public void Move(int finger, double x, double y)
    {
        Fresh();
        if (finger is < 0 or >= MostFingers) return;
        ref var f = ref _fingers[finger];
        double dx = x - f.X, dy = y - f.Y;
        (f.X, f.Y) = (x, y);
        if (f.Owner == Owner.Nobody) return;
        Idle = 0;
        switch (f.Owner)
        {
            case Owner.Stick:
                Stick.Move(x, y);
                break;
            case Owner.View:
                if (ViewFingers() >= 2) Pinch(dx, dy);
                else if (_look != Look.Rate) Out.Move(dx * Follow / Plan.Dp, dy * Follow / Plan.Dp);
                break;
            case Owner.Calls:
                Point(x, y);
                break;
            case Owner.Target:
                var t = f.Target!;
                if (t.Looks)
                {
                    if (_look != Look.Rate && _look != Look.None && Away(f) > 6 * Plan.Dp) Out.Move(dx * Follow / Plan.Dp, dy * Follow / Plan.Dp);
                }
                else if (t.Kind is TouchKind.Stay or TouchKind.Lift && !Near(t.Zone, x, y))
                {
                    f.Owner = Owner.Nobody;
                    f.Target = null;
                    Release(t);
                }
                break;
        }
    }

    public void Up(int finger) => Up(finger, true);

    /// <summary>The system has taken the finger away: what it held is let go, but nothing is done by it.</summary>
    public void Cancel(int finger) => Up(finger, false);

    private void Up(int finger, bool counts)
    {
        Fresh();
        if (finger is < 0 or >= MostFingers) return;
        ref var f = ref _fingers[finger];
        var (owner, target) = (f.Owner, f.Target);
        var tap = _clock - f.Since < Short && Away(f) < 10 * Plan.Dp;
        f.Owner = Owner.Nobody;
        f.Target = null;
        switch (owner)
        {
            case Owner.Stick:
                if (counts && Flight is { } flight && g.Mode == "flight")
                {
                    if (Holding)
                    {
                        flight.HeldThrust = 1;
                        Feel?.Invoke(TouchFeel.Done);
                    }
                    else if (tap && flight.HeldThrust > 0)
                    {
                        flight.HeldThrust = 0;
                        Feel?.Invoke(TouchFeel.Press);
                    }
                }
                EndStick();
                break;
            case Owner.View:
                BeginView();
                break;
            case Owner.Calls:
                Release(_phrase);
                if (counts) Say(f.X, f.Y);
                break;
            case Owner.Target:
                if (counts && target!.Kind == TouchKind.Lift) Fire(target);
                Release(target!);
                break;
        }
    }

    private static double Away(in Finger f) => Math.Sqrt((f.X - f.X0) * (f.X - f.X0) + (f.Y - f.Y0) * (f.Y - f.Y0));

    /// <summary>A finger slides a little while it presses.</summary>
    private bool Near(in Zone z, double x, double y)
    {
        var room = 14 * Plan.Dp;
        return x >= z.X - room && y >= z.Y - room && x < z.Right + room && y < z.Bottom + room;
    }

    /// <summary>What lies there. Between two of them the closer one is meant.</summary>
    private TouchTarget? Hit(double x, double y)
    {
        TouchTarget? best = null;
        var least = 4 * Plan.Dp;
        foreach (var t in _shown)
        {
            if (t.Kind == TouchKind.Text) continue;
            var z = t.Zone;
            double dx = Math.Max(0, Math.Max(z.X - x, x - z.Right)), dy = Math.Max(0, Math.Max(z.Y - y, y - z.Bottom));
            var away = Math.Max(dx, dy);
            if (away >= least) continue;
            (least, best) = (away, t);
            if (away == 0) return t;
        }
        return best;
    }

    // ---------- What it does ----------

    private void Press(TouchTarget t)
    {
        t.Down = true;
        t.Shine = 1;
        Feel?.Invoke(TouchFeel.Press);
        if (t.Kind is TouchKind.Hold or TouchKind.Stay) Out.Hold(t.Action, 1);
        else if (t.Kind == TouchKind.Tap) Fire(t);
    }

    private void Fire(TouchTarget t)
    {
        if (t.Action == "more") Toggle(ref _drawer);
        else if (t.Action == "phrase") Toggle(ref _calls);
        else if (t.Action == "look") _lookAround = !_lookAround;
        else if (t.Spot == TouchSpot.Call) Call(t);
        else Out.Tap(t.Action);
        // One tap away, and gone again.
        if (t.Spot == TouchSpot.Drawer) _drawer = false;
    }

    private void Toggle(ref bool open)
    {
        var was = open;
        CloseAll();
        open = !was;
        _openedAt = _clock;
    }

    /// <summary>No finger holds it any more. Another control for the same action may still be held.</summary>
    private void Release(TouchTarget t)
    {
        t.Down = false;
        if (t.Kind is not (TouchKind.Hold or TouchKind.Stay)) return;
        for (var i = 0; i < _fingers.Length; i++) if (_fingers[i].Target is { } other && other != t && other.Action == t.Action) return;
        Out.Hold(t.Action, 0);
    }

    private void EndStick()
    {
        Stick.End();
        Holding = false;
        _pulled = false;
        foreach (var action in Axes) Out.Hold(action, 0);
        // On foot it runs.
        if (!BoostDown) Out.Hold("boost", 0);
    }

    private static readonly string[] Axes = ["forward", "back", "left", "right"];

    /// <summary>After <see cref="GameInput.ReleaseAll"/> nothing is held any more, whatever still lies on the glass.</summary>
    private void Fresh()
    {
        if (_releases == Out.Releases) return;
        _releases = Out.Releases;
        LetGo();
    }

    private void LetGo()
    {
        for (var i = 0; i < _fingers.Length; i++)
        {
            ref var f = ref _fingers[i];
            if (f.Target is { } t)
            {
                f.Target = null;
                Release(t);
            }
            f.Owner = Owner.Nobody;
        }
        if (Stick.Down) EndStick();
        Out.Turn(0, 0);
        Out.FreeLook = false;
        _lookAround = false;
        View = default;
        CloseAll();
    }

    // ---------- View ----------

    private int ViewFingers()
    {
        var n = 0;
        for (var i = 0; i < _fingers.Length; i++) if (_fingers[i].Owner == Owner.View) n++;
        return n;
    }

    /// <summary>Another number of fingers turns the view: whoever stays begins from where they are.</summary>
    private void BeginView()
    {
        for (var i = 0; i < _fingers.Length; i++)
        {
            ref var f = ref _fingers[i];
            if (f.Owner == Owner.View) (f.X0, f.Y0) = (f.X, f.Y);
        }
        _pinch = Spread();
        Out.Turn(0, 0);
    }

    /// <summary>Distance of the first two fingers of the view, 0 = there are no two.</summary>
    private double Spread()
    {
        var first = -1;
        for (var i = 0; i < _fingers.Length; i++)
        {
            if (_fingers[i].Owner != Owner.View) continue;
            if (first < 0) first = i;
            else return Math.Max(1, Math.Sqrt(Math.Pow(_fingers[i].X - _fingers[first].X, 2) + Math.Pow(_fingers[i].Y - _fingers[first].Y, 2)));
        }
        return 0;
    }

    /// <summary>Two fingers: apart is closer, together is farther; both the same way look around.</summary>
    private void Pinch(double dx, double dy)
    {
        var spread = Spread();
        if (_pinch > 0 && _zooms) Out.Zoom(-Math.Log(spread / _pinch) / PinchStep);
        _pinch = spread;
        if (_look == Look.Rate) Out.FreeLook = true;
        // Each of the two moves the middle by half of its own way.
        Out.Move(dx / 2 * Follow / Plan.Dp, dy / 2 * Follow / Plan.Dp);
    }

    /// <summary>The finger that turns the view: one of its own, otherwise one that slides from a button.</summary>
    private int Leader()
    {
        var slid = -1;
        for (var i = 0; i < _fingers.Length; i++)
        {
            if (_fingers[i].Owner == Owner.View) return i;
            if (slid < 0 && _fingers[i] is { Owner: Owner.Target, Target.Looks: true }) slid = i;
        }
        return slid;
    }

    private void Turn()
    {
        var i = _look == Look.None ? -1 : Leader();
        var two = ViewFingers() >= 2;
        Out.FreeLook = _lookAround || (i >= 0 && (_look == Look.Free || (two && _look == Look.Rate)));
        if (i < 0)
        {
            View = default;
            Out.Turn(0, 0);
            return;
        }
        ref var f = ref _fingers[i];
        var button = f.Owner == Owner.Target;
        var rate = _look == Look.Rate && !two;
        double dx = (f.X - f.X0) / Plan.Dp, dy = (f.Y - f.Y0) / Plan.Dp, way = Math.Sqrt(dx * dx + dy * dy), from = button ? RateFromButton : RateFrom;
        View = (!button || way > from, rate, f.X0, f.Y0, f.X, f.Y);
        if (!rate || way <= from)
        {
            Out.Turn(0, 0);
            return;
        }
        var k = Math.Min(1, (way - from) / (RateFull - from)) / way;
        Out.Turn(dx * k, dy * k);
    }

    // ---------- Stick ----------

    private bool BoostDown => Held("boost");

    /// <summary>A finger lies on a control for this action.</summary>
    private bool Held(string action)
    {
        for (var i = 0; i < _fingers.Length; i++) if (_fingers[i].Target is { } t && t.Action == action) return true;
        return false;
    }

    private void Steer(double real)
    {
        var foot = g.Mode == "eva";
        var auto = Flight?.Auto is not null || g.Get<Guide>("guide")?.Auto == true;
        var (x, y) = Stick.Value(auto, foot);
        var flight = g.Mode == "flight" ? Flight : null;
        if (flight is { HeldThrust: > 0 } && y < 0)
        {
            // Pulling takes back what is held first; going backwards needs a second pull.
            flight.HeldThrust -= -y * PullBack * real;
            _pulled = true;
        }
        if (_pulled)
        {
            if (y >= 0) _pulled = false;
            y = Math.Max(0, y);
        }
        var far = Stick.Far && y > 0.8;
        if (far && !Holding && flight is not null) Feel?.Invoke(TouchFeel.Press);
        Holding = far && flight is not null;
        // Full thrust means ahead, unless the stick says something else.
        if (BoostDown && !foot && x == 0 && y == 0) y = 1;
        Out.Hold("forward", Math.Max(0, y));
        Out.Hold("back", Math.Max(0, -y));
        Out.Hold("left", Math.Max(0, -x));
        Out.Hold("right", Math.Max(0, x));
        if (foot) Out.Hold("boost", Stick.Far ? 1 : 0);
    }

    // ---------- Frame ----------

    /// <summary>After all other systems: what is there now, and what the resting fingers go on doing.</summary>
    /// <param name="real">Seconds, also in the pause.</param>
    public void Update(double real)
    {
        _clock += real;
        Idle += real;
        Fresh();
        foreach (var t in _shown) if (t.Shine > 0 && !t.Down) t.Shine = Math.Max(0, t.Shine - real / 0.25);
        Situate();
        Forget();
        if (!Playing)
        {
            // Also without a menu, which would have let go of everything.
            if (_played) LetGo();
            _played = false;
            return;
        }
        _played = true;
        if (_sticky != StickOn && !StickOn && Stick.Down) DropStick();
        _sticky = StickOn;
        if (StickOn || BoostDown) Steer(real);
        else if (_steered) foreach (var action in Axes) Out.Hold(action, 0);
        _steered = StickOn || BoostDown;
        Turn();
        for (var i = 0; i < _fingers.Length; i++) if (_fingers[i].Owner != Owner.Nobody) Idle = 0;
    }

    private bool _sticky, _steered, _played;

    private void DropStick()
    {
        for (var i = 0; i < _fingers.Length; i++) if (_fingers[i].Owner == Owner.Stick) _fingers[i].Owner = Owner.Nobody;
        EndStick();
    }

    /// <summary>What a finger held is gone, or does nothing any more: let go.</summary>
    private void Forget()
    {
        for (var i = 0; i < _fingers.Length; i++)
        {
            ref var f = ref _fingers[i];
            if (f.Target is not { } t || (t.Shown && t.Enabled)) continue;
            f.Target = null;
            f.Owner = Owner.Nobody;
            Release(t);
        }
    }
}
