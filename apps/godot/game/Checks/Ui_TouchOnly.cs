using Echolot.Core;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Story;
using Echolot.Core.Ui;
using Echolot.Game.Dev;
using Echolot.Game.Ui;
using Godot;
using Slider = Echolot.Game.Ui.Slider;

namespace Echolot.Game.Checks;

/// <summary>
/// The sister of <see cref="Ui_KeyboardOnly"/>: with nothing but fingers one gets everywhere. Every entry, every setting, every body and destination of
/// the map, every page of the logbook, the photo mode, the lobby and the pause; and in the real session a game is started, saved and continued.
/// </summary>
/// <remarks>Only what can be seen is tapped. Writing is the exception: the keyboard of the phone sends keys.</remarks>
public sealed class Ui_TouchOnly : Check
{
    private UiBench _bench = null!;
    private Hand _hand = null!;
    private string _where = "";
    private HudLab Lab => _bench.Lab;
    private GameUi Ui => _bench.Ui;
    private GameCore G => _bench.Lab.Game;
    private Shell Menu => (Shell)Ui.TopScreen!;
    private TouchControls Controls => Ui.Touch;
    private float Dp => Ui.Metrics.Dp;

    protected override async Task Run()
    {
        var before = Loc.Lang;
        try
        {
            // The smallest phone, a usual one with its hole on the other side, and a tablet.
            foreach (var (width, height, dpi, hole) in ((int, int, int, Cutout)[])[(1280, 720, 320, Cutout.Left), (2400, 1080, 420, Cutout.Right), (2048, 1536, 264, Cutout.Left)])
            {
                Loc.Lang = Lang.De;
                _where = $"{width} × {height}";
                _bench = UiBench.Phone(Root, width, height, dpi, hole);
                _hand = new Hand(_bench);
                await Boot();
                await Try(MainMenu, "MainMenu");
                await Try(Language, "Language");
                await Try(Pause, "Pause");
                foreach (var part in (Action[])[Settings, LongPages, Drawer, Log, Photo, Rest, Lobby, Join, UnderWay])
                {
                    await Try(() =>
                    {
                        part();
                        return Task.CompletedTask;
                    }, part.Method.Name);
                }
                await Try(Map, "Map");
                _bench.Close();
                await NextFrame();
            }
            await Journey();
        }
        finally
        {
            Loc.Lang = before;
        }
        await NextFrame();
    }

    // ---------- Fingers ----------

    private void Good(bool condition, string text) => Expect(condition, $"{_where}: {text}");

    /// <summary>What is missing in one part is not to hide what is missing in the next.</summary>
    private async Task Try(Func<Task> part, string name)
    {
        try
        {
            await part();
        }
        catch (Exception e)
        {
            Good(false, $"{name} stops: {e}");
        }
    }

    private void Set(string state)
    {
        Lab.Set(state);
        _bench.Frames(20);
    }

    /// <summary>Scrolls to it and taps it, if it can be seen and nothing lies over it.</summary>
    private bool Press(Control? on, string what)
    {
        if (on is null || !UiBench.Shown(on))
        {
            Good(false, $"{what} cannot be seen");
            return false;
        }
        _hand.Reach(on);
        var seen = Hand.Seen(on);
        if (!seen.Grow(1).Encloses(on.GetGlobalRect()) || !Ui.Metrics.Safe.Grow(1).Encloses(seen))
        {
            Good(false, $"{what} cannot be seen completely: {on.GetGlobalRect()}, visible {seen}, safe area {Ui.Metrics.Safe}");
            return false;
        }
        _hand.Tap(on);
        _bench.Frames(2);
        return true;
    }

    /// <summary>Taps one of the controls over the picture.</summary>
    private void Touch(string action)
    {
        _bench.Frames(2);
        TouchTarget? target = null;
        foreach (var t in Controls.Shown) if (t.Action == action && t.Kind != TouchKind.Text) target ??= t;
        if (target is null)
        {
            Good(false, $"there is no control for {action}");
            return;
        }
        _hand.Tap(new Vector2((float)target.Zone.MiddleX, (float)target.Zone.MiddleY));
        _bench.Frames(3);
    }

    private static UiButton? Find(Node? root, Func<UiButton, bool> which) => root is null ? null : Hand.All<UiButton>(root).Find(b => UiBench.Shown(b) && which(b));

    private UiButton? Labelled(string label) => Find(Ui.TopScreen, b => b.Label == label);

