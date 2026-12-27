using Echolot.Core;
using Echolot.Core.Audio;
using Echolot.Core.Crew;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// The life of an app on a phone, with the notifications Android sends to a real session: first start, away in the middle of a line
/// and back hours later, the back gesture on every level, and the same with a crew. After "away" no frame may be needed for anything.
/// </summary>
public sealed class AppLife : CrewCheck
{
    private MemoryStorage _storage = new();
    private GameSession _session = null!;
    private int _quits;

    private GameUi Ui => _session.Ui;
    private Shell? Menu => Ui.TopScreen as Shell;
    private IAudioEngine Audio => g.Get<Sound>("sound")!.Engine;

    protected override async Task Run()
    {
        await Open();
        FirstStart();
        await MainMenu();
        await Alone();
        BackGesture();
        await Close();
        await WhileLoading();
        await WithACrew();
        await Close();
    }

    private async Task Open(bool load = true)
    {
        _session = new GameSession { Name = "Session", Storage = _storage, Seed = 1, Manual = true, Phone = true, Unseen = () => false, Leave = () => { }, Quit = () => _quits++ };
        Root.AddChild(_session);
        g = _session.G;
        if (!load) return;
        await Loaded();
    }

    private async Task Loaded()
    {
        await Until(() => _session.Loaded, "loading", 60);
        Ui.OpenMainMenu();
        await Frames(5);
    }

    private async Task Close()
    {
        foreach (var failure in _session.Failures) Fail(failure);
        _session.QueueFree();
        await NextFrame(2);
    }

    /// <summary>Frames as the engine gives them, with the time that has passed since the last one.</summary>
    private async Task Frames(int count, double delta = Dt)
    {
        for (var i = 0; i < count; i++)
        {
            await Root.ToSignal(Root.GetTree(), SceneTree.SignalName.ProcessFrame);
            if (_session.Loaded) _session.Frame(delta);
            else _session.Step(delta);
        }
    }

    private async Task Until(Func<bool> done, string what, double seconds)
    {
        var end = Time.GetTicksMsec() + seconds * 1000;
        while (!done())
        {
            if (Time.GetTicksMsec() > end) throw new TimeoutException(what);
            await Frames(1);
        }
    }

    // ---------- What Android does ----------

    private static void Tell(params long[] notifications)
    {
        foreach (var what in notifications) ((SceneTree)Engine.GetMainLoop()).Root.PropagateNotification((int)what);
    }

    /// <summary>In this order they come from the engine (Godot.kt, onPause and onResume).</summary>
    private static void PutAway() => Tell(Node.NotificationWMWindowFocusOut, Node.NotificationApplicationFocusOut, Node.NotificationApplicationPaused);
    private static void TakeOut() => Tell(Node.NotificationApplicationResumed, Node.NotificationWMWindowFocusIn, Node.NotificationApplicationFocusIn);
    private static void GoBack() => Tell(Node.NotificationWMGoBackRequest);

    private static void Finger(int index, Vector2 at, bool down) => Input.ParseInputEvent(new InputEventScreenTouch { Index = index, Position = at, Pressed = down });

    // ---------- Alone ----------

    private void FirstStart()
    {
        Expect(g.Settings is { Quality: "niedrig", DynamicRes: true }, $"a phone begins with quality {g.Settings.Quality}, dynamic resolution {g.Settings.DynamicRes}");
        Expect(g.Input.OnTouch, "a phone does not begin with touch");
    }

    private async Task MainMenu()
    {
        PutAway();
        Expect(_storage.Get(SaveGame.Key) is null, "the main menu saves a game");
        Expect(!Audio.Running, "the main menu is heard in the background");
        await Frames(5);
        TakeOut();
        await Frames(5);
        Expect(Audio.Running && Menu is { Open: null }, "the main menu does not come back as it was");
        GoBack();
        Expect(_quits == 0 && Menu is { Open: not null }, "the back gesture does not ask before leaving the game");
        await Frames(3);
        GoBack();
        Expect(_quits == 0 && Menu is { Open: null }, "the back gesture does not close the question");
        Menu!.Choose("settings");
        await Frames(3);
        GoBack();
        Expect(_quits == 0 && Menu is { Open: null }, "the back gesture does not close a page of the main menu");
        GoBack();
        await Frames(2);
        Press(Key.Enter);
        await Frames(2);
        Expect(_quits == 1, "whoever says yes does not get out");
    }

