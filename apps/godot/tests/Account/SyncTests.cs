using System.Net;
using System.Text.Json.Nodes;
using Echolot.Core;
using Echolot.Core.Account;
using static Echolot.Tests.Account.AccountBench;

namespace Echolot.Tests.Account;

/// <summary>Saves stay the same on all computers of a player, whatever happens to the connection, the programs and the clocks.</summary>
public sealed class SyncTests : IDisposable
{
    private readonly AccountBench b = new();

    public void Dispose() => b.Dispose();

    private FakeService.Stored? There(SaveSlot? slot = null) => b.Jo.Saves.GetValueOrDefault((slot ?? SaveSlots.Journey).Name);

    private static void Stop(Computer c) => c.Do(Wish.Close);

    // ---------- The table ----------

    [Fact]
    public void Unchanged_and_the_same_version_does_nothing()
    {
        var c = b.Playing();
        c.Journey = Save();
        b.Run(100);
        Stop(c);
        var (version, puts) = (There()!.Version, b.Service.Count("PUT"));
        c.Start();
        b.Run(20_000);
        Assert.Equal(version, There()!.Version);
        Assert.Equal(puts, b.Service.Count("PUT"));
        Same(Save(), c.Journey);
    }

    [Fact]
    public void Unchanged_and_another_played_later_takes_the_one_of_the_service()
    {
        var one = b.Playing();
        one.Journey = Save();
        b.Run(100);
        Stop(one);
        var two = b.Playing();
        two.Journey = Save("m4");
        b.Run(100);
        Stop(two);
        one.Start();
        b.Run(1000);
        Same(Save("m4"), one.Journey);
        Same(Save("m4"), File.ReadAllText(one.SaveFile(b.Jo, SaveSlots.Journey)));
        Assert.Empty(b.Jo.Earlier);
    }

    [Fact]
    public void Unchanged_and_another_played_earlier_uploads_because_the_database_was_restored()
    {
        var c = b.Playing();
        c.Journey = Save("m1");
        b.Run(6000);
        var backup = b.Jo.Backup();
        c.Journey = Save("m2");
        b.Run(6000);
        Stop(c);
        b.Jo.Restore(backup);
        c.Start();
        b.Run(1000);
        Same(Save("m2"), c.Journey);
        Same(Save("m2"), There()!.Data);
    }

    [Fact]
    public void The_database_was_restored_to_a_time_before_the_first_save()
    {
        var c = b.Playing();
        c.Journey = Save("m2");
        b.Run(100);
        Stop(c);
        b.Jo.Restore([]);
        c.Start();
        b.Run(1000);
        Same(Save("m2"), There()!.Data);
    }

    [Fact]
    public void Changed_on_the_version_of_the_service_uploads_also_after_a_crash()
    {
        var c = b.Playing();
        c.Journey = Save("m1");
        b.Run(6000);
        b.Service.Down = true;
        c.Journey = Save("m2");
        c.Crash();
        b.Service.Down = false;
        Same(Save("m1"), There()!.Data);
        // The turn of the crashed game is still given out: that takes ten seconds at most.
        c.Start();
        b.Run(12_000);
        Same(Save("m2"), There()!.Data);
        Assert.Empty(b.Jo.Earlier);
    }

