using System.Text.Json;
using Echolot.Core;
using Echolot.Core.Game;
using Echolot.Core.Maths;
using Echolot.Core.Story;
using Echolot.Core.Ui;
using Echolot.Core.World;
using Echolot.Game.Render;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Dev;

/// <summary>
/// The displays of the cockpit and the helmet, on a computer without a graphics card: "board…" shows all six pages side by side,
/// "cabin…" lays them over the displays in a recorded picture of the cockpit with the interface above it, "helmet…" has a recorded
/// picture from the surface as the background.
/// </summary>
/// <remarks>
/// … --displays integrated cabinflight boardflight      without --displays everything is as in the classic version
/// … --fov 50                                           the recorded picture is only enlarged or made smaller, black around it
/// These states are not among the others when no names are given.
/// </remarks>
public partial class HudLab
{
    private static readonly string[] Situations = ["flight", "landing", "cruise", "ice", "warn", "long", "talk", "test"];

    private static readonly string[] DisplayStates = [.. Situations.Select(s => "cabin" + s), .. Situations.Select(s => "board" + s), "helmetbright", "helmetdark"];

    /// <summary>"classic" or "integrated"; the states of old belong to the classic displays.</summary>
    internal string Displays { get; set; } = "classic";
    /// <summary>Field of view in degrees; 0 = as in the settings.</summary>
    internal double Fov { get; set; }

    private double _power = 1;
    private CockpitPanel? _panel;

    /// <summary>Recorded picture behind the interface.</summary>
    private sealed partial class Photo : Control
    {
        private readonly Texture2D _picture;
        /// <summary>Size against the recording, because of another field of view.</summary>
        private readonly float _k;

        public Photo(string name, double fov)
        {
            var image = Image.LoadFromFile(Goldens($"shots/{name}.webp"));
            image.GenerateMipmaps();
            _picture = ImageTexture.CreateFromImage(image);
            _k = (float)(Math.Tan(31 * Math.PI / 180) / Math.Tan(fov * Math.PI / 360));
            TextureFilter = TextureFilterEnum.LinearWithMipmaps;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            var size = GetViewportRect().Size;
            DrawRect(new Rect2(Vector2.Zero, size), Colors.Black);
            var tall = size.Y * _k;
            var wide = tall * _picture.GetWidth() / _picture.GetHeight();
            DrawTextureRect(_picture, new Rect2((size.X - wide) / 2, (size.Y - tall) / 2, wide, tall), false);
        }
    }

    private static string Goldens(string file) => ProjectSettings.GlobalizePath("res://") + "../goldens/" + file;

    /// <summary>
    /// The six pages, each on a canvas of its own. MipPicture needs a graphics card, so the picture of every viewport is fetched
    /// and drawn by the interface.
    /// </summary>
    private sealed partial class CockpitPanel : Control
    {
        /// <summary>Order of the displays in the cabin from left to right, the receiver last.</summary>
        private static readonly int[] Order = [4, 0, 1, 3, 2, 5];
        /// <summary>Pieces of a display along each side: its picture is drawn in perspective.</summary>
        private const int Pieces = 12;
        /// <summary>The recorded displays are a little darker than their pages.</summary>
        private static readonly Color Glow = new(0.93f, 0.93f, 0.93f);

        private readonly GameCore g;
        private readonly bool _board;
        private readonly double _fov;
        private readonly Canvas2D[] _canvas = new Canvas2D[CockpitPages.Count];
        private readonly CockpitPages[] _pages = new CockpitPages[CockpitPages.Count];
        private readonly Texture2D?[] _pictures = new Texture2D?[CockpitPages.Count];
        private readonly ulong[] _prints = new ulong[CockpitPages.Count];
        private readonly ShipSystems _systems;
        private readonly ShipTelemetry _telemetry;

