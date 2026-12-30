using PacketDotNet;
using SharpPcap;

namespace Soulcrest.App.Network;

/// <summary>First packets of a connection that Windows has not yet attributed to the game: held briefly until the proof arrives.</summary>
internal sealed partial class GameTrafficCapture
{
    private static readonly TimeSpan IncomingProbeInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan IncomingPacketLifetime = TimeSpan.FromMilliseconds(250);
    private const int MaxIncomingFlows = 16, MaxIncomingPackets = 128, MaxIncomingBytes = 512 * 1024;
    private readonly record struct IncomingFlow(string RemoteAddress, int RemotePort, string LocalAddress, int LocalPort)
    {
        public bool Matches(CaptureConnection connection) => connection.RemoteAddress == RemoteAddress
            && connection.RemotePort == RemotePort && connection.LocalAddress == LocalAddress && connection.LocalPort == LocalPort;
    }
    private sealed record PendingIncoming(IncomingFlow Flow, RawCapture Raw, object Device, long Generation, DateTimeOffset At,
        long DiagnosticSessionId);
    private readonly List<PendingIncoming> _incomingPackets = [];
    // A flow remains a barrier while its current packet is being dispatched, including reentrant callbacks.
    private readonly HashSet<IncomingFlow> _incomingBarriers = [];
    private int _incomingBytes;
    private bool _incomingProbeRunning;
    private Task _incomingProbeTask = Task.CompletedTask;
    private DateTimeOffset? _lastIncomingProbeAt;
    private long _incomingProbes, _incomingDroppedPackets;
    internal Func<DateTimeOffset> IncomingOwnershipUtcNow { get; set; } = () => DateTimeOffset.UtcNow;
    internal Func<TimeSpan, Task> IncomingOwnershipWait { get; set; } = delay => Task.Delay(delay);
    internal Task IncomingOwnershipTask { get { lock (gate) return _incomingProbeTask; } }
    internal (int Flows, int Packets, int Bytes, bool ProbeRunning, long Probes, long DroppedPackets) IncomingOwnershipQueue
    {
        get { lock (gate) return (_incomingBarriers.Count, _incomingPackets.Count, _incomingBytes,
            _incomingProbeRunning, _incomingProbes, _incomingDroppedPackets); }
    }

    /// <summary>
    /// Preserve an eligible first packet until a fresh native snapshot proves its exact game-owned tuple.
    /// Native reads and waits never hold either capture lock; this path never changes the device/filter.
    /// </summary>
    internal void ProcessDevicePacket(object sender, RawCapture raw)
    {
        lock (gate)
        {
            if (!Running || !IsCaptureDeviceLocked(sender) || _target is not { Connections: not null } target) return;
            Packets++;
            DropExpiredIncomingPacketsLocked(IncomingOwnershipUtcNow());
            if (!Running || !IsCaptureDeviceLocked(sender) || _target is not { Connections: not null } current) return;
            target = current;
            var packet = Packet.ParsePacket(raw.LinkLayerType, raw.Data);
            if (packet.Extract<TcpPacket>() is not { } tcp || packet.Extract<IPPacket>() is not { } ip) return;
            var flow = new IncomingFlow(ip.SourceAddress.ToString(), tcp.SourcePort, ip.DestinationAddress.ToString(), tcp.DestinationPort);
            var owned = target.Connections.Any(flow.Matches);
            // Bidirectional raw tap uses the same exact native owner tuples. Outgoing data is
            // never fed into the tracker. Keep its counters and dispatch path unchanged.
            if (packet.Extract<IPv4Packet>() is not null && target.Connections.Any(connection =>
                connection.MatchesIncoming(ip.DestinationAddress, tcp.DestinationPort, ip.SourceAddress, tcp.SourcePort)))
                _diagnosticRecorder?.TryRecord(raw, _generation);
            if (owned && !_incomingBarriers.Contains(flow))
            {
                if (packet.Extract<IPv4Packet>() is not null) _diagnosticRecorder?.TryRecord(raw, _generation);
                DispatchCapturedPacket(raw, countPacket: false);
                return;
            }
            if (!_incomingBarriers.Contains(flow) &&
                (tcp.PayloadData is not { Length: > 0 } || !_installedCoverage.Contains(new(flow.RemoteAddress, flow.RemotePort)))) return;
            if (raw.Data.Length > MaxIncomingBytes - _incomingBytes || _incomingPackets.Count >= MaxIncomingPackets ||
                !_incomingBarriers.Contains(flow) && _incomingBarriers.Count >= MaxIncomingFlows)
            {
                _incomingDroppedPackets++;
                ClearIncomingPacketsLocked(invalidate: true);
                return;
            }
            _incomingBarriers.Add(flow);
            var retained = new RawCapture(raw.LinkLayerType, raw.Timeval, raw.Data.ToArray(), null)
                { PacketLength = raw.PacketLength };
            _incomingPackets.Add(new(flow, retained, sender, _generation, IncomingOwnershipUtcNow(),
                _diagnosticRecorder?.SessionId ?? 0));
            _incomingBytes += retained.Data.Length;
            StartIncomingProbeLocked();
        }
    }

    private void StartIncomingProbeLocked()
    {
        if (_incomingProbeRunning || _incomingPackets.Count == 0 || !Running) return;
        _incomingProbeRunning = true;
        _incomingProbeTask = Task.Run(ProbeIncomingOwnership);
    }

