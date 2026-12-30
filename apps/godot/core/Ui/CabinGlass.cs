using Echolot.Core.Game;
using Echolot.Core.Maths;

namespace Echolot.Core.Ui;

/// <summary>
/// What stands on the windscreen and where: the subtitle just above the dashboard, prompts above it, and what is new further up. The
/// places are those of the head at rest, so nothing moves while somebody looks around. Only when the windscreen is gone from there,
/// subtitle and prompts stand where they are without a cabin.
/// </summary>
/// <remarks>
/// Whoever leans in to the displays takes the windscreen along: the text stays above the dashboard, which leaves all displays free.
/// While the beam works on the ice the text stands above the sight.
/// </remarks>
public sealed class CabinGlass(GameCore g, HudPlaces places, CabinLean lean)
{
    /// <summary>The dashboard may rise by this part of the height before the text would lie on it, and has to come back this far.</summary>
    private const double Rise = 0.08, RiseBack = 0.04;
    /// <summary>The middle window may move this far to the side, in heights of the picture.</summary>
    private const double Aside = 0.68, AsideBack = 0.54;
    /// <summary>Lower than this the dashboard has left the picture.</summary>
    private const double Under = 0.97, UnderBack = 0.92;
    /// <summary>Seconds that prompts wait before they change their place, and at most what is being said.</summary>
    private const double Dwell = 0.25, Longest = 4;
    /// <summary>Distance of the text from the dashboard, rem.</summary>
    private const double Above = 0.6;

    private enum Spot { Flat, Dashboard, Sight }

    private readonly Windscreen _rest = new();
    private CabinView _view;
    private double _rem, _edge, _waiting;
    private bool _crew, _gone, _was;
    private Spot _spot;
    private string? _page;

    /// <summary>The dashboard as it is in the picture now, wherever the head is turned; only with <see cref="Cabin"/>.</summary>
    public Windscreen Now { get; } = new();
    /// <summary>The picture is that of the cabin, with integrated displays.</summary>
    public bool Cabin => places.Cabin;
    /// <summary>Subtitle and prompts stand on the glass.</summary>
    public bool On => Cabin && _spot != Spot.Flat;
    /// <summary>Counts up when subtitle and prompts have another place.</summary>
    public int Moves { get; private set; }
    /// <summary>Width of the lines of a subtitle, px.</summary>
    public double Width { get; private set; }
    /// <summary>Lower edge of the text, px from the upper edge of the picture.</summary>
    public double Bottom { get; private set; }
    /// <summary>Upper edge of what is new, px.</summary>
    public double Top { get; private set; }
    /// <summary>Left and right edge for a new objective, and for new notes; px.</summary>
    public (double Left, double Right) Goal { get; private set; }
    public (double Left, double Right) Notes { get; private set; }

    /// <summary>Once per frame, after <see cref="HudPlaces"/> and when the camera of the picture is fixed.</summary>
    /// <param name="real">Seconds.</param>
    /// <param name="rem">Unit of all sizes, px.</param>
    /// <param name="page">What is being said now, or null.</param>
    /// <param name="asked">There are prompts.</param>
    /// <param name="sight">Radius of the sight for the ice in px, 0 = there is none.</param>
    public void Update(double real, double rem, string? page, bool asked, double sight)
    {
        if (!Cabin)
        {
            if (_was) Go(Spot.Flat);
            (_was, _page) = (false, page);
            return;
        }
        var crew = g.Crew is not null;
        if (places.View != _view || rem != _rem || crew != _crew) Lay(rem, crew);
        var turn = g.Ship.Quat.Inverse() * g.View.Quat;
        Now.See(new CabinCamera(_view.Width, _view.Height, g.View.Fov, _view.Eye + lean.Offset, turn));
        _gone = lean.Amount <= 0 && Gone();
        var over = _view.Height / 2 - sight * 1.04 - Above * rem;
        var want = _gone ? Spot.Flat : sight > 0 && lean.Amount <= 0 && over > 10 * rem ? Spot.Sight : Spot.Dashboard;
        Follow(want, real, page, asked);
        _was = true;
        Bottom = _spot == Spot.Sight && sight > 0 ? over : _spot == Spot.Sight ? Bottom : (lean.Amount > 0 ? LeanedEdge() : _edge) - Above * rem;
    }

    /// <summary>Not in the middle of what is being said, if that can be avoided. After a cut everything has its place at once.</summary>
    private void Follow(Spot want, double real, string? page, bool asked)
    {
        var other = !ReferenceEquals(page, _page);
        _page = page;
        _waiting = want == _spot && _was ? 0 : _waiting + real;
        if (want == _spot && _was) return;
        if (_was && page is not null && !other && _waiting < Longest) return;
        if (_was && page is null && asked && _waiting < Dwell) return;
        _waiting = 0;
        if (want != _spot) Go(want);
    }

    private void Go(Spot spot)
    {
        _spot = spot;
        Moves++;
    }

    /// <summary>The windscreen is no longer where the text stands. It has to come back further than it had to go, or the text would jump to and fro.</summary>
    private bool Gone()
    {
        double h = _view.Height, middle = _view.Width / 2, aside = Math.Abs(Now.Middle - _rest.Middle);
        // Behind the camera it is not a number.
        if (!(aside < (_gone ? AsideBack : Aside) * h)) return true;
        var edge = Now.Highest(middle - Width / 2, middle + Width / 2);
        return edge > (_gone ? UnderBack : Under) * h || _edge - edge > (_gone ? RiseBack : Rise) * h;
    }

    private double LeanedEdge()
    {
        _leaned.See(lean.Seen(_view));
        return _leaned.Highest(_view.Width / 2 - Width / 2, _view.Width / 2 + Width / 2);
    }

    private readonly Windscreen _leaned = new();

    private void Lay(double rem, bool crew)
    {
        (_view, _rem, _crew) = (places.View, rem, crew);
        double w = _view.Width, h = _view.Height, middle = w / 2, margin = HudLayout.Edge(w, rem);
        _rest.See(CabinCamera.At(_view));
        // The middle window is narrowest at the bottom. From the folding seats it is not in the middle of the picture.
        _edge = _rest.Highest(middle - 13 * rem, middle + 13 * rem);
        var free = 2 * Math.Min(middle - _rest.Frame(-1, true, _edge), _rest.Frame(1, true, _edge) - middle) - 1.2 * rem;
        Width = _view.Seat == 0 ? HudLayout.GlassWidth(free, rem) : HudLayout.GlassWidth(30 * rem, rem);
        _edge = Math.Min(_rest.Highest(middle - Width / 2, middle + Width / 2), h - 2 * rem);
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