    /// <summary>The way back that every screen shows.</summary>
    private void Leave(string where) => Press(Find(Ui.TopScreen, b => b.Kind == UiButton.Look.Back), $"{where}: the way back");

    // ---------- Menus ----------

    private async Task Boot()
    {
        Set("boot");
        Press(Find(Ui.Boot, b => b.Label == "English"), "the language while loading");
        // The change is put off to the end of the frame.
        await NextFrame(2);
        Good(Loc.En && Ui.Booting, "the language does not change while loading");
        Loc.Lang = Lang.De;
        Set("bootfail");
        Press(Find(Ui.Boot, b => b.Kind != UiButton.Look.Segment), "the button after a failure");
        Good(Lab.Asked.SequenceEqual(["again"]), "after a failure the button does not start afresh");
    }

    /// <summary>Every entry a menu has. The ones without an expectation fail: nobody has thought of them here.</summary>
    private async Task Entries(string state, IEnumerable<MenuEntry> entries, Dictionary<string, Func<Task>> expected)
    {
        foreach (var entry in entries)
        {
            Set(state);
            var menu = Menu;
            if (!menu.Items.Any(i => i.Id == entry.Id))
            {
                Good(false, $"{state}: there is no entry {entry.Id}");
                continue;
            }
            if (!Press(menu.EntryOf(entry.Id), $"{state}, {entry.Id}")) continue;
            if (entry.Disabled) Good(Ui.TopScreen == menu && menu.Open is null, $"{state}: {entry.Id} does something although it is pale");
            else if (!expected.TryGetValue(entry.Id, out var check)) Good(false, $"{state}: nobody has said what {entry.Id} has to do");
            else await check();
        }
    }

    /// <summary>The entry has opened a page, from which the way back leads to the entries again.</summary>
    private Func<Task> Page(string what) => () =>
    {
        Good(Menu.Open is not null, $"{what}: no page");
        Leave(what);
        Good(Ui.TopScreen is Shell { Open: null }, $"{what}: the way back does not lead to the entries");
        return Task.CompletedTask;
    };

    /// <summary>The entry asks first: "no" does nothing, "yes" does it.</summary>
    private Func<Task> Asks(string id, params string[] asked) => async () =>
    {
        var question = Hand.All<UiButton>(Menu.Open!);
        Good(Lab.Asked.Count == 0 && question.Count == 2, $"{id} does not ask first");
        Press(question[1], $"{id}: cancel");
        Good(Menu.Open is null && Lab.Asked.Count == 0, $"{id}: cancel does not close the question");
        // Only at the end of a frame the engine throws away the page that has been closed; until then it takes the finger.
        await NextFrame();
        Press(Menu.EntryOf(id), id);
        Press(Hand.All<UiButton>(Menu.Open!)[0], $"{id}: yes");
        Does(id, asked);
    };

    private void Does(string id, params string[] asked)
    {
        _bench.Frames(150);
        Good(Lab.Asked.SequenceEqual(asked), $"{id} leads to {string.Join(' ', Lab.Asked)} instead of {string.Join(' ', asked)}");
    }

    private async Task MainMenu()
    {
        Dictionary<string, Func<Task>> expected = new()
        {
            ["continue"] = () =>
            {
                Does("continue", "continue");
                return Task.CompletedTask;
            },
            ["new"] = Asks("new", "new"),
            ["free"] = Asks("free", "free"),
            ["quit"] = () =>
            {
                Does("quit", "quit");
                return Task.CompletedTask;
            },
            ["crew"] = Page("crew"),
            ["settings"] = Page("settings"),
            ["controls"] = Page("controls"),
            ["credits"] = Page("credits"),
        };
        await Entries("menu", MenuTexts.Main(new SaveSummary("", "", false)), expected);
        // Nothing is saved, so nothing can be lost.
        expected["new"] = () =>
        {
            Does("new", "new");
            return Task.CompletedTask;
        };
        await Entries("menu1", MenuTexts.Main(null), expected);
    }

