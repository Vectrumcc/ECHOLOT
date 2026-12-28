namespace Echolot.Core.Ui;

/// <summary>A rectangle of the screen, px.</summary>
public readonly record struct Zone(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double MiddleX => X + W / 2;
    public double MiddleY => Y + H / 2;

    /// <summary>The other one lies completely inside; half a pixel does not count.</summary>
    public bool Holds(in Zone z) => z.X >= X - 0.5 && z.Y >= Y - 0.5 && z.Right <= Right + 0.5 && z.Bottom <= Bottom + 0.5;
    public bool Holds(double x, double y) => x >= X && y >= Y && x < Right && y < Bottom;
    public bool Meets(in Zone z) => z.X < Right - 0.5 && X < z.Right - 0.5 && z.Y < Bottom - 0.5 && Y < z.Bottom - 0.5;
}

/// <summary>
/// Which part of a touchscreen belongs to what while playing, so that displays and controls never meet. Displays lie at the top and in the middle,
/// the thumbs have the lower corners.
/// </summary>
/// <remarks>Everything but <see cref="Stick"/> is beside each other, inside of <see cref="Safe"/> and leaves the middle of the picture free.</remarks>
public readonly record struct TouchPlan
{
    /// <summary>All sizes below are dp.</summary>
    private const double Target = 48, Space = 8, Middle = 20;

    public double Width { get; private init; }
    public double Height { get; private init; }
    public double Dp { get; private init; }
    public Zone Safe { get; private init; }
    /// <summary>Side of a button for the thumb, and the distance between two of them.</summary>
    public double Button { get; private init; }
    public double Gap { get; private init; }
    public int Columns { get; private init; }
    public int Rows { get; private init; }
    public bool LeftHanded { get; private init; }

    /// <summary>Upper left: what to do.</summary>
    public Zone Goal { get; private init; }
    /// <summary>Top, middle: speed, height, sink rate, oxygen … in one line. Warnings hang below it.</summary>
    public Zone Strip { get; private init; }
    /// <summary>Upper right corner: two buttons, the drawer with everything that is one tap away and the pause.</summary>
    public Zone Corner { get; private init; }
    /// <summary>Below the corner: Listener, notes, crew.</summary>
    public Zone Side { get; private init; }
    /// <summary>Above the resting stick: landing aid, sensor head, rolling the hull. It lies in <see cref="Stick"/>, a thumb there goes through it.</summary>
    public Zone Aid { get; private init; }
    /// <summary>Lower corner of the hand that aims: the buttons that are always needed.</summary>
    public Zone Buttons { get; private init; }
    /// <summary>Below the middle of the picture: what can be done here and now, as buttons with words.</summary>
    public Zone Actions { get; private init; }
    /// <summary>On a tablet the thumbs do not reach the middle: <see cref="Actions"/> stands beside <see cref="Buttons"/>.</summary>
    public bool ActionsAside { get; private init; }
    /// <summary>Bottom, middle: what is being said.</summary>
    public Zone Subtitle { get; private init; }
    /// <summary>Lower corner of the hand that steers: where the stick can be seen while nobody touches it.</summary>
    public Zone StickRest { get; private init; }
    /// <summary>Above it, only with a crew: two small buttons, mark and call.</summary>
    public Zone Calls { get; private init; }
    /// <summary>Wherever a thumb lands in it, the stick appears. Displays may lie over it, buttons win.</summary>
    public Zone Stick { get; private init; }

    /// <summary>The same with <see cref="Calls"/> in use: <see cref="Aid"/> stands beside the two buttons.</summary>
    public TouchPlan ForCrew()
    {
        var step = Calls.W + Gap;
        return this with { Aid = Aid with { X = LeftHanded ? Aid.X : Aid.X + step, W = Aid.W - step } };
    }

    /// <param name="size">Size of the controls from the settings, 1 = normal.</param>
    /// <returns>Nothing (default) without a touchscreen.</returns>
    public static TouchPlan Of(double width, double height, in ScreenShape shape, double size, bool leftHanded)
    {
        if (!shape.Touch) return default;
        var dp = shape.Dp;
        // In dp from here on; the safe area begins at (x0, y0).
        double x0 = shape.Left / dp, y0 = shape.Top / dp, w = (width - shape.Left - shape.Right) / dp, h = (height - shape.Top - shape.Bottom) / dp;
        var edge = Math.Clamp(h * 0.045 - 8, 8, 24);
        double left = x0 + edge, right = x0 + w - edge, top = y0 + edge, bottom = y0 + h - edge;
        double middleX = width / dp / 2, middleY = height / dp / 2;

        var button = Math.Max(Target, 54 * size);
        double Row(int n) => n * button + (n - 1) * Space;
        var rows = bottom - top - Row(3) - Target - 2 * Space >= 56 ? 3 : 2;
        // Four buttons have to fit there at a sensor head.
        var rest = Math.Max(2 * Target + Space, 108 * size);
        var columns = right - left - rest - 2 * Space - Row(3) >= 240 ? 3 : 2;

        var corner = new Zone(right - 2 * Target - Space, top, 2 * Target + Space, Target);
        var goalWidth = Math.Min(300, 0.36 * w);
        var goal = new Zone(left, top, goalWidth, Math.Min(0.32 * h, 150));
        var strip = new Zone(goal.Right + Space, top, corner.X - goal.Right - 2 * Space, Target);
        var cluster = Row(rows);
        var side = new Zone(0, corner.Bottom + Space, Math.Min(260, right - middleX - Middle - Space), 0);
        side = side with { X = right - side.W, H = Math.Min(bottom - Math.Max(cluster, leftHanded ? rest + Space + Target : 0) - Space - side.Y, 220) };

        double handWidth = Row(columns), leftWidth = leftHanded ? handWidth : rest, rightWidth = leftHanded ? rest : handWidth;
        var buttons = new Zone(leftHanded ? left : right - handWidth, bottom - cluster, handWidth, cluster);
        var stickRest = new Zone(leftHanded ? right - rest : left, bottom - rest, rest, rest);
        var pair = 2 * Target + Space;
        var calls = new Zone(leftHanded ? right - pair : left, stickRest.Y - Space - Target, pair, Target);
        double lineLeft = left + leftWidth + Space, lineWidth = right - rightWidth - Space - lineLeft;
        // In the middle of the picture as far as both sides leave room.
        double half = Math.Min(middleX - lineLeft, lineLeft + lineWidth - middleX);
        if (half >= 170) (lineLeft, lineWidth) = (middleX - Math.Min(half, 300), 2 * Math.Min(half, 300));
        var spoken = Math.Clamp(0.2 * h, 72, 110);
        var subtitle = new Zone(lineLeft, bottom - spoken, lineWidth, spoken);
        var room = subtitle.Y - Space - (middleY + Middle);
        var actionHeight = Math.Clamp(room, Target, 2 * Target + Space);
        var actions = new Zone(lineLeft, subtitle.Y - Space - actionHeight, lineWidth, actionHeight);

        var aside = width / dp > 1000;
        if (aside) actions = actions with { W = Math.Min(lineWidth, 400) };
        if (aside) actions = actions with { X = leftHanded ? buttons.Right + Space : buttons.X - Space - actions.W };

        // Both columns of a left-handed player are on the right: the upper one leaves something to the lower one.
        var aidBottom = Math.Min(stickRest.Y, actions.Y) - Space;
        if (leftHanded) side = side with { H = Math.Min(side.H, Math.Max(56, aidBottom - Space - 72 - side.Y)) };
        var stickTop = leftHanded ? side.Bottom + Space : goal.Bottom + Space;
        var stick = leftHanded ? new Zone(middleX + Middle, stickTop, x0 + w - middleX - Middle, y0 + h - stickTop) : new Zone(x0, stickTop, middleX - Middle - x0, y0 + h - stickTop);

        var aidTop = Math.Max(leftHanded ? side.Bottom + Space : goal.Bottom + Space, aidBottom - 190);
        var aid = new Zone(0, aidTop, Math.Min(260 + pair, leftHanded ? right - middleX - Middle : middleX - Middle - left), aidBottom - aidTop);
        aid = aid with { X = leftHanded ? right - aid.W : left };

        Zone Px(in Zone z) => new(z.X * dp, z.Y * dp, z.W * dp, z.H * dp);
        return new TouchPlan
        {
            Width = width, Height = height, Dp = dp, Safe = new Zone(shape.Left, shape.Top, w * dp, h * dp), Button = button * dp, Gap = Space * dp, Columns = columns, Rows = rows,
            LeftHanded = leftHanded, ActionsAside = aside, Goal = Px(goal), Strip = Px(strip), Corner = Px(corner), Side = Px(side), Aid = Px(aid), Buttons = Px(buttons), Actions = Px(actions), Subtitle = Px(subtitle),
            StickRest = Px(stickRest), Calls = Px(calls), Stick = Px(stick),
        };
    }
}
