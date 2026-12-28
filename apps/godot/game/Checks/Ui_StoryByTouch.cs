using Echolot.Core.Story;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Checks;

/// <summary>
/// The bot plays the whole story on a phone, on the smallest screen there is. It does not use its fingers, but for everything it does there has to be
/// a control in reach at that moment: <see cref="TouchReach"/>.
/// </summary>
public sealed class Ui_StoryByTouch : StoryPlays
{
    private TouchReach? _reach;

    private protected override bool Phone => true;

    protected override async Task Run()
    {
        // Without a display the window has 64 × 64 pixels.
        var window = Root.GetWindow();
        var before = window.Size;
        window.Size = new Vector2I(1280, 720);
        await base.Run();
        window.Size = before;
        if (_reach is not { } reach)
        {
            Fail("the bot has not begun");
            return;
        }
        foreach (var gap in reach.Gaps()) Fail(gap);
        GD.Print($"info {reach.Count} uses of {string.Join(' ', reach.Actions)}");
        Expect(reach.Count > 100, "too few actions were seen, the check does not work");
    }

    private protected override void Begin(GameSession session) => session.Ui.Shape = size => ScreenShape.Bench(size.X, size.Y, 320, Cutout.Left);

    private protected override void After(GameSession session)
    {
        if (_reach is null && session.G.Get<Bot>("bot") is { } bot) _reach = new TouchReach(session.G, session.Ui.Touch, session.Story, bot) { Hidden = name => UiBench.Hidden(session.Ui, name) };
        _reach?.Frame();
    }
}
