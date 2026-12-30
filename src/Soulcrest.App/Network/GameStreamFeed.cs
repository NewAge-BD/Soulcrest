using PacketDotNet;
using SharpPcap;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

/// <summary>A complete message of a stream, or a gap in it.</summary>
internal sealed record ReceivedMessage(string Stream, byte[] Data, bool Gap = false, GameMessageStream? Transport = null,
        bool EndStream = false, string GapReason = "stream-gap");

/// <summary>TCP packets of one direction → complete game messages and explicit gaps.</summary>
internal static class GameStreamFeed
{
    internal static List<ReceivedMessage> ReadOwn(Dictionary<CaptureConnection, (TcpReassembler Tcp, GameMessageStream Messages)> streams,
        RawCapture raw, CaptureTarget target)
    {
        var packet = Packet.ParsePacket(raw.LinkLayerType, raw.Data);
        if (packet.Extract<TcpPacket>() is not { } tcp || packet.Extract<IPPacket>() is not { } ip || target.Connections is null)
            return [];
        foreach (var connection in target.Connections)
            if (connection.MatchesIncoming(ip.SourceAddress, tcp.SourcePort, ip.DestinationAddress, tcp.DestinationPort))
                return ReadPacket(streams, tcp, connection, connection.StreamKey, deferFinish: true);
        return [];
    }

    /// <summary>Server → game TCP payload of one packet through reassembly and message splitting.</summary>
    internal static List<ReceivedMessage> Read(Dictionary<(string, int, int), (TcpReassembler Tcp, GameMessageStream Messages)> streams, RawCapture raw,
        IReadOnlySet<int> serverPorts, IReadOnlySet<int>? gamePorts)
    {
        var result = new List<ReceivedMessage>();
        var packet = Packet.ParsePacket(raw.LinkLayerType, raw.Data);
        if (packet.Extract<TcpPacket>() is not { } tcp || packet.Extract<IPPacket>() is not { } ip)
            return result;
        if (!serverPorts.Contains(tcp.SourcePort) || gamePorts is not null && !gamePorts.Contains(tcp.DestinationPort))
            return result;
        var key = (ip.SourceAddress.ToString(), (int)tcp.SourcePort, (int)tcp.DestinationPort);
        return ReadPacket(streams, tcp, key, $"{key.Item1}:{key.Item2}:{key.Item3}");
    }

    private sealed class TcpSynStart(uint sequence)
    {
        public uint Sequence { get; } = sequence;
        public bool FirstPayloadPending { get; set; } = true;
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameMessageStream, TcpSynStart> TcpSynStarts = new();

    private static List<ReceivedMessage> ReadPacket<TKey>(Dictionary<TKey, (TcpReassembler Tcp, GameMessageStream Messages)> streams,
        TcpPacket tcp, TKey key, string streamKey, bool deferFinish = false) where TKey : notnull
    {
        var result = new List<ReceivedMessage>();
        // A reset has no deliverable tail. Report closure even when the control packet has no payload.
        if (tcp.Reset)
        {
            streams.Remove(key);
            result.Add(new ReceivedMessage(streamKey, [], Gap: true, GapReason: "tcp-reset"));
            return result;
        }
        var synBoundary = false;
        if (tcp.Synchronize && (!streams.TryGetValue(key, out var synStream)
            || !TcpSynStarts.TryGetValue(synStream.Messages, out var knownSyn)
            || !knownSyn.FirstPayloadPending || knownSyn.Sequence != tcp.SequenceNumber))
        {
            // A new handshake is a new transport even when its tuple is reused and the old
            // FIN/RST was not observed. Only its exact repeat before the first payload is harmless;
            // after payload even the same ISN cannot distinguish a retransmission from tuple reuse.
            streams.Remove(key);
            if (streams.Count >= 64)
            {
                streams.Clear();
                result.Add(new ReceivedMessage("*", [], Gap: true, GapReason: "stream-limit"));
            }
            var fresh = (Tcp: new TcpReassembler(), Messages: new GameMessageStream(requireVerifiedSync: true));
            streams[key] = fresh;
            TcpSynStarts.Add(fresh.Messages, new(tcp.SequenceNumber));
            result.Add(new ReceivedMessage(streamKey, [], Gap: true, GapReason: "tcp-start"));
            synBoundary = true;
        }
        var payload = tcp.PayloadData;
        if (payload is null || payload.Length == 0)
        {
            if (tcp.Finished)
            {
                streams.Remove(key);
                result.Add(new ReceivedMessage(streamKey, [], Gap: true, GapReason: "tcp-finished"));
            }
            return result;
        }
        var startedHere = false;
        if (!streams.TryGetValue(key, out var stream))
        {
            startedHere = true;
            // A capture may span many reconnects; old TCP contexts must not accumulate forever.
            if (streams.Count >= 64)
            {
                streams.Clear();
                result.Add(new ReceivedMessage("*", [], Gap: true, GapReason: "stream-limit"));
            }
            streams[key] = stream = (new TcpReassembler(), new GameMessageStream(requireVerifiedSync: true));
        }
        if (TcpSynStarts.TryGetValue(stream.Messages, out var initialSyn) && initialSyn.FirstPayloadPending)
        {
            startedHere = true;
            initialSyn.FirstPayloadPending = false;
        }
        // TCP SYN consumes one sequence position before any optional payload.
        var payloadSequence = unchecked(tcp.SequenceNumber + (tcp.Synchronize ? 1u : 0u));
        foreach (var chunk in stream.Tcp.Add(payloadSequence, payload))
        {
            if (chunk.Gap)
            {
                stream.Messages.Break();
                if (!synBoundary)
                    result.Add(new ReceivedMessage(streamKey, [], Gap: true,
                        GapReason: startedHere ? "tcp-start" : "tcp-pending-overflow"));
                startedHere = false;
            }
            if (chunk.Data.Length > 0)
            {
                var before = (stream.Messages.Resyncs, stream.Messages.ContinuityBreaks);
                var decoded = stream.Messages.Append(chunk.Data);
                if (stream.Messages.Resyncs > before.Resyncs || stream.Messages.ContinuityBreaks > before.ContinuityBreaks)
                    result.Add(new ReceivedMessage(streamKey, [], Gap: true, GapReason: "framing-gap"));
                result.AddRange(decoded.Select(message => new ReceivedMessage(streamKey, message, Transport: stream.Messages)));
            }
        }
        // Live dispatch retains this transport until its complete FIN payload has been delivered.
        if (tcp.Finished)
        {
            if (!deferFinish) streams.Remove(key);
            result.Add(new ReceivedMessage(streamKey, [], Gap: true, EndStream: deferFinish, GapReason: "tcp-finished"));
        }
        return result;
    }
}