    private void Settings()
    {
        Set("menu");
        G.Settings.TouchLearned.Add("aim");
        Press(Menu.EntryOf("settings"), "settings");
        var rows = SettingsPage.Groups(G.Settings, () => { }, touch: true).SelectMany(g => g.Rows).ToList();
        var blocks = Hand.All<SettingBlock>(Menu.Open!);
        Good(rows.Count >= 13, $"only {rows.Count} settings");
        foreach (var row in rows)
        {
            if (blocks.Find(b => b.Label == row.Label) is not { } block)
            {
                Good(false, $"\"{row.Label}\" is not on the page");
                continue;
            }
            var control = (Control)block.Stops[0];
            if (row is ActionRow action)
            {
                Press(Hand.All<UiButton>(control)[0], $"\"{action.Label}\"");
                Good(G.Settings.TouchLearned.Count == 0, $"\"{action.Label}\" does nothing");
                Good(Hand.All<UiButton>(control)[0].Disabled, $"nothing shows that \"{action.Label}\" has been pressed");
                continue;
            }
            var before = Value(row);
            if (control is Slider slider)
            {
                _hand.Reach(slider);
                var box = slider.GetGlobalRect();
                foreach (var share in (float[])[0.15f, 0.7f])
                {
                    if (Value(row) == before) _hand.Tap(new Vector2(box.Position.X + share * box.Size.X, box.GetCenter().Y));
                }
            }
            else
            {
                var options = Hand.All<UiButton>(control);
                Good(options.Count == ((ChoiceRow)row).Options.Count, $"\"{row.Label}\" shows {options.Count} choices");
                // The one that is chosen already comes last.
                for (var i = 1; i <= options.Count; i++)
                {
                    var option = ((int)before + i) % options.Count;
                    Press(options[option], $"\"{row.Label}\", {options[option].Label}");
                    Good(Value(row) == option && options[option].Checked, $"\"{row.Label}\", {options[option].Label}: a tap chooses number {Value(row)}");
                }
                continue;
            }
            Good(Value(row) != before, $"\"{row.Label}\" does not change with the finger");
        }
        Good(Echolot.Core.Settings.Load(G.Storage).Resolution == G.Settings.Resolution, "settings are not stored");
        Leave("settings");
        Good(Menu.Open is null, "the way back does not close the settings");
    }

    private async Task Language()
    {
        Set("menu");
        Press(Menu.EntryOf("settings"), "settings");
        foreach (var (label, english) in ((string, bool)[])[("English", true), ("Deutsch", false)])
        {
            Press(Labelled(label), $"the language {label}");
            // The change is put off to the end of the frame, and the page comes back in the other language.
            await NextFrame(2);
            _bench.Frames(20);
            Good(Loc.En == english && Ui.TopScreen is Shell { Open: not null }, $"a tap on {label} does not change the language");
        }
    }

    private static double Value(SettingRow row) => row switch { RangeRow r => r.Get(), ChoiceRow c => c.Get(), _ => 0 };

    /// <summary>Pages that only have text: a finger moves them to their end and presses nothing.</summary>
    private void LongPages()
    {
        foreach (var id in (string[])["controls", "credits"])
        {
            Set("menu");
            Press(Menu.EntryOf(id), id);
            var page = Menu.Open;
            ToTheEnd(Hand.All<ScrollArea>(Menu.Open!)[0], id);
            Good(Menu.Open == page && Lab.Asked.Count == 0, $"{id}: scrolling has pressed something");
            Leave(id);
            Good(Menu.Open is null, $"{id}: the way back does not lead back");
        }
    }

    private void ToTheEnd(ScrollArea area, string what)
    {
        // On a tablet a page may fit.
        Good(area.Range > 0 || Ui.Metrics.Height > 500 * Dp, $"{what} is expected to be longer than the screen");
        var place = area.GetGlobalRect();
        for (var i = 0; i < 300 && area.At < area.Range - 1; i++)
        {
            var from = new Vector2(place.GetCenter().X, place.End.Y - area.Soft - 10);
            _hand.Drag(from, from - new Vector2(0, 0.7f * place.Size.Y), 6, 2);
        }
        Good(area.At >= area.Range - 1, $"the end of {what} cannot be reached: {area.At} of {area.Range}");
    }