    private async Task ProbeIncomingOwnership()
    {
        try
        {
            while (true)
            {
                CaptureTarget target;
                object device;
                long generation, revision;
                TimeSpan delay;
                Func<CaptureTarget?> reader;
                Func<TimeSpan, Task> wait;
                lock (gate)
                {
                    DropExpiredIncomingPacketsLocked(IncomingOwnershipUtcNow());
                    DrainOwnedIncomingPacketsLocked();
                    if (!Running || _device is null || _target is null || _incomingPackets.Count == 0) return;
                    target = _target; device = _device; generation = _generation;
                    var now = IncomingOwnershipUtcNow();
                    if (_lastIncomingProbeAt is { } previous && now < previous) _lastIncomingProbeAt = null;
                    delay = _lastIncomingProbeAt is { } last ? IncomingProbeInterval - (now - last) : TimeSpan.Zero;
                    var remaining = _incomingPackets.Min(packet => packet.At) + IncomingPacketLifetime - now;
                    if (delay > remaining) delay = remaining;
                    reader = IncomingOwnershipReader;
                    wait = IncomingOwnershipWait;
                    revision = _ownershipRevision;
                    if (delay <= TimeSpan.Zero) { _lastIncomingProbeAt = now; _incomingProbes++; revision = ++_ownershipRevision; }
                }
                if (delay > TimeSpan.Zero)
                {
                    await wait(delay).ConfigureAwait(false);
                    continue;
                }
                CaptureTarget? native = null;
                try { native = reader(); }
                catch (Exception)
                {
                    // A failed/empty native lookup cannot revoke the independently established old ownership.
                }
                lock (gate)
                {
                    DropExpiredIncomingPacketsLocked(IncomingOwnershipUtcNow());
                    if (!Running || generation != _generation || !ReferenceEquals(device, _device)) continue;
                    if (revision == _ownershipRevision && ReferenceEquals(target, _target) && native is { Connections: not null } &&
                        string.Equals(native.Device, target.Device, StringComparison.OrdinalIgnoreCase))
                    {
                        var covered = native.Connections.Where(connection => _installedCoverage.Contains(connection.RemoteEndpoint)).ToHashSet();
                        // A consistent native snapshot is usable only after it proves an actual queued incoming tuple.
                        if (_incomingPackets.Any(pending => pending.Generation == generation && IsCaptureDeviceLocked(pending.Device)
                            && covered.Any(pending.Flow.Matches)))
                        {
                            var removed = target.Connections!.Except(covered).ToArray();
                            _target = target with { Connections = covered,
                                GamePorts = covered.Select(connection => connection.LocalPort).ToHashSet(),
                                ServerPorts = covered.Select(connection => connection.RemotePort).ToHashSet() };
                            RemoveCapturedConnections(removed);
                        }
                    }
                    // A periodic native refresh may already own the flow. Never adopt the now-stale probe snapshot.
                    DrainOwnedIncomingPacketsLocked();
                }
            }
        }
        catch
        {
            // A failing injected wait or unexpected callback must not cause a finally/restart hot loop.
            lock (gate) ClearIncomingPacketsLocked(invalidate: true);
            throw;
        }
        finally
        {
            lock (gate)
            {
                _incomingProbeRunning = false;
                StartIncomingProbeLocked();
            }
        }
    }

    private void DrainOwnedIncomingPacketsLocked()
    {
        for (var index = 0; index < _incomingPackets.Count;)
        {
            var pending = _incomingPackets[index];
            if (!Running || pending.Generation != _generation || !IsCaptureDeviceLocked(pending.Device))
            {
                DropIncomingFlowLocked(pending.Flow, invalidate: false);
                index = 0;
                continue;
            }
            if (_target?.Connections?.Any(pending.Flow.Matches) != true) { index++; continue; }
            _incomingPackets.RemoveAt(index);
            _incomingBytes -= pending.Raw.Data.Length;
            // A pending packet is eligible only after the existing fresh native ownership proof,
            // and only for the diagnostic session active when its capture callback ran.
            if (Packet.ParsePacket(pending.Raw.LinkLayerType, pending.Raw.Data).Extract<IPv4Packet>() is not null)
                _diagnosticRecorder?.TryRecord(pending.Raw, pending.Generation, pending.DiagnosticSessionId);
            // Keep its barrier during dispatch: callbacks may supply the next bytes of this same flow.
            DispatchCapturedPacket(pending.Raw, countPacket: false);
            if (!_incomingPackets.Any(item => item.Flow == pending.Flow)) _incomingBarriers.Remove(pending.Flow);
            index = 0;
        }
    }

    private void DropExpiredIncomingPacketsLocked(DateTimeOffset now)
    {
        foreach (var flow in _incomingPackets.Where(packet => now < packet.At || now - packet.At >= IncomingPacketLifetime)
            .Select(packet => packet.Flow).Distinct().ToArray()) DropIncomingFlowLocked(flow, invalidate: true);
    }

    private void DropIncomingFlowLocked(IncomingFlow flow, bool invalidate)
    {
        var dropped = _incomingPackets.Where(packet => packet.Flow == flow).ToArray();
        _incomingPackets.RemoveAll(packet => packet.Flow == flow);
        _incomingBytes -= dropped.Sum(packet => packet.Raw.Data.Length);
        _incomingDroppedPackets += dropped.Length;
        foreach (var pending in dropped) _diagnosticRecorder?.RecordDropped(1, pending.DiagnosticSessionId);
        _incomingBarriers.Remove(flow);
        if (!invalidate) return;
        foreach (var connection in _target?.Connections?.Where(flow.Matches).ToArray() ?? [])
        {
            _streams.Remove(connection);
            sink.StreamBroken(connection.StreamKey, "incoming-dropped");
        }
    }

    /// <summary>Forgets held packets whose connection was not yet proven to belong to the game.</summary>
    internal void DropUnprovenPackets() => ClearIncomingPacketsLocked(invalidate: false);

    private void ClearIncomingPacketsLocked(bool invalidate)
    {
        foreach (var flow in _incomingBarriers.ToArray()) DropIncomingFlowLocked(flow, invalidate);
    }
}
