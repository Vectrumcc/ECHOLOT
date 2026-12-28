using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Story;
using Echolot.Core.World;

namespace Echolot.Core.Ui;

/// <summary>Which controls there are in which situation. Only what can be used right now is there; the rest is in the drawer.</summary>
public sealed partial class TouchControls
{
    /// <summary>Radar height below which gear and autoland matter, and height from which a cruise may begin, m.</summary>
    private const double NearGround = 6000, CruiseFrom = 4000;
    /// <summary>The calls close by themselves after so many seconds.</summary>
    private const double CallsTime = 6;
    /// <summary>In less gravity than this one floats, and sinks by jet (Eva).</summary>
    private const double Micro = 0.3;

    private enum Look
    {
        None,
        /// <summary>The view follows the finger.</summary>
        Follow,
        /// <summary>The same with the view alone; the ship does not turn.</summary>
        Free,
        /// <summary>The distance of the finger is the rate of turn.</summary>
        Rate,
    }

    private Look _look;
    private bool _drawer, _calls, _lookAround, _zooms;
    private double _openedAt;
    private Goal? _goal;
    private string? _asked;
    private string _mode = "";

    /// <summary>What the story waits for, as an action; null = nothing in particular.</summary>
    public string? AskedAction => _asked;
    public bool DrawerOpen => _drawer;
    public bool CallsOpen => _calls;
    /// <summary>There are buttons with words above the subtitle.</summary>
    public bool ActionsAbove => _row.Count > 0 && !Plan.ActionsAside;
    /// <summary>A finger on the picture turns the view: with its movement, or by its distance from where it came down.</summary>
    public bool TurnsWithFinger => _look == Look.Follow;
    public bool TurnsByDistance => _look == Look.Rate;
    /// <summary>Two fingers bring the camera closer.</summary>
    public bool Zooms => _zooms;

    /// <summary>The player is at the controls and uses the touchscreen.</summary>
    public bool Playing => Plan.Width > 0 && g.Input.OnTouch && _ui.Playing && !_ui.MenuOpen && g.Ui?.MenuOpen != true && g.Crew?.Ui is not CrewHud { Covered: true };

    private void CloseAll() => _drawer = _calls = false;

    private void Situate()
    {
        foreach (var t in _all) t.Wanted = t.Covered = false;
        _row.Clear();
        _items.Clear();
        Panel = default;
        StickOn = _zooms = false;
        _look = Look.None;
        if (Playing) Want();
        else CloseAll();
        Settle();
    }

    private void Want()
    {
        var story = g.Get<IStoryGoal>("story");
        var cine = story?.Cine == true || g.Mode == "cinematic";
        var film = cine || _ui.Boxed;
        var crew = g.Crew;
        var pilot = crew is null || crew.Pilot;
        _goal = story?.ActiveGoal;
        _asked = Asked(_goal);
        if (_mode != g.Mode)
        {
            _mode = g.Mode;
            CloseAll();
            _lookAround = false;
        }
        if (_calls && _clock - _openedAt > CallsTime && !AnyCall()) _calls = false;

        Cell(_pause, "pause", TouchKind.Lift, "", TouchSpot.Corner, new Zone(Plan.Corner.Right - Plan.Corner.H, Plan.Corner.Y, Plan.Corner.H, Plan.Corner.H));
        Speech(story);
        Prompts(film || !_ui.HudOn);
        if (film)
        {
            _look = Look.Follow;
            AskedFor();
            LayoutActions();
            return;
        }
        Cell(_more, "more", TouchKind.Tap, "", TouchSpot.Corner, new Zone(Plan.Corner.X, Plan.Corner.Y, Plan.Corner.H, Plan.Corner.H));
        _more.Lit = _drawer;
        switch (g.Mode)
        {
            case "flight" when pilot:
                AtControls(story, crew);
                break;
            case "flight" or "cruise" when crew is { Pilot: false }:
                AtHead(crew);
                break;
            case "cruise":
                UnderWay(crew);
                break;
            case "eva":
                OnFoot(story);
                break;
            case "dive":
                InCapsule();
                break;
        }
        Beam(story, crew);
        AskedFor();
        if (crew is not null) Team(crew);
        if (_lookAround && _look != Look.None) Looking();
        if (_drawer) Drawer(crew, pilot, story);
        HotToo();
        LayoutActions();
    }