    private async Task Pause()
    {
        foreach (var (id, open) in ((string, Type)[])[("map", typeof(MapScreen)), ("log", typeof(LogScreen)), ("photo", typeof(PhotoScreen))])
        {
            Flying();
            Touch("pause");
            Good(Ui.TopScreen is Shell, "the button for the pause does not open it");
            if (Ui.TopScreen is not Shell) continue;
            Press(Menu.EntryOf(id), $"pause, {id}");
            Good(Ui.TopScreen?.GetType() == open, $"pause, {id}: {Ui.TopScreen} is open");
            GoOut(id);
            Good(!G.Paused, $"after {id} the game does not go on");
        }
        foreach (var state in (string[])["pause", "crewpause"])
        {
            var crew = state == "crewpause";
            Set(state);
            Func<Task> Opens(string id, Type screen) => () =>
            {
                Good(Ui.TopScreen?.GetType() == screen, $"{state}, {id}: {Ui.TopScreen} is open");
                GoOut(id);
                return Task.CompletedTask;
            };
            await Entries(state, MenuTexts.Pause(G.Mode, crew), new()
            {
                ["resume"] = () =>
                {
                    Good(!Ui.MenuOpen, $"{state}: \"continue\" does not close the menu");
                    return Task.CompletedTask;
                },
                ["map"] = Opens("map", typeof(MapScreen)),
                ["log"] = Opens("log", typeof(LogScreen)),
                ["photo"] = Opens("photo", typeof(PhotoScreen)),
                ["crew"] = Page($"{state}, crew"),
                ["settings"] = Page($"{state}, settings"),
                ["controls"] = Page($"{state}, controls"),
                ["menu"] = Asks("menu", "save", "leave"),
                ["leave"] = async () =>
                {
                    var left = false;
                    G.Crew!.Left = () => left = true;
                    await Asks("leave")();
                    Good(left, "\"leave the ship\" does not leave it");
                },
                ["quit"] = Asks("quit", "save", "quit"),
            });
        }
    }

    /// <summary>In flight, with a logbook that is not empty.</summary>
    private void Flying()
    {
        Set("log");
        Ui.Pop(Ui.TopScreen!);
        _bench.Frames(5);
    }

    /// <summary>Goes back until the game is there again. From the map that may be two steps: the moons of a planet, then the map.</summary>
    private void GoOut(string what)
    {
        for (var i = 0; i < 3 && Ui.MenuOpen; i++) Leave(what);
        Good(!Ui.MenuOpen, $"there is no way out of {what}");
    }

    /// <summary>While flying: map, logbook and photo mode lie behind "more".</summary>
    private void Drawer()
    {
        foreach (var (action, open) in ((string, Type)[])[("map", typeof(MapScreen)), ("log", typeof(LogScreen)), ("photo", typeof(PhotoScreen))])
        {
            Flying();
            Touch("more");
            Touch(action);
            Good(Ui.TopScreen?.GetType() == open, $"more, {action}: {Ui.TopScreen} is open");
            if (Ui.MenuOpen) GoOut(action);
        }
    }

    // ---------- Map ----------

    /// <summary>A place where a finger meets this body also if it is 6 dp beside it.</summary>
    private Vector2? PlaceOf(SystemMap map, string id)
    {
        var safe = Ui.Metrics.Safe;
        var panel = Hand.All<MapPanel>(Ui.TopScreen!)[0].GetGlobalRect();
        var off = 6 * Dp;
        for (var y = safe.Position.Y + off; y < safe.End.Y - off; y += 4)
        {
            for (var x = safe.Position.X + off; x < panel.Position.X - off; x += 4)
            {
                if (map.At(x, y) != id || map.At(x - off, y) != id || map.At(x + off, y) != id || map.At(x, y - off) != id || map.At(x, y + off) != id) continue;
                if (_bench.Targets().Exists(t => t.Seen.HasPoint(new Vector2(x, y)))) continue;
                return new Vector2(x, y);
            }
        }
        return null;
    }

    /// <summary>Two fingers move apart, or together.</summary>
    private void Pinch(float factor)
    {
        var panel = Hand.All<MapPanel>(Ui.TopScreen!)[0].GetGlobalRect();
        var middle = new Vector2((Ui.Metrics.Safe.Position.X + panel.Position.X) / 2, Ui.Metrics.Safe.GetCenter().Y);
        var way = new Vector2(factor > 1 ? 50 : 50 / factor, 0) * Dp;
        Lab.Finger(0, middle - way);
        Lab.Finger(1, middle + way);
        _bench.Frames(1, 1 / 60.0);
        for (var i = 1; i <= 8; i++)
        {
            var now = way * Mathf.Lerp(1, factor, i / 8f);
            Lab.Finger(0, middle - now);
            Lab.Finger(1, middle + now);
            _bench.Frames(1, 1 / 60.0);
        }
        Lab.Lift(0);
        Lab.Lift(1);
        _bench.Frames(40);
    }

    /// <summary>The map knows where its bodies stand once it has drawn them.</summary>
    private async Task Drawn()
    {
        _bench.Frames(30);
        await NextFrame(2);
    }

