using System.Runtime.InteropServices;

namespace Soulcrest.App.Network;

/// <summary>
/// How many sockets of each kind the game holds (diagnosis). Only counts, no addresses or ports: they show whether the
/// game server is reached in a way the IPv4/TCP capture cannot see.
/// </summary>
internal readonly record struct GameSockets(int Tcp4, int Tcp4NonWeb, int Loopback, int Tcp6, int Tcp6NonWeb, int Udp)
{
    private const int AfInet = 2, AfInet6 = 23, TcpOwnerPidAll = 5, UdpOwnerPid = 1, Established = 5;

    internal static GameSockets Read(IReadOnlySet<int> gamePids, IReadOnlyList<TcpTable.Row> tcp4)
    {
        var own = tcp4.Where(row => row.Established && gamePids.Contains(row.Pid)).ToList();
        var loopback = own.Count(row => System.Net.IPAddress.IsLoopback(row.Remote.Address));
        var tcp6 = 0;
        var tcp6NonWeb = 0;
        var table = Table((nint buffer, ref int size) => GetExtendedTcpTable(buffer, ref size, false, AfInet6, TcpOwnerPidAll, 0));
        // MIB_TCP6ROW_OWNER_PID: local address, scope, port, remote address, scope, port, state, process.
        for (var row = 4; row + 56 <= table.Length && (row - 4) / 56 < BitConverter.ToInt32(table, 0); row += 56)
        {
            if (BitConverter.ToInt32(table, row + 48) != Established || !gamePids.Contains(BitConverter.ToInt32(table, row + 52))) continue;
            tcp6++;
            if (!IsWeb(table[row + 44] << 8 | table[row + 45])) tcp6NonWeb++;
        }
        var udp = CountUdp(gamePids, AfInet, 12, 8) + CountUdp(gamePids, AfInet6, 28, 24);
        return new(own.Count - loopback, own.Count(row => !System.Net.IPAddress.IsLoopback(row.Remote.Address) && !IsWeb(row.Remote.Port)),
            loopback, tcp6, tcp6NonWeb, udp);
    }

    internal static bool IsWeb(int port) => port is 80 or 443;

    private static int CountUdp(IReadOnlySet<int> gamePids, int family, int rowSize, int processOffset)
    {
        var table = Table((nint buffer, ref int size) => GetExtendedUdpTable(buffer, ref size, false, family, UdpOwnerPid, 0));
        var count = 0;
        for (var row = 4; row + rowSize <= table.Length && (row - 4) / rowSize < BitConverter.ToInt32(table, 0); row += rowSize)
            if (gamePids.Contains(BitConverter.ToInt32(table, row + processOffset))) count++;
        return count;
    }

    private delegate uint TableReader(nint buffer, ref int size);

    /// <summary>The raw table, or an empty one when Windows does not deliver it.</summary>
    private static byte[] Table(TableReader read)
    {
        var size = 0;
        _ = read(0, ref size);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            size += 1024; // room for sockets opened between the two calls
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var capacity = size;
                if (read(buffer, ref size) != 0) continue;
                var bytes = new byte[capacity];
                Marshal.Copy(buffer, bytes, 0, capacity);
                return bytes;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return new byte[4];
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(nint table, ref int size, bool order, int family, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedUdpTable(nint table, ref int size, bool order, int family, int tableClass, uint reserved);
}
