namespace Echolot.Core.Account;

/// <summary>How things stand between this game and the account.</summary>
public enum Stand
{
    /// <summary>Just started: is somebody signed in, and does the service answer?</summary>
    Looking,
    /// <summary>Another game on this computer uses the account already.</summary>
    AlreadyRunning,
    /// <summary>Nobody has signed in here yet, and there is no internet.</summary>
    NeedsInternet,
    SignedOut,
    /// <summary>Signing in goes on in the browser.</summary>
    Browser,
    /// <summary>Asks for the turn; another computer may still have to save.</summary>
    Claiming,
    /// <summary>The service does not answer. The player decides whether to play without it.</summary>
    Offline,
    PlayingOffline,
    Playing,
    /// <summary>The game has to stop, because another computer plays or the session has ended. It still saves.</summary>
    Yielding,
    /// <summary>Another computer plays.</summary>
    Elsewhere,
    /// <summary>The saves are from a newer version of the game.</summary>
    Outdated,
    /// <summary>The program ends, and everything that could be uploaded is.</summary>
    Closed,
}

/// <summary>What the player wants, or the game for them.</summary>
public enum Wish
{
    TryAgain, SignIn, Cancel, PlayOffline,
    /// <summary>Play here and no longer on the other computer.</summary>
    ContinueHere,
    /// <summary>The game has saved and does not play any more.</summary>
    Yield,
    SignOut,
    /// <summary>Also if something is lost by it.</summary>
    SignOutAnyway,
    Close,
}

/// <summary>What happened before, if a page has to say it.</summary>
public enum Hint
{
    None,
    /// <summary>Signing in did not work.</summary>
    Failed,
    /// <summary>Nobody came back from the browser for ten minutes.</summary>
    TooLate,
    /// <summary>The session has ended, for example because the password was changed.</summary>
    Ended,
    /// <summary>Signing out would lose progress, because the service does not answer.</summary>
    WouldLose,
    /// <summary>Signing out would lose progress that the service does not take, for example because it is too large.</summary>
    WouldLoseForGood,
    /// <summary>The service does not answer, but it has everything.</summary>
    WouldNotTell,
}

/// <summary>The account as the pages see it. Called on the thread of the game; nothing here waits.</summary>
public interface IAccount
{
    Stand Stand { get; }
    Hint Hint { get; }
    /// <summary>Another number whenever something here has changed.</summary>
    int Version { get; }
    /// <summary>Of whoever is signed in, masked by the service. Empty = nobody.</summary>
    string Email { get; }
    /// <summary>What the browser has to open while the player signs in there.</summary>
    string Link { get; }
    void Do(Wish wish);

    /// <summary>The only thing that opens the main menu and everything behind it.</summary>
    bool MayPlay => Stand is Stand.Playing or Stand.PlayingOffline or Stand.Yielding;
}