    /// <summary>Chooses a body with the finger. If it stands too close to another one, two fingers pull the picture apart, and one turns it.</summary>
    private async Task<bool> Choose(SystemMap map, string id)
    {
        var level = map.LevelId;
        for (var i = 0; i < 8; i++)
        {
            await Drawn();
            if (map.LevelId != level) break;
            if (PlaceOf(map, id) is { } place)
            {
                _hand.Tap(place);
                await Drawn();
                return map.Selected == id;
            }
            if (i % 2 == 0)
            {
                Pinch(1.5f);
                continue;
            }
            var safe = Ui.Metrics.Safe;
            var from = new Vector2(safe.Position.X + 0.1f * safe.Size.X, safe.Position.Y + 0.6f * safe.Size.Y);
            _hand.Drag(from, from + new Vector2(0.25f * safe.Size.X, 0));
        }
        return false;
    }

    private async Task Map()
    {
        var seen = new HashSet<string>();
        Set("mapfree");
        ToTheSun();
        var planets = Core.World.Bodies.All.Where(b => b.Parent is null or "sun").Select(b => b.Id).ToList();
        foreach (var planet in planets)
        {
            // Each one from the beginning: that a pinch before has not moved the picture away.
            Set("mapfree");
            var map = ToTheSun();
            if (!await Choose(map, planet)) continue;
            seen.Add(planet);
            Destinations(map);
            var moons = Core.World.Bodies.All.Where(b => planet != "sun" && b.Parent == planet).Select(b => b.Id).ToList();
            if (moons.Count == 0) continue;
            if (map.LevelId == "sun" && PlaceOf(map, planet) is { } place) _hand.Tap(place);
            await Drawn();
            Good(map.LevelId == planet, $"map: a second tap on {planet} does not lead to its moons");
            if (map.LevelId != planet) continue;
            foreach (var moon in moons)
            {
                if (!await Choose(map, moon)) continue;
                seen.Add(moon);
                Destinations(map);
            }
            Press(Find(Ui.TopScreen, b => b.Kind == UiButton.Look.Crumb), $"the way back from {planet}");
            Good(map.LevelId == "sun", $"map: from the moons of {planet} the way back leads to {map.LevelId}");
        }
        var missing = Core.World.Bodies.All.Where(b => !seen.Contains(b.Id)).Select(b => b.Id).ToArray();
        Good(missing.Length == 0, "not reached on the map: " + string.Join(' ', missing));
        Good(_destinations > 25, $"only {_destinations} destinations were there");
        _destinations = 0;
        await Course();
    }

    private int _destinations;

    /// <summary>Everywhere the chosen body can be travelled to.</summary>
    private void Destinations(SystemMap map)
    {
        var panel = Hand.All<MapPanel>(Ui.TopScreen!)[0];
        var (body, count) = (map.Selected, map.Info.Destinations.Count);
        for (var i = 0; i < count; i++)
        {
            var place = map.Info.Destinations[i];
            var blocks = Hand.All<DestinationsBlock>(panel);
            if (blocks.Count != 1 || blocks[0].Buttons.Count != count)
            {
                Good(false, $"{body}: the panel shows other destinations than there are");
                return;
            }
            Press(blocks[0].Buttons[i], $"{body}: the destination {place.Name}");
            Good(map.Info.Place == place.Id && map.Selected == body, $"{body}: a tap on {place.Name} chooses {map.Info.Place} of {map.Selected}");
            _destinations++;
        }
    }

    private SystemMap ToTheSun()
    {
        var map = ((MapScreen)Ui.TopScreen!).Map;
        if (map.LevelId != "sun") Press(Find(Ui.TopScreen, b => b.Kind == UiButton.Look.Crumb), "the way back to the solar system");
        _bench.Frames(20);
        Good(map.LevelId == "sun", $"the way back leads to {map.LevelId}");
        return map;
    }

    /// <summary>The button sets the course to the destination that was chosen last.</summary>
    private async Task Course()
    {
        Set("mapfree");
        TravelTarget? travel = null;
        G.Events.On<TravelTarget>("travel", t => travel = t);
        var map = ToTheSun();
        Good(await Choose(map, "mars"), "Mars cannot be chosen");
        var panel = Hand.All<MapPanel>(Ui.TopScreen!)[0];
        Destinations(map);
        var last = map.Info.Destinations[^1];
        Press(Find(panel, b => b.Kind == UiButton.Look.Go), "the button that sets the course");
        Good(map.Info.Open && travel is { Body: "mars" } && travel.Place == last.Id && !Ui.MenuOpen, $"the course leads to {travel} ({map.Info.Advice})");
    }