    /// <summary>What was switched on in the drawer can be seen, and ended, without opening it.</summary>
    private void Looking()
    {
        _lookAway.Action = _lookAway.Symbol = "look";
        _lookAway.Word = "";
        _lookAway.Kind = TouchKind.Tap;
        _lookAway.Lit = _lookAway.Enabled = true;
        Below(_lookAway);
    }

    /// <summary>"Jump!": the button for it under the thumb turns orange. In the middle it would cover what one jumps over, so it stands there only without such a button.</summary>
    private void HotToo()
    {
        for (var i = 0; i < _prompts.Length; i++)
        {
            if (_prompts[i] is not { Wanted: true, Hot: true, Action.Length: > 0 } prompt) continue;
            foreach (var t in _all)
            {
                if (!t.Wanted || t.Action != prompt.Action || t.Spot is not (TouchSpot.Cell or TouchSpot.Wide)) continue;
                t.Hot = true;
                prompt.Wanted = false;
            }
            if (!prompt.Wanted) _row.Remove(prompt);
        }
    }

    // ---------- Places ----------

    private void AtControls(IStoryGoal? story, ICrew? crew)
    {
        if (Flight is not { } flight) return;
        var s = g.Ship;
        var auto = flight.Auto is not null;
        var guided = g.Get<Guide>("guide");
        var free = !flight.Locked;
        _zooms = flight.Cam == "chase";
        _look = s.Landed || !free || auto || flight.FreeLook || guided?.Auto == true || _lookAround ? Look.Free : Look.Rate;
        if (!free || story?.Recovering == true) return;
        if (s.Landed)
        {
            Square(_up, "up", 0, 1, "landed").Hot = _asked == "up";
            return;
        }
        StickOn = true;
        Square(_up, "up", 0, 1).Hot = _asked == "up";
        Square(_down, "down", 0, 0);
        Square(_boost, "boost", 1, 1);
        Square(_brake, "brake", 1, 0);
        var ground = g.World.Ref.Landable;
        if ((ground && s.RadarAlt < NearGround) || s.GearTarget > 0.5)
        {
            var gear = Square(_gear, "gear", 2, 0, kind: TouchKind.Tap);
            gear.Lit = s.GearTarget > 0.5;
            // Coming down without legs, or far away from the ground with them.
            gear.Hot = _asked == "gear" || (ground && !gear.Lit && s.RadarAlt < 150 && s.VSpeed < -0.5);
        }
        if (ground && (auto || g.Terrain is not null || _goal?.Kind == "land")) Square(_autoland, "autoland", 2, 1, kind: TouchKind.Tap).Lit = auto;
        // One button for the autopilot and for the cruise: on the keyboard it is one key as well.
        if (!Autopilot(guided) && MayCruise(crew)) Square(_cruise, "cruise", 2, 2, kind: TouchKind.Tap).Hot = _asked == "cruise";
    }

    /// <summary>The autopilot, if it steers or offers something.</summary>
    private bool Autopilot(Guide? guide)
    {
        if (guide is not ({ Auto: true } or { Offer: not (null or "land") })) return false;
        Square(_cruise, "cruise", 2, 2, "auto", TouchKind.Tap).Lit = guide.Auto;
        return true;
    }

    /// <summary>There is a course and nothing in the way. The cheap questions first: the last one builds its answer as a sentence.</summary>
    private bool MayCruise(ICrew? crew)
    {
        if (g.Get<StorySystem>("story") is not { Nav: not null } story || g.Ship.Landed) return false;
        if (g.World.Ref.Landable && g.Ship.Alt < CruiseFrom) return false;
        if (crew is not null && crew.AnyOut()) return false;
        return (story.Step != "m0" || story.Stage is not { Id: not "kurs" }) && story.CanLaunch().Ok;
    }

    private void UnderWay(ICrew? crew)
    {
        _look = Look.Follow;
        _zooms = Flight?.Cam == "chase";
        if (g.Get<Cruise>("cruise") is { Active: true, Progress: < 0.93 }) Square(_cruise, "cruise", 0, 0, "cruise", TouchKind.Tap);
        if (crew is not { Pilot: true }) return;
        Square(_rollLeft, "rollLeft", 1, 1).Hot = _asked == "rollLeft";
        Square(_rollRight, "rollRight", 0, 1).Hot = _asked == "rollRight";
    }

