using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Story;

namespace Echolot.Core.Ui;

/// <summary>
/// For checks: whether a finger could do what the bot does, at the moment it does it. The control for the action has to be there, enabled, inside of the
/// safe area and with nothing over it.
/// </summary>
/// <remarks>
/// The bot presses blindly now and then. A person would wait for the control. So what is held is only missing if there is no control for it
/// <see cref="Patience"/> seconds of use long, a press after more than <see cref="Tries"/> in a row, and both if there is none as long as the same goal
/// lasts. They do not count where the key would do nothing either:
/// shortly after the same action has been within reach (the thing is done, only the bot still holds the key), and in the cases of <see cref="Idle"/>.
/// </remarks>
public sealed class TouchReach
{
    /// <summary>So long, s of play in which the bot uses it, an action may be without a control.</summary>
    private const double Patience = 1.5;
    /// <summary>So long, s, a key may be held on after its control has gone.</summary>
    private const double After = 0.5;
    /// <summary>So often in a row a press may find nothing.</summary>
    private const int Tries = 2;

    private sealed class Use
    {
        public double Seconds, Without, Longest;
        public int Times, Reached, Misses, MostMisses;
        public string Why = "";
    }

    private readonly GameCore g;
    private readonly TouchControls _controls;
    private readonly StorySystem _story;
    private readonly Dictionary<(string Where, string Goal, string Mode, string Action, bool Held), Use> _uses = [];
    private readonly Dictionary<(string Where, string Goal, string Mode, string Action, bool Held), string?> _now = [];
    private readonly Dictionary<string, double> _reached = [];
    private double _last;

    public TouchReach(GameCore game, TouchControls controls, StorySystem story, Bot bot)
    {
        g = game;
        _controls = controls;
        _story = story;
        bot.Using = Hear;
    }

    /// <summary>Set by a bench that has no controls at some time, because a system of the game is missing in it.</summary>
    public Func<bool>? Blind { get; init; }

    /// <summary>Why this control cannot be seen, null = it can. For whoever has a picture.</summary>
    public Func<string, string?>? Hidden { get; init; }

    /// <summary>Actions that were used, each once for every goal.</summary>
    public int Count => _uses.Count;
    /// <summary>Different actions that were used.</summary>
    public IEnumerable<string> Actions => _uses.Keys.Select(k => k.Action).Distinct().Order();

    /// <summary>The bot uses it: on the glass is still what the frame before has left there.</summary>
    private void Hear(string action, bool held)
    {
        var goal = _story.ActiveGoal;
        if (Idle(action, goal) || Blind?.Invoke() == true) return;
        var key = ($"{_story.Step}/{_story.Stage?.Id}", $"{goal.Kind} {goal.Id}".Trim(), g.Mode, action, held);
        if (!_now.TryGetValue(key, out var why) || why is not null) _now[key] = Missing(action, held);
    }

    /// <summary>
    /// The key does nothing now either. Each line repeats a condition of the system that reads the key: whoever changes it there has to change it here.
    /// </summary>
    private bool Idle(string action, Goal goal)
    {
        var crew = g.Crew;
        var heads = crew?.Heads as Heads;
        var aboard = crew is { Pilot: false, My.Body: null } && g.Mode is "flight" or "cruise";
        switch (action)
        {
            // Interact: nothing within reach. Goals of other kinds listen to the key themselves.
            case "interact":
                return goal.Kind is "use" or "enter" or "exit" && g.Get<Interact>("interact") is { Current: null };
            // Pings.Free.
            case "mark" or "phrase":
                return _story.Cine || crew?.Quiet == true;
            // Scan.Update.
            case "scan":
                return _story.Cine || (g.Mode == "flight" && (g.Get<Flight>("flight")?.Locked == true || heads is { On: true, Locked: true }));
            // Heads.Give, and beside the head only the countdown on the ground hears it.
            case "up" when aboard:
                return heads is { On: true } ? heads.Locked || crew!.Now() < heads.Ready || _story.Cine : !(g.Ship.Landed && crew!.AnyOut());
            // Only the pilot brakes.
            case "brake":
                return aboard;
            default:
                return false;
        }
    }

