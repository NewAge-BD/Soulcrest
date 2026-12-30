using PacketDotNet;
using SharpPcap;
using SharpPcap.LibPcap;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

/// <summary>What the reception reports. Every call except CaptureEnded and StatusChanged runs under the shared gate.</summary>
internal interface IGameTrafficSink
{
    void MessageReceived(string stream, byte[] message, DateTimeOffset at);
    /// <summary>Continuity of one stream ("*": of all) is lost; nothing may be concluded across it.</summary>
    void StreamBroken(string stream, string reason, DateTimeOffset? capturedAtUtc = null);
    void CaptureClosed(string reason);
    void CaptureEnded();
    void CaptureEvent(NetworkProgressDiagnosticEvent entry);
    void StatusChanged();
}

/// <summary>
/// Reception only: finds the game's own connections, reads their server → client packets via Npcap and hands
/// complete messages to the sink. Knows nothing about their meaning. Read-only, nothing decrypted, nothing sent.
/// The gate is shared with the sink: revoking a connection and interpreting its messages must exclude each other.
/// </summary>
internal sealed partial class GameTrafficCapture(object gate, IGameTrafficSink sink) : IDisposable
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);
    internal readonly object _connectionGate = new();
    internal NetworkDiagnosticRecorder? _diagnosticRecorder;
    public NetworkDiagnosticRecorder DiagnosticRecorder
    {
        get
        {
            lock (gate)
                return _diagnosticRecorder ??= new NetworkDiagnosticRecorder(begin =>
                {
                    lock (gate)
                        return Volatile.Read(ref _disposed) == 0 && Running && _target?.Connections is { Count: > 0 } && begin();
                });
        }
    }
    private int _disposed;
    internal readonly Dictionary<CaptureConnection, (TcpReassembler Tcp, GameMessageStream Messages)> _streams = [];
    internal IReadOnlySet<CaptureEndpoint> _installedCoverage = new HashSet<CaptureEndpoint>();
    internal ILiveDevice? _device;
    // Filters are immutable after capture starts: Npcap clears the handle's packet buffer on
    // pcap_setfilter. Additional, disjoint game endpoints get an independent narrow handle.
    private readonly Dictionary<ILiveDevice, IReadOnlySet<CaptureEndpoint>> _additionalDevices = new(ReferenceEqualityComparer.Instance);
    private const int MaxCaptureHandles = 32;
    internal Func<string, ILiveDevice> CaptureDeviceFactory { get; set; } = name =>
        CaptureDeviceList.New().FirstOrDefault(device => string.Equals(device.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"Npcap-Gerät {name} nicht gefunden (Loopback-Unterstützung von Npcap aktiv?).");
    internal CaptureTarget? _target;
    private System.Threading.Timer? _check;
    private long _ownershipRevision;
    private Task _deviceLifecycleTask = Task.CompletedTask;
    internal Task DeviceLifecycleTask { get { lock (gate) return _deviceLifecycleTask; } }
    private readonly CaptureRouteSelector _routes = new();
    internal (int Candidates, long Switches, bool Confirmed) RouteDiagnostics => _routes.Diagnostics;
    private readonly HashSet<(string Device, string Stream)> _readableStreams = [];
    private GameSockets? _gameSockets;
    internal GameSockets? GameSocketDiagnostics { get { lock (gate) return _gameSockets; } }
    /// <summary>Anonymous kind of the current capture route: loopback, adapter or null without a route.</summary>
    internal string? RouteKind
    {
        get
        {
            lock (gate) return _target is null ? null
                : string.Equals(_target.Device, CaptureTarget.LoopbackDevice, StringComparison.OrdinalIgnoreCase) ? "loopback" : "adapter";
        }
    }
    private Func<CaptureTarget?>? _incomingOwnershipReader, _periodicOwnershipReader;
    // Only the periodic check may change the route; a first-packet probe stays on the current one.
    internal Func<CaptureTarget?> IncomingOwnershipReader
    {
        get => _incomingOwnershipReader ?? (() => _routes.Current(CaptureTarget.FindAll()));
        set => _incomingOwnershipReader = value;
    }
    internal Func<CaptureTarget?> PeriodicOwnershipReader
    {
        get => _periodicOwnershipReader ?? (() =>
        {
            var candidates = CaptureTarget.FindAll(out var sockets);
            HashSet<(string, string)> readable;
            lock (gate)
            {
                _gameSockets = sockets;
                // Only open connections count, so the set stays small and a closed one no longer proves its route.
                _readableStreams.IntersectWith(candidates.SelectMany(route =>
                    route.Connections!.Select(connection => (route.Device, connection.StreamKey))));
                readable = [.. _readableStreams];
            }
            return _routes.Choose(candidates, route => route.Connections!.Any(connection =>
                readable.Contains((route.Device, connection.StreamKey))), DateTimeOffset.UtcNow);
        });
        set => _periodicOwnershipReader = value;
    }
    internal long _generation;
    /// <summary>Changes with every closed capture; facts of an older generation prove nothing.</summary>
    internal long Generation => _generation;
    internal bool Disposed => Volatile.Read(ref _disposed) != 0;

    internal bool Running { get; set; }
    internal string Status { get; set; } = "Netzwerk-Quelle aus.";
    internal bool StatusIsError { get; set; }
    internal string? Connection => _target?.Description;
    internal long Packets { get; set; }
    internal long Messages { get; set; }
    internal int Resyncs { get; private set; }

    /// <summary>The uninterrupted transport behind a stream; another instance means another connection.</summary>
    internal GameMessageStream? TransportOf(string stream) =>
        _streams.FirstOrDefault(pair => pair.Key.StreamKey == stream).Value.Messages;

    /// <summary>Whether the stream still belongs to the game. Without a capture nothing can contradict it.</summary>
    internal bool Owns(string stream) => _target is null || _target.Connections?.Any(connection => connection.StreamKey == stream) == true;

    /// <summary>Whether Npcap is installed (its wpcap.dll in System32\Npcap).</summary>
    public static bool NpcapInstalled =>
        File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Npcap", "wpcap.dll"));
    public void Start()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        if (Monitor.IsEntered(gate)) { QueueDeviceLifecycle(StartCore); return; }
        lock (_connectionGate) StartCore();
    }

    private void StartCore()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var npcapInstalled = NpcapInstalled;
        lock (gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || Running) return;
            if (!npcapInstalled)
            {
                SetStatus("Npcap ist nicht installiert (npcap.com). Ohne Npcap kann die Netzwerk-Quelle nichts lesen.", error: true);
                return;
            }
            Running = true;
            Packets = Messages = 0;
            _readableStreams.Clear();
            // Install before notifying subscribers: a reentrant Stop/Dispose must also dispose
            // this timer, rather than allowing the outer Start to install one after that stop.
            _check = new System.Threading.Timer(_ => CheckConnection(), null, TimeSpan.Zero, CheckEvery);
            SetStatus("Suche die Verbindung des Spiels …");
        }
    }

    public void Stop()
    {
        // Synchronous subscribers run under gate. Invalidate immediately, but never acquire
        // _connectionGate or join the capture callback from that reentrant call.
        if (Monitor.IsEntered(gate)) { StopCore(); return; }
        lock (_connectionGate) StopCore();
    }

    private void StopCore()
    {
        Running = false;
        _diagnosticRecorder?.SourceStopped();
        _check?.Dispose();
        _check = null;
        CloseDevice();
        SetStatus("Netzwerk-Quelle gestoppt.");
    }
    private void CheckConnection()
    {
        CheckConnectionCore();
    }

    internal static bool SameConnection(CaptureTarget current, CaptureTarget next) =>
        current.Device == next.Device && current.Filter == next.Filter
        && current.GamePorts.SetEquals(next.GamePorts) && current.ServerPorts.SetEquals(next.ServerPorts)
        && (current.Connections is null && next.Connections is null ||
            current.Connections is { } own && next.Connections is { } nextOwn && own.SetEquals(nextOwn));

    /// <summary>Local-port changes need no filter update when the installed remote coverage already includes them.</summary>
    internal static bool CanRetainCapture(CaptureTarget current, CaptureTarget next, IReadOnlySet<CaptureEndpoint> installedCoverage) =>
        string.Equals(current.Device, next.Device, StringComparison.OrdinalIgnoreCase) &&
        current.Connections is not null && next.Connections is { Count: > 0 } &&
        next.RemoteEndpoints.All(installedCoverage.Contains);

    /// <summary>Keep running filters unchanged; capture newly proven endpoints on a disjoint handle.</summary>
    internal bool TryRetainCapture(CaptureTarget next) => TryRetainCapture(next, out _);

    private bool TryRetainCapture(CaptureTarget next, out bool filterRetry)
    {
        filterRetry = false;
        CaptureTarget current;
        CaptureConnection[] removed;
        IReadOnlySet<CaptureEndpoint> oldCoverage;
        HashSet<CaptureEndpoint> added;
        long generation, revision;
        lock (gate)
        {
            revision = ++_ownershipRevision;
            if (_target is not { Connections: not null } existing || !string.Equals(existing.Device, next.Device, StringComparison.OrdinalIgnoreCase) ||
                next.Connections is not { Count: > 0 }) return false;
            current = existing;
            removed = current.Connections!.Except(next.Connections).ToArray();
            added = next.RemoteEndpoints.Except(_installedCoverage).ToHashSet();
            if (added.Count == 0)
            {
                _target = next;
                RemoveCapturedConnections(removed);
                return true;
            }
            if (_device is null) return false;
            oldCoverage = _installedCoverage;
            generation = _generation;
        }
        ILiveDevice? device = null;
        var claimed = false;
        var handleLimit = false;
        try
        {
            // Never run native open/start/close under the packet gate. A callback may need it
            // while StartCapture/StopCapture waits for the capture thread.
            lock (gate)
                if (_additionalDevices.Count >= MaxCaptureHandles - 1)
                {
                    handleLimit = true;
                    throw new InvalidOperationException("Capture handle limit reached.");
                }
            device = CaptureDeviceFactory(next.Device);
            lock (gate)
                if (IsCaptureDeviceLocked(device)) throw new InvalidOperationException("Capture factory reused a live handle.");
            device.Open(new DeviceConfiguration { Mode = DeviceModes.None, ReadTimeout = 250 });
            device.Filter = "tcp and (" + string.Join(" or ", added.OrderBy(endpoint => endpoint.Address, StringComparer.Ordinal)
                .ThenBy(endpoint => endpoint.Port).Select(endpoint => $"(host {endpoint.Address} and port {endpoint.Port})")) + ")";
            lock (gate)
            {
                if (!Running || generation != _generation || revision != _ownershipRevision || !ReferenceEquals(current, _target))
                {
                    filterRetry = true;
                    return false;
                }
                device.OnPacketArrival += OnPacketArrival;
                device.OnCaptureStopped += OnCaptureStopped;
                _additionalDevices.Add(device, added);
                claimed = true;
                _installedCoverage = oldCoverage.Union(added).ToHashSet();
                _target = next;
                RemoveCapturedConnections(removed);
                if (!Running || generation != _generation || !IsCaptureDeviceLocked(device)) return false;
            }
            device.StartCapture();
            lock (gate)
            {
                if (!Running || generation != _generation || !IsCaptureDeviceLocked(device)) return false;
                sink.CaptureEvent(new(DateTimeOffset.UtcNow, NetworkProgressEventKind.FilterExpanded));
                return true;
            }
        }
        catch (Exception error) when (error is PcapException or DllNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            lock (gate)
            {
                if (!Running || generation != _generation) return false;
                if (claimed && device is not null)
                {
                    // A capture-stopped callback may already own the failed handle's cleanup.
                    if (!_additionalDevices.Remove(device)) return false;
                    claimed = false;
                    foreach (var flow in _incomingPackets.Where(packet => ReferenceEquals(packet.Device, device)).Select(packet => packet.Flow).Distinct().ToArray())
                    {
                        DropIncomingFlowLocked(flow, invalidate: true);
                        if (!Running || generation != _generation) return false;
                    }
                    // Another existing handle may have failed during StartCapture. Never restore
                    // coverage from the pre-start snapshot and resurrect that failed sender.
                    var remaining = _installedCoverage.Except(added).ToHashSet();
                    _installedCoverage = remaining.SetEquals(oldCoverage) ? oldCoverage : remaining;
                    if (_target is { Connections: not null } active)
                    {
                        var retained = active.Connections.Where(connection => _installedCoverage.Contains(connection.RemoteEndpoint)).ToHashSet();
                        _target = active with { Connections = retained,
                            GamePorts = retained.Select(connection => connection.LocalPort).ToHashSet(),
                            ServerPorts = retained.Select(connection => connection.RemotePort).ToHashSet() };
                        RemoveCapturedConnections(active.Connections.Except(retained));
                        if (!Running || generation != _generation) return false;
                    }
                }
                // Removed native tuples lose authority even when adding a handle fails.
                if (ReferenceEquals(current, _target) && removed.Length > 0)
                {
                    var surviving = current.Connections!.Except(removed).ToHashSet();
                    _target = current with { Connections = surviving,
                        GamePorts = surviving.Select(connection => connection.LocalPort).ToHashSet(),
                        ServerPorts = surviving.Select(connection => connection.RemotePort).ToHashSet() };
                    RemoveCapturedConnections(removed);
                    if (!Running || generation != _generation) return false;
                }
                filterRetry = true;
                sink.CaptureEvent(new(DateTimeOffset.UtcNow, NetworkProgressEventKind.FilterFailed,
                    ResetReason: handleLimit ? "capture-handle-limit" : null));
                SetStatus("Mitschnittfilter konnte nicht erweitert werden. Bestehende Spielverbindungen werden weiter gelesen; ein neuer Versuch folgt.", error: true);
                return false;
            }
        }
        finally
        {
            if (device is not null && !claimed)
            {
                bool active;
                lock (gate) active = IsCaptureDeviceLocked(device);
                if (!active) CloseDetachedDevice(device);
            }
        }
    }

    private bool IsCaptureDeviceLocked(object device) => ReferenceEquals(device, _device) ||
        device is ILiveDevice live && _additionalDevices.ContainsKey(live);

    private void RemoveCapturedConnections(IEnumerable<CaptureConnection> removed)
    {
        var generation = _generation;
        foreach (var connection in removed)
        {
            if (generation != _generation) break;
            _streams.Remove(connection);
            sink.StreamBroken(connection.StreamKey, "ownership-removed");
        }
    }

    internal void CheckConnectionCore()
    {
        CaptureTarget? before;
        long generation, revision;
        lock (gate)
        {
            if (!Running) return;
            before = _target; generation = _generation; revision = ++_ownershipRevision;
        }
        try
        {
            // Both periodic and first-packet native reads run outside both locks. A newer proof
            // adopted while this read was in flight must not be revoked by its stale result.
            var target = PeriodicOwnershipReader();
            UpdateCaptureTargetIfCurrent(target, before, generation, revision);
        }
        catch (Exception exception) when (exception is PcapException or DllNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            lock (_connectionGate)
            {
                if (!CloseDeviceIfCurrent(before, generation, revision)) return;
                SetStatus("Mitschnitt nicht möglich: " + exception.Message, error: true);
            }
        }
    }

    /// <summary>Apply one TCP ownership snapshot without opening a device in synthetic retention tests.</summary>
    internal void UpdateCaptureTarget(CaptureTarget? target)
    {
        if (!Monitor.IsEntered(gate)) { UpdateCaptureTargetIfCurrent(target, null, null); return; }
        _ownershipRevision++;
        if (!Running) return;
        if (_target is { } current && target is not null && CanRetainCapture(current, target, _installedCoverage))
        {
            TryRetainCapture(target);
            return;
        }
        if (_target is { Connections: not null } retained && target is { Connections.Count: > 0 } &&
            string.Equals(retained.Device, target.Device, StringComparison.OrdinalIgnoreCase))
        {
            var epoch = _generation;
            var observation = _ownershipRevision;
            QueueDeviceLifecycle(() => UpdateCaptureTargetIfCurrent(target, retained, epoch, observation));
            return;
        }
        CloseDevice();
        var generation = _generation;
        QueueDeviceLifecycle(() =>
        {
            lock (gate) if (!Running || generation != _generation || _target is not null) return;
            if (target is not null) OpenDevice(target, generation);
        });
    }

    private void UpdateCaptureTargetIfCurrent(CaptureTarget? target, CaptureTarget? expected, long? expectedGeneration, long? expectedRevision = null)
    {
        lock (_connectionGate)
        {
            CaptureTarget? current;
            long generation;
            lock (gate)
            {
                if (!Running || expectedGeneration is { } epoch &&
                    (epoch != _generation || !ReferenceEquals(expected, _target)) ||
                    expectedRevision is { } observation && observation != _ownershipRevision) return;
                // Even a same/null snapshot is a newer native observation than an in-flight probe.
                _ownershipRevision++;
                current = _target; generation = _generation;
                if (target is not null)
                {
                    if (current is not null && SameConnection(current, target))
                    {
                        if (StatusIsError && _device is not null) SetStatus($"Liest den Spielverkehr {target.Description}.");
                        return;
                    }
                }
            }
            if (target is not null)
            {
                if (TryRetainCapture(target, out var filterRetry))
                {
                    lock (gate)
                        if (Running && generation == _generation) SetStatus($"Liest den Spielverkehr {target.Description}.");
                    return;
                }
                if (filterRetry) return;
            }
            // Detach atomically, but never hold gate while StopCapture can wait for its callback.
            if (current is not null && !CloseDeviceIfCurrent(current, generation)) return;
            if (target is null)
            {
                SetStatus("Keine Verbindung von AION2 gefunden – läuft das Spiel?");
                return;
            }
            if (current is null && !CloseDeviceIfCurrent(null, generation)) return;
            OpenDevice(target, generation + 1);
        }
    }

    private void OpenDevice(CaptureTarget target, long expectedGeneration)
    {
        lock (gate)
            if (Volatile.Read(ref _disposed) != 0 || !Running || expectedGeneration != _generation || _device is not null || _target is not null) return;
        var device = CaptureDeviceFactory(target.Device);
        lock (gate)
        {
            // Enumeration runs outside the gate. Stop or a reentrant reset may have won since
            // the first check; an unopened device must not be claimed by that obsolete request.
            if (Volatile.Read(ref _disposed) != 0 || !Running || expectedGeneration != _generation || _device is not null || _target is not null) return;
            device.OnPacketArrival += OnPacketArrival;
            device.OnCaptureStopped += OnCaptureStopped;
            _device = device;
            _target = target;
            _installedCoverage = target.RemoteEndpoints.ToHashSet();
            _streams.Clear();
        }
        // Native operations stay outside the gate. A callback can stop the source while an
        // operation is in flight; the detached handle is then closed by its queued lifecycle.
        try
        {
            device.Open(new DeviceConfiguration { Mode = DeviceModes.None, ReadTimeout = 250 });
            device.Filter = target.Filter;
            lock (gate)
                if (Volatile.Read(ref _disposed) != 0 || !Running || expectedGeneration != _generation || !ReferenceEquals(device, _device)) return;
            device.StartCapture();
            lock (gate)
                if (Running && expectedGeneration == _generation && ReferenceEquals(device, _device))
                    SetStatus($"Liest den Spielverkehr {target.Description}.");
        }
        catch (Exception error)
        {
            if (CloseDeviceIfCurrent(target, expectedGeneration) && Running)
                SetStatus("Mitschnitt nicht möglich: " + error.Message, error: true);
            throw;
        }
    }

    internal void CloseDevice() => CloseDeviceIfCurrent(null, null);

    private bool CloseDeviceIfCurrent(CaptureTarget? expected, long? expectedGeneration, long? expectedRevision = null)
    {
        var reentrant = Monitor.IsEntered(gate);
        ILiveDevice[] devices;
        lock (gate)
        {
            if (expectedGeneration is { } epoch && (epoch != _generation || !ReferenceEquals(expected, _target)) ||
                expectedRevision is { } observation && observation != _ownershipRevision) return false;
            devices = (_device is { } primary ? _additionalDevices.Keys.Append(primary) : _additionalDevices.Keys).ToArray();
            _additionalDevices.Clear();
            _device = null;
            _target = null;
            _installedCoverage = new HashSet<CaptureEndpoint>();
            _streams.Clear();
            _diagnosticRecorder?.RecordBoundary();
            ClearIncomingPacketsLocked(invalidate: false);
            _generation++;
            _ownershipRevision++;
            sink.CaptureClosed(Running ? "capture-closed" : "capture-stopped");
        }
        sink.CaptureEnded();
        if (devices.Length == 0) return true;
        void CloseAll() { foreach (var device in devices) CloseDetachedDevice(device); }
        if (reentrant) QueueDeviceLifecycle(CloseAll);
        else CloseAll();
        return true;
    }

    private void QueueDeviceLifecycle(Action action)
    {
        lock (gate)
            _deviceLifecycleTask = _deviceLifecycleTask.ContinueWith(_ =>
            {
                lock (_connectionGate) action();
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private void CloseDetachedDevice(ILiveDevice device)
    {
        device.OnPacketArrival -= OnPacketArrival;
        device.OnCaptureStopped -= OnCaptureStopped;
        try
        {
            device.StopCapture();
        }
        catch (PcapException)
        {
            // already closed
        }
        // Closing must still be attempted when stopping a partially opened/failed handle fails.
        try { device.Close(); }
        catch (PcapException) { }
    }

    private void OnPacketArrival(object sender, PacketCapture capture)
    {
        ProcessDevicePacket(sender, capture.GetPacket());
    }

    private void OnCaptureStopped(object sender, CaptureStoppedEventStatus status)
    {
        if (status != CaptureStoppedEventStatus.ErrorWhileCapturing) return;
        lock (gate)
        {
            if (!Running || sender is not ILiveDevice device || !IsCaptureDeviceLocked(device)) return;
            sink.CaptureEvent(new(DateTimeOffset.UtcNow, NetworkProgressEventKind.FilterFailed,
                ResetReason: "capture-handle-error"));
            if (ReferenceEquals(device, _device))
            {
                // This callback is on the native capture thread. Detach now, join only afterwards.
                CloseDevice();
            }
            else if (_additionalDevices.Remove(device, out var coverage))
            {
                var generation = _generation;
                // Cleanup ownership is transferred before any invalidation callback can Stop.
                QueueDeviceLifecycle(() => CloseDetachedDevice(device));
                _ownershipRevision++;
                _installedCoverage = _installedCoverage.Except(coverage).ToHashSet();
                foreach (var flow in _incomingPackets.Where(packet => ReferenceEquals(packet.Device, device))
                    .Select(packet => packet.Flow).Distinct().ToArray())
                {
                    DropIncomingFlowLocked(flow, invalidate: true);
                    if (!Running || generation != _generation) return;
                }
                if (_target is { Connections: not null } target)
                {
                    var surviving = target.Connections.Where(connection => !coverage.Contains(connection.RemoteEndpoint)).ToHashSet();
                    _target = target with { Connections = surviving,
                        GamePorts = surviving.Select(connection => connection.LocalPort).ToHashSet(),
                        ServerPorts = surviving.Select(connection => connection.RemotePort).ToHashSet() };
                    foreach (var connection in target.Connections.Except(surviving))
                    {
                        _streams.Remove(connection);
                        sink.StreamBroken(connection.StreamKey, "capture-handle-error");
                        if (!Running || generation != _generation) return;
                    }
                }
            }
            if (Running)
                SetStatus("Mitschnittfilter konnte nicht erweitert werden. Bestehende Spielverbindungen werden weiter gelesen; ein neuer Versuch folgt.", error: true);
        }
    }

    /// <summary>Strict live dispatch, also usable with synthetic packets without opening a capture device.</summary>
    internal void ProcessCapturedPacket(RawCapture raw) => DispatchCapturedPacket(raw, countPacket: true);

    private void DispatchCapturedPacket(RawCapture raw, bool countPacket)
    {
        // Keep Feed and dispatch under the same gate as target refresh. An already decoded identity
        // from a removed connection must not be rebound after its scoped invalidation.
        lock (gate)
        {
            if (!Running || _target is not { } target) return;
            if (countPacket) Packets++;
            var messages = GameStreamFeed.ReadOwn(_streams, raw, target);
            foreach (var message in messages)
                if (message.Data.Length > 0)
                {
                    Messages++;
                    _readableStreams.Add((target.Device, message.Stream));
                }
            Resyncs = _streams.Values.Sum(stream => stream.Messages.Resyncs);
            var generation = _generation;
            foreach (var received in messages)
            {
                if (!Running || generation != _generation) break;
                // Event handlers may refresh ownership reentrantly on this thread as well.
                if (received.Stream != "*" && _target?.Connections?.Any(connection => connection.StreamKey == received.Stream) != true) break;
                if (received.Transport is not null && !_streams.Any(pair => pair.Key.StreamKey == received.Stream &&
                    ReferenceEquals(pair.Value.Messages, received.Transport))) break;
                if (received.Gap)
                {
                    if (received.EndStream)
                        foreach (var connection in _streams.Keys.Where(connection => connection.StreamKey == received.Stream).ToArray())
                            _streams.Remove(connection);
                    sink.StreamBroken(received.Stream, received.GapReason, new DateTimeOffset(raw.Timeval.Date).ToUniversalTime());
                    continue;
                }
                sink.MessageReceived(received.Stream, received.Data, DateTimeOffset.UtcNow);
            }
        }
    }

    private void SetStatus(string text, bool error = false)
    {
        Status = text;
        StatusIsError = error;
        sink.StatusChanged();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Stop();
    }
}
