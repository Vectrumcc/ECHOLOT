using Echolot.Core.Account;
using Echolot.Core.Ui;
using Godot;

namespace Echolot.Game.Ui;

/// <summary>
/// The way into the main menu leads through the account: as long as nobody may play here, a page stands in its place, whoever opens the
/// menu. All ways into a game start from the main menu.
/// </summary>
public sealed partial class Menus
{
    /// <summary>So long the loading screen stays while the account is being asked, in s.</summary>
    private const float SettleWithin = 4;

    private Shell? _gate;
    private Stand _shown = Stand.Playing;
    private int _seen;
    private float _settled;
    private bool _wasFullScreen;

    /// <summary>The answer will be there in a moment: no page that is gone again at once.</summary>
    internal bool Settling => _settled < SettleWithin && actions.Account?.Stand is Stand.Looking or Stand.Claiming;

    /// <summary>Nobody may play, or something has changed that the menus have not seen yet.</summary>
    internal bool AccountWaits => actions.Account is { } account && (!account.MayPlay || account.Version != _seen);

    /// <summary>Shows the page of the account, if there has to be one.</summary>
    /// <returns>False = the main menu may open.</returns>
    private bool Gate()
    {
        if (actions.Account is not { } account) return false;
        _seen = account.Version;
        if (account.MayPlay)
        {
            Show(Stand.Playing);
            _gate = null;
            return false;
        }
        var stand = account.Stand;
        Show(stand);
        var page = AccountTexts.Page(account);
        var pane = new Pane(page.Title).Text(page.Text);
        if (stand == Stand.Browser)
        {
            var copy = new CopyButton(AccountTexts.CopyLink, () => account.Link);
            copy.Changed = () => pane.Refit(static () => { });
            pane.Text(AccountTexts.NoBrowser).Add(new LinkBlock(account.Link)).Buttons(copy);
        }
        Instead(page.Entries, id =>
        {
            if (id == "quit") actions.Quit?.Invoke();
            else if (id == "again") actions.OpenBrowser?.Invoke(account.Link);
            else account.Do(Enum.Parse<Wish>(id));
        }, pane, LanguageRow(false));
        return true;
    }

    /// <summary>A page in place of the main menu.</summary>
    private void Instead(IReadOnlyList<MenuEntry> entries, Action<string> chosen, Pane pane, SegmentRow? language = null)
    {
        ui.PopAll();
        _main = null;
        _gate = new Shell(title: true);
        _gate.SetItems(entries.Select(e => Item(e, () => chosen(e.Id))), language);
        ui.Push(_gate);
        _gate.ShowPane(pane);
    }

    /// <summary>The browser needs the screen, and afterwards the game has it back.</summary>
    private void Show(Stand stand)
    {
        var before = _shown;
        _shown = stand;
        if (stand == Stand.Browser && before != Stand.Browser)
        {
            _wasFullScreen = ui.FullScreen;
            if (_wasFullScreen) ui.FullScreen = false;
            actions.OpenBrowser?.Invoke(actions.Account!.Link);
        }
        else if (before == Stand.Browser && stand != Stand.Browser)
        {
            if (_wasFullScreen) ui.FullScreen = true;
            if (stand != Stand.SignedOut) DisplayServer.WindowMoveToForeground();
        }
    }

    /// <summary>Every frame: something may have happened to the account, also in the middle of a game.</summary>
    private void FollowAccount(float real)
    {
        if (actions.Account is not { } account) return;
        _settled += real;
        // Nothing is open yet, or a game is just beginning.
        if ((_main is null && _gate is null) || flow.Leaving || account.Version == _seen) return;
        _seen = account.Version;
        if (account.MayPlay)
        {
            if (_gate is not null)
            {
                ui.PopAll();
                _gate = null;
                MainMenu();
                Arrive();
            }
            if (account.Hint is Hint.WouldLose or Hint.WouldLoseForGood or Hint.WouldNotTell && _main is { } menu) AskAgain(menu, account);
            return;
        }
        actions.Memory.Forget();
        // Whoever signs in next has other journeys.
        _boarding = null;
        if (g.Crew is { } crew)
        {
            crew.Leave();
            return;
        }
        actions.Memory.Close(forGood: true);
        ui.PopAll();
        if (g.Mode != "menu")
        {
            // It has saved already, see GameSession.
            actions.LeaveGame?.Invoke();
            g.Pipeline.Fade = 1;
        }
        MainMenu();
    }

    private void SignOut(Wish how)
    {
        actions.Memory.Forget();
        actions.Memory.Close(forGood: true);
        actions.Account!.Do(how);
        // Nobody may begin a game meanwhile.
        Instead([MenuTexts.Quit], _ => actions.Quit?.Invoke(), new Pane(AccountTexts.SigningOut).Text(AccountTexts.SigningOutText));
    }

    private void AskAgain(Shell menu, IAccount account)
    {
        var question = AccountTexts.SignOutAnyway(account.Hint);
        menu.Choose("signout");
        // The question comes a while after the last one: whoever presses Enter once more must not lose anything by it.
        var pane = new Pane(question.Title).Text(question.Text).Buttons(
            new UiButton(UiButton.Look.Go, MenuTexts.Cancel, () =>
            {
                account.Do(Wish.Cancel);
                menu.ShowPane(null);
            }),
            new UiButton(UiButton.Look.Plain, question.Yes, () => SignOut(Wish.SignOutAnyway)));
        menu.ShowPane(pane);
        pane.Enter();
    }
}

/// <summary>A long address, broken wherever a line ends.</summary>
public sealed partial class LinkBlock(string link) : Block
{
    private const float FontSize = 0.85f, LineHeight = 1.4f;
    private Letters _font = null!;
    private int _perLine = 1;

    public override float Below => 0.6f;

    protected override float Arrange(float width)
    {
        _font = new Letters(Style.Mono, M.Font(FontSize));
        _perLine = Math.Max(1, (int)(Mathf.Min(width, 38 * M.Rem) / _font.Width("0")));
        return ((link.Length + _perLine - 1) / _perLine) * FontSize * LineHeight * M.Rem;
    }

    public override void _Draw()
    {
        var height = FontSize * LineHeight * M.Rem;
        for (var i = 0; i * _perLine < link.Length; i++) Pen.Text(this, _font, 0, _font.Baseline(i * height, height), link.Substring(i * _perLine, Math.Min(_perLine, link.Length - i * _perLine)), Style.Ink, Halo.None);
    }
}