    private static void Press(Key key)
    {
        foreach (var down in (bool[])[true, false]) Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = down });
    }

    private async Task Alone()
    {
        GoBack(); // closes the question
        Menu!.Choose("new");
        await Until(() => g.Mode == "flight" && Audio.IsVoicePlaying, "the first line", 180);
        _storage.Remove(SaveGame.Key);
        Finger(0, new Vector2(200, 500), true);
        Finger(1, new Vector2(900, 500), true);
        await Frames(2);
        g.Input.Touch.Hold("forward", 1);
        Expect(g.Input.Touch.Fingers == 2 && g.Input.Held("forward") > 0, "two fingers do not arrive");

        PutAway();
        Expect(_storage.Get(SaveGame.Key) is not null, "not saved before the game is out of sight");
        Expect(!Audio.Running, "the game is heard in the background");
        Expect(g.Input.Touch.Fingers == 0 && g.Input.Held("forward") == 0, "a finger stays on the glass");
        Expect(Menu is not null, "no pause menu behind the scenes");
        var (time, sound, jd) = (g.Time, Audio.Now, g.World.Jd);
        await Frames(15); // some still come until the picture is taken away
        Expect(g.Time == time && Audio.Now == sound && !Audio.Running, "the game goes on in the background");

        TakeOut();
        await Frames(1, 3 * 3600);
        Expect(Menu is not null && g.Paused, "back from the background the game is not paused");
        Expect(Audio.Running && !Audio.IsVoicePlaying, "the sound does not come back, or the voice goes on in the pause");
        Expect(g.Time == time && g.World.Jd == jd, $"time has jumped by {g.Time - time} s");
        GoBack();
        await Frames(1, 3 * 3600);
        Expect(!Ui.MenuOpen && !g.Paused, "the game does not go on");
        Expect(g.Time - time is > 0 and <= 0.25, $"time has jumped by {g.Time - time} s after the pause");
        await Frames(15);
        Expect(Audio.IsVoicePlaying, "the line does not go on");
    }

    private void BackGesture()
    {
        GoBack();
        Expect(Menu is { Open: null } && Ui.MenuOpen, "the back gesture does not open the pause menu");
        Menu!.Choose("settings");
        GoBack();
        Expect(Menu is { Open: null }, "the back gesture does not close a page, or closes the whole menu");
        GoBack();
        Expect(!Ui.MenuOpen, "the back gesture does not close the pause menu");
        foreach (var (open, what) in new (Action, string)[] { (Ui.OpenMap, "the map"), (() => Ui.OpenLog(), "the logbook"), (Ui.OpenPhoto, "the photo mode") })
        {
            open();
            Expect(Ui.MenuOpen, $"{what} does not open");
            for (var i = 0; i < 3 && Ui.MenuOpen; i++) GoBack();
            Expect(!Ui.MenuOpen, $"the back gesture does not close {what}");
        }
        Expect(_quits == 1, "the back gesture has ended the game");
    }

    /// <summary>Whoever leaves while the game loads finds it loading.</summary>
    private async Task WhileLoading()
    {
        _storage = new MemoryStorage();
        await Open(load: false);
        PutAway();
        GoBack();
        TakeOut();
        await Loaded();
        Expect(_storage.Get(SaveGame.Key) is null && Menu is not null && Audio.Running, "leaving while loading has done harm");
    }

    // ---------- With a crew ----------

    private async Task WithACrew()
    {
        Ui.PopAll();
        await Meet();
        Expect(g.Crew!.Host, "the phone does not lead");
        for (var i = 0; i < 60; i++) Both();
        PutAway();
        Expect(!Audio.Running && Menu is not null, "with a crew the game is heard in the background, or no menu waits");
        var frames = 0;
        while (!_friend.Crew!.Host && frames++ < 150) FriendSteps();
        GD.Print($"info the friend leads after {frames * Dt:0.0} s");
        Expect(_friend.Crew.Host, "nobody takes over the ship");
        for (var i = 0; i < 600; i++) FriendSteps();
        await NextFrame();

        TakeOut();
        _session.Frame(20);
        for (var i = 0; i < 300; i++) Both();
        await NextFrame();
        Expect(Audio.Running && Menu is not null && !g.Paused, "back with the crew: sound and menu");
        Expect(_friend.Crew.Host && !g.Crew.Host, "two lead, or the wrong one");
        Expect(g.Crew.Active.Count == 2 && _friend.Crew.Active.Count == 2, $"{g.Crew.Active.Count} and {_friend.Crew.Active.Count} aboard");
        Expect(!_friend.Crew.Members.First(m => !m.Me).Hidden, "the phone still counts as away");
    }

    private void Both()
    {
        FriendSteps();
        TaskQueue.Current = g.Tasks;
        _session.Frame(Dt);
    }
}