    /// <summary>Both play apart from each other, "one" without a connection.</summary>
    private (Computer One, Computer Two) Apart(string one, string two, bool oneLast)
    {
        var a = b.Playing();
        a.Journey = Save("m1");
        b.Run(100);
        Stop(a);
        var c = b.Playing();
        Same(Save("m1"), c.Journey);
        if (oneLast)
        {
            c.Journey = two;
            b.Run(100);
        }
        Stop(c);
        b.Service.Down = true;
        a.Start();
        b.Run(20_000);
        Assert.Equal(Stand.Offline, a.Account.Stand);
        a.Do(Wish.PlayOffline);
        Assert.Equal(Stand.PlayingOffline, a.Account.Stand);
        a.Journey = one;
        Stop(a);
        b.Service.Down = false;
        b.Skip(1000);
        if (!oneLast)
        {
            c.Start();
            b.Run(1000);
            c.Journey = two;
            b.Run(100);
            Stop(c);
        }
        return (a, c);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Both_changed_the_one_played_last_wins_and_the_other_goes_to_the_earlier_saves(bool offlineLast)
    {
        var (one, _) = Apart(Save("m2"), Save("m3"), offlineLast);
        one.Start();
        b.Run(1000);
        var (winner, loser) = offlineLast ? ("m2", "m3") : ("m3", "m2");
        Same(Save(winner), one.Journey);
        Same(Save(winner), There()!.Data);
        Same(Save(loser), Assert.Single(b.Jo.Earlier).Data);
        var puts = b.Service.Count("PUT");
        b.Run(20_000);
        Assert.Equal(puts, b.Service.Count("PUT"));
    }

    [Fact]
    public void Crews_that_changed_on_both_sides_are_merged_by_journey()
    {
        var now = b.Service.Now;
        var one = b.Playing();
        one.Set(SaveSlots.Crew, Journey("aaaaaaaa", now));
        b.Run(100);
        Stop(one);
        var two = b.Playing();
        two.Set(SaveSlots.Crews, $"[{Journey("aaaaaaaa", now + 500, 200)}]");
        two.Set(SaveSlots.Crew, Journey("bbbbbbbb", now));
        b.Run(6000);
        Stop(two);
        b.Service.Down = true;
        one.Start();
        b.Run(20_000);
        one.Do(Wish.PlayOffline);
        one.Set(SaveSlots.Crews, $"[{Journey("aaaaaaaa", now + 300, 150)}]");
        one.Set(SaveSlots.Crew, Journey("cccccccc", now));
        Stop(one);
        b.Service.Down = false;
        one.Start();
        b.Run(12_000);
        foreach (var (crew, crews) in new[] { (one.Storage.Get(SaveSlots.Crew.Key), one.Storage.Get(SaveSlots.Crews.Key)), (There(SaveSlots.Crew)!.Data, There(SaveSlots.Crews)!.Data) })
        {
            Assert.Equal(["cccccccc"], Ids(crew));
            Assert.Equal(["bbbbbbbb", "aaaaaaaa"], Ids(crews));
            Assert.Equal(200, (double)JsonNode.Parse(crews!)![1]!["save"]!["playTime"]!);
        }
        Assert.Contains(b.Jo.Earlier, e => e.Slot == "crew" && (double)JsonNode.Parse(e.Data)!["save"]!["playTime"]! == 150);
    }

    /// <summary>The other computer was cut off between its two uploads: a journey has moved, but only one of the two slots knows.</summary>
    [Fact]
    public void A_journey_that_moved_between_the_slots_is_neither_lost_nor_there_twice()
    {
        var c = b.Playing();
        c.Set(SaveSlots.Crew, Journey("cccccccc", 0));
        b.Run(100);
        b.Service.Down = true;
        c.Set(SaveSlots.Crews, $"[{Journey("aaaaaaaa", b.Service.Now - 50_000)}]");
        c.Crash();
        b.Service.Down = false;
        b.Skip(20_000);
        b.Jo.Saves["crew"] = new FakeService.Stored(Guid.NewGuid(), b.Service.Now, Journey("aaaaaaaa", b.Service.Now, 300), "web");
        c.Start();
        b.Run(6000);
        Assert.Equal(["aaaaaaaa"], Ids(There(SaveSlots.Crew)!.Data));
        Assert.Equal(["cccccccc"], Ids(There(SaveSlots.Crews)!.Data));
    }

    [Fact]
    public void Merging_keeps_four_journeys_and_drops_the_shortest()
    {
        var (crew, crews, lost) = SaveSlots.Merge(Journey("aaaaaaaa", 10, 5), $"[{Journey("bbbbbbbb", 9, 50)},{Journey("cccccccc", 8, 1)}]", Journey("dddddddd", 7, 60), $"[{Journey("eeeeeeee", 6, 70)},7,null]");
        Assert.Equal(["aaaaaaaa"], Ids(crew));
        Assert.Equal(["bbbbbbbb", "dddddddd", "eeeeeeee"], Ids(crews));
        Assert.Equal(["cccccccc"], lost.SelectMany(Ids));
    }

    // ---------- New journeys ----------

    [Fact]
    public void A_new_journey_puts_the_old_one_under_the_earlier_saves()
    {
        var c = b.Playing();
        c.Journey = Save("m5");
        b.Run(6000);
        c.Journey = null;
        c.Journey = Save("m0", 0);
        b.Run(6000);
        Same(Save("m0", 0), There()!.Data);
        Same(Save("m5"), Assert.Single(b.Jo.Earlier).Data);
        c.Journey = Save("m0", 1);
        b.Run(6000);
        Assert.Single(b.Jo.Earlier);
    }

    [Fact]
    public void A_new_journey_also_keeps_what_the_service_never_got()
    {
        var c = b.Playing();
        c.Journey = Save("m4");
        b.Run(100);
        Stop(c);
        b.Service.Down = true;
        c.Start();
        b.Run(20_000);
        c.Do(Wish.PlayOffline);
        c.Journey = Save("m5");
        c.Journey = null;
        c.Journey = Save("m0", 0);
        c.Crash();
        b.Service.Down = false;
        c.Start();
        b.Run(1000);
        Same(Save("m0", 0), There()!.Data);
        Assert.Equal(2, b.Jo.Earlier.Count);
        foreach (var step in new[] { "m4", "m5" }) Assert.Contains(b.Jo.Earlier, e => SaveSlots.Same(e.Data, Save(step)));
        Assert.False(File.Exists(Path.Combine(c.SaveFolder(b.Jo), LocalSaves.AsideKey + ".json")));
    }

    [Fact]
    public void The_key_for_the_seat_stays_here_and_the_journey_has_the_time_of_the_service()
    {
        var c = b.Computer(false);
        c.Wrong = -86_400_000;
        b.SignedIn(c, b.Jo);
        c.Start();
        b.Run(1000);
        c.Set(SaveSlots.Crew, Journey("aaaaaaaa", b.Service.Now + c.Wrong));
        b.Run(100);
        var there = JsonNode.Parse(There(SaveSlots.Crew)!.Data!)!;
        Assert.Equal("", (string?)there["key"]);
        Assert.InRange((long)there["at"]!, b.Service.Now - 200, b.Service.Now);
        Stop(c);
        b.Service.Down = true;
        c.Start();
        b.Run(20_000);
        c.Do(Wish.PlayOffline);
        c.Set(SaveSlots.Crew, Journey("aaaaaaaa", b.Service.Now + c.Wrong, 200));
        var played = b.Service.Now;
        Stop(c);
        b.Service.Down = false;
        b.Skip(3_600_000);
        c.Start();
        b.Run(1000);
        Assert.InRange((long)JsonNode.Parse(There(SaveSlots.Crew)!.Data!)!["at"]!, played - 1000, played + 1000);
    }

    /// <summary>Another game with the same account, newer than this one, wrote in between although this one has the turn.</summary>
    [Fact]
    public void A_save_of_a_newer_game_is_not_overwritten_while_playing_either()
    {
        var c = b.Playing();
        const string newer = """{"v":2,"step":"m1"}""";
        b.Jo.Saves["journey"] = new FakeService.Stored(Guid.NewGuid(), b.Service.Now, newer, "web");
        c.Journey = Save("m1");
        b.Run(20_000);
        Assert.Equal(newer, There()!.Data);
    }

    // ---------- Connection ----------

    [Fact]
    public void Uploads_at_most_every_five_seconds_and_always_the_newest()
    {
        var c = b.Playing();
        for (var i = 0; i < 40; i++)
        {
            c.Journey = Save("m1", i);
            b.Run(500);
        }
        Assert.InRange(b.Service.Count("PUT"), 4, 5);
        b.Run(5000);
        Same(Save("m1", 39), There()!.Data);
    }

    [Fact]
    public void A_lost_connection_does_not_stop_the_game_and_is_tried_again_ever_less_often()
    {
        var c = b.Playing();
        b.Service.Down = true;
        var tried = 0;
        b.Service.Down = false;
        b.Service.Instead = _ =>
        {
            tried++;
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        };
        c.Journey = Save("m1");
        b.Run(300_000);
        Assert.Equal(Stand.Playing, c.Account.Stand);
        Assert.InRange(tried, 10, 20);
        b.Service.Instead = _ => null;
        b.Run(31_000);
        Same(Save("m1"), There()!.Data);
        Assert.Equal(Stand.Playing, c.Account.Stand);
    }

    [Fact]
    public void An_answer_that_got_lost_does_not_make_a_conflict()
    {
        var c = b.Playing();
        b.Service.Swallow = r => r.Method == HttpMethod.Put;
        c.Journey = Save("m1");
        b.Run(100);
        b.Service.Swallow = _ => false;
        c.Journey = Save("m2");
        b.Run(10_000);
        Same(Save("m2"), There()!.Data);
        Assert.Empty(b.Jo.Earlier);
    }

    [Fact]
    public void An_answer_that_got_lost_before_a_crash_does_not_make_a_conflict()
    {
        var c = b.Playing();
        b.Service.Swallow = r => r.Method == HttpMethod.Put;
        c.Journey = Save("m1");
        b.Run(100);
        c.Crash();
        b.Service.Swallow = _ => false;
        c.Start();
        b.Run(12_000);
        Same(Save("m1"), c.Journey);
        Assert.Equal(1, b.Service.Count("PUT"));
        Assert.Empty(b.Jo.Earlier);
    }

    [Fact]
    public void After_a_start_without_a_connection_the_game_stays_offline()
    {
        var c = b.Playing();
        c.Journey = Save("m1");
        b.Run(100);
        Stop(c);
        b.Service.Down = true;
        c.Start();
        b.Run(20_000);
        Assert.Equal(Stand.Offline, c.Account.Stand);
        Assert.False(c.I.MayPlay);
        Assert.Null(c.Journey);
        c.Do(Wish.PlayOffline);
        Same(Save("m1"), c.Journey);
        b.Service.Down = false;
        var before = b.Service.Log.Count;
        c.Journey = Save("m2");
        b.Run(60_000);
        Assert.Equal(Stand.PlayingOffline, c.Account.Stand);
        Assert.Equal(before, b.Service.Log.Count);
        Stop(c);
        c.Start();
        b.Run(1000);
        Assert.Equal(Stand.Playing, c.Account.Stand);
        Same(Save("m2"), There()!.Data);
    }

    [Fact]
    public void Closing_uploads_what_is_open_and_lets_go_of_the_turn()
    {
        var c = b.Playing();
        c.Journey = Save("m1");
        b.Run(100);
        c.Journey = Save("m2");
        Stop(c);
        Assert.Equal(Stand.Closed, c.Account.Stand);
        Same(Save("m2"), There()!.Data);
        Assert.Null(b.Jo.Turn);
    }

    [Fact]
    public void Too_many_requests_are_no_reason_to_stop()
    {
        var c = b.Playing();
        b.Service.Instead = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { { "Retry-After", "7" } } };
        c.Journey = Save("m1");
        b.Run(200);
        b.Service.Instead = _ => null;
        var before = b.Service.Log.Count;
        b.Run(6000);
        Assert.Equal(before, b.Service.Log.Count);
        b.Run(2000);
        Same(Save("m1"), There()!.Data);
    }

