using Echolot.Core.Game;
using Echolot.Core.Maths;

namespace Echolot.Core.Ui;

/// <summary>What wants to stand on the windscreen in this frame, or stands in its way. Lengths in px.</summary>
/// <param name="Page">What is being said now, or null.</param>
/// <param name="Prompts">Another number whenever there are other prompts; negative = there are none.</param>
/// <param name="Tall">Height of the subtitle with the prompts above it.</param>
/// <param name="Ceiling">Lower edge of what else stands above them.</param>
/// <param name="Sight">Radius of the sight for the ice, 0 = there is none.</param>
/// <param name="Title">Name of a chapter: left, right, upper and lower edge from the upper left corner of the picture; null = there is none.</param>
public readonly record struct GlassTexts(string? Page, int Prompts, double Tall = 0, double Ceiling = 0, double Sight = 0, Area? Title = null)
{
    public bool Asked => Prompts >= 0;
}

/// <summary>
/// What stands on the windscreen and where: the subtitle just above the dashboard, prompts above it, and what is new further up. The
/// places are those of the head at rest, so nothing moves while somebody looks around; only when the dashboard comes up from below, or the
/// receiver on it, the text rises with them. When there is no room left above the dashboard, or the head is turned away from the windscreen,
/// subtitle and prompts stand where they are without a cabin.
/// </summary>
/// <remarks>
/// Whoever leans in to the displays takes the windscreen along: the text stays above the dashboard, which leaves all displays free.
/// While the beam works on the ice the text stands above the sight, and above the name of a chapter as long as that is there.
/// </remarks>
public sealed class CabinGlass(GameCore g, HudPlaces places, CabinLean lean)
{
    /// <summary>The middle window may move this far to the side, in heights of the picture.</summary>
    private const double Aside = 0.68, AsideBack = 0.54;
    /// <summary>
    /// Seconds that prompts wait before they change their place, and at most what is being said while the head is turned away; prompts alone also go down
    /// after that time from where something had pushed them up.
    /// </summary>
    private const double Dwell = 0.25, Longest = 4;
    /// <summary>Distance of the text from the dashboard and from whatever it stands above, rem.</summary>
    private const double Above = 0.6;
    /// <summary>The dashboard may come this much nearer before the text moves, rem: then a trembling head does not make it tremble.</summary>
    private const double Calm = 0.35;
    /// <summary>The text makes room for the receiver from this distance on, rem.</summary>
    private const double Soon = 8;
    /// <summary>Distance from what stands above the text; so much more room has to be there before it comes back, rem.</summary>
    private const double Below = 0.4, Back = 1.2;

    /// <summary>The upper edge of the window has to go up again by this much, rem; from the folding seats only halfway to where it is at rest.</summary>
    private const double UpBack = 5;

    private enum Spot { Flat, Dashboard, Sight, Title }

    private readonly Windscreen _rest = new();
    private CabinView _view;
    private double _rem, _edge, _waiting, _line = double.NaN, _held, _ramp;
    private bool _crew, _was, _moving, _patient;
    private Spot _spot;
    private string? _page;
    private int _prompts;

    /// <summary>The dashboard as it is in the picture now, wherever the head is turned; only with <see cref="Cabin"/>.</summary>
    public Windscreen Now { get; } = new();
    /// <summary>The picture is that of the cabin, with integrated displays.</summary>
    public bool Cabin => places.Cabin;
    /// <summary>Subtitle and prompts stand on the glass. If the power fails what is being said still ends there.</summary>
    public bool On => places.Seated && _spot != Spot.Flat;
    /// <summary>Counts up when subtitle and prompts have another place. They fade in there; everything else is a glide.</summary>
    public int Moves { get; private set; }
    /// <summary>Width of the lines of a subtitle, px.</summary>
    public double Width { get; private set; }
    /// <summary>Lower edge of the text, px from the upper edge of the picture.</summary>
    public double Bottom { get; private set; }
    /// <summary>So much of its last change comes from the head, px: everything on the glass goes along.</summary>
    public double Carried { get; private set; }
    /// <summary>Upper edge of what is new, px.</summary>
    public double Top { get; private set; }
    /// <summary>Left and right edge for a new objective, and for new notes; px.</summary>
    public (double Left, double Right) Goal { get; private set; }
    public (double Left, double Right) Notes { get; private set; }