        public CockpitPanel(GameCore game, bool board, double fov, double power)
        {
            g = game;
            (_board, _fov) = (board, fov);
            MouseFilter = MouseFilterEnum.Ignore;
            TextureFilter = TextureFilterEnum.LinearWithMipmaps;
            for (var i = 0; i < _canvas.Length; i++)
            {
                var (width, height) = CockpitPages.Size(i);
                _canvas[i] = new Canvas2D(this, new Vector2I(width, height), "b612-mono-latin-400-normal.woff2");
                _pages[i] = new CockpitPages(_canvas[i]) { Power = power };
            }
            _systems = new ShipSystems(g);
            _telemetry = new ShipTelemetry(g, _systems);
            g.Events.On("objective", (ObjectiveChange? o) =>
            {
                foreach (var page in _pages) page.SetObjective(o?.Text ?? "", o?.Hint ?? "");
            });
            g.Events.On("say", (SayStart? said) =>
            {
                if (said is null || Lines.Find(said.Id) is not { } line) return;
                foreach (var page in _pages) page.SetRadio(line.Who == "falk" ? "FALK · DARMSTADT" : line.Who.ToUpperInvariant(), line.Text);
            });
        }

        /// <summary>One frame of the game.</summary>
        public void Step(double dt, bool listening)
        {
            _systems.Update(dt, 1, true);
            _telemetry.Update(dt, 0);
            (_telemetry.Signal, _telemetry.SignalStrength) = (listening ? Wave : null, listening ? 0.6 : 0);
            if (listening) _telemetry.SignalBearing = new Bearing(0.35, 0.1);
            foreach (var page in _pages) page.Step(dt, _telemetry);
        }

        /// <summary>Draws all pages and waits until their pictures are there.</summary>
        public async Task Take()
        {
            for (var i = 0; i < _pages.Length; i++)
            {
                _canvas[i].Begin(1);
                _pages[i].Draw(i, _telemetry);
                _prints[i] = 0;
                _canvas[i].End(ref _prints[i]);
            }
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            for (var i = 0; i < _pages.Length; i++)
            {
                var image = RenderingServer.Texture2DGet(_canvas[i].Picture);
                var (width, height) = CockpitPages.Size(i);
                image = image.GetRegion(new Rect2I(0, 0, width, height));
                image.GenerateMipmaps();
                _pictures[i] = ImageTexture.CreateFromImage(image);
            }
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (_board) DrawBoard();
            else DrawCabin();
        }

        private void DrawBoard()
        {
            var size = GetViewportRect().Size;
            DrawRect(new Rect2(Vector2.Zero, size), new Color("26282a"));
            var gap = size.Y / 60;
            var wide = Mathf.Min((size.X - 4 * gap) / 3, (size.Y - 3 * gap) / 2 * 640 / 496);
            var left = (size.X - 3 * wide - 2 * gap) / 2;
            for (var n = 0; n < Order.Length; n++)
            {
                if (_pictures[Order[n]] is not { } picture) continue;
                var tall = wide * picture.GetHeight() / picture.GetWidth();
                DrawTextureRect(picture, new Rect2(left + n % 3 * (wide + gap), gap + n / 3 * (wide * 496 / 640 + gap), wide, tall), false);
            }
        }

        private void DrawCabin()
        {
            var size = GetViewportRect().Size;
            var view = new CabinView(size.X, size.Y, _fov, default);
            Span<Vector2> points = stackalloc Vector2[4], uvs = stackalloc Vector2[4];
            for (var i = 0; i < _pictures.Length; i++)
            {
                if (_pictures[i] is not { } picture) continue;
                for (var n = 0; n < Pieces * Pieces; n++)
                {
                    for (var c = 0; c < 4; c++)
                    {
                        float u = (n % Pieces + (c is 1 or 2 ? 1 : 0)) / (float)Pieces, v = (n / Pieces + (c >= 2 ? 1 : 0)) / (float)Pieces;
                        var corners = CabinView.Corners(i);
                        var p = view.Project(corners[0].Lerp(corners[1], u).Lerp(corners[3].Lerp(corners[2], u), v));
                        (points[c], uvs[c]) = (new Vector2((float)p.X, (float)p.Y), new Vector2(u, v));
                    }
                    DrawPolygon(points, [Glow], uvs, picture);
                }
            }
        }
    }

