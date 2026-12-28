using Echolot.Core.Account;

namespace Echolot.Game.Dev;

/// <summary>The pages of the account, without a service and without a browser.</summary>
public partial class HudLab
{
    private static readonly string[] AccountStates =
    [
        "accwelcome", "accended", "accfailed", "acclate", "accinternet", "accbrowser", "accwait", "accoffline", "accelsewhere", "accold", "accmenu", "accsignout", "accsigning", "accloses", "acclosesall", "acctells", "accrunning",
    ];

    /// <summary>Does what a test says and writes down what the pages wish.</summary>
    internal sealed class PaperAccount(List<string> log) : IAccount
    {
        public Stand Stand { get; private set; } = Stand.Playing;
        public Hint Hint { get; private set; }
        public int Version { get; private set; }
        public string Email => "j…@example.com";
        public string Link => "https://login.example/authorize?client=godot&redirect_uri=http%3A%2F%2F127.0.0.1%3A40123%2Fcallback&state=" + new string('x', 43) + "&code_challenge=" + new string('y', 43) + "&code_challenge_method=S256&lang=en";
        public void Do(Wish wish) => log.Add(wish.ToString());

        public void Set(Stand stand, Hint hint = Hint.None)
        {
            (Stand, Hint) = (stand, hint);
            Version++;
        }
    }

    private PaperAccount? _account;
    /// <summary>Every state has somebody signed in, not only those of the account.</summary>
    internal bool SignedIn { get; set; }
    internal PaperAccount? Account => _account;

    private void AccountState(string state)
    {
        var (stand, hint) = state switch
        {
            "accwelcome" => (Stand.SignedOut, Hint.None),
            "accended" => (Stand.SignedOut, Hint.Ended),
            "accfailed" => (Stand.SignedOut, Hint.Failed),
            "acclate" => (Stand.SignedOut, Hint.TooLate),
            "accrunning" => (Stand.AlreadyRunning, Hint.None),
            "accinternet" => (Stand.NeedsInternet, Hint.None),
            "accbrowser" => (Stand.Browser, Hint.None),
            "accwait" => (Stand.Claiming, Hint.None),
            "accoffline" => (Stand.Offline, Hint.None),
            "accelsewhere" => (Stand.Elsewhere, Hint.None),
            "accold" => (Stand.Outdated, Hint.None),
            _ => (Stand.Playing, Hint.None),
        };
        _saved = true;
        _account!.Set(stand, hint);
        _ui.OpenMainMenu();
        if (state is "accsignout" or "accsigning") Choose("signout");
        if (state == "accsigning") Keys("Enter");
        if (state is not ("accloses" or "acclosesall" or "acctells")) return;
        _account.Set(Stand.Playing, state == "accloses" ? Hint.WouldLose : state == "acclosesall" ? Hint.WouldLoseForGood : Hint.WouldNotTell);
        Frame(0.1);
    }
}