    /// <summary>On board without the controls: at a sensor head, or on the own seat in the cabin.</summary>
    private void AtHead(ICrew crew)
    {
        _look = Look.Follow;
        if (g.Mode == "cruise" && g.Get<Cruise>("cruise") is { Active: true, Progress: < 0.93 }) Square(_cruise, "cruise", 1, 0, "cruise", TouchKind.Tap);
        if (crew.Heads is not Heads { On: true } heads)
        {
            _zooms = Flight?.Cam == "chase";
            return;
        }
        _zooms = true;
        if (heads.Locked) return;
        var rest = Plan.StickRest;
        var side = (Math.Min(rest.W, rest.H) - Plan.Gap) / 2;
        double right = rest.X + side + Plan.Gap, low = rest.Y + side + Plan.Gap;
        Cell(_rollLeft, "rollLeft", TouchKind.Tap, "head", TouchSpot.Cell, new Zone(rest.X, rest.Y, side, side)).Hot = _asked == "rollLeft";
        Cell(_rollRight, "rollRight", TouchKind.Tap, "head", TouchSpot.Cell, new Zone(right, rest.Y, side, side)).Hot = _asked == "rollRight";
        Cell(_back, "back", TouchKind.Hold, "head", TouchSpot.Cell, new Zone(rest.X, low, side, side));
        Cell(_forward, "forward", TouchKind.Hold, "head", TouchSpot.Cell, new Zone(right, low, side, side));
        var power = Square(_up, "up", 0, 0, "head");
        power.Enabled = crew.Now() >= heads.Ready;
        power.Hot = _asked == "up";
        Autopilot(g.Get<Guide>("guide"));
    }

    private void OnFoot(IStoryGoal? story)
    {
        _look = Look.Follow;
        if (g.Get<IEva>("eva") is not { Active: true } eva) return;
        _zooms = eva is Eva { View: "third" };
        if (eva.Locked || eva.Busy || story?.Recovering == true || g.Crew?.My.Station == Station.Down) return;
        StickOn = true;
        Square(_up, "up", 0, 0, "eva").Hot = _asked == "up";
        if (eva is Eva { Grav: < Micro }) Square(_down, "down", 1, 0);
        Autopilot(g.Get<Guide>("guide"));
    }

    private void InCapsule()
    {
        if (g.Get<IDive>("dive") is not { Active: true } any) return;
        _look = Look.Rate;
        if (any is not Dive { Phase: DivePhase.Water, Locked: false } dive) return;
        _zooms = dive.View == "chase";
        if (g.Get<Guide>("guide")?.Auto == true) _look = Look.Follow;
        StickOn = true;
        Square(_up, "up", 0, 1, "dive");
        Square(_down, "down", 0, 0, "dive");
        Square(_boost, "boost", 1, 1, "dive");
        Square(_brake, "brake", 1, 0, "dive");
        Square(_rollRight, "rollRight", 2, 0, "dive", TouchKind.Tap).Hot = _asked == "rollRight";
        Autopilot(g.Get<Guide>("guide"));
    }

    /// <summary>The beam: there as soon as something can be measured, and as long as it is on.</summary>
    private void Beam(IStoryGoal? story, ICrew? crew)
    {
        var heads = crew?.Heads as Heads;
        var may = g.Mode switch
        {
            "flight" => Flight is not { Locked: true } && !g.Ship.Landed && heads is not { On: true, Locked: true },
            "cruise" => heads is { On: true, Locked: false },
            "eva" or "dive" => true,
            _ => false,
        };
        var scan = g.Get<Scan>("scan");
        PromptView? prompt = null;
        for (var i = 0; i < _ui.Prompts.Count; i++) if (_ui.Prompts[i] is { } p && (p.Id == "scan" || (p.RawName == "R" && p.Id != "crew:ask"))) prompt = p;
        if (!may || !(prompt is { Bare: false } || scan is { Current: not null } or { Active: true } or { Fight: true } || _goal?.Kind == "scan" || _asked == "scan" || _scan.Down)) return;
        _scan.Action = "scan";
        _scan.Kind = TouchKind.Hold;
        _scan.Symbol = "scan";
        // The symbol stands for "measure"; what matters is the name of the target.
        _scan.Word = scan?.Current?.Label() ?? (prompt is { Bare: false } ? prompt.Word : TouchNames.Of("scan", g.Mode));
        _scan.Progress = prompt?.Progress;
        _scan.Looks = true;
        _scan.Enabled = scan?.Jammed != true || _scan.Down;
        _scan.Hot = _asked == "scan" || scan is { Fight: true, Current: not null };
        if (Plan.Rows >= 3)
        {
            _scan.Spot = TouchSpot.Wide;
            _scan.Zone = At(0, 2, 2);
            _scan.Wanted = true;
        }
        else
        {
            Below(_scan);
        }
    }