    private void DisplayState(string state)
    {
        if (state.StartsWith("helmet", StringComparison.Ordinal))
        {
            Walking();
            _back.AddChild(new Photo(state == "helmetbright" ? "moon_2m_low_sun" : "triton_ground", 62));
            Ui.Objective(Loc.L("Geh zum Empfängerschrank", "Walk to the receiver cabinet"));
            return;
        }
        var board = state.StartsWith("board", StringComparison.Ordinal);
        var situation = state[5..];
        g.Settings.Fov = Fov > 0 ? Fov : g.Settings.Fov;
        _power = situation == "test" ? 0.5 : 1;
        var picture = situation is "landing" or "warn" ? "cockpit_moon" : "cockpit_orbit";
        g.Get<Flight>("flight")!.Cam = "cockpit";
        g.Add(new Logbook(g));
        _story = g.Add(new StorySystem(g));
        Recorded(picture);
        _panel = new CockpitPanel(g, board, g.Settings.Fov, _power);
        if (board)
        {
            var above = new CanvasLayer { Layer = 30 };
            above.AddChild(_panel);
            _back.AddChild(above);
        }
        else
        {
            _back.AddChild(new Photo(picture, g.Settings.Fov));
            _back.AddChild(_panel);
        }
        Situation(situation);
    }

    /// <summary>Ship and camera as they were when the picture was taken.</summary>
    private void Recorded(string name)
    {
        using var all = JsonDocument.Parse(System.IO.File.ReadAllBytes(Goldens("views.json")));
        var view = all.RootElement.GetProperty("views").GetProperty(name);
        JsonElement ship = view.GetProperty("ship"), camera = view.GetProperty("camera");
        g.SetRef(view.GetProperty("body").GetString()!);
        g.World.Jd = view.GetProperty("jd").GetDouble();
        g.World.Update(0);
        var s = g.Ship;
        (s.Pos, s.Quat) = (Vector(ship.GetProperty("pos")), Turn(ship.GetProperty("quat")));
        (s.Alt, s.RadarAlt, s.Fuel) = (Number("alt"), Number("radarAlt"), Number("fuel"));
        s.Gear = s.GearTarget = Number("gear");
        s.Lights = ship.GetProperty("lights").GetBoolean();
        (g.View.Pos, g.View.Quat, g.View.Fov) = (Vector(camera.GetProperty("pos")), Turn(camera.GetProperty("quat")), g.Settings.Fov);
        if (g.World.Ref.Id == "moon") (g.Terrain, g.SurfaceId) = (new Slope(), "moon");

        double Number(string key) => ship.GetProperty(key).GetDouble();
        static DVec3 Vector(JsonElement e) => new(e[0].GetDouble(), e[1].GetDouble(), e[2].GetDouble());
        static DQuat Turn(JsonElement e) => new(e[0].GetDouble(), e[1].GetDouble(), e[2].GetDouble(), e[3].GetDouble());
    }

