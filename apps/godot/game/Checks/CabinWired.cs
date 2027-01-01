using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Ui;
using Echolot.Game.Entities;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// In the real session: the interface hands its news to the displays of the ship, in a scene without an interface as well, and
/// leaning in is only seen by the picture. Displays that do not get the news leave everything over the picture. Runs without a
/// graphics card.
/// </summary>
public sealed class CabinWired : Check
{
    private const double Dt = 1 / 60.0;
    private GameSession _session = null!;

    private GameUi Ui => _session.Ui;
    private GameCore G => _session.G;

    protected override async Task Run()
    {
        // Without a display the window has 64 × 64 pixels, and nobody could read anything there.
        var window = Root.GetWindow();
        var before = window.Size;
        window.Size = new Vector2I(1280, 720);
        _session = new GameSession { Name = "Session", Storage = new MemoryStorage(), Seed = 1, Manual = true, Leave = () => { }, Quit = () => { } };
        Root.AddChild(_session);
        var end = Time.GetTicksMsec() + 120000;
        while (!_session.Loaded && Time.GetTicksMsec() < end) await Frames(1);
        if (!_session.Loaded)
        {
            Fail("the session does not load");
            return;
        }
        var cockpit = G.Get<ShipView>("shipView")!.Cockpit;
        var flight = G.Get<Flight>("flight")!;
        G.Settings.Displays = "integrated";
        G.Pipeline.Fade = 1;
        G.SetRef("earth");
        G.SetMode("flight");
        flight.Place(new DVec3(-0.96, 0.14, 0.24), 412000);
        flight.Cam = "cockpit";
        await Frames(30);

        Expect(cockpit.News == Ui.News, "the cockpit does not get the news of the interface");
        Expect(cockpit.Screens.Shown == Ui.News, "the displays do not show the news of the interface");
        Expect(Ui.Places.Of(HudItem.Objective) == HudPlace.Display, "the objective does not stand on its display");
        await Told("Fliege zum Mond", "with the interface");
        Expect(Ui.News.OnGlass(HudItem.Objective), "a new objective is not over the picture");
        Ui.State.HudOn = false;
        await Told("Lande bei der Station Daedalus", "in a scene without the interface");
        Ui.State.HudOn = true;

        // Leaning in
        G.Input.Virtual["lean"] = 1;
        await Frames(40);
        Expect(Ui.LeanIn.Amount == 1 && G.Drawn.Pos.DistanceTo(G.View.Pos) > 0.1, "leaning in does not move the picture");
        Expect(G.View.Fov == G.Settings.Fov, "the game sees the camera of the picture");
        G.Input.Virtual.Clear();
        await Frames(40);
        Expect(G.Drawn == G.View, "the camera does not come back");

        // Whatever breaks the way of the news: flat, not lost.
        cockpit.News = null;
        await Frames(3);
        foreach (var item in (HudItem[])[HudItem.Objective, HudItem.Notes, HudItem.Warnings, HudItem.Listener])
            Expect(Ui.Places.Of(item) == HudPlace.Flat, $"{item} is lost when the displays do not get the news");
        foreach (var failure in _session.Failures) Fail(failure);
        _session.QueueFree();
        window.Size = before;
        await NextFrame(2);
    }

    private async Task Told(string objective, string when)
    {
        var version = Ui.News.Version(CabinNews.Mission);
        Ui.State.Objective(objective, "");
        await Frames(3);
        Expect(Ui.News.Objective == objective && Ui.News.Version(CabinNews.Mission) > version, $"{when}: the display is not told of a new objective");
    }

    private async Task Frames(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _session.Step(Dt);
            await NextFrame();
        }
    }
}