    // ---------- Logbook, photo mode ----------

    private void Log()
    {
        Set("log");
        var screen = (LogScreen)Ui.TopScreen!;
        foreach (var tab in LogPages.Tabs)
        {
            Press(Find(screen, b => b.Label == LogPages.TabName(tab)), $"logbook, {LogPages.TabName(tab)}");
            Good(screen.Tab == tab, $"the finger leads to {screen.Tab} instead of {tab}");
            foreach (var id in screen.Items.Select(i => i.Id).ToList())
            {
                if (!UiBench.Shown(screen.EntryOf(id))) Leave($"logbook, page before {id}");
                if (!Press(screen.EntryOf(id), $"logbook, {id}")) continue;
                Good(screen.CurrentId == id && screen.Open is not null, $"logbook: {id} has no page");
                if (screen.Open is { } page && Hand.All<ScrollArea>(page) is [{ Range: > 1 } area, ..]) ToTheEnd(area, id);
                if (tab != LogTab.Radio) continue;
                Press(Find(screen.Open, b => b.Kind == UiButton.Look.Play), $"{id}: the recording");
                Good(Find(screen.Open, b => b.Checked && b.Kind == UiButton.Look.Play) is not null, $"{id}: a tap does not play a recording");
            }
            if (Find(screen, b => b.Label == LogPages.TabName(LogTab.Places)) is null) Leave("logbook, last page");
        }
        GoOut("the logbook");
    }

    private void Photo()
    {
        Set("photo");
        var sliders = Hand.All<Slider>(Ui.TopScreen!);
        Good(sliders.Count == 3, $"photo mode: {sliders.Count} sliders");
        foreach (var slider in sliders)
        {
            var before = (G.View.Fov, G.Pipeline.ExposureBias, G.View.Quat);
            var box = slider.GetGlobalRect();
            Good(Ui.Metrics.Safe.Grow(1).Encloses(box), $"photo mode: a slider at {box} lies outside of the safe area");
            var from = new Vector2(box.GetCenter().X, box.GetCenter().Y);
            _hand.Drag(from, from + new Vector2(0.3f * box.Size.X, 0));
            _bench.Frames(20);
            Good(before != (G.View.Fov, G.Pipeline.ExposureBias, G.View.Quat), "photo mode: a slider changes nothing");
        }
        var view = G.View.Pos;
        var safe = Ui.Metrics.Safe;
        var middle = safe.Position + new Vector2(0.5f, 0.4f) * safe.Size;
        _hand.Drag(middle, middle + new Vector2(0.2f * safe.Size.X, 0));
        _bench.Frames(20);
        Good((G.View.Pos - view).Length > 1, "photo mode: a finger does not turn the view");
        Good(Find(Ui.TopScreen, b => b.Kind == UiButton.Look.Go) is { } save && safe.Grow(1).Encloses(save.GetGlobalRect()), "photo mode: \"save picture\" cannot be reached");
        var bar = Hand.All<PhotoBar>(Ui.TopScreen!);
        Good(bar.Count == 1, "photo mode: no bar");
        // A tap on the picture takes the bar away and brings it back.
        _hand.Tap(middle);
        _bench.Frames(20);
        Good(bar.Count == 1 && !UiBench.Shown(bar[0]), "photo mode: the bar cannot be hidden");
        _hand.Tap(middle);
        _bench.Frames(20);
        Good(bar.Count == 1 && UiBench.Shown(bar[0]), "photo mode: the bar does not come back");
        Press(Labelled(Loc.L("Beenden", "Close")) ?? Find(Ui.TopScreen, b => b.Kind == UiButton.Look.Back), "photo mode: the way out");
        Good(!Ui.MenuOpen, "there is no way out of the photo mode");
    }

    private void Rest()
    {
        foreach (var index in (int[])[0, 1])
        {
            Set("choice");
            string? chosen = null;
            G.Events.On<IdEvent>("choice", e => chosen = e.Id);
            var answers = Hand.All<UiButton>(Ui.TopScreen!);
            Press(answers[index], $"the answer {answers[index].Label}");
            Good(chosen == (index == 0 ? "answer" : "listen") && !Ui.MenuOpen, $"a tap on {answers[index].Label} chooses {chosen}");
        }
        Set("credits");
        Good(!((RollScreen)Ui.TopScreen!).Hinting, "the hint stays while the long lines run through its place");
        Leave("credits");
        Good(!Ui.MenuOpen, "the way back does not end the credits");
        Set("end");
        if (Ui.TopScreen is Shell)
        {
            Press(Menu.EntryOf("menu"), "last page: main menu");
            Good(Lab.Asked.SequenceEqual(["save", "leave"]), "the last page does not lead to the main menu: " + string.Join(' ', Lab.Asked));
        }
        else
        {
            Good(false, "there is no last page");
        }
    }

