using System.Text.Json;
using Echolot.Core;
using Echolot.Core.Crew;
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
/// "cabin…" lays them over the displays in a recorded picture of the cockpit with the interface above it, "helmet…" is in
/// HudLab.Helmet.cs.
/// </summary>
/// <remarks>
/// … --displays integrated cabinflight boardflight      without --displays everything is as in the classic version
/// … --fov 50                                           the recorded picture is only enlarged or made smaller, black around it
/// "fresh" and "manyfresh" (several notes at once) are taken while everything is new, "lean" with the key for
/// leaning in held: the recorded picture behind the displays is then only moved and enlarged, which is right for the row of the displays
/// and wrong for what is nearer or farther away. "place" has the words of setting up a post. The integrated displays run for some
/// seconds before the picture, until nothing is new any more.
/// What is said and asked on the windscreen: "asking" with two long lines and three prompts, "bright" the same in front of sunlit ice, "allfresh" with everything
/// at once, "beam" while the beam works, "aside" and "deep" with the head turned away from the windscreen, "down" and "right" with the dashboard or the receiver in the way, "film" with black bars,
/// "scene" without the displays, "title" with the name of a chapter, "crowdedfresh" with more than there is room for, "leanasking" while leaning in.
/// "cabincrew" is the pilot of a crew, "cabinmate" one on a folding seat: from there the recorded picture is only moved and wrong for everything but the displays.
/// These states are not among the others when no names are given.
/// </remarks>
public partial class HudLab
{
    private static readonly string[] Situations = ["flight", "landing", "cruise", "ice", "warn", "long", "talk", "test", "fresh", "lean", "place", "quiet", "manyfresh", "asking", "bright", "allfresh", "beam", "aside", "down", "deep", "right", "film", "scene", "title", "crowdedfresh", "longfresh", "leanasking"];

    /// <summary>In the cockpit with a crew.</summary>
    private static readonly string[] CrewCabins = ["cabincrew", "cabinmate"];

    private static readonly string[] DisplayStates = [.. Situations.Select(s => "cabin" + s), .. Situations.Select(s => "board" + s), .. HelmetStates, .. CrewCabins];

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
        /// <summary>Camera that has moved away from where the picture was taken.</summary>
        private readonly Func<(DVec3 Offset, DQuat Turn, double Fov)?> _lean;

        public Photo(string name, double fov, Func<(DVec3, DQuat, double)?>? lean = null)
        {
            _lean = lean ?? (() => null);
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
            var place = new Rect2((size.X - wide) / 2, (size.Y - tall) / 2, wide, tall);
            if (_lean() is { Offset.Length: < 1e-6 } turned)
            {
                DrawTurned(size, turned.Turn, tall);
                return;
            }
            if (_lean() is { } lean)
            {
                // As if everything lay in the plane of the displays.
                var before = new CabinView(size.X, size.Y, 2 * Math.Atan(Math.Tan(31 * Math.PI / 180) / _k) * 180 / Math.PI, default);
                var (from, to) = (Row(p => before.Project(p)), Row(p => Seen(p, size, lean)));
                var k = to.Size / from.Size;
                place = new Rect2(to.Position + (place.Position - from.Position) * k, place.Size * k);
            }
            DrawTextureRect(_picture, place, false);
        }

        /// <summary>From the same place in another direction the picture is right, except for what it does not reach.</summary>
        private void DrawTurned(Vector2 size, in DQuat turn, float tall)
        {
            const int Wide = 48, High = 27;
            var way = turn.Inverse() * CabinCamera.Rest;
            var scale = tall / 2 / Math.Tan(31 * Math.PI / 180);
            double half = Math.Tan(31 * Math.PI / 180), side = half * _picture.GetWidth() / _picture.GetHeight();
            Span<Vector2> points = stackalloc Vector2[4], uvs = stackalloc Vector2[4];
            for (var n = 0; n < Wide * High; n++)
            {
                var seen = true;
                for (var c = 0; c < 4 && seen; c++)
                {
                    float u = (n % Wide + (c is 1 or 2 ? 1 : 0)) / (float)Wide, v = (n / Wide + (c >= 2 ? 1 : 0)) / (float)High;
                    var p = new DVec3((2 * u - 1) * side, (1 - 2 * v) * half, -1).Rotate(way);
                    seen = p.Z < -0.1;
                    (points[c], uvs[c]) = (new Vector2((float)(size.X / 2 - p.X / p.Z * scale), (float)(size.Y / 2 + p.Y / p.Z * scale)), new Vector2(u, v));
                }
                if (seen) DrawPolygon(points, [Colors.White], uvs, _picture);
            }
        }

