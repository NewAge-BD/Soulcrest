using SharpPcap;
using SharpPcap.LibPcap;
using Soulcrest.App.Network;
using Soulcrest.Core.Network;
using Xunit;
using Xunit.Abstractions;

namespace Soulcrest.App.Tests;

/// <summary>
/// Diagnose: reads a local game capture (SOULCREST_PCAP, server ports in SOULCREST_PCAP_PORTS, e.g. the
/// relay port "57117") with the app's network loot path and prints every soul message. Captures stay
/// local (they contain character names), so there is no fixture in the repository.
/// </summary>
public sealed class NetworkCaptureExploration(ITestOutputHelper output)
{
    [DiagnosticFact]
    [Trait("Category", "Diagnostic")]
    public void ReadsTheLootMessagesOfACapture()
    {
        var path = TestPrerequisites.RequiredFile("SOULCREST_PCAP");
        var ports = (Environment.GetEnvironmentVariable("SOULCREST_PCAP_PORTS") ?? "57117").Split(',').Select(int.Parse).ToHashSet();
        var souls = ReadCaptureFile(path, ports);
        foreach (var (at, gain) in souls)
            output.WriteLine($"{at.ToLocalTime():HH:mm:ss.fff} #{gain.PetNumber} {PetIdTable.Find(gain.PetNumber)?.En ?? "?"} x{gain.Souls}");
        output.WriteLine($"{souls.Count} Einträge, {souls.Sum(s => s.Gain.Souls)} Souls");
    }

    private static List<(DateTimeOffset At, SoulGain Gain)> ReadCaptureFile(string path, IReadOnlySet<int> serverPorts)
    {
        var found = new List<(DateTimeOffset, SoulGain)>();
        var streams = new Dictionary<(string, int, int), (TcpReassembler, GameMessageStream)>();
        using var device = new CaptureFileReaderDevice(path);
        device.Open();
        while (device.GetNextPacket(out var capture) == GetPacketStatus.PacketRead)
        {
            var raw = capture.GetPacket();
            var at = new DateTimeOffset(raw.Timeval.Date);
            foreach (var received in GameStreamFeed.Read(streams, raw, serverPorts, null))
                if (LootMessage.TryParse(received.Data) is { } gains) found.AddRange(gains.Select(g => (at, g)));
        }
        return found;
    }
}