    // ---------- Crew ----------

    /// <summary>The keyboard of the phone sends keys with letters.</summary>
    private void Type(string text)
    {
        foreach (var c in text)
        {
            foreach (var down in (bool[])[true, false]) Lab.Send(new InputEventKey { Unicode = c, Pressed = down });
            _bench.Frames(1);
        }
    }

    private void Write(int field, string text)
    {
        var fields = Hand.All<TextField>(Menu.Open!);
        if (field >= fields.Count)
        {
            Good(false, $"there is no field number {field + 1} to write in");
            return;
        }
        Press(fields[field], $"the field for {text}");
        Type(text);
        Good(fields[field].Input.Text == text, $"instead of {text} the field says {fields[field].Input.Text}");
    }

    private Control? Lock => Hand.All<ToggleButton>(Ui.TopScreen!).Find(b => b.Label == CrewTexts.Lock);

    private bool InLobby(string who)
    {
        _bench.Frames(60);
        Good(Ui.TopScreen is LobbyScreen, $"{who}: not in the lobby but {Ui.TopScreen?.GetType().Name}; {Ui.Boarding.Notice.Say}");
        return Ui.TopScreen is LobbyScreen;
    }

    private void Lobby()
    {
        Set("togetherhub");
        Press(Menu.EntryOf("crew"), "crew");
        Write(0, "Jo");
        Press(Labelled(Loc.L("Schiff bereitstellen", "Open a ship")), "open a ship");
        if (!InLobby("opening")) return;
        Lab.JoinLobby();
        _bench.Frames(60);
        var cards = Hand.All<CardButton>(Ui.TopScreen!);
        foreach (var card in cards)
        {
            if (G.Crew!.My.Who == Who.Mika) Press(card, "a card");
            _bench.Frames(20);
        }
        Good(cards.Count > 0 && G.Crew!.My is { Picked: true } && G.Crew.My.Who != Who.Mika, "no other card can be chosen");
        var before = G.Crew!.Lobby.Locked;
        Press(Lock, "the lock of the ship");
        _bench.Frames(20);
        Good(G.Crew.Lobby.Locked != before, "the ship cannot be locked");
        Lab.ReadyAll();
        _bench.Frames(60);
        Press(Labelled(((LobbyScreen)Ui.TopScreen!).Model.Go.Label), "cast off");
        _bench.Frames(150);
        Good(G.Mode == "flight" && !Ui.MenuOpen, $"after casting off: mode {G.Mode}, menu open {Ui.MenuOpen}");
    }

    private void Join()
    {
        Set("togetherfriend");
        if (Menu.Open is null) Press(Menu.EntryOf("crew"), "crew");
        // The name is there already.
        Write(1, "KRMRN");
        Press(Labelled(Loc.L("An Bord gehen", "Go aboard")), "go aboard");
        if (!InLobby("joining")) return;
        foreach (var card in Hand.All<CardButton>(Ui.TopScreen!))
        {
            if (!G.Crew!.My.Picked) Press(card, "a free card");
            _bench.Frames(20);
        }
        Press(Labelled(Loc.L("Bereit", "Ready")), "ready");
        _bench.Frames(20);
        Good(G.Crew!.My is { Picked: true, Ready: true }, "a friend cannot take a card and be ready");
        Leave("the lobby");
        _bench.Frames(5);
        if (Ui.TopScreen is Shell { Open: { } question }) Press(Hand.All<UiButton>(question)[0], "leave the ship: yes");
        _bench.Frames(20);
        Good(G.Crew is null || Ui.TopScreen is not LobbyScreen || Lab.Asked.Contains("leave"), "the lobby cannot be left");
    }

    private void UnderWay()
    {
        Set("crewpage");
        var locked = G.Crew!.Lobby.Locked;
        Press(Lock, "the lock under way");
        _bench.Frames(20);
        Good(G.Crew.Lobby.Locked != locked, "the ship cannot be locked under way");
        Leave("the page of the crew");
        Good(Ui.TopScreen is Shell { Open: null }, "the way back does not lead to the entries");
        Set("crewhud");
        Touch("phrase");
        Good(Controls.CallsOpen, "the calls do not open");
    }