    /// <summary>After the frame has been drawn: also what has just appeared counts, as long as the mode is the same.</summary>
    public void Frame()
    {
        var passed = Math.Clamp(g.Time - _last, 0, 1);
        _last = g.Time;
        if (_now.Count == 0) return;
        foreach (var (key, before) in _now)
        {
            var action = key.Action;
            // In another mode the same action is something else: the button that ends a cruise is not the one that begins it.
            var why = before is null || g.Mode != key.Mode ? before : Missing(action, key.Held);
            if (why is null) _reached[action] = g.Time;
            else if (_reached.TryGetValue(action, out var last) && g.Time - last < After) continue;
            if (!_uses.TryGetValue(key, out var use)) _uses[key] = use = new Use();
            use.Times++;
            use.Seconds += passed;
            if (why is null)
            {
                use.Reached++;
                use.Without = use.Misses = 0;
                continue;
            }
            use.Why = why;
            use.Without += passed;
            use.Longest = Math.Max(use.Longest, use.Without);
            use.MostMisses = Math.Max(use.MostMisses, ++use.Misses);
        }
        _now.Clear();
    }

    /// <summary>Why no finger can do it now; null = one can.</summary>
    private string? Missing(string action, bool held)
    {
        if (_controls.Find(action) is not { } place) return (_controls.Playing ? "there is no control for it" : "there are no controls at all") + Situation();
        if (!place.Enabled) return $"{place.Name} does nothing{Situation()}";
        if (held && place.Kind is (TouchKind.Tap or TouchKind.Lift)) return $"{place.Name} cannot be held";
        if (Hidden?.Invoke(place.Name) is { } hidden) return $"{place.Name} {hidden}";
        var (zone, safe) = (place.Zone, _controls.Plan.Safe);
        if (zone.W <= 0 || zone.H <= 0 || zone.X < safe.X - 1 || zone.Y < safe.Y - 1 || zone.Right > safe.Right + 1 || zone.Bottom > safe.Bottom + 1) return $"{place.Name} lies outside of the safe area";
        foreach (var other in _controls.Shown)
        {
            if (other.Name != place.Name && other.Kind != TouchKind.Text && other.Zone.Holds(zone.MiddleX, zone.MiddleY)) return $"{other.Name} lies over {place.Name}";
        }
        return null;
    }

    /// <summary>For whoever looks for the reason.</summary>
    private string Situation()
    {
        var all = "";
        void Add(bool on, string word) => all += on ? (all.Length == 0 ? " (" : ", ") + word : "";
        Add(g.Ship.Landed && g.Mode != "dive", "landed");
        Add(g.Get<Flight>("flight") is { Locked: true }, "flight locked");
        Add(g.Get<IEva>("eva") is { Active: true, Locked: true }, "locked on foot");
        Add(g.Get<IEva>("eva") is { Active: true, Busy: true }, "busy on foot");
        Add(_story.Cine, "film");
        Add(_story.Recovering, "recovering");
        if (g.Crew is not { } crew) return all.Length == 0 ? "" : all + ")";
        Add(!crew.Pilot, "not the pilot");
        Add(crew.Quiet, "quiet");
        Add(crew.Heads is Heads { On: true }, "at a head");
        Add(crew.Heads is Heads { On: true, Locked: true }, "head locked");
        Add(crew.Heads is Heads { On: true } heads && crew.Now() < heads.Ready, "head recharging");
        Add(crew.My.Station == Station.Down, "in the wheel");
        return all.Length == 0 ? "" : all + ")";
    }

    /// <summary>What no finger could have done: stage, goal, mode and action.</summary>
    public IEnumerable<string> Gaps()
    {
        foreach (var ((where, goal, mode, action, held), use) in _uses)
        {
            if (use.Reached > 0 && (held ? use.Longest <= Patience : use.MostMisses <= Tries)) continue;
            yield return FormattableString.Invariant($"{where}, goal {goal}, mode {mode}: {action} {(held ? "held" : "pressed")} {use.Times} times ({use.Seconds:0.0} s), {use.Reached} times within reach, without a control for {use.Longest:0.0} s or {use.MostMisses} times in a row: {use.Why}");
        }
    }
}