    [Fact]
    public void A_state_the_service_does_not_take_stays_here_and_is_not_sent_again()
    {
        var c = b.Playing();
        var large = Save("m1", 1, $",\"more\":\"{new string('x', 70_000)}\"");
        c.Journey = large;
        b.Run(60_000);
        Assert.Equal(1, b.Service.Count("PUT"));
        Assert.Equal(Stand.Playing, c.Account.Stand);
        Assert.NotEmpty(c.Warnings);
        Same(large, c.Journey);
        c.Journey = Save("m2");
        b.Run(1000);
        Same(Save("m2"), There()!.Data);
    }

    // ---------- Two computers ----------

    [Fact]
    public void The_second_computer_goes_on_exactly_where_the_first_one_was()
    {
        var one = b.Playing();
        one.Journey = Save("m1");
        b.Run(1000);
        var two = b.Computer(false);
        b.SignedIn(two, b.Jo);
        two.Start();
        b.Run(3000);
        Assert.Equal(Stand.Yielding, one.Account.Stand);
        Assert.True(one.I.MayPlay);
        // The game saves and says so.
        one.Journey = Save("m2");
        one.Do(Wish.Yield);
        Assert.Equal(Stand.Elsewhere, one.Account.Stand);
        one.Journey = Save("m9");
        b.Run(600);
        Assert.Equal(Stand.Playing, two.Account.Stand);
        Same(Save("m2"), two.Journey);
        Assert.Empty(b.Jo.Earlier);

        two.Journey = Save("m3");
        b.Run(100);
        one.Do(Wish.ContinueHere);
        b.Run(3000);
        two.Do(Wish.Yield);
        b.Run(600);
        Assert.Equal(Stand.Playing, one.Account.Stand);
        Same(Save("m3"), one.Journey);
        // What "one" wrote after it had stopped counts nowhere.
        Assert.Empty(b.Jo.Earlier);
    }

