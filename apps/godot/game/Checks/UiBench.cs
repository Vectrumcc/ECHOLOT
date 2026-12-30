using Echolot.Core;
using Echolot.Core.Ui;
using Echolot.Game.Dev;
using Echolot.Game.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>The interface in a window of any size, without a 3D picture; works without a display, too.</summary>
internal sealed class UiBench
{
    private readonly SubViewport _window;
    private readonly Node _root;

    /// <param name="screen">As on a touchscreen of this kind: <see cref="Phone"/>.</param>
    public UiBench(Node root, int width, int height, Func<Vector2, ScreenShape>? screen = null)
    {
        _root = root;
        _window = new SubViewport { Size = new Vector2I(width, height), RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        Lab = new HudLab { Driven = true, Screen = screen };
        root.AddChild(_window);
        _window.AddChild(Lab);
    }

    /// <summary>The screens on which the mobile version has to work: pixels and dpi.</summary>
    public static readonly (int Width, int Height, int Dpi)[] Phones = [(2400, 1080, 420), (1280, 720, 320), (1600, 720, 280), (3120, 1440, 560), (2560, 1600, 320), (2048, 1536, 264)];

    /// <summary>A bench like a phone, in landscape.</summary>
    public static UiBench Phone(Node root, int width, int height, double dpi, Cutout hole) =>
        new(root, width, height, size => ScreenShape.Bench(size.X, size.Y, dpi, hole));

    public HudLab Lab { get; }
    public GameUi Ui => Lab.Interface;
    public Vector2 Size => _window.Size;

    /// <summary>The window gets another size while the game runs.</summary>
    public void Resize(int width, int height) => _window.Size = new Vector2I(width, height);

    public void Close() => _window.QueueFree();

    public void Frames(int count, double seconds = 1 / 30.0)
    {
        for (var i = 0; i < count; i++) Lab.Frame(seconds);
    }

    /// <summary>A text on the screen. Owner: what it was drawn by.</summary>
    /// <param name="Font">Size of the letters in px of the window.</param>
    public readonly record struct Seen(CanvasItem Owner, Rect2 Box, float Font, string Text);

    /// <summary>Has everything drawn once and returns the texts that are visible, with their place in the window.</summary>
    public async Task<List<Seen>> Look()
    {
        var all = new List<Seen>();
        Pen.Audit = (item, box, size, text) => all.Add(new Seen(item, box, size, text));
        try
        {
            Redraw(_window);
            await _root.ToSignal(_root.GetTree(), SceneTree.SignalName.ProcessFrame);
            await _root.ToSignal(_root.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        finally
        {
            Pen.Audit = null;
        }
        var visible = new List<Seen>();
        foreach (var seen in all)
        {
            if (!GodotObject.IsInstanceValid(seen.Owner) || seen.Owner.IsQueuedForDeletion() || !Shown(seen.Owner)) continue;
            if (seen.Owner is HelmetPage page)
            {
                // Drawn in a picture of its own, which the pane of the helmet bends.
                visible.Add(seen with { Box = page.Part.InWindow(seen.Box), Font = seen.Font * HelmetPart.OnScreen });
                continue;
            }
            var place = seen.Owner.GetGlobalTransformWithCanvas();
            visible.Add(seen with { Box = place * seen.Box, Font = seen.Font * place.Scale.Y });
        }
        return visible;
    }

    private static void Redraw(Node node)
    {
        if (node is CanvasItem item) item.QueueRedraw();
        foreach (var child in node.GetChildren()) Redraw(child);
    }

    /// <summary>Visible, and not in the middle of fading out.</summary>
    public static bool Shown(CanvasItem item) => Opacity(item) > 0.05f;

    /// <summary>With everything it lies in; 0 = not there.</summary>
    private static float Opacity(CanvasItem item)
    {
        var alpha = item.SelfModulate.A;
        for (Node? node = item; node is not null; node = node.GetParent())
        {
            if (node.IsQueuedForDeletion()) return 0;
            if (node is CanvasLayer { Visible: false }) return 0;
            if (node is not CanvasItem c) continue;
            if (!c.Visible) return 0;
            alpha *= c.Modulate.A;
        }
        return alpha;
    }

    /// <summary>As faint as the controls get while they rest, with the setting for it at its lowest; less than that is a mistake.</summary>
    private const float Faintest = 0.8f * 0.2f - 0.01f;

    /// <summary>Why nobody can see this control of the touchscreen; null = one can. The view is the picture itself.</summary>
    public static string? Hidden(GameUi ui, string name)
    {
        if (name == "view") return null;
        if (ui.DrawnBy(name) is not { On: true } part) return "is not drawn";
        var opacity = Opacity(part);
        return opacity < Faintest ? FormattableString.Invariant($"can hardly be seen, its opacity is {opacity:0.00}") : null;
    }

    /// <summary>Something a finger can press.</summary>
    /// <param name="Box">The whole of it.</param>
    /// <param name="Seen">The part of it that is not scrolled away.</param>
    public readonly record struct Target(Control? On, Rect2 Box, Rect2 Seen, string Name);

    /// <summary>Everything a finger can press now.</summary>
    /// <remarks>
    /// Whatever takes the finger counts, so nothing new is forgotten. Only what covers a whole part of the screen to keep fingers off the picture is
    /// left out, and the picture itself: a page, the panel of the map, the bar of the photo mode, the loading screen.
    /// </remarks>
    public List<Target> Targets()
    {
        var all = new List<Target>();
        Collect(_window, all);
        var controls = Ui.Touch;
        foreach (var t in controls.Shown)
        {
            if (t.Kind != TouchKind.Text) Add(t.Name, t.Zone);
        }
        if (controls.StickOn && !controls.Plan.StickRest.Meets(controls.Panel)) Add("stick", controls.Plan.StickRest);
        return all;

        void Add(string name, in Zone zone)
        {
            var box = TouchBox(zone);
            all.Add(new Target(null, box, box, name));
        }
    }

    private static Rect2 TouchBox(in Zone zone) => new((float)zone.X, (float)zone.Y, (float)zone.W, (float)zone.H);

    /// <summary>The open drawer or the calls are painted over everything else: what lies below cannot be seen.</summary>
    public List<Seen> Uncovered(List<Seen> texts)
    {
        var panel = TouchBox(Ui.Touch.Panel);
        return panel.Size.X <= 0 || !Ui.Touch.Playing ? texts : texts.FindAll(t => t.Owner is TouchPart || !panel.Intersects(t.Box));
    }

    private static void Collect(Node node, List<Target> into)
    {
        if (node.IsQueuedForDeletion() || node is CanvasItem { Visible: false } or CanvasLayer { Visible: false }) return;
        if (node is Control { MouseFilter: Control.MouseFilterEnum.Stop } control and not (MenuScreen or MapPanel or PhotoBar or BootScreen) && Shown(control))
        {
            var seen = Hand.Seen(control);
            // Of something that is scrolled away nothing can be pressed.
            if (seen.Size.X > 1 && seen.Size.Y > 1) into.Add(new Target(control, control.GetGlobalRect(), seen, NameOf(control)));
        }
        foreach (var child in node.GetChildren()) Collect(child, into);
    }

    public static string NameOf(Control control) => control is UiButton { Label.Length: > 0 } b ? $"button \"{b.Label}\"" : control.GetType().Name;

    /// <summary>The scrolled part something lies in, or null.</summary>
    public static ScrollArea? AreaOf(CanvasItem item)
    {
        for (Node? node = item; node is not null; node = node.GetParent()) if (node is ScrollArea area) return area;
        return null;
    }

    /// <summary>The credits move through the window from below.</summary>
    private static bool Rolls(CanvasItem item) => item is Block && item.GetParent()?.GetParent() is RollScreen;

    /// <summary>What does not fit: beyond the window (on a touchscreen beyond its safe area), outside its button, or over another text.</summary>
    public List<string> Problems(List<Seen> texts)
    {
        var bad = new List<string>();
        var window = Ui.Metrics.Touch ? Ui.Metrics.Safe : new Rect2(Vector2.Zero, Size);
        var plain = new List<(Seen Seen, Rect2 Box)>();
        foreach (var t in texts)
        {
            if (Rolls(t.Owner))
            {
                if (t.Box.Position.X < window.Position.X || t.Box.End.X > window.End.X) bad.Add($"\"{t.Text}\" is wider than the window");
                continue;
            }
            var area = AreaOf(t.Owner);
            var room = window;
            if (area is not null)
            {
                var part = area.GetGlobalRect();
                // Above and below one can get by scrolling, but to the side everything has to fit; the end can be reached.
                if (Ui.Metrics.Touch) part = part.Intersection(window);
                room = new Rect2(part.Position.X, part.Position.Y - area.At, part.Size.X, part.Size.Y + area.Range);
            }
            // Names in the picture may run over the edge, as in the browser version. On a touchscreen they are there completely or not at all.
            var loose = t.Owner is MapCanvas or MarkerNode && (!Ui.Metrics.Touch || !t.Box.Intersects(new Rect2(Vector2.Zero, Size)));
            if (!room.Grow(1).Encloses(t.Box) && !loose) bad.Add($"\"{t.Text}\" at {t.Box} is outside {room} ({t.Owner.GetType().Name})");
            if (t.Owner is UiButton button && !button.GetGlobalRect().Grow(1).Encloses(t.Box)) bad.Add($"\"{t.Text}\" does not fit into its button");
            // Names on the map and at the markers have their own rules; they may lie over anything.
            if (t.Owner is MapCanvas or MarkerNode) continue;
            var box = area is null ? t.Box : t.Box.Intersection(area.GetGlobalRect());
            if (box.Size.Y < 0.5f * t.Box.Size.Y) continue;
            foreach (var (other, otherBox) in plain)
            {
                var both = box.Intersection(otherBox);
                if (both.Size.X > 1.5f && both.Size.Y > 0.12f * Math.Min(box.Size.Y, otherBox.Size.Y) && !(other.Owner == t.Owner && other.Text == t.Text)) bad.Add($"\"{t.Text}\" lies over \"{other.Text}\" ({t.Owner.GetType().Name}, {other.Owner.GetType().Name})");
            }
            plain.Add((t, box));
        }
        return bad;
    }
}
