using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Soulcrest.App.Capture;

namespace Soulcrest.App.Network;

/// <summary>An incoming endpoint covered by an installed kernel filter.</summary>
public readonly record struct CaptureEndpoint(string Address, int Port);

/// <summary>One connection owned by the game process in the same Windows TCP-table snapshot.</summary>
public readonly record struct CaptureConnection(int GamePid, string LocalAddress, int LocalPort, string RemoteAddress, int RemotePort)
{
    public CaptureEndpoint RemoteEndpoint => new(RemoteAddress, RemotePort);
    // Include both addresses and the owner: a reused port must never inherit another session.
    public string StreamKey => $"{GamePid}:{RemoteAddress}:{RemotePort}>{LocalAddress}:{LocalPort}";
    public bool MatchesIncoming(IPAddress source, int sourcePort, IPAddress destination, int destinationPort) =>
        RemotePort == sourcePort && LocalPort == destinationPort &&
        RemoteAddress == source.ToString() && LocalAddress == destination.ToString();
}

/// <summary>
/// What to capture for the network loot source: the game's server connections, or - when the game runs
/// through a local relay like ExitLag (AION2 → 127.0.0.1:&lt;port&gt; → tunnel) - its connections to that relay
/// on the loopback adapter. Only the game's own traffic, decided from the Windows TCP table (process ids).
/// </summary>
public sealed record CaptureTarget(string Device, string Filter, IReadOnlySet<int> ServerPorts, IReadOnlySet<int> GamePorts, string Description,
    IReadOnlySet<CaptureConnection>? Connections = null)
{
    public const string LoopbackDevice = @"\Device\NPF_Loopback";
    public IReadOnlySet<CaptureEndpoint> RemoteEndpoints => Connections is { } connections
        ? connections.Select(connection => connection.RemoteEndpoint).ToHashSet() : new HashSet<CaptureEndpoint>();

    /// <summary>All ways the running game may reach its server, most likely first; empty without a connection.</summary>
    public static IReadOnlyList<CaptureTarget> FindAll()
    {
        var gamePids = GameProcess.FindIds();
        return gamePids.Count == 0 ? [] : CandidatesFromRows(gamePids, TcpTable.Read(), DeviceFor, ProcessName, DeviceOf);
    }

    /// <summary>The same, together with the socket counts for the diagnosis.</summary>
    internal static IReadOnlyList<CaptureTarget> FindAll(out GameSockets sockets)
    {
        var gamePids = GameProcess.FindIds();
        var table = gamePids.Count == 0 ? [] : TcpTable.Read();
        sockets = gamePids.Count == 0 ? default : GameSockets.Read(gamePids, table);
        return gamePids.Count == 0 ? [] : CandidatesFromRows(gamePids, table, DeviceFor, ProcessName, DeviceOf);
    }

    /// <summary>Pure target construction; duplicate/reordered TCP-table rows do not change the filter.</summary>
    internal static CaptureTarget? FromRows(IReadOnlySet<int> gamePids, IReadOnlyList<TcpTable.Row> table,
        Func<IPAddress, string?> deviceFor, Func<int, string> processName) =>
        CandidatesFromRows(gamePids, table, deviceFor, processName).FirstOrDefault();

    /// <summary>
    /// One target per capture device. A direct connection that is not plain web traffic comes first: a launcher that
    /// talks to the game on loopback must not hide it. A known relay (<see cref="IsKnownRelay"/>) carries the game itself and
    /// stays first. Next to any loopback route, a direct route with web connections only is left out.
    /// The adapter comes from the connection's own local address (<paramref name="deviceOf"/>). The route Windows would
    /// choose now can differ with a VPN or split tunnel, so it is only the fallback and a later candidate.
    /// </summary>
    internal static IReadOnlyList<CaptureTarget> CandidatesFromRows(IReadOnlySet<int> gamePids, IReadOnlyList<TcpTable.Row> table,
        Func<IPAddress, string?> deviceFor, Func<int, string> processName, Func<IPAddress, string?>? deviceOf = null)
    {
        var game = table.Where(r => gamePids.Contains(r.Pid) && r.Established).ToList();
        var candidates = new List<CaptureTarget>();
        var knownRelay = false;

        // Relay: a loopback connection whose other end belongs to another process.
        var relay = game.Where(r => IPAddress.IsLoopback(r.Remote.Address)
                && table.Any(o => o.Local.Port == r.Remote.Port && IPAddress.IsLoopback(o.Local.Address) && !gamePids.Contains(o.Pid)))
            .ToList();
        // A server on this computer reached through its own network address also stays on the loopback adapter.
        var local = game.Where(r => !IPAddress.IsLoopback(r.Remote.Address) && r.Remote.Address.Equals(r.Local.Address)).ToList();
        if (relay.Count > 0)
        {
            var ports = relay.Select(r => r.Remote.Port).Distinct().Order().ToArray();
            var owner = table.First(o => o.Local.Port == relay[0].Remote.Port && !gamePids.Contains(o.Pid)).Pid;
            var name = processName(owner);
            knownRelay = relay.Any(r => IsKnownRelay(processName(table.First(o => o.Local.Port == r.Remote.Port && !gamePids.Contains(o.Pid)).Pid)));
            candidates.Add(Create(LoopbackDevice, [.. relay, .. local], $"über lokalen Relay {name} (Port {string.Join(", ", ports)})"));
        }
        else if (local.Count > 0)
            candidates.Add(Create(LoopbackDevice, local, "lokaler Server (" + Endpoints(local) + ")"));

        var remote = game.Where(r => !IPAddress.IsLoopback(r.Remote.Address) && !r.Remote.Address.Equals(r.Local.Address)).ToList();
        var routed = remote.Select(r => r.Remote.Address).Distinct().ToDictionary(address => address, deviceFor);
        var owned = remote.Select(r => r.Local.Address).Distinct().ToDictionary(address => address, address => deviceOf?.Invoke(address));
        var routes = Group(r => owned[r.Local.Address] ?? routed[r.Remote.Address]);
        foreach (var other in Group(r => routed[r.Remote.Address]))
            if (!routes.Any(route => string.Equals(route.Device, other.Device, StringComparison.OrdinalIgnoreCase))) routes.Add(other);
        var gameRoutes = routes.Where(route => route.Rows.Any(r => !GameSockets.IsWeb(r.Remote.Port))).ToList();
        if (gameRoutes.Count == 0 && candidates.Count == 0) gameRoutes = routes.Take(1).ToList();
        candidates.InsertRange(knownRelay ? 1 : 0, gameRoutes.Select(route => Create(route.Device, route.Rows, "direkt (" + Endpoints(route.Rows) + ")")));
        return candidates;

        List<(string Device, List<TcpTable.Row> Rows)> Group(Func<TcpTable.Row, string?> device) =>
            remote.Where(r => device(r) is not null).GroupBy(r => device(r)!, StringComparer.OrdinalIgnoreCase)
                .Select(group => (group.Key, group.ToList())).ToList();
    }

    /// <summary>Relay programs seen carrying the game connection themselves (ExitLag, NETWORK_LOOT.md).</summary>
    internal static bool IsKnownRelay(string processName) => processName.Contains("ExitLag", StringComparison.OrdinalIgnoreCase);

    private static string Endpoints(IEnumerable<TcpTable.Row> rows) =>
        string.Join(", ", rows.Select(r => r.Remote.ToString()).Distinct().Order());

    private static CaptureTarget Create(string device, IReadOnlyList<TcpTable.Row> rows, string description)
    {
        var connections = rows.Select(row => new CaptureConnection(row.Pid, row.Local.Address.ToString(), row.Local.Port,
            row.Remote.Address.ToString(), row.Remote.Port)).ToHashSet();
        var endpoints = connections.Select(connection => connection.RemoteEndpoint).Distinct()
            .OrderBy(endpoint => endpoint.Address, StringComparer.Ordinal).ThenBy(endpoint => endpoint.Port);
        var filter = "tcp and (" + string.Join(" or ", endpoints.Select(endpoint => $"(host {endpoint.Address} and port {endpoint.Port})")) + ")";
        return new(device, filter, rows.Select(row => row.Remote.Port).ToHashSet(), rows.Select(row => row.Local.Port).ToHashSet(),
            description, connections);
    }

    private static string ProcessName(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return $"PID {pid}";
        }
    }

    /// <summary>Npcap device name of the interface that routes to <paramref name="address"/>.</summary>
    private static string? DeviceFor(IPAddress address)
    {
        if (GetBestInterface(BitConverter.ToUInt32(address.GetAddressBytes(), 0), out var index) != 0)
            return null;
        var adapter = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n => n.Supports(NetworkInterfaceComponent.IPv4) && n.GetIPProperties().GetIPv4Properties()?.Index == index);
        return adapter is null ? null : $@"\Device\NPF_{adapter.Id}";
    }

    /// <summary>Npcap device name of the interface that owns the local <paramref name="address"/>.</summary>
    private static string? DeviceOf(IPAddress address)
    {
        var adapter = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n => n.GetIPProperties().UnicastAddresses.Any(unicast => unicast.Address.Equals(address)));
        return adapter is null ? null : $@"\Device\NPF_{adapter.Id}";
    }

    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterface(uint destAddr, out uint bestIfIndex);
}