    [Fact]
    public void A_game_that_does_not_get_round_to_saving_still_lets_go()
    {
        var one = b.Playing();
        one.Journey = Save("m1");
        b.Run(100);
        var two = b.Computer(false);
        b.SignedIn(two, b.Jo);
        two.Start();
        b.Run(8000);
        Assert.Equal(Stand.Elsewhere, one.Account.Stand);
        Assert.Equal(Stand.Playing, two.Account.Stand);
        Same(Save("m1"), two.Journey);
    }

    [Fact]
    public void A_session_that_ended_while_the_computer_slept_does_not_make_an_old_state_new()
    {
        var one = b.Playing();
        one.Journey = Save("m1");
        b.Run(6000);
        var asleep = one.Account;
        one.Crash();
        b.Skip(3_600_000);
        var two = b.Playing();
        two.Journey = Save("m5");
        b.Run(100);
        Stop(two);
        // The password was changed meanwhile.
        b.Service.EndSessions(b.Jo);
        b.Skip(3_600_000);
        Assert.True(asleep.Step() > 0);
        Assert.Equal(Stand.Yielding, asleep.Stand);
        asleep.Storage.Set(SaveGame.Key, Save("m1", 101));
        // It may save more than once before it stops.
        asleep.Storage.Set(SaveGame.Key, Save("m1", 102));
        asleep.Do(Wish.Yield);
        asleep.Step();
        Assert.Equal((Stand.SignedOut, Hint.Ended), (asleep.Stand, asleep.Hint));
        // Signed in again.
        b.SignedIn(one, b.Jo);
        one.Start();
        b.Run(1000);
        Same(Save("m5"), one.Journey);
        Same(Save("m5"), There()!.Data);
        Assert.Contains(b.Jo.Earlier, e => SaveSlots.Same(e.Data, Save("m1", 102)));
    }

    [Fact]
    public void A_computer_that_wakes_up_and_saves_at_once_does_not_make_an_old_state_new()
    {
        var one = b.Playing();
        one.Journey = Save("m1");
        b.Run(6000);
        var asleep = one.Account;
        one.Crash();
        b.Skip(3_600_000);
        var two = b.Playing();
        two.Journey = Save("m5");
        b.Run(100);
        Stop(two);
        b.Skip(3_600_000);
        // The game is quicker than the question whose turn it is.
        asleep.Storage.Set(SaveGame.Key, Save("m1", 101));
        asleep.Step();
        Assert.Equal(Stand.Yielding, asleep.Stand);
        asleep.Do(Wish.Yield);
        asleep.Step();
        asleep.Do(Wish.ContinueHere);
        for (var i = 0; i < 5 && asleep.Stand != Stand.Playing; i++) asleep.Step();
        Same(Save("m5"), asleep.Storage.Get(SaveGame.Key));
        Same(Save("m5"), There()!.Data);
    }

    [Fact]
    public void A_journey_with_a_crew_that_was_brought_back_wins_over_what_was_played_before()
    {
        var c = b.Playing();
        c.Set(SaveSlots.Crew, Journey("aaaaaaaa", b.Service.Now, 100));
        b.Run(6000);
        c.Set(SaveSlots.Crew, Journey("aaaaaaaa", b.Service.Now, 200));
        c.Crash();
        b.Skip(3_600_000);
        // The account page gives the earlier state a new version and the time now. Its text stays as it was.
        var was = b.Jo.Saves["crew"];
        b.Jo.Saves["crew"] = was with { Version = Guid.NewGuid(), PlayedAt = b.Service.Now };
        c.Start();
        b.Run(1000);
        Assert.Equal(100, (double)JsonNode.Parse(c.Storage.Get(SaveSlots.Crew.Key)!)!["save"]!["playTime"]!);
        Assert.Contains(b.Jo.Earlier, e => JsonNode.Parse(e.Data)!["save"]?["playTime"]?.GetValue<double>() == 200);
    }

    [Fact]
    public void Nobody_else_on_the_computer_can_read_the_saves()
    {
        if (OperatingSystem.IsWindows()) return;
        var c = b.Playing();
        c.Journey = Save("m1");
        c.Journey = null;
        c.Journey = Save("m2");
        c.Storage.Set("echolot.settings.v1", "{}");
        b.Run(100);
        const UnixFileMode file = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        Assert.Equal(file | UnixFileMode.UserExecute, File.GetUnixFileMode(c.SaveFolder(b.Jo)));
        var files = Directory.GetFiles(c.SaveFolder(b.Jo));
        Assert.Contains(c.SaveFile(b.Jo, SaveSlots.Journey), files);
        foreach (var f in files) Assert.Equal(file, File.GetUnixFileMode(f));
        // Everything else of the game stays as it was.
        Assert.NotEqual(file, File.GetUnixFileMode(c.File("echolot.settings.v1.json")));
    }