    // ---------- A game in the real session ----------

    private GameSession _session = null!;
    private int _quits, _leaves;

    private async Task Journey()
    {
        _where = "real session, 1280 × 720";
        Loc.Lang = Lang.De;
        // Without a display the window has 64 × 64 pixels.
        var window = Root.GetWindow();
        var before = window.Size;
        window.Size = new Vector2I(1280, 720);
        var storage = new MemoryStorage();
        try
        {
            await Open(storage);
            await TapEntry("new");
            await Wait(() => Radio is not null || _session.G.Mode != "menu", "a new game", 90);
            await Wait(() => _session.Story.Running && _session.Ui.Touch.Playing && Shown("pause") is not null, "the first controls", 180);
            Good(storage.Get(SaveGame.Key) is null || SaveGame.Load(storage) is not null, "the game is stored in a way nobody can read");
            await Hold("pause");
            await Wait(() => _session.Ui.TopScreen is Shell, "the pause menu", 5);
            await TapEntry("menu");
            if (_session.Ui.TopScreen is Shell { Open: { } question })
            {
                await Tap(Hand.All<UiButton>(question)[0]);
            }
            await Wait(() => _leaves == 1, "back to the main menu", 5);
            Good(storage.Get(SaveGame.Key) is not null, "leaving the game has not saved it");
            await Shut();

            await Open(storage);
            await TapEntry("continue");
            await Wait(() => _session.Story.Running && _session.Ui.Touch.Playing, "the saved game", 180);
            Good(_session.Story.Step == "m0", $"the saved game goes on at {_session.Story.Step}");
            GD.Print($"info a game was started, saved and continued at {_session.Story.Step}/{_session.Story.Stage?.Id}");
            await Shut();
        }
        catch (TimeoutException e)
        {
            Good(false, $"it does not get further than: {e.Message}");
            await Shut();
        }
        window.Size = before;
    }

    private string? Radio => _session.Ui.State.Spoken;

    private async Task Open(IStorage storage)
    {
        _leaves = 0;
        _session = new GameSession { Name = "Session", Storage = storage, Seed = 1, Manual = true, Phone = true, NewPhone = true, Unseen = () => false, Leave = () => _leaves++, Quit = () => _quits++ };
        Root.AddChild(_session);
        _session.Ui.Shape = size => ScreenShape.Bench(size.X, size.Y, 320, Cutout.Left);
        await Wait(() => _session.Loaded, "loading", 90);
        _session.Ui.OpenMainMenu();
        await Frames(10);
    }

    private async Task Shut()
    {
        foreach (var failure in _session.Failures) Fail(failure);
        _session.QueueFree();
        await NextFrame(2);
    }

    private async Task Frames(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await NextFrame();
            if (_session.Loaded) _session.Frame(1 / 30.0);
            else _session.Step(1 / 30.0);
        }
    }

    private async Task Wait(Func<bool> done, string what, double seconds)
    {
        var end = Time.GetTicksMsec() + seconds * 1000;
        while (!done())
        {
            if (Time.GetTicksMsec() > end) throw new TimeoutException(what);
            await Frames(1);
        }
    }

    /// <summary>The engine makes the mouse for the menus out of it by itself.</summary>
    private async Task Tap(Vector2 at)
    {
        foreach (var down in (bool[])[true, false])
        {
            Input.ParseInputEvent(new InputEventScreenTouch { Index = 0, Position = at, Pressed = down });
            await Frames(3);
        }
    }

    private Task Tap(Control on)
    {
        Good(UiBench.Shown(on) && _session.Ui.Metrics.Safe.Grow(1).Encloses(on.GetGlobalRect()), $"{on} at {on.GetGlobalRect()} cannot be seen completely");
        return Tap(Hand.Middle(on));
    }

    private Task TapEntry(string id)
    {
        if (_session.Ui.TopScreen is not Shell menu) throw new TimeoutException($"the menu with {id}");
        return Tap(menu.EntryOf(id));
    }

    private TouchPlace? Shown(string action) => _session.Ui.Touch.Find(action) is { Enabled: true, InDrawer: false } place ? place : null;

    private Task Hold(string action)
    {
        if (Shown(action) is not { } place) throw new TimeoutException($"the control {action}");
        return Tap(new Vector2((float)place.Zone.MiddleX, (float)place.Zone.MiddleY));
    }
}
