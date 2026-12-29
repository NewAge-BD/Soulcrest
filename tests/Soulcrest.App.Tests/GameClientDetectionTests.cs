using System.Net;
using Soulcrest.App.Capture;
using Soulcrest.App.Network;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>Synthetic names, paths and TCP rows; nothing is captured.</summary>
public sealed class GameClientDetectionTests
{
    private static readonly HashSet<int> Game = [42];
    private static readonly DateTimeOffset At = new(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("AION2", true)]
    [InlineData("aion2", true)]
    [InlineData("Aion2-Win64-Shipping", true)]
    [InlineData("AION2 Companion", false)]
    [InlineData("Soulcrest", false)]
    [InlineData(null, false)]
    public void OnlyExactClientNamesCount(string? name, bool expected) => Assert.Equal(expected, GameProcess.IsKnownName(name));

    [Theory]
    [InlineData("AION2  ", true)]
    [InlineData("Aion 2", true)]
    [InlineData("AION2 Companion", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyTheGameTitleCounts(string? title, bool expected) => Assert.Equal(expected, GameProcess.IsGameTitle(title));

    [Theory]
    [InlineData(@"D:\Games\Other\Aion2\Binaries\Win64\Client.exe", true)]
    [InlineData(@"D:\Games\Other\Engine\Binaries\Win64\EpicWebHelper.exe", false)]
    [InlineData(@"D:\Games\MyAion2\Binaries\Win64\Client.exe", false)]
    [InlineData(@"D:\Games\Aion2\Launcher.exe", false)]
    [InlineData(null, false)]
    public void ARenamedClientIsRecognisedByItsFolder(string? path, bool expected) => Assert.Equal(expected, GameProcess.IsGamePath(path));

    [Fact]
    public void RelayWithOnlyWebTrafficBesideItStaysTheOnlyRoute()
    {
        var candidates = Find(Relay(), RelayOwner(), Row("192.0.2.2", 50001, "198.51.100.1", 443));
        Assert.Equal(CaptureTarget.LoopbackDevice, Assert.Single(candidates).Device);
    }

    [Fact]
    public void ALauncherOnLoopbackNeverHidesTheDirectGameConnection()
    {
        var candidates = Find(Relay(), RelayOwner(), Row("192.0.2.2", 50001, "198.51.100.1", 7777));
        Assert.Equal(["lan", CaptureTarget.LoopbackDevice], candidates.Select(c => c.Device));
        Assert.Equal([7777], candidates[0].ServerPorts);
    }

    [Fact]
    public void WebTrafficOnAnotherAdapterDoesNotDecideTheRoute()
    {
        var candidates = Find(Row("192.0.2.2", 50001, "198.51.100.1", 443), Row("10.8.0.2", 50002, "10.8.0.1", 7777));
        Assert.Equal("vpn", Assert.Single(candidates).Device);
    }

    [Fact]
    public void AServerOnTheSameComputerIsReadOnLoopback()
    {
        var target = Assert.Single(Find(Row("192.0.2.2", 50001, "192.0.2.2", 7777)));
        Assert.Equal(CaptureTarget.LoopbackDevice, target.Device);
    }

    [Fact]
    public void ForeignProcessesNeverBecomeARoute() =>
        Assert.Empty(Find(Row("192.0.2.2", 50001, "198.51.100.1", 7777) with { Pid = 99 }));

    [Fact]
    public void TheAdapterOfTheLocalAddressWinsOverTheCurrentWindowsRoute()
    {
        TcpTable.Row[] rows = [Row("192.0.2.2", 50001, "10.1.1.1", 7777)];
        var candidates = CaptureTarget.CandidatesFromRows(Game, rows, _ => "vpn", _ => "unused", _ => "lan");
        Assert.Equal(["lan", "vpn"], candidates.Select(c => c.Device));
        Assert.All(candidates, c => Assert.Equal([7777], c.ServerPorts));
        // The usual case: both agree and only one route remains.
        Assert.Single(CaptureTarget.CandidatesFromRows(Game, rows, _ => "lan", _ => "unused", _ => "LAN"));
        Assert.Equal("vpn", Assert.Single(CaptureTarget.CandidatesFromRows(Game, rows, _ => "vpn", _ => "unused", _ => null)).Device);
    }

    [Fact]
    public void SocketCountsSeparateWebLoopbackAndGameConnections()
    {
        var sockets = GameSockets.Read(new HashSet<int> { -42 }, [Row("192.0.2.2", 1, "198.51.100.1", 443) with { Pid = -42 },
            Row("192.0.2.2", 2, "198.51.100.1", 7777) with { Pid = -42 }, Relay() with { Pid = -42 }, Row("192.0.2.2", 3, "198.51.100.1", 7777)]);
        Assert.Equal(new GameSockets(2, 1, 1, 0, 0, 0), sockets);
    }

    [Fact]
    public void AKnownRelayStaysFirstBesideADirectConnection()
    {
        TcpTable.Row[] rows = [Relay(), RelayOwner(), Row("192.0.2.2", 50001, "198.51.100.1", 7777)];
        Assert.Equal([CaptureTarget.LoopbackDevice, "lan"],
            CaptureTarget.CandidatesFromRows(Game, rows, _ => "lan", _ => "ExitLag").Select(c => c.Device));
    }

    [Fact]
    public void AnUnreadableRouteIsReplacedAndAReadableOneIsKept()
    {
        var routes = Both();
        var selector = new CaptureRouteSelector();
        Assert.Same(routes[0], selector.Choose(routes, None, At));
        Assert.Same(routes[0], selector.Choose(routes, None, At + CaptureRouteSelector.Patience - TimeSpan.FromSeconds(1)));
        var switched = At + CaptureRouteSelector.Patience;
        Assert.Same(routes[1], selector.Choose(routes, None, switched));
        Assert.Same(routes[1], selector.Current(routes));
        // Silence after proven messages (loading, logout) never moves the capture away while the connection is open.
        Assert.Same(routes[1], selector.Choose(routes, _ => true, switched.AddSeconds(5)));
        Assert.Same(routes[1], selector.Choose(routes, _ => true, switched.AddHours(1)));
        Assert.Equal((2, 1L, true), selector.Diagnostics);
    }

    [Fact]
    public void AnUnsuccessfulAlternativeReturnsToTheFirstRouteSooner()
    {
        Assert.True(CaptureRouteSelector.AlternativePatience < CaptureRouteSelector.Patience);
        var routes = Both();
        var selector = new CaptureRouteSelector();
        selector.Choose(routes, None, At);
        var switched = At + CaptureRouteSelector.Patience;
        selector.Choose(routes, None, switched);
        Assert.Same(routes[0], selector.Choose(routes, None, switched + CaptureRouteSelector.AlternativePatience));
    }

    [Fact]
    public void ANewGameConnectionIsFollowedAtOnce()
    {
        var launcher = Find(Relay(), RelayOwner());
        var both = Both();
        var selector = new CaptureRouteSelector();
        Assert.Equal(CaptureTarget.LoopbackDevice, selector.Choose(launcher, None, At)!.Device);
        Assert.Equal("lan", selector.Choose(both, None, At.AddSeconds(5))!.Device);
        // Also when the first route already existed and only gained the connection.
        var tried = At.AddSeconds(5) + CaptureRouteSelector.Patience;
        Assert.Equal(CaptureTarget.LoopbackDevice, selector.Choose(both, None, tried)!.Device);
        var next = Find(Relay(), RelayOwner(), Row("192.0.2.2", 50001, "198.51.100.1", 7777), Row("192.0.2.2", 50002, "198.51.100.2", 7778));
        Assert.Equal("lan", selector.Choose(next, None, tried.AddSeconds(5))!.Device);
    }

    [Fact]
    public void ANewWebConnectionOrAReadableRouteDoesNotMoveTheCapture()
    {
        var both = Both();
        var web = Find(Relay(), RelayOwner(), Row("192.0.2.2", 50001, "198.51.100.1", 7777), Row("192.0.2.2", 50002, "198.51.100.2", 443));
        var selector = new CaptureRouteSelector();
        selector.Choose(both, None, At);
        var switched = At + CaptureRouteSelector.Patience;
        selector.Choose(both, None, switched);
        Assert.Equal(CaptureTarget.LoopbackDevice, selector.Choose(web, None, switched.AddSeconds(5))!.Device);
        var game = Find(Relay(), RelayOwner(), Row("192.0.2.2", 50003, "198.51.100.3", 7777));
        Assert.Equal(CaptureTarget.LoopbackDevice, selector.Choose(game, _ => true, switched.AddSeconds(6))!.Device);
    }

    [Fact]
    public void ARouteWhoseReadableConnectionClosedMustProveItselfAgain()
    {
        var routes = Both();
        var selector = new CaptureRouteSelector();
        selector.Choose(routes, None, At);
        selector.Choose(routes, _ => true, At.AddHours(1));
        Assert.True(selector.Diagnostics.Confirmed);
        Assert.Same(routes[0], selector.Choose(routes, None, At.AddHours(1).AddSeconds(5)));
        Assert.False(selector.Diagnostics.Confirmed);
        Assert.Same(routes[1], selector.Choose(routes, None, At.AddHours(1) + CaptureRouteSelector.Patience));
    }

    [Fact]
    public void AVanishedRouteIsReplacedAtOnce()
    {
        var both = Both();
        var selector = new CaptureRouteSelector();
        selector.Choose(both, None, At);
        selector.Choose(both, _ => true, At.AddSeconds(5));
        Assert.Same(both[1], selector.Choose([both[1]], None, At.AddSeconds(10)));
        Assert.False(selector.Diagnostics.Confirmed);
        Assert.Null(selector.Choose([], None, At.AddSeconds(15)));
        Assert.Null(selector.Current(both));
    }

    [Fact]
    public void TheForegroundCheckSearchesOnlyNowAndThen()
    {
        long now = 0;
        var searches = 0;
        var recent = new RecentProcessIds(() => { searches++; return new HashSet<int> { 42 }; }, () => now);
        for (; now < RecentProcessIds.KeepMs; now += 16) { Assert.True(recent.Contains(42)); Assert.False(recent.Contains(7)); }
        Assert.Equal(1, searches);
        recent.Contains(42);
        Assert.Equal(2, searches);
    }

    private static bool None(CaptureTarget _) => false;
    private static IReadOnlyList<CaptureTarget> Both() => Find(Relay(), RelayOwner(), Row("192.0.2.2", 50001, "198.51.100.1", 7777));

    private static IReadOnlyList<CaptureTarget> Find(params TcpTable.Row[] rows) => CaptureTarget.CandidatesFromRows(Game, rows,
        address => address.ToString().StartsWith("10.", StringComparison.Ordinal) ? "vpn" : "lan", _ => "Synthetic helper");

    private static TcpTable.Row Relay() => Row("127.0.0.1", 50000, "127.0.0.1", 20000);
    private static TcpTable.Row RelayOwner() =>
        new(new IPEndPoint(IPAddress.Loopback, 20000), new IPEndPoint(IPAddress.Any, 0), 99, false);
    private static TcpTable.Row Row(string local, int localPort, string remote, int remotePort) =>
        new(new IPEndPoint(IPAddress.Parse(local), localPort), new IPEndPoint(IPAddress.Parse(remote), remotePort), 42, true);
}