/// <summary>IPv4 TCP connections with their owning process (GetExtendedTcpTable).</summary>
internal static class TcpTable
{
    internal readonly record struct Row(IPEndPoint Local, IPEndPoint Remote, int Pid, bool Established);

    public static List<Row> Read()
    {
        const int AfInet = 2, TcpTableOwnerPidAll = 5, MibTcpStateEstablished = 5;
        const uint ErrorInsufficientBuffer = 122;
        var size = 0;
        _ = GetExtendedTcpTable(0, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
        // A connection opened between the size query and the read makes the buffer too small; an empty list
        // would close the loot capture for a while (review 2026-10-07). Ask again with the new size and room.
        nint buffer = 0;
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                size += 24 * 16;
                buffer = Marshal.AllocHGlobal(size);
                var result = GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
                if (result == 0)
                    break;
                Marshal.FreeHGlobal(buffer);
                buffer = 0;
                if (result != ErrorInsufficientBuffer || attempt == 4)
                    return [];
            }
            var count = Marshal.ReadInt32(buffer);
            var rows = new List<Row>(count);
            var rowPtr = buffer + 4;
            for (var i = 0; i < count; i++, rowPtr += 24)
            {
                var state = Marshal.ReadInt32(rowPtr);
                var localAddr = (uint)Marshal.ReadInt32(rowPtr, 4);
                var localPort = Port(Marshal.ReadInt32(rowPtr, 8));
                var remoteAddr = (uint)Marshal.ReadInt32(rowPtr, 12);
                var remotePort = Port(Marshal.ReadInt32(rowPtr, 16));
                var pid = Marshal.ReadInt32(rowPtr, 20);
                rows.Add(new Row(new IPEndPoint(localAddr, localPort), new IPEndPoint(remoteAddr, remotePort), pid, state == MibTcpStateEstablished));
            }
            return rows;
        }
        finally
        {
            if (buffer != 0)
                Marshal.FreeHGlobal(buffer);
        }
    }

    // The port sits in network byte order in the low 16 bits.
    private static int Port(int raw) => ((raw & 0xff) << 8) | ((raw >> 8) & 0xff);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(nint table, ref int size, bool order, int afInet, int tableClass, uint reserved);
}
