using System.Diagnostics;
using Echolot.Core;
using Echolot.Core.Crew;
using Echolot.Core.Crew.Net;
using Echolot.Tests.Crew;

namespace Echolot.Tests.Account;

/// <summary>From the page "Fly together" through the account to a relay that only lets in players with a pass.</summary>
public sealed class AccountPassTests : PassBench
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_signed_in_comes_aboard(bool signedIn)
    {
        using var bench = new AccountBench();
        bench.Service.Pass = () => Pass(Now + 86400);
        var c = signedIn ? bench.Playing() : bench.Computer();
        var relay = Guarded();
        var desk = new Desk(new MemoryStorage(), new CrewMemory(), way => Nets.OpenNet(way, c.Account.Passes), name: "Ada");
        desk.G.Settings.Relay = AddressOf(relay);
        desk.Do(desk.Boarding.Open);
        var clock = Stopwatch.StartNew();
        while (desk.Lobby is null && desk.Boarding.Stopped is null && clock.Elapsed.TotalSeconds < 6)
        {
            desk.Step(0.01);
            Thread.Sleep(10);
        }
        Assert.Equal(signedIn, desk.Lobby is not null);
        if (!signedIn) Assert.Equal(Stop.NoPass, desk.Boarding.Stopped);
        Assert.Equal(signedIn ? 1 : 0, bench.Service.Count("GET /api/pass"));
        desk.Memory.Close(forGood: true);
    }
}