    /// <summary>Mark and call for whoever plays with others.</summary>
    private void Team(ICrew crew)
    {
        if (crew.Quiet || crew.N < 2 || crew.My.Station == Station.Down) return;
        var z = Plan.Calls;
        Cell(_mark, "mark", TouchKind.Tap, g.Mode, TouchSpot.Corner, new Zone(z.X, z.Y, z.H, z.H)).Hot = _asked == "mark";
        Cell(_phrase, "phrase", TouchKind.Tap, g.Mode, TouchSpot.Corner, new Zone(z.Right - z.H, z.Y, z.H, z.H)).Lit = _calls;
        if (_calls) LayoutCalls();
    }

    // ---------- What is said and offered ----------

    private void Speech(IStoryGoal? story)
    {
        var talking = _ui.SubtitleShown;
        var busy = story?.RadioBusy == true;
        // Without subtitles there is still somebody to be cut short; and between two lines whoever holds it goes on holding.
        if (!talking && !(busy && (!g.Settings.Subtitles || _skip.Down))) return;
        var zone = Plan.Subtitle;
        var spot = talking || g.Settings.Subtitles ? TouchSpot.Subtitle : TouchSpot.Corner;
        if (spot == TouchSpot.Corner) zone = new Zone(zone.MiddleX - Plan.Corner.H / 2, zone.Bottom - Plan.Corner.H, Plan.Corner.H, Plan.Corner.H);
        else if (Spoken.W > 0) zone = AroundText(zone);
        Cell(_skip, "skip", TouchKind.Talk, g.Mode, spot, zone);
        // A crew agrees on every line, nothing has to be held.
        if (!_skip.Down || g.Crew is not null) return;
        for (var i = 0; i < _fingers.Length; i++) if (_fingers[i].Target == _skip) _skip.Progress = Math.Min(1, (_clock - _fingers[i].Since) / (Hesitate + SkipAll));
    }

    /// <summary>Where the subtitle is drawn, px; empty = all of its place in the plan. Beside it the thumbs steer and look.</summary>
    public Zone Spoken { get; set; }

    /// <summary>The text itself, but large enough for a finger.</summary>
    private Zone AroundText(in Zone place)
    {
        double least = Tall * Plan.Dp, w = Math.Min(Math.Max(Spoken.W, 2 * least), place.W), h = Math.Max(Spoken.H, least);
        return new Zone(Spoken.MiddleX - w / 2, Math.Min(Spoken.Y, Spoken.Bottom - h), w, h);
    }

    /// <summary>
    /// The button of this prompt. It stays the same for as long as the prompt is there, whatever comes and goes before it: a finger may lie on it.
    /// </summary>
    private TouchTarget? Slot(string id)
    {
        foreach (var t in _prompts) if (t.Id == id && !t.Wanted) return t;
        foreach (var t in _prompts)
        {
            if (t.Wanted || Prompted(t.Id)) continue;
            t.Id = id;
            return t;
        }
        return null;
    }

    private bool Prompted(string id)
    {
        for (var i = 0; i < _ui.Prompts.Count; i++) if (_ui.Prompts[i].Id == id) return true;
        return false;
    }

    /// <summary>What stands beside a key on a computer is a button here.</summary>
    /// <param name="film">The displays are off: only what belongs to the scene.</param>
    private void Prompts(bool film)
    {
        for (var i = 0; i < _ui.Prompts.Count; i++)
        {
            var p = _ui.Prompts[i];
            if ((film && !p.Film && p.Id != "crew:ask" && p.Id != "crew:vote") || p.Id == "scan" || (p.RawName == "R" && p.Id != "crew:ask") || p.Id == "ui:maus") continue;
            if (Slot(p.Id) is not { } t) continue;
            t.Action = ActionOf(p);
            t.Kind = t.Action.Length == 0 ? TouchKind.Text : TouchKind.Stay;
            t.Symbol = t.Action is "" or "interact" ? "" : TouchNames.Symbol(t.Action, g.Mode);
            t.Word = p.Word;
            t.Progress = p.Progress;
            t.Hot = p.Hot;
            t.Enabled = true;
            t.Lit = false;
            Below(t);
        }
        // The loose panel of a crew's ship: the box above says what to do, this is the key for it.
        if (g.Crew?.Repair is Repair { Shown: true, Fixed: false } && !HasAction("interact")) Extra("interact", Loc.L("Halten", "Hold"), true);
    }

