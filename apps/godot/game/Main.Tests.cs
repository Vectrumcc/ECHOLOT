using System.Globalization;
using Echolot.Core;
using Echolot.Core.Account;
using Echolot.Core.Game;
using Echolot.Core.Story;
using Echolot.Game.Checks;
using Echolot.Game.Dev;
using Godot;

namespace Echolot.Game;

/// <summary>
/// Arguments after "--" for tests: --check Name (test, exit code 0 or 1), --shot view out.png (see Shot),
/// --autoplay normal|auto|ruhig|eilig [--from m1/anflug] [--until m2] [--speed 4] [--watch] [--pictures folder] (the bot plays, exit code 0 = without
/// errors; --watch lists long frames and compiled pipelines),
/// --crew folder [--seat 0…3] [--from stage] (one of several games on this computer, goes aboard by itself; see scripts/crew.sh and CrewWindow),
/// --quit-after seconds (closes the window like Alt+F4, see scripts/quit.sh),
/// --login http://127.0.0.1:8080 (another login service).
/// All but the last one play without an account. That is why this file, like all of Checks and dev, is not part of a finished game:
/// see Echolot.csproj.
/// </summary>
public partial class Main
{
    partial void TestSwitches(string[] args, ref bool taken)
    {
        taken = true;
        if (Option(args, "--check") is { } check) RunCheck(check);
        else if (Option(args, "--shot") is not null) TakeShots(args);
        else if (Option(args, "--autoplay") is { } style) RunBot(style, args);
        else if (CrewWindowOptions.Parse(name => Option(args, name)) is { } crew) RunCrew(crew);
        else if (Option(args, "--quit-after") is { } seconds) QuitAfter(double.Parse(seconds, CultureInfo.InvariantCulture));
        else if (Option(args, "--login") is { } service) SignIn(new AccountOptions { Folder = OS.GetUserDataDir(), Service = new Uri(service), Warn = Report });
        else taken = false;
    }

    /// <summary>The whole program for the check AccountWay, which plays the browser itself.</summary>
    internal PlayerAccount Begin(AccountOptions options, Action<string> browser)
    {
        OpenBrowser = browser;
        SignIn(options);
        return _account!;
    }

    internal GameSession Session => _session!;

    /// <summary>As if the program ended: the last upload, and nothing stays behind.</summary>
    internal async GameTask End()
    {
        _session!.Save();
        var closed = CloseAccount();
        while (!closed.IsDone) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        RemoveChild(_session);
        _session.QueueFree();
        (_session, _account) = (null, null);
    }

    private async void RunCheck(string name) => Quit(await Check.Execute(this, name));

    private async void TakeShots(string[] args)
    {
        var code = 1;
        try
        {
            code = await new Shot(this, args).Run();
        }
        catch (Exception e)
        {
            GD.Print("FAILED ", e);
        }
        Quit(code);
    }

    private async void QuitAfter(double seconds)
    {
        Start(new MemoryStorage());
        await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
        GD.Print("closing");
        GetTree().Root.PropagateNotification((int)NotificationWMCloseRequest);
    }

    private void RunCrew(CrewWindowOptions options)
    {
        // Without a screen a window has 64 × 64 pixels, and the credits would roll for half an hour.
        if (DisplayServer.GetName() == "headless") GetWindow().Size = new Vector2I(1280, 720);
        Start(options.Storage());
        AddChild(new CrewWindow(() => _session!, options));
    }

    private void RunBot(string style, string[] args)
    {
        var from = (Option(args, "--from") ?? "").Split('/');
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        var errors = new ErrorCounter();
        OS.AddLogger(errors);
        FrameWatch? watch = null;
        _session = new GameSession
        {
            Name = "Session",
            Storage = new MemoryStorage(),
            Seed = 12345,
            Leave = () => { },
            Quit = () => { },
            Autoplay = new BotOptions
            {
                Style = style,
                From = from[0].Length > 0 ? from[0] : null,
                Stage = from.Length > 1 ? from[1] : null,
                Until = Option(args, "--until") ?? "m2",
            },
            BotSpeed = int.Parse(Option(args, "--speed") ?? "1"),
            Pictures = Option(args, "--pictures"),
            BotDone = result =>
            {
                foreach (var note in result.Log) GD.Print($"{note.T,8:0.0}  {note.Kind} {note.What} {note.More}");
                foreach (var error in result.Errors) GD.Print("ERROR IN STORY ", error);
                watch?.Summary();
                var failures = _session!.Failures;
                foreach (var failure in failures) GD.Print("ERROR ", failure);
                GD.Print($"{result.Result} after {result.T / 60:0.0} min of play, {errors.Count} errors of the engine {errors.First}");
                Quit(result.Result == "ok" && result.Errors.Count == 0 && errors.Count == 0 && failures.Count == 0 ? 0 : 1);
            },
        };
        AddChild(_session);
        if (Array.IndexOf(args, "--watch") >= 0) AddChild(watch = new FrameWatch(_session));
    }
}
