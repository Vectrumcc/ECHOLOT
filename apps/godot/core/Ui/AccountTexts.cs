using Echolot.Core.Account;

namespace Echolot.Core.Ui;

/// <summary>What stands in place of the main menu as long as nobody may play here.</summary>
/// <param name="Entries">Their ids are wishes, or "again" (opens the browser once more) and "quit".</param>
public sealed record AccountPage(string Title, string Text, IReadOnlyList<MenuEntry> Entries);

/// <summary>Texts about the account. The browser version has the same ones in src/account/index.ts, as far as it needs them.</summary>
public static class AccountTexts
{
    private static MenuEntry Entry(Wish wish, string label) => new(wish.ToString(), label);
    private static string SignIn => Loc.L("Anmelden", "Sign in");
    private static string AnswersNot => Loc.L("Prüfe deine Internetverbindung oder warte einen Moment.", "Check your internet connection or wait a moment.");

    public static AccountPage Page(IAccount account)
    {
        var (title, text, entries) = Of(account.Stand, account.Hint);
        return new AccountPage(title, text, [.. entries, MenuTexts.Quit]);
    }

    private static (string Title, string Text, MenuEntry[] Entries) Of(Stand stand, Hint hint) => stand switch
    {
        Stand.SignedOut => hint switch
        {
            Hint.Ended => (Loc.L("Du bist abgemeldet", "You are signed out"),
                Loc.L("Melde dich wieder an, dann geht es weiter. Dein Fortschritt ist auf diesem Computer gespeichert.", "Sign in again to go on. Your progress is saved on this computer."),
                [Entry(Wish.SignIn, SignIn)]),
            Hint.Failed => (Loc.L("Das Anmelden hat nicht geklappt", "Signing in didn't work"), AnswersNot + " " + Loc.L("Fang dann noch einmal von vorn an.", "Then start again from the beginning."), [Entry(Wish.SignIn, SignIn)]),
            Hint.TooLate => (Loc.L("Das hat zu lange gedauert", "That took too long"), Loc.L("Das Spiel wartet zehn Minuten auf die Anmeldung im Browser. Fang einfach noch einmal von vorn an.", "The game waits ten minutes for you to sign in with the browser. Simply start again from the beginning."), [Entry(Wish.SignIn, SignIn)]),
            _ => (Loc.L("Willkommen an Bord", "Welcome aboard"),
                Loc.L("Melde dich an, dann ist deine Reise auf jedem Computer dieselbe. Dazu öffnet sich dein Browser. Wenn du noch kein Konto hast, legst du es dort an.",
                    "Sign in and your journey is the same on every computer. Your browser opens for that. If you don't have an account yet, you can create one there."),
                [Entry(Wish.SignIn, SignIn)]),
        },
        Stand.NeedsInternet => (Loc.L("Keine Verbindung", "No connection"), Loc.L("Zum Anmelden brauchst du einmal das Internet.", "You need the internet once to sign in.") + " " + AnswersNot, [Entry(Wish.TryAgain, Loc.L("Noch einmal versuchen", "Try again"))]),
        Stand.AlreadyRunning => (Loc.L("ECHOLOT läuft schon", "ECHOLOT is already running"),
            Loc.L("Spiel dort weiter oder beende es zuerst. Zwei gleichzeitig würden sich gegenseitig den Spielstand überschreiben.", "Go on playing there, or quit it first. Two at the same time would overwrite each other's saves."),
            [Entry(Wish.TryAgain, Loc.L("Noch einmal versuchen", "Try again"))]),
        Stand.Browser => (Loc.L("Weiter geht es im Browser", "Go on in your browser"),
            Loc.L("Melde dich auf der Seite an, die sich gerade geöffnet hat. Danach geht es hier von selbst weiter.", "Sign in on the page that has just opened. After that the game goes on by itself."),
            [new MenuEntry("again", Loc.L("Seite noch einmal öffnen", "Open the page again")), Entry(Wish.Cancel, MenuTexts.Cancel)]),
        Stand.Offline => (Loc.L("Du bist offline", "You are offline"),
            Loc.L("Dein Fortschritt wird auf diesem Computer gespeichert und beim nächsten Start mit Internet abgeglichen.", "Your progress is saved on this computer and synced the next time you start the game online."),
            [Entry(Wish.PlayOffline, Loc.L("Offline spielen", "Play offline"))]),
        Stand.Elsewhere => (Loc.L("Du spielst jetzt auf einem anderen Computer", "You are playing on another computer now"),
            Loc.L("Hier geht es mit dem neuesten Stand weiter, sobald du willst.", "Whenever you like, you can go on here from the newest save."),
            [Entry(Wish.ContinueHere, Loc.L("Hier weiterspielen", "Continue here"))]),
        Stand.Outdated => (Loc.L("Bitte aktualisiere ECHOLOT", "Please update ECHOLOT"), Loc.L("Dein Spielstand stammt aus einer neueren Fassung des Spiels. Mit ihr geht es weiter, er bleibt solange unverändert.", "Your save comes from a newer version of the game. Get that version to go on. Until then your save stays as it is."), []),
        _ => (Loc.L("Einen Moment", "One moment"), Loc.L("Dein Spielstand wird geholt. Wenn du gerade noch auf einem anderen Computer spielst, speichert der zuerst.", "Fetching your save. If you are still playing on another computer, that one saves first."), []),
    };