    /// <summary>Once per frame, after <see cref="HudPlaces"/> and when the camera of the picture is fixed.</summary>
    /// <param name="real">Seconds.</param>
    /// <param name="rem">Unit of all sizes, px.</param>
    /// <param name="texts">What wants to stand there.</param>
    public void Update(double real, double rem, in GlassTexts texts)
    {
        Carried = 0;
        // Only a cut of the camera and a scene change everything at once. Power that comes or goes is none.
        var cut = !_was || !places.Seated;
        _was = places.Seated;
        if (!places.Seated || (!Cabin && _spot == Spot.Flat))
        {
            if (_spot != Spot.Flat) Go(Spot.Flat);
            (_page, _prompts, _patient) = (texts.Page, texts.Prompts, places.Seated);
            return;
        }
        var crew = g.Crew is not null;
        if (Cabin && (places.View != _view || rem != _rem || crew != _crew)) Lay(rem, crew);
        var turn = g.Ship.Quat.Inverse() * g.View.Quat;
        Now.See(new CabinCamera(_view.Width, _view.Height, g.View.Fov, _view.Eye + lean.Offset, turn));
        var before = _line;
        Settle(real, cut || _spot == Spot.Flat);
        var low = _line - Above * rem;
        var over = _view.Height / 2 - texts.Sight * 1.04 - Above * rem;
        var (want, pressing) = Wanted(texts, turn, low, over);
        Follow(want, cut, pressing, real, texts);
        if (_spot == Spot.Sight && texts.Sight > 0) _held = over;
        if (_spot == Spot.Title && texts.Title is { } title) _held = title.Top - Above * rem;
        if (_spot == Spot.Title && texts.Sight > 0) _held = Math.Min(_held, over);
        Bottom = _spot is Spot.Sight or Spot.Title ? Math.Min(low, _held) : low;
        if (Bottom == low && !double.IsNaN(before)) Carried = _line - before;
    }

    /// <summary>Where the text belongs now, and whether it has to go there at once because it would cover something or be covered.</summary>
    private (Spot Spot, bool Pressing) Wanted(in GlassTexts texts, in DQuat turn, double low, double over)
    {
        var need = texts.Tall + Below * _rem;
        if (!Cabin) return (Spot.Flat, false);
        // Leaning in the displays are looked at, and there is always room above them.
        if (lean.Amount > 0) return (Spot.Dashboard, _spot == Spot.Flat);
        // Only if the head goes down: at rest the news step aside.
        var room = low - need - (_line < _edge ? Math.Max(texts.Ceiling, 0) : 0);
        if (room < (_spot == Spot.Flat && _line < _edge ? Back * _rem : 0)) return (Spot.Flat, true);
        if (Away(turn) || Under(low)) return (Spot.Flat, false);
        if (texts.Title is { } title && title.Top - Above * _rem > need)
        {
            var half = _view.Width / 2 - Width / 2 - Above * _rem;
            var touches = title.Right > half && title.Left < _view.Width - half && title.Top < low && title.Bottom + Above * _rem > low - texts.Tall;
            if (_spot == Spot.Title || touches) return (Spot.Title, true);
        }
        return texts.Sight > 0 && over > need ? (Spot.Sight, true) : (Spot.Dashboard, false);
    }

    /// <summary>Not in the middle of what is being said, if that can be avoided. After a cut everything has its place at once.</summary>
    private void Follow(Spot want, bool cut, bool pressing, double real, in GlassTexts texts)
    {
        var next = !ReferenceEquals(texts.Page, _page) || (texts.Page is null && texts.Prompts != _prompts);
        (_page, _prompts) = (texts.Page, texts.Prompts);
        // From above the sight or a title it goes down with the next line, and to the displays that have just got their power, too.
        var patient = _patient || _spot is Spot.Sight or Spot.Title;
        _waiting = want == _spot ? 0 : _waiting + real;
        if (want == _spot)
        {
            _patient = false;
            return;
        }
        if (!cut && !pressing && !next)
        {
            if (texts.Page is not null && (patient || _waiting < Longest)) return;
            if (texts.Page is null && texts.Asked && _waiting < (patient || !Cabin ? Longest : Dwell)) return;
        }
        Go(want);
    }

    private void Go(Spot spot)
    {
        _spot = spot;
        (_waiting, _patient) = (0, false);
        Moves++;
    }

    /// <summary>The head is turned so far to the side that the text would no longer stand on the middle window. It has to come back further than it had to go.</summary>
    private bool Away(in DQuat turn)
    {
        var ahead = new DVec3(0, 0, -1).Rotate(turn);
        // Behind there is no such place.
        if (ahead.Z > -0.05) return true;
        var aside = Math.Abs(ahead.X / ahead.Z) * _view.Height / 2 / Math.Tan(g.View.Fov * Math.PI / 360);
        return aside > (_spot == Spot.Flat ? AsideBack : Aside) * _view.Height;
    }