        private static Rect2 Row(Func<DVec3, DVec3> project)
        {
            var box = new Rect2();
            for (var i = 0; i < 5; i++)
            {
                foreach (var corner in CabinView.Corners(i))
                {
                    var p = project(corner);
                    var at = new Vector2((float)p.X, (float)p.Y);
                    box = box.HasArea() || box.Position != default ? box.Expand(at) : new Rect2(at, Vector2.Zero);
                }
            }
            return box;
        }
    }

    /// <summary>Sunlit ice up to the horizon in the middle window: the brightest thing that a text can stand in front of.</summary>
    private sealed partial class Ice(double fov) : Control
    {
        public override void _Draw()
        {
            var size = GetViewportRect().Size;
            var glass = new Windscreen();
            glass.See(CabinCamera.At(new CabinView(size.X, size.Y, fov, default)));
            double top = size.Y * 0.4, low = glass.Dashboard(size.X / 2);
            Vector2 At(int side, double y) => new((float)glass.Frame(side, true, y), (float)y);
            DrawPolygon([At(-1, top), At(1, top), At(1, low), At(-1, low)], [new Color("e4ebee"), new Color("e4ebee"), new Color("f4f3ee"), new Color("f4f3ee")]);
        }
    }

    /// <summary>A point of the cabin as somebody sees it who has leaned in.</summary>
    private static DVec3 Seen(in DVec3 point, Vector2 size, in (DVec3 Offset, DQuat Turn, double Fov) lean)
    {
        var p = (point - lean.Offset).Rotate(lean.Turn.Inverse());
        var k = size.Y / 2 / Math.Tan(lean.Fov * Math.PI / 360) / Math.Max(1e-3, -p.Z);
        return new DVec3(size.X / 2 + p.X * k, size.Y / 2 - p.Y * k, -p.Z);
    }

    private IPlacing? _placing;

    /// <summary>A post that is being set up, for its words on the receiver.</summary>
    private sealed class Words(string word) : IPlacing
    {
        public string Id => "lab";
        public string Kind => "antenne";
        public bool Done => false;
        public double Level => 0.4;
        public string? Word => word;
        public bool Close => true;
        public DVec3 Pos => default;
        public void Cancel() { }
    }

    private DVec3 _restPos;
    private bool _turned;

    /// <summary>How the camera stands to the ship while somebody leans in or looks elsewhere, or null.</summary>
    private (DVec3 Offset, DQuat Turn, double Fov)? Leaning()
    {
        if (_ui.LeanIn.Drawn is not { } seen) return _turned ? (default, g.Ship.Quat.Inverse() * g.View.Quat, g.View.Fov) : null;
        var back = g.Ship.Quat.Inverse();
        return ((seen.Pos - _restPos).Rotate(back), back * seen.Quat, seen.Fov);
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

        /// <summary>Contents of the integrated pages; without them the pages are the old ones.</summary>
        private readonly CabinNews _news;
        private readonly Func<(DVec3, DQuat, double)?> _lean;

        public CockpitPanel(GameCore game, bool board, double fov, double power, CabinNews news, Func<(DVec3, DQuat, double)?> lean)
        {
            g = game;
            (_board, _fov, _news, _lean) = (board, fov, news, lean);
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
                foreach (var page in _pages) page.SetRadio(CabinNews.Speaker(line.Who), line.Text);
            });
        }

        /// <summary>One frame of the game.</summary>
        public void Step(double dt, bool listening)
        {
            _systems.Update(dt, 1, true);
            _telemetry.Update(dt, 0);
            (_telemetry.Signal, _telemetry.SignalStrength) = (listening ? Wave : null, listening ? 0.6 : 0);
            if (listening) _telemetry.SignalBearing = new Bearing(0.35, 0.1);
            foreach (var page in _pages)
            {
                page.News = _news.Integrated ? _news : null;
                page.Step(dt, _telemetry);
            }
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
            var lean = _lean();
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
                        var point = corners[0].Lerp(corners[1], u).Lerp(corners[3].Lerp(corners[2], u), v);
                        var p = lean is { } way ? Seen(point, size, way) : view.Project(point);
                        (points[c], uvs[c]) = (new Vector2((float)p.X, (float)p.Y), new Vector2(u, v));
                    }
                    DrawPolygon(points, [Glow], uvs, picture);
                }
            }
        }
    }

    /// <summary>The head looks a little down at the desk, as the view of the ship makes it look in the game.</summary>
    private sealed class Nodding(GameCore g) : IGameSystem
    {
        public string Name => "nodding";
        public void Update(double dt) => g.View.Quat = g.View.Quat * CabinCamera.Rest;
    }

    private void CrewCabin(string state)
    {
        Board();
        g.Settings.Fov = Fov > 0 ? Fov : g.Settings.Fov;
        var flight = g.Get<Flight>("flight")!;
        flight.Cam = "cockpit";
        if (state == "cabinmate")
        {
            Crew.LeaveSeat();
            Frames(5);
            _friends[0].Crew!.TakeSeat();
            Frames(60);
            // Not at the head that is free, but in the cabin.
            Crew.Heads.Seat(true);
            Frames(30);
        }
        g.Add(new Nodding(g));
        _panel = new CockpitPanel(g, false, g.Settings.Fov, _power, _ui.News, FromSeat);
        _back.AddChild(new Photo("cockpit_orbit", g.Settings.Fov, FromSeat));
        _back.AddChild(_panel);
        var (goal, hint) = (Loc.L("Fliege zum Mond", "Fly to the Moon"), Loc.L("M  Systemkarte öffnen, Ziel wählen. Danach T  Reiseflug.", "M  Open the system map, choose a destination. Then T  cruise."));
        Ui.Objective(goal, hint);
        g.Events.Emit("objective", new ObjectiveChange(goal, hint));
        Ui.Subtitle("falk", Loc.L("Seit elf Tagen hört unser Teleskop etwas, das nicht hineingehört. Einen Rhythmus.", "For eleven days our telescope has been hearing something that does not belong. A rhythm."), 60);
        ((CrewHud)g.Crew!.Ui).Vote(new CrewVote("skip", 1, 2, "Enter"));
        Ui.Prompt("t", Loc.L("Messen: Mond", "Scan: Moon"), new PromptOpts("R", 0.6));
        Ui.Notify(Loc.L("Harter Aufprall droht", "Hard impact ahead"), "warn");
        _friends[1].Crew!.Pings.Phrase(3);
        Frames(20);

        (DVec3 Offset, DQuat Turn, double Fov)? FromSeat()
        {
            var back = g.Ship.Quat.Inverse();
            var seen = g.Drawn;
            var offset = (seen.Pos - g.Ship.Pos).Rotate(back) - flight.Eye;
            // The pilot at rest sees what was recorded.
            return offset.Length < 0.01 ? null : (offset, back * seen.Quat, seen.Fov);
        }
    }

    private void DisplayState(string state)
    {
        if (state.StartsWith("helmet", StringComparison.Ordinal))
        {
            HelmetState(state);
            return;
        }
        var board = state.StartsWith("board", StringComparison.Ordinal);
        var situation = state[5..];
        g.Settings.Fov = Fov > 0 ? Fov : g.Settings.Fov;
        _power = situation == "test" ? 0.5 : 1;
        _turned = situation is "aside" or "down" or "deep" or "right";
        var picture = situation is "landing" or "warn" or "asking" or "bright" or "allfresh" or "down" or "deep" or "right" or "title" or "crowdedfresh" or "leanasking" ? "cockpit_moon" : "cockpit_orbit";
        g.Get<Flight>("flight")!.Cam = "cockpit";
        g.Add(new Logbook(g));
        _story = g.Add(new StorySystem(g));
        Recorded(picture);
        _restPos = g.View.Pos;
        _panel = new CockpitPanel(g, board, g.Settings.Fov, _power, _ui.News, Leaning);
        if (board)
        {
            var above = new CanvasLayer { Layer = 30 };
            above.AddChild(_panel);
            _back.AddChild(above);
        }
        else
        {
            _back.AddChild(new Photo(picture, g.Settings.Fov, Leaning));
            if (situation == "bright") _back.AddChild(new Ice(g.Settings.Fov));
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
            case "flight" or "talk" or "test" or "fresh" or "lean":
                if (name == "lean") g.Input.Virtual["lean"] = 1;
                if (name == "fresh") s.Warnings.Add("TREIBSTOFF");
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
            case "manyfresh":
                Goal(L("Lande bei der Station Daedalus", "Land at Daedalus station"), L("Unter 2 m/s aufsetzen.", "Touch down below 2 m/s."));
                Ui.Notify(L("Logbuch: Station Daedalus", "Logbook: Daedalus station"), "log");
                Ui.Notify(L("Funkspruch aus Darmstadt · Laufzeit 1 h 12 min", "Radio message from Darmstadt · delay 1 h 12 min"));
                Ui.Notify(L("Der Empfänger braucht freie Sicht zum Himmel", "The receiver needs a clear view of the sky"));
                break;
            case "quiet":
                Goal(L("Horche nach dem Rhythmus", "Listen for the rhythm"), L("N  Horcher einschalten", "N  switch on the Listener"));
                break;
            case "place":
                Listen("jupiter");
                _placing = new Words(L("Zu nah am Schiff", "Too close to the ship"));
                Goal(L("Antenne aufstellen", "Set up the antenna"), L("F  halten: aufstellen", "F  hold: set up"));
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
            case "asking" or "bright" or "aside" or "down" or "deep" or "right" or "allfresh" or "film" or "scene" or "title" or "crowdedfresh" or "leanasking":
                if (name == "leanasking") g.Input.Virtual["lean"] = 1;
                if (name == "crowdedfresh") Goal(L("Setze den Empfänger zwischen den Spalten von Conamara Chaos auf festes Eis", "Set up the receiver on firm ice between the crevasses of Conamara Chaos"), L("Lande neben der Markierung.", "Land beside the marker."));
                else Goal(L("Lande bei der Station Daedalus", "Land at Daedalus station"), L("Unter 2 m/s aufsetzen.", "Touch down below 2 m/s."));
                Ui.Subtitle("falk", L("Seit elf Tagen hört unser Teleskop etwas, das nicht hineingehört. Einen Rhythmus.", "For eleven days our telescope has been hearing something that does not belong. A rhythm."), 60);
                s.Vel = up * -1.6 + ahead * 2.1;
                (s.Speed, s.HSpeed, s.VSpeed, s.ThrLift) = (2.6, 2.1, -1.6, 0.4);
                if (name == "film")
                {
                    Ui.Letterbox(true);
                    Ui.Hud(false);
                    break;
                }
                if (name == "scene")
                {
                    Ui.Hud(false);
                    Ui.Prompt("yes", L("Antworten", "Answer"), new PromptOpts("F") { Film = true });
                    Ui.Prompt("no", L("Schweigen", "Stay silent"), new PromptOpts("G") { Film = true });
                    break;
                }
                Ui.Prompt("b", L("B  Landeautomatik", "B  Autoland"));
                Ui.Prompt("t", L("Messen: Mond", "Scan: Moon"), new PromptOpts("R", 0.6));
                Ui.Prompt("n", L("Horcher einschalten", "Switch on the Listener"), new PromptOpts("N"));
                Mark("goal", At(14, -9, 160), L("Station Daedalus", "Daedalus station"), "goal");
                if (name == "aside") g.View.Quat = s.Quat * DQuat.FromAxisAngle(DVec3.UnitY, 1.2) * CabinCamera.Rest;
                // The nod of the head goes away as it turns down.
                if (name == "down") g.View.Quat = s.Quat * DQuat.FromAxisAngle(DVec3.UnitX, -0.14 - CabinView.Nod * 0.72);
                if (name == "deep") g.View.Quat = s.Quat * DQuat.FromAxisAngle(DVec3.UnitX, -0.95);
                if (name == "right") g.View.Quat = s.Quat * DQuat.FromAxisAngle(DVec3.UnitY, -0.38) * CabinCamera.Rest;
                if (name == "title") Ui.Title(L("Rückseite", "The Far Side"), L("Mond · Krater Daedalus", "Moon · Daedalus crater"), 60);
                if (name is not ("allfresh" or "crowdedfresh")) break;
                (s.Fuel, s.Gear, s.GearTarget) = (0.17, 0, 0);
                if (name == "crowdedfresh")
                {
                    s.Warnings.AddRange(["TREIBSTOFF", "SINKRATE", "FAHRWERK", "AUSSENDRUCK"]);
                    Ui.Notify(L("Harter Aufprall droht", "Hard impact ahead"), "warn");
                    Ui.Notify(L("Zu schnell für das Fahrwerk: S  bremst", "Too fast for the gear: S  slows down"), "warn");
                    Ui.Notify(L("Kein Weg zurück? F  halten: LOT steuert den Anzug zum Schiff.", "No way back? F  hold: LOT steers the suit to the ship."));
                    break;
                }
                s.Warnings.AddRange(["TREIBSTOFF", "SINKRATE", "FAHRWERK"]);
                Ui.Notify(L("Harter Aufprall droht", "Hard impact ahead"), "warn");
                Ui.Notify(L("Kein Weg zurück? F  halten: LOT steuert den Anzug zum Schiff.", "No way back? F  hold: LOT steers the suit to the ship."));
                Mark("goal", At(6, -48, 160), L("Station Daedalus", "Daedalus station"), "goal");
                Mark("ship", At(-14, -60, 160), "Kormoran", "ship");
                Mark("poi", At(-20, -13, 160), L("Empfänger", "Receiver"), "target");
                break;
            case "beam":
                g.Add(new Sampler(At(0, 0, 160), At(-9, 7, 150)));
                Goal(L("Sammle eine Probe im Eis", "Collect a sample in the ice"), L("R  auf das Eis halten   ·   T  Automatik zielt", "R  hold on the ice   ·   T  autopilot aims"));
                Ui.Subtitle("lot", L("Es werden weniger. Gleich sind wir durch, dann haben wir genug für die Analyse.", "There are fewer of them now. We're nearly through, then we have enough to analyse."), 60);
                Ui.Prompt("t", L("Automatik zielt", "Autopilot aims"), new PromptOpts("T"));
                break;
            case "long" or "longfresh":
                if (name == "longfresh") s.Warnings.Add("TREIBSTOFF");
                Goal(L("Setze den Empfänger zwischen den Spalten von Conamara Chaos auf festes Eis", "Set up the receiver on firm ice between the crevasses of Conamara Chaos"),
                    L("Lande neben der Markierung, steige aus und trage den Empfänger mit F  zum Rand der großen Spalte. Achte auf den Sauerstoff und kehre um, bevor er unter ein Viertel fällt.",
                        "Land beside the marker, climb out and carry the receiver with F  to the edge of the large crevasse. Watch your oxygen and turn back before it drops below a quarter."));
                Ui.Notify(L("Logbuch: Conamara Chaos, das zerbrochene Eis", "Logbook: Conamara Chaos, the broken ice"), "log");
                break;
        }
    }
}