    // ---------- While signing in ----------

    public static string NoBrowser => Loc.L("Es hat sich kein Browser geöffnet? Dann öffne diesen Link selbst, auf diesem Computer:", "No browser opened? Then open this link yourself, on this computer:");
    public static string CopyLink => Loc.L("Link kopieren", "Copy link");

    // ---------- In the main menu ----------

    public static string SignedInAs(string email) => Loc.L($"Angemeldet als {email}", $"Signed in as {email}");
    public static MenuEntry SignOutEntry => new("signout", Loc.L("Abmelden", "Sign out"), Loc.L("Dein Spielstand bleibt in deinem Konto.", "Your progress stays in your account."));

    public static Question SignOut => new(Loc.L("Abmelden?", "Sign out?"),
        Loc.L("Dein Spielstand bleibt in deinem Konto und wird von diesem Computer entfernt.", "Your progress stays in your account and is removed from this computer."), Loc.L("Abmelden", "Sign out"));

    private static string Anyway => Loc.L("Trotzdem abmelden", "Sign out anyway");

    /// <summary>Signing out would lose something, or the service does not hear of it.</summary>
    public static Question SignOutAnyway(Hint hint) => hint switch
    {
        Hint.WouldLoseForGood => new(Loc.L("Nicht alles ist in deinem Konto", "Not everything is in your account"),
            Loc.L("Dein letzter Stand lässt sich nicht hochladen. Es gibt ihn nur auf diesem Computer, und beim Abmelden geht er verloren.",
                "Your last save can't be uploaded. It only exists on this computer and is lost when you sign out."), Anyway),
        Hint.WouldLose => new(Loc.L("Noch nicht alles ist hochgeladen", "Not everything has been uploaded yet"),
            Loc.L("Was auf diesem Computer noch offen ist, geht beim Abmelden verloren. Beim nächsten Start mit Internet lädt das Spiel es von selbst hoch.",
                "Whatever is still open on this computer is lost when you sign out. The next time you start the game online, it uploads it by itself."), Anyway),
        _ => new(Loc.L("Keine Verbindung", "No connection"),
            Loc.L("Dein Spielstand ist vollständig in deinem Konto. Auf diesem Computer kannst du dich jetzt abmelden, im Browser bleibst du aber angemeldet.",
                "Your progress is all in your account. You can sign out on this computer now, but you stay signed in with your browser."), Anyway),
    };

    public static string SigningOut => Loc.L("Du wirst abgemeldet", "Signing you out");
    public static string SigningOutText => Loc.L("Dein letzter Stand wird noch hochgeladen.", "Your last save is still being uploaded.");
}