    /// <summary>The head looks up so far that the text would no longer stand on the middle window, but on the roof. To come back the window has to go up further.</summary>
    private bool Under(double low)
    {
        if (_spot != Spot.Flat) return Now.Top > low;
        return Now.Top > Math.Min(low, Math.Max(low - UpBack * _rem, (_rest.Top + _edge - Above * _rem) / 2));
    }

    /// <summary>
    /// The line above which the text stands. It is that of the head at rest, or the dashboard as it is seen now if that is higher. The text glides after
    /// it, and does not follow what is only a trembling.
    /// </summary>
    private void Settle(double real, bool atOnce)
    {
        var seen = Edge(Now);
        var goal = seen > _edge - Calm * _rem ? _edge : seen;
        if (atOnce || double.IsNaN(_line)) (_line, _moving) = (goal, false);
        else if (goal != _line && (goal == _edge || Math.Abs(goal - _line) > Calm * _rem)) _moving = true;
        if (_moving)
        {
            _line += (goal - _line) * (1 - Math.Exp(-12 * real));
            if (Math.Abs(goal - _line) < 0.5) (_line, _moving) = (goal, false);
        }
        // However fast the head moves, the text never lies on the dashboard.
        double left = _view.Width / 2 - Width / 2, right = _view.Width / 2 + Width / 2;
        _line = Math.Min(_line, Now.Highest(left, right) + (Above - 0.1) * _rem);
    }

    /// <summary>The upper edge of the dashboard below the text. The receiver counts as soon as it comes near, a little at first.</summary>
    private double Edge(Windscreen glass)
    {
        double left = _view.Width / 2 - Width / 2, right = _view.Width / 2 + Width / 2;
        var edge = glass.Highest(left, right);
        if (glass.Box is not { } box || box.Top >= edge) return edge;
        var near = 1 - Math.Max(0, Math.Max(box.Left - right, left - box.Right)) / _ramp;
        return near <= 0 ? edge : edge + (box.Top - edge) * near * near * (3 - 2 * near);
    }

    private void Lay(double rem, bool crew)
    {
        (_view, _rem, _crew) = (places.View, rem, crew);
        double w = _view.Width, h = _view.Height, middle = w / 2, margin = HudLayout.Edge(w, rem);
        _rest.See(CabinCamera.At(_view));
        // The middle window is narrowest at the bottom. From the folding seats it is not in the middle of the picture.
        _edge = _rest.Highest(middle - 13 * rem, middle + 13 * rem);
        var free = 2 * Math.Min(middle - _rest.Frame(-1, true, _edge), _rest.Frame(1, true, _edge) - middle) - 1.2 * rem;
        // With the widest view the receiver is nearer than the frame.
        if (_rest.Box is { } beside && beside.Left > middle) free = Math.Min(Math.Max(free, 26 * rem), 2 * (beside.Left - middle) - 0.4 * rem);
        Width = _view.Seat == 0 ? HudLayout.GlassWidth(free, rem) : HudLayout.GlassWidth(30 * rem, rem);
        // At rest the receiver is either below the text or does not matter.
        var box = _rest.Box is { } seen ? Math.Max(seen.Left - middle, middle - seen.Right) - Width / 2 : 0;
        _ramp = box > 0 ? Math.Min(box, Soon * rem) : Soon * rem;
        _edge = Math.Min(Edge(_rest), h - 2 * rem);
        _line = double.NaN;
        Top = Math.Max(margin * 0.9, _view.Seat == 0 ? _rest.Top + 0.8 * rem : 0);
        Goal = (margin, margin + 22 * rem);
        Notes = (w - margin - 20 * rem, w - margin);
        if (_view.Seat != 0) return;
        // The windows on both sides, if there is enough room in them; with a crew its names and calls stand there.
        var side = _rest.Frame(-1, false, Top) - 0.8 * rem;
        if (!crew && side - margin >= 15 * rem)
        {
            Goal = (margin, Math.Min(side, Goal.Right));
            Notes = (Math.Max(w - side, Notes.Left), w - margin);
            return;
        }
        // Otherwise both halves of the middle window.
        var left = Math.Max(margin, _rest.Frame(-1, true, Top + 7 * rem) + 0.8 * rem);
        if (middle - 0.5 * rem - left < 12 * rem) return;
        Goal = (left, Math.Min(middle - 0.5 * rem, left + 22 * rem));
        Notes = (Math.Max(middle + 0.5 * rem, w - left - 20 * rem), w - left);
    }
}