    [Fact]
    public void A_computer_that_slept_does_not_win_with_an_old_state()
    {
        var one = b.Playing();
        one.Journey = Save("m1");
        b.Run(6000);
        // "one" sleeps, "two" plays on and stops.
        var asleep = one.Account;
        one.Crash();
        b.Skip(3_600_000);
        var two = b.Playing();
        two.Journey = Save("m5");
        b.Run(100);
        Stop(two);
        b.Skip(3_600_000);
        Assert.True(asleep.Step() > 0);
        Assert.Equal(Stand.Yielding, asleep.Stand);
        asleep.Storage.Set(SaveGame.Key, Save("m1", 101));
        asleep.Do(Wish.Yield);
        asleep.Step();
        Assert.Equal(Stand.Elsewhere, asleep.Stand);
        Assert.Contains(b.Jo.Earlier, e => SaveSlots.Same(e.Data, Save("m1", 101)));
        asleep.Do(Wish.ContinueHere);
        for (var i = 0; i < 5 && asleep.Stand != Stand.Playing; i++) asleep.Step();
        Same(Save("m5"), asleep.Storage.Get(SaveGame.Key));
        Same(Save("m5"), There()!.Data);
    }

    /// <summary>"One" sleeps while "two" plays on to m5 and stops.</summary>
    private (Computer One, PlayerAccount Asleep) Slept(bool offline = false)
    {
        var one = b.Playing();
        one.Journey = Save("m1");
        b.Run(6000);
        if (offline)
        {
            Stop(one);
            b.Service.Down = true;
            one.Start();
            b.Run(20_000);
            one.Do(Wish.PlayOffline);
            b.Run(60_000);
            b.Service.Down = false;
        }
        var asleep = one.Account;
        one.Crash();
        b.Skip(3_600_000);
        var two = b.Playing();
        two.Journey = Save("m5");
        b.Run(100);
        Stop(two);
        b.Skip(8 * 3_600_000);
        return (one, asleep);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void A_computer_that_wakes_up_without_a_network_does_not_make_an_old_state_new(bool asksFirst, bool offline)
    {
        var (one, asleep) = Slept(offline);
        b.Service.Down = true;
        if (asksFirst) asleep.Step();
        asleep.Storage.Set(SaveGame.Key, Save("m1", 101));
        for (var i = 0; i < 10; i++)
        {
            b.Skip(5000);
            asleep.Step();
        }
        // Still the same night, however often the game saves and asks.
        asleep.Storage.Set(SaveGame.Key, Save("m1", 102));
        asleep.Do(Wish.Close);
        asleep.Step();
        b.Service.Down = false;
        one.Start();
        b.Run(12_000);
        Same(Save("m5"), There()!.Data);
        Same(Save("m5"), one.Journey);
        Assert.Contains(b.Jo.Earlier, e => SaveSlots.Same(e.Data, Save("m1", 102)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hours_without_a_connection_count_as_played(bool fromTheStart)
    {
        var one = b.Playing();
        one.Journey = Save("m1");
        b.Run(6000);
        if (fromTheStart)
        {
            Stop(one);
            b.Service.Down = true;
            one.Start();
            b.Run(20_000);
            // The page with the warning may stand there for a while.
            b.Skip(600_000);
            one.Do(Wish.PlayOffline);
        }
        b.Service.Down = true;
        b.Run(1_800_000);
        one.Journey = Save("m6");
        var at = b.Service.Now;
        Stop(one);
        Assert.InRange(new LocalSaves(one.SaveFolder(b.Jo)).Read(SaveSlots.Journey).Note.PlayedAt, at - 1000, at);
    }

    [Fact]
    public void After_the_service_has_confirmed_the_turn_a_save_counts_as_now_again()
    {
        var one = b.Playing();
        one.Journey = Save("m1");
        b.Run(6000);
        b.Skip(3_600_000);
        one.Wake();
        b.Run(6000);
        one.Journey = Save("m2");
        b.Run(6000);
        Assert.InRange(There()!.PlayedAt, b.Service.Now - 7000, b.Service.Now);
    }

    // ---------- The same computer twice ----------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_second_game_on_the_same_computer_touches_nothing(bool offline)
    {
        var c = b.Playing();
        c.Journey = Save("m1");
        b.Run(6000);
        if (offline)
        {
            Stop(c);
            b.Service.Down = true;
            c.Start();
            b.Run(20_000);
            c.Do(Wish.PlayOffline);
            b.Service.Down = false;
        }
        var requests = b.Service.Log.Count;
        var second = b.Second(c);
        b.Run(0);
        var stand = c.Account.Stand;
        Assert.Equal(Stand.AlreadyRunning, second.Account.Stand);
        Assert.False(second.I.MayPlay);
        second.Journey = Save("m9");
        foreach (var wish in Enum.GetValues<Wish>()) if (wish != Wish.Close) second.Do(wish);
        Assert.Equal((Stand.AlreadyRunning, "", null), (second.Account.Stand, second.Account.Email, second.Journey));
        Assert.Equal(requests, b.Service.Log.Count);
        Assert.Equal(stand, c.Account.Stand);
        c.Journey = Save("m5");
        second.Do(Wish.Close);
        // Closing the second one does not open the door for a third.
        var third = b.Second(c);
        b.Run(0);
        Assert.Equal(Stand.AlreadyRunning, third.Account.Stand);
        Stop(c);
        third.Do(Wish.TryAgain);
        b.Run(12_000);
        Assert.Equal(Stand.Playing, third.Account.Stand);
        Same(Save("m5"), third.Journey);
        Same(Save("m5"), There()!.Data);
    }

    [Fact]
    public void After_a_crash_the_next_start_is_not_locked_out()
    {
        var c = b.Playing();
        c.Crash();
        c.Start();
        b.Run(12_000);
        Assert.Equal(Stand.Playing, c.Account.Stand);
    }

    [Fact]
    public void Without_a_place_for_the_lock_the_game_goes_on()
    {
        var c = b.Computer(false);
        b.SignedIn(c, b.Jo);
        Directory.CreateDirectory(c.File(FolderLock.Name));
        c.Start();
        b.Run(1000);
        Assert.Equal(Stand.Playing, c.Account.Stand);
        Assert.NotEmpty(c.Warnings);
    }

    // ---------- Closing early ----------

    [Fact]
    public void Closing_while_asking_for_the_turn_withdraws_the_question()
    {
        var one = b.Playing();
        var two = b.Computer(false);
        b.SignedIn(two, b.Jo);
        two.Start();
        b.Run(100);
        Assert.Equal(Stand.Claiming, two.Account.Stand);
        two.Do(Wish.Close);
        Assert.Equal(Stand.Closed, two.Account.Stand);
        Assert.Equal(1, b.Service.Count("DELETE /api/play/"));
        one.Do(Wish.Close);
    }

    private sealed class Silent : HttpMessageHandler
    {
        public int Asked;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Interlocked.Increment(ref Asked);
            await Task.Delay(Timeout.Infinite, stop);
            throw new InvalidOperationException();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Closing_does_not_wait_for_a_service_that_says_nothing(bool signedIn)
    {
        var c = b.Computer(false);
        if (signedIn) b.SignedIn(c, b.Jo);
        var silent = new Silent();
        using var account = new PlayerAccount(new AccountOptions { Folder = c.Folder, Service = FakeService.Address, Handler = silent });
        var thread = new Thread(account.Run) { IsBackground = true };
        thread.Start();
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref silent.Asked) > 0, 5000));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        account.Do(Wish.Close);
        Assert.True(thread.Join(5000));
        Assert.Equal(Stand.Closed, account.Stand);
        Assert.InRange(clock.ElapsedMilliseconds, 0, 1800);
    }

    // ---------- What the service does not take ----------

    [Theory]
    [InlineData(true, Hint.WouldLoseForGood)]
    [InlineData(false, Hint.WouldLose)]
    public void Signing_out_only_promises_an_upload_that_will_happen(bool tooLarge, Hint hint)
    {
        var c = b.Playing();
        c.Journey = Save("m1", 100, tooLarge ? $",\"x\":\"{new string('x', 70_000)}\"" : "");
        if (!tooLarge) b.Service.Down = true;
        b.Run(100);
        c.Do(Wish.SignOut);
        Assert.Equal((Stand.Playing, hint), (c.Account.Stand, c.Account.Hint));
        // Also without a connection the service would not take it the next time.
        c.Do(Wish.Cancel);
        b.Service.Down = true;
        c.Do(Wish.SignOut);
        Assert.Equal((Stand.Playing, hint), (c.Account.Stand, c.Account.Hint));
        var upload = Core.Ui.AccountTexts.SignOutAnyway(hint).Text.Contains(Loc.L("lädt", "uploads"), StringComparison.Ordinal);
        Assert.Equal(!tooLarge, upload);
    }

    /// <summary>As the browser version does: other crews of another game are not thrown away by the ones here.</summary>
    [Fact]
    public void Journeys_with_crews_that_somebody_else_stored_meanwhile_are_kept()
    {
        var c = b.Playing();
        var now = b.Service.Now;
        c.Set(SaveSlots.Crew, Journey("aaaaaaaa", now, 100));
        c.Set(SaveSlots.Crews, $"[{Journey("bbbbbbbb", now - 1000, 50)}]");
        b.Run(6000);
        b.Jo.Saves["crews"] = new FakeService.Stored(Guid.NewGuid(), now, $"[{Journey("cccccccc", now - 500, 60)},{Journey("bbbbbbbb", now - 5000, 40)},{Journey("aaaaaaaa", now - 5000, 10)},{Journey("dddddddd", now - 9000, 5)}]", "web");
        c.Set(SaveSlots.Crews, $"[{Journey("bbbbbbbb", now - 1000, 50)},{Journey("eeeeeeee", now - 2000, 70)}]");
        b.Run(12_000);
        foreach (var text in new[] { c.Storage.Get(SaveSlots.Crews.Key), There(SaveSlots.Crews)!.Data }) Assert.Equal(["cccccccc", "bbbbbbbb", "eeeeeeee"], Ids(text));
        Assert.Equal(50, (double)JsonNode.Parse(There(SaveSlots.Crews)!.Data!)![1]!["save"]!["playTime"]!);
        // What did not fit, and the older state of the same journey, can be brought back.
        var earlier = b.Jo.Earlier.Where(e => e.Slot == "crew").Select(e => (double)JsonNode.Parse(e.Data)!["save"]!["playTime"]!).ToList();
        Assert.Contains(5, earlier);
        Assert.Contains(40, earlier);
        Assert.DoesNotContain(50, earlier);
    }

    // ---------- Session, disk, clock ----------

    [Fact]
    public void An_ended_session_keeps_the_saves_and_asks_for_a_new_sign_in()
    {
        var c = b.Playing();
        c.Journey = Save("m1");
        b.Run(6000);
        b.Service.EndSessions(b.Jo);
        b.Run(3000);
        Assert.Equal(Stand.Yielding, c.Account.Stand);
        // The game saves once more before it stops.
        c.Journey = Save("m2");
        c.Do(Wish.Yield);
        Assert.Equal((Stand.SignedOut, Hint.Ended, ""), (c.Account.Stand, c.Account.Hint, c.Account.Email));
        Assert.False(c.I.MayPlay);
        Assert.Null(c.Journey);
        b.SignedIn(c, b.Jo);
        c.Start();
        b.Run(1000);
        Same(Save("m2"), c.Journey);
        Same(Save("m2"), There()!.Data);
    }

    [Fact]
    public void Two_players_on_one_computer_do_not_see_each_other()
    {
        var kim = new FakeService.Player("k…@example.com");
        var c = b.Playing();
        c.Journey = Save("m1");
        b.Service.EndSessions(b.Jo);
        b.Run(7000);
        Assert.Equal(Stand.SignedOut, c.Account.Stand);
        b.SignedIn(c, kim);
        c.Start();
        b.Run(1000);
        Assert.Null(c.Journey);
        c.Journey = Save("m7");
        b.Run(1000);
        Stop(c);
        Same(Save("m7"), kim.Saves["journey"].Data);
        b.SignedIn(c, b.Jo);
        c.Start();
        b.Run(1000);
        Same(Save("m1"), c.Journey);
        Same(Save("m1"), There()!.Data);
    }

    [Fact]
    public void Signing_out_uploads_and_removes_everything_from_this_computer()
    {
        var c = b.Playing();
        c.Storage.Set("echolot.settings.v1", "{}");
        c.Journey = Save("m1");
        b.Run(100);
        c.Journey = Save("m2");
        c.Do(Wish.SignOut);
        Assert.Equal((Stand.SignedOut, Hint.None), (c.Account.Stand, c.Account.Hint));
        Same(Save("m2"), There()!.Data);
        Assert.False(b.Service.Knows(b.Jo));
        Assert.False(Directory.Exists(c.SaveFolder(b.Jo)));
        Assert.False(File.Exists(c.File(SessionFile.Name)));
        Assert.Equal("{}", c.Storage.Get("echolot.settings.v1"));
    }

    [Fact]
    public void Signing_out_without_a_connection_asks_before_it_throws_anything_away()
    {
        var c = b.Playing();
        b.Service.Down = true;
        c.Journey = Save("m1");
        c.Do(Wish.SignOut);
        Assert.Equal((Stand.Playing, Hint.WouldLose), (c.Account.Stand, c.Account.Hint));
        Same(Save("m1"), c.Journey);
        c.Do(Wish.Cancel);
        Assert.Equal((Stand.Playing, Hint.None), (c.Account.Stand, c.Account.Hint));
        c.Do(Wish.SignOutAnyway);
        Assert.Equal(Stand.SignedOut, c.Account.Stand);
        Assert.False(Directory.Exists(c.SaveFolder(b.Jo)));
        Assert.False(File.Exists(c.File(SessionFile.Name)));
    }

    [Fact]
    public void Signing_out_without_a_connection_says_when_nothing_would_be_lost()
    {
        var c = b.Playing();
        b.Service.Down = true;
        c.Do(Wish.SignOut);
        Assert.Equal((Stand.Playing, Hint.WouldNotTell), (c.Account.Stand, c.Account.Hint));
    }

    [Fact]
    public void A_full_disk_does_not_keep_the_newest_state_from_the_service()
    {
        var c = b.Playing();
        c.Journey = Save("m1");
        b.Run(6000);
        // A folder where the file has to go: nothing can be written there any more, by nobody.
        var note = Path.Combine(c.SaveFolder(b.Jo), LocalSaves.NoteKey + ".json");
        File.Delete(note);
        Directory.CreateDirectory(Path.Combine(note, "x"));
        Assert.ThrowsAny<Exception>(() => c.Journey = Save("m2"));
        c.Wake();
        b.Run(6000);
        Same(Save("m2"), There()!.Data);
        Same(Save("m2"), c.Journey);
        Assert.Equal(Stand.Playing, c.Account.Stand);
        Assert.NotEmpty(c.Warnings);
        // Another computer asks for the turn while nothing can be stored or uploaded: afterwards the memory still counts.
        b.Service.Instead = r => r.Method == HttpMethod.Put ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : null;
        Assert.ThrowsAny<Exception>(() => c.Journey = Save("m2", 101));
        b.Jo.Turn = null;
        c.Wake();
        b.Run(7000);
        Assert.Equal(Stand.Elsewhere, c.Account.Stand);
        b.Service.Instead = _ => null;
        c.Do(Wish.ContinueHere);
        b.Run(1000);
        Same(Save("m2", 101), c.Journey);
        Directory.Delete(note, true);
        c.Journey = Save("m3");
        b.Run(6000);
        Same(Save("m3"), File.ReadAllText(c.SaveFile(b.Jo, SaveSlots.Journey)));
    }

    [Fact]
    public void A_wrong_clock_changes_nothing()
    {
        var one = b.Computer(false);
        one.Wrong = 3L * 365 * 86_400_000;
        b.SignedIn(one, b.Jo);
        one.Start();
        b.Run(1000);
        one.Journey = Save("m1");
        b.Run(100);
        Assert.InRange(There()!.PlayedAt, b.Service.Now - 200, b.Service.Now);
        Stop(one);
        // Offline the wrong clock is all there is. The next online start corrects it.
        b.Service.Down = true;
        one.Start();
        b.Run(20_000);
        one.Do(Wish.PlayOffline);
        one.Journey = Save("m2");
        var played = b.Service.Now;
        Stop(one);
        b.Service.Down = false;
        b.Skip(1000);
        var two = b.Playing();
        two.Journey = Save("m3");
        b.Run(100);
        Stop(two);
        one.Start();
        b.Run(1000);
        Same(Save("m3"), one.Journey);
        Same(Save("m2"), Assert.Single(b.Jo.Earlier).Data);
        Assert.True(played < There()!.PlayedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"v\":1,\"step\":")]
    [InlineData("[]")]
    public void A_damaged_save_is_replaced_by_the_one_of_the_service(string damaged)
    {
        var c = b.Playing();
        c.Journey = Save("m4");
        b.Run(100);
        Stop(c);
        File.WriteAllText(c.SaveFile(b.Jo, SaveSlots.Journey), damaged);
        c.Start();
        b.Run(1000);
        Same(Save("m4"), c.Journey);
        Same(Save("m4"), There()!.Data);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nonsense")]
    public void Without_a_note_nothing_is_lost(string? note)
    {
        var c = b.Playing();
        c.Journey = Save("m4");
        b.Run(100);
        Stop(c);
        var file = Path.Combine(c.SaveFolder(b.Jo), LocalSaves.NoteKey + ".json");
        if (note is null) File.Delete(file);
        else File.WriteAllText(file, note);
        File.WriteAllText(c.SaveFile(b.Jo, SaveSlots.Journey), Save("m5"));
        c.Start();
        b.Run(1000);
        Same(Save("m4"), c.Journey);
        Same(Save("m5"), Assert.Single(b.Jo.Earlier).Data);
    }

    // ---------- Newer versions of the game ----------

    [Theory]
    [InlineData("journey", """{"v":2,"step":"m1"}""")]
    [InlineData("journey", """{"v":1,"step":"m11","done":false}""")]
    [InlineData("crew", """{"v":2,"id":"aaaaaaaa","at":1,"key":"k","save":{"v":1,"step":"m1"}}""")]
    [InlineData("crew", """{"v":1,"id":"aaaaaaaa","at":1,"key":"k","save":{"v":3,"step":"m1"}}""")]
    [InlineData("crews", """[{"v":1,"id":"aaaaaaaa","at":1,"key":"k","save":{"v":1,"step":"zz"}}]""")]
    public void A_save_of_a_newer_game_is_never_overwritten(string slot, string data)
    {
        b.Jo.Saves[slot] = new FakeService.Stored(Guid.NewGuid(), b.Service.Now, data, "web");
        var c = b.Computer(false);
        b.SignedIn(c, b.Jo);
        c.Start();
        b.Run(1000);
        Assert.Equal(Stand.Outdated, c.Account.Stand);
        Assert.False(c.I.MayPlay);
        Assert.Null(b.Jo.Turn);
        foreach (var s in SaveSlots.All) c.Storage.Set(s.Key, "{}");
        foreach (var wish in Enum.GetValues<Wish>()) if (wish != Wish.Close) c.Do(wish);
        b.Run(20_000);
        Assert.Equal(data, b.Jo.Saves[slot].Data);
        Assert.Equal(0, b.Service.Count("PUT"));
    }

    [Fact]
    public void A_save_of_a_newer_game_is_not_overwritten_offline_either()
    {
        var c = b.Playing();
        c.Journey = """{"v":2,"step":"m1"}""";
        b.Run(100);
        Stop(c);
        b.Service.Down = true;
        c.Start();
        b.Run(20_000);
        c.Do(Wish.PlayOffline);
        Assert.Equal(Stand.Outdated, c.Account.Stand);
    }

    [Fact]
    public void Settings_language_and_the_trial_of_the_crew_stay_on_this_computer()
    {
        var c = b.Playing();
        foreach (var key in new[] { "echolot.settings.v1", "echolot.lang", "echolot.crew.key" })
        {
            c.Storage.Set(key, "\"x\"");
            Assert.Equal("\"x\"", c.Storage.Get(key));
            Assert.True(File.Exists(c.File(key + ".json")));
        }
        Assert.True(new Core.Crew.CoopSaves(c.Storage).CanStore);
        b.Run(10_000);
        Assert.Equal(0, b.Service.Count("PUT"));
    }

    /// <summary>Three computers, played at random, with bad connections, crashes and lost answers: at the end everybody has what was played last.</summary>
    [Fact]
    public void Whatever_happens_the_state_played_last_wins()
    {
        for (var seed = 0; seed < 150; seed++)
        {
            using var bench = new AccountBench();
            var random = new Random(seed);
            var all = Enumerable.Range(0, 3).Select(_ => bench.Computer(false)).ToArray();
            foreach (var c in all) bench.SignedIn(c, bench.Jo);
            var running = new bool[3];
            var newest = 0;
            for (var step = 0; step < 60; step++)
            {
                var i = random.Next(3);
                var c = all[i];
                switch (random.Next(9))
                {
                    case 0 when !running[i]:
                    case 1 when !running[i]:
                        c.Start();
                        running[i] = true;
                        break;
                    case 2 when running[i]:
                        c.Do(Wish.Close);
                        c.Dispose();
                        running[i] = false;
                        break;
                    case 3 when running[i]:
                        c.Crash();
                        running[i] = false;
                        break;
                    case 4:
                        bench.Service.Down = random.Next(3) == 0;
                        break;
                    case 5:
                        var lost = random.Next(3) == 0;
                        bench.Service.Swallow = _ => lost && random.Next(2) == 0;
                        break;
                    case 6 when running[i]:
                        c.Do(Wish.PlayOffline);
                        c.Do(Wish.ContinueHere);
                        break;
                    default:
                        if (running[i] && c.Account.Stand is Stand.Playing or Stand.PlayingOffline) c.Journey = Save("m1", ++newest);
                        break;
                }
                bench.Run(random.Next(1, 90) * 100);
            }
            bench.Service.Down = false;
            bench.Service.Swallow = _ => false;
            for (var i = 0; i < 3; i++) if (running[i]) all[i].Crash();
            for (var round = 0; round < 2; round++)
            {
                foreach (var c in all)
                {
                    c.Start();
                    bench.Run(12_000);
                    Assert.Equal(Stand.Playing, c.Account.Stand);
                    c.Do(Wish.Close);
                    if (round == 1) Same(newest == 0 ? null : Save("m1", newest), bench.Jo.Saves.GetValueOrDefault("journey")?.Data);
                }
            }
        }
    }
}