    /// <summary>What stands for a key in the texts of the game. Hints use it as well (TouchText).</summary>
    internal static readonly Dictionary<string, string> Keys = new()
    {
        ["F"] = "interact", ["R"] = "scan", ["LEER"] = "up", ["T"] = "cruise", ["I"] = "group", ["K"] = "mark", ["U"] = "phrase", ["V"] = "view", ["G"] = "gear", ["B"] = "autoland",
        ["L"] = "lights", ["N"] = "receiver", ["H"] = "horizon", ["O"] = "visor", ["Z"] = "decouple", ["Q"] = "rollLeft", ["E"] = "rollRight", ["C"] = "down", ["X"] = "brake",
        ["1"] = "seat1", ["2"] = "seat2", ["3"] = "seat3", ["4"] = "seat4", ["Enter"] = "skip", ["ENTER"] = "skip", ["M"] = "map", ["J"] = "log", ["P"] = "photo",
    };

    private static string ActionOf(PromptView p) => p.RawName.Length > 0 && Keys.TryGetValue(p.RawName, out var action) ? action : "";

    /// <summary>The key the story waits for, or what brings its goal closer; null = nothing in particular.</summary>
    private string? Asked(Goal? goal)
    {
        if (goal is null) return null;
        var s = g.Ship;
        switch (goal.Kind)
        {
            case "key": return goal.Id;
            case "tap": return "interact";
            case "scan": return null;
            case "receiver": return g.Get<Receiver>("receiver")?.On == true ? null : "receiver";
            case "quiet": return s.Lights && g.Mode == "flight" ? "lights" : null;
            case "lampOff": return g.Get<Eva>("eva") is { Active: true } eva && eva.Lamp != (goal.Min is not (null or 0)) ? "lights" : null;
            case "liftoff": return "up";
            case "travel" when g.Mode == "flight": return s.Landed ? "up" : "cruise";
            case "alt" when g.Mode == "flight" && s.Landed: return "up";
            default: return null;
        }
    }

    /// <summary>Whatever the story asks for has a button of its own if it is not there anyway.</summary>
    private void AskedFor()
    {
        if (_asked is not { } action || _goal?.Kind is not ("key" or "tap" or "receiver" or "quiet" or "lampOff") || HasAction(action)) return;
        if (action is "rollLeft" or "rollRight")
        {
            // The way changes while one does it.
            Extra("rollLeft", TouchNames.Of("rollLeft", g.Mode), action == "rollLeft");
            Extra("rollRight", TouchNames.Of("rollRight", g.Mode), action == "rollRight");
            return;
        }
        var word = action != "interact" ? TouchNames.Of(action, g.Mode) : _goal.Kind == "tap" ? _goal.Min > 0 ? Loc.L("Halten", "Hold") : Loc.L("Klopfen", "Tap") : TouchNames.Of(action, g.Mode);
        Extra(action, word, true);
    }

    private void Extra(string action, string word, bool hot)
    {
        foreach (var t in _extras)
        {
            // Every action has one of its own, for the same reason.
            if (t.Wanted || (t.Action != action && ExtraFor(action))) continue;
            t.Action = action;
            t.Kind = action is "receiver" or "lights" or "view" or "gear" or "autoland" or "mark" ? TouchKind.Tap : TouchKind.Stay;
            t.Symbol = action == "interact" ? "" : TouchNames.Symbol(action, g.Mode);
            t.Word = word;
            t.Hot = hot;
            t.Progress = null;
            Below(t);
            return;
        }
    }

    private bool ExtraFor(string action)
    {
        foreach (var t in _extras) if (t.Action == action) return true;
        return false;
    }

    /// <summary>There is a control for it already, outside of the drawer.</summary>
    private bool HasAction(string action)
    {
        foreach (var t in _all) if (t.Wanted && t.Action == action && t.Kind != TouchKind.Text && t.Spot != TouchSpot.Drawer) return true;
        return false;
    }

    // ---------- Drawer ----------