    private void Situation(string name)
    {
        var s = g.Ship;
        var up = s.Pos.Normalized();
        var ahead = new DVec3(0, 0, -1).Rotate(s.Quat);
        string L(string de, string en) => Loc.L(de, en);
        void Goal(string text, string hint)
        {
            Ui.Objective(text, hint);
            g.Events.Emit("objective", new ObjectiveChange(text, hint));
        }
        DVec3 At(double x, double y, double z) => g.View.Pos + new DVec3(x, y, -z).Rotate(g.View.Quat);
        _story!.Nav = new TravelTarget("moon", "daedalus");
        g.Events.Emit("say", new SayStart("m0_02", "falk", 8));
        switch (name)
        {
            case "flight" or "talk" or "test":
                Goal(L("Fliege zum Mond", "Fly to the Moon"), L("M  Systemkarte öffnen, Ziel wählen. Danach T  Reiseflug.", "M  Open the system map, choose a destination. Then T  cruise."));
                Ui.Notify(L("Logbuch: Station Daedalus", "Logbook: Daedalus station"), "log");
                Ui.Notify(L("Funkspruch aus Darmstadt, Laufzeit 43 min", "Radio message from Darmstadt, delay 43 min"));
                Listen("jupiter");
                s.Vel = ahead * 7660;
                s.Speed = s.HSpeed = 7660;
                if (name != "talk") break;
                Ui.Subtitle("falk", L("Kurz die Lage. Seit elf Tagen hört unser Teleskop auf der Mondrückseite etwas, das in Jupiters Radiorauschen nicht hineingehört. Einen Rhythmus.", "Here is where we stand. For eleven days our telescope on the far side of the Moon has been hearing something that does not belong in Jupiter's radio noise. A rhythm."), 9);
                Ui.Prompt("t", L("Messen: Mond", "Scan: Moon"), new PromptOpts("R", 0.6));
                break;
            case "landing":
                Goal(L("Lande bei der Station Daedalus", "Land at Daedalus station"), L("Unter 2 m/s aufsetzen.", "Touch down below 2 m/s."));
                Ui.Subtitle("lot", L("Fahrwerk nicht vergessen. Unter zwei Metern pro Sekunde aufsetzen, dann bleiben wir Freunde.", "Don't forget the gear. Touch down below two metres per second and we stay friends."), 8);
                Ui.Prompt("b", L("B  Landeautomatik", "B  Autoland"));
                s.Vel = up * -1.6 + ahead * 2.1;
                (s.Speed, s.HSpeed, s.VSpeed, s.ThrLift) = (2.6, 2.1, -1.6, 0.4);
                Mark("goal", At(14, -9, 160), L("Station Daedalus", "Daedalus station"), "goal");
                break;
            case "warn":
                Goal(L("Lande bei der Station Daedalus", "Land at Daedalus station"), L("Unter 2 m/s aufsetzen.", "Touch down below 2 m/s."));
                s.Vel = up * -31 + ahead * 12;
                (s.Speed, s.HSpeed, s.VSpeed, s.Fuel, s.Gear, s.GearTarget) = (33, 12, -31, 0.17, 0, 0);
                s.Warnings.AddRange(["TREIBSTOFF", "SINKRATE", "FAHRWERK", "AUSSENDRUCK"]);
                Ui.Notify(L("Harter Aufprall droht", "Hard impact ahead"), "warn");
                break;
            case "cruise":
                if (!g.Get<Cruise>("cruise")!.Start(new TravelTarget("jupiter"))) GD.PushError("cruise did not start");
                g.Get<Flight>("flight")!.Cam = "cockpit";
                Ui.Subtitle("lot", L("Kurs liegt an. Zeitraffer läuft.", "Course is set. Time-lapse running."), 40);
                for (var i = 0; i < 500; i++) g.Step(1 / 30.0);
                // The story, which has not begun here, would have taken it away.
                Goal(L("Fliege zum Jupiter", "Fly to Jupiter"), L("Leertaste halten: Zeit läuft schneller.", "Hold the space bar: time runs faster."));
                break;
            case "ice":
                g.Add(new Sampler(At(0, 0, 160), At(-9, 7, 150)));
                Goal(L("Sammle eine Probe im Eis", "Collect a sample in the ice"), L("R  auf das Eis halten   ·   T  Automatik zielt", "R  hold on the ice   ·   T  autopilot aims"));
                Ui.Subtitle("lot", L("Es werden weniger. Gleich sind wir durch.", "There are fewer of them now. We're nearly through."), 9);
                break;
            case "long":
                Goal(L("Setze den Empfänger zwischen den Spalten von Conamara Chaos auf festes Eis", "Set up the receiver on firm ice between the crevasses of Conamara Chaos"),
                    L("Lande neben der Markierung, steige aus und trage den Empfänger mit F  zum Rand der großen Spalte. Achte auf den Sauerstoff und kehre um, bevor er unter ein Viertel fällt.",
                        "Land beside the marker, climb out and carry the receiver with F  to the edge of the large crevasse. Watch your oxygen and turn back before it drops below a quarter."));
                Ui.Notify(L("Logbuch: Conamara Chaos, das zerbrochene Eis", "Logbook: Conamara Chaos, the broken ice"), "log");
                break;
        }
    }
}