    private void Drawer(ICrew? crew, bool pilot, IStoryGoal? story)
    {
        var flying = g.Mode == "flight" && pilot && !g.Ship.Landed && Flight is not { Locked: true };
        if (g.Mode != "dive" && story?.Choosing != true) Item("map", kind: TouchKind.Lift);
        if (g.Get<Logbook>("log") is not null) Item("log", kind: TouchKind.Lift);
        if (g.Mode != "cruise") Item("photo", kind: TouchKind.Lift);
        Item("view");
        if (g.Mode is "eva" or "dive" || (g.Mode == "flight" && pilot))
        {
            Item("lights", g.Mode switch { "eva" => (g.Get<IEva>("eva") as Eva)?.Lamp == true, "dive" => (g.Get<IDive>("dive") as Dive)?.Lamp == true, _ => g.Ship.Lights });
        }
        if (g.Mode == "eva") Item("visor", (g.Get<IEva>("eva") as Eva)?.Visor == true);
        if (g.Get<Receiver>("receiver") is { } ear) Item("receiver", ear.On);
        if (flying)
        {
            Item("horizon");
            Item("decouple", g.Ship.Decoupled);
            if (!_lookAround) Item("look");
            Item("gear", g.Ship.GearTarget > 0.5);
            Item("rollLeft", kind: TouchKind.Hold);
            Item("rollRight", kind: TouchKind.Hold);
        }
        if (crew is not null)
        {
            if (g.Mode is "flight" or "cruise" && crew.My.Body is null && crew.N > 1)
            {
                Item("seat1", crew.Pilot);
                Item("seat2", crew.My.Station == Station.Mast);
                Item("seat3", crew.My.Station == Station.Belly);
                Item("seat4", crew.My.Station == Station.Stern);
            }
            // Who does not fly may suggest the destination.
            if (g.Mode == "flight" && !pilot && g.Get<StorySystem>("story")?.Nav is not null) Item("cruise");
            if (crew.Help is Help { CanJoin: true }) Item("group");
        }
        LayoutDrawer();
    }

    private void Item(string action, bool lit = false, TouchKind kind = TouchKind.Tap)
    {
        if (HasAction(action)) return;
        var t = _drawerItems[action];
        t.Action = action;
        t.Kind = kind;
        t.Symbol = TouchNames.Symbol(action, g.Mode);
        t.Word = action == "look" ? Loc.L("Umsehen", "Look around") : TouchNames.Of(action, g.Mode);
        t.Lit = lit;
        _items.Add(t);
    }

    // ---------- For checks ----------

    /// <summary>
    /// Where this action can be touched now; null = nowhere. Steering counts as the stick, running on foot as pushing it beyond its rim. "aim" is the
    /// view, as with the mouse.
    /// </summary>
    public TouchPlace? Find(string action)
    {
        foreach (var t in _shown)
        {
            if (t.Action == action && t.Kind != TouchKind.Text) return new TouchPlace(t.Name, t.Zone, t.Enabled, false, t.Kind);
        }
        // T takes the offer to land as well, but on the glass one button for it is enough.
        if (action == "cruise" && g.Get<Guide>("guide")?.Offer == "land") return Find("autoland");
        if (action == "aim") return _look == Look.None ? null : new TouchPlace("view", ViewZone, true, false, TouchKind.Hold);
        if (StickOn && (action is "forward" or "back" or "left" or "right" || (action == "boost" && g.Mode == "eva"))) return new TouchPlace("stick", Plan.StickRest, true, false, TouchKind.Hold);
        if (!_more.Shown || _drawer || !Playing) return null;
        // What would lie in the drawer if it were open.
        _items.Clear();
        _drawer = true;
        Drawer(g.Crew, g.Crew is null || g.Crew.Pilot, g.Get<IStoryGoal>("story"));
        _drawer = false;
        TouchKind? there = null;
        foreach (var t in _items)
        {
            if (t.Action == action) there = t.Kind;
            t.Wanted = false;
        }
        _items.Clear();
        Panel = default;
        return there is { } kind ? new TouchPlace(_more.Name, _more.Zone, true, true, kind) : null;
    }

    /// <summary>A free part of the picture where a finger turns the view: beside the middle, on the side of the hand that aims.</summary>
    private Zone ViewZone
    {
        get
        {
            var side = 48 * Plan.Dp;
            var middle = Plan.Width / 2 + (Plan.LeftHanded ? -1 : 1) * 60 * Plan.Dp;
            return new Zone(middle - side / 2, Plan.Height / 2 - side, side, side);
        }
    }
}
