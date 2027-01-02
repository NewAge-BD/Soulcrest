using System.Collections.Immutable;
using System.Threading.Channels;
using Soulcrest.App.Network;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

/// <summary>One own session, monotonic clock and journal for all qualified loot activities.</summary>
public sealed partial class UnifiedLootTrackerService : IDisposable, IAsyncDisposable, ICommittedLootFactSource
{
    private readonly SettingsService _settings;
    private readonly INetworkFarmSource _farm;
    private readonly INetworkKinaSource _kina;
    private readonly INetworkGatheringSource _gathering;
    private readonly INetworkAbyssSource _abyss;
    private readonly INetworkAbyssCombatSource? _combat;
    private readonly Func<OwnCharacterContext, LootTrackerCharacterSnapshot?> _bind;
    private readonly Func<WorldContextSnapshot> _world;
    private readonly Func<RecorderPositionSnapshot?> _position;
    private readonly Func<string, string> _mapName;
    private readonly Func<int, string> _itemName;
    private readonly LifeskillGatherPointResolver _resolver;
    private readonly UnifiedLootSessionStore _store;
    private readonly DailyMonsterKinaStore _dailyStore;
    private readonly TimeProvider _time;
    private readonly Func<LootTrackerSession, bool>? _deleteLegacy;
    private readonly Func<UnifiedLootLegacyRead>? _readLegacy;
    private readonly Func<RecorderPositionSnapshot, FarmLocationMatch?>? _locationName;
    private readonly List<Action> _detach = [];
    private readonly Channel<Command> _commands = Channel.CreateBounded<Command>(new BoundedChannelOptions(4096)
        { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });
    private readonly object _earlyGate = new();
    private List<Command>? _early = [];
    private Observation? _earlyStretch;
    private readonly Task _worker;
    private readonly CancellationTokenSource _historyReading = new();
    private readonly ITimer _timer;
    private readonly List<LootTrackerSession> _history = [];
    private readonly Dictionary<GainChannel, (long Generation, long Sequence)> _sequences = [];
    private LootTrackerSnapshot _snapshot = LootTrackerSnapshot.Empty;
    private UnifiedLootOverlayState _overlayState = UnifiedLootOverlayState.Empty;
    private LootTrackerSession? _active, _durable;
    private OwnCharacterContext? _own;
    private OwnCharacterIdentity? _activeIdentity;
    private LootTrackerCharacterSnapshot? _character;
    private WorldContextSnapshot? _observedWorld;
    private NetworkAbyssSnapshot _absolute = NetworkAbyssSnapshot.Empty;
    private NetworkDailyMonsterKinaSnapshot _daily = new(null, null, null, 0);
    private SavedDailyMonsterKina? _cachedDaily;
    private long _dailyGeneration = -1, _dailySequence = -1;
    private volatile bool _dailyConfirmed, _available, _statusError;
    private volatile string _status = "Loot-Verlauf wird geladen …";
    private bool _storageIssue, _cleanupPending;
    private long _gatheringWarningVersion;
    private string? _gatheringWarning;
    private long _startStamp, _lastActivityStamp, _lastActivityElapsedTicks, _lastPresenceSave, _pausedElapsedTicks;
    private string? _suppressedAbyssProfile, _announcedSession;
    private readonly TimeSpan _startAfter;
    private bool _sessionShown;
    private volatile bool _startPending;
    private long _emptyAbyssVisits;
    private int _disposed, _overflow, _fatal;
    private LootRecordingFaultSnapshot? _recordingFault;
    private LootHistoryStorage? _storage;

    public UnifiedLootTrackerService(SettingsService settings, INetworkFarmSource farm, INetworkKinaSource kina,
        INetworkGatheringSource gathering, INetworkAbyssSource abyss, ExplorationService exploration,
        WorldContextService world, MapTrackingService tracking, ProgressService progress,
        IEnumerable<LootTrackerSession>? legacyHistory = null, INetworkAbyssCombatSource? combat = null,
        Func<LootTrackerSession, bool>? deleteLegacy = null, Func<UnifiedLootLegacyRead>? readLegacyHistory = null,
        TimeSpan? startAfter = null)
        : this(settings, farm, kina, gathering, abyss, exploration.TryGetBoundCharacter, () => world.Snapshot,
            new(Path.Combine(AppPaths.DataDirectory, "loot-tracker", "unified-sessions")), TimeProvider.System,
            () => tracking.TryGetRecorderPositionSnapshot(out var value) ? value : null,
            id => progress.Maps.FirstOrDefault(map => map.Id == id)?.Label ?? id,
            id => LifeskillItemNameCatalog.Default.Name(id), CreateResolver(progress), legacyHistory, combat,
            new(Path.Combine(AppPaths.DataDirectory, "loot-tracker", "daily-monster-kina.json")), deleteLegacy, readLegacyHistory,
            locationName: CreateLocationResolver(settings, progress), awaitMarketValues: true, startAfter: startAfter)
    { world.Changed += SourceChanged; _detach.Add(() => world.Changed -= SourceChanged); }

    internal UnifiedLootTrackerService(SettingsService settings, INetworkFarmSource farm, INetworkKinaSource kina,
        INetworkGatheringSource gathering, INetworkAbyssSource abyss,
        Func<OwnCharacterContext, LootTrackerCharacterSnapshot?> bind, Func<WorldContextSnapshot> world,
        UnifiedLootSessionStore store, TimeProvider time, Func<RecorderPositionSnapshot?>? position = null,
        Func<string, string>? mapName = null, Func<int, string>? itemName = null, LifeskillGatherPointResolver? pointResolver = null,
        IEnumerable<LootTrackerSession>? legacyHistory = null, INetworkAbyssCombatSource? combat = null,
        DailyMonsterKinaStore? dailyStore = null, Func<LootTrackerSession, bool>? deleteLegacy = null,
        Func<UnifiedLootLegacyRead>? readLegacyHistory = null,
        Func<RecorderPositionSnapshot, FarmLocationMatch?>? locationName = null, bool awaitMarketValues = false,
        TimeSpan? startAfter = null)
    {
        _startAfter = startAfter ?? TimeSpan.FromSeconds(LootTrackerPresentation.SessionStartSeconds);
        _settings = settings; _farm = farm; _kina = kina; _gathering = gathering; _abyss = abyss;
        _combat = combat ?? farm as INetworkAbyssCombatSource; _bind = bind; _world = world; _store = store; _time = time;
        _position = position ?? (() => null); _mapName = mapName ?? (id => id);
        _itemName = itemName ?? (id => LifeskillItemNameCatalog.Default.Name(id));
        _resolver = pointResolver ?? new(new ResourceNodeCatalog([]), _ => null, _ => null);
        _dailyStore = dailyStore ?? new(Path.Combine(AppPaths.DataDirectory, "loot-tracker", "daily-monster-kina.json"));
        _lifetime = new(store.LifetimePath); _awaitMarketValues = awaitMarketValues;
        _deleteLegacy = deleteLegacy; _readLegacy = readLegacyHistory; _locationName = locationName;
        if (legacyHistory is not null) _history.AddRange(legacyHistory.Where(session => session.UnifiedVersion == 0)
            .Select(InterruptLegacy));
        settings.Changed += SourceChanged; _detach.Add(() => settings.Changed -= SourceChanged);
        var attached = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (attached.Add(farm)) { farm.Changed += SourceChanged; farm.OwnCharacterChanged += SourceChanged;
            _detach.Add(() => { farm.Changed -= SourceChanged; farm.OwnCharacterChanged -= SourceChanged; }); }
        if (attached.Add(kina)) { kina.Changed += SourceChanged; kina.OwnCharacterChanged += SourceChanged;
            _detach.Add(() => { kina.Changed -= SourceChanged; kina.OwnCharacterChanged -= SourceChanged; }); }
        if (attached.Add(gathering)) { gathering.Changed += SourceChanged; gathering.OwnCharacterChanged += SourceChanged;
            _detach.Add(() => { gathering.Changed -= SourceChanged; gathering.OwnCharacterChanged -= SourceChanged; }); }
        if (attached.Add(abyss)) { abyss.Changed += SourceChanged; abyss.OwnCharacterChanged += SourceChanged;
            _detach.Add(() => { abyss.Changed -= SourceChanged; abyss.OwnCharacterChanged -= SourceChanged; }); }
        farm.MonsterKinaGained += MonsterKina; farm.FarmDropGained += FarmDrop;
        kina.KinaGained += AbyssKina; gathering.GatheringCompleted += Gathered;
        abyss.AbyssPointsGained += PointsGained; abyss.RankPointsChanged += RankChanged;
        if (_combat is not null) _combat.CombatEvent += CombatObserved;
        _worker = Task.Run(Run);
        SourceChanged();
        _timer = time.CreateTimer(_ => Enqueue(new Tick()), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public LootTrackerSnapshot Snapshot => Volatile.Read(ref _snapshot);
    public UnifiedLootOverlayState OverlayState => Volatile.Read(ref _overlayState);
    public bool SourceAvailable => _available;
    public string Status => _status;
    public bool StatusIsError => _statusError;
    /// <summary>Gains are already recorded, but the session is not shown yet.</summary>
    public bool SessionStartPending => _startPending;
    /// <summary>Abyss visits of this run that ended without any own fact and were therefore not kept.</summary>
    public long EmptyAbyssVisitCount => Interlocked.Read(ref _emptyAbyssVisits);
    /// <summary>How the saved history was read at the start; null until then.</summary>
    public LootHistoryStorage? HistoryStorage => Volatile.Read(ref _storage);
    public LootRecordingFaultSnapshot? RecordingFault => Volatile.Read(ref _recordingFault);
    public NetworkDailyMonsterKinaSnapshot DailyMonsterKinaSnapshot => Volatile.Read(ref _daily);
    public SavedDailyMonsterKina? CachedDailyMonsterKina => Volatile.Read(ref _cachedDaily);
    public bool DailyMonsterKinaConfirmed => _dailyConfirmed;
    public event Action? Changed;
    public event Action<string>? SessionStarted;
    public event Action<AcceptedFarmLootDrop>? DropAccepted;
    public event Action<CommittedLootFact>? LootFactCommitted;
    public event Action<string>? SessionDeleted;

    private abstract record Command;
    private sealed record Observation(OwnCharacterContext? Own, LootTrackerCharacterSnapshot? Character,
        WorldContextSnapshot World, bool Running, NetworkDailyMonsterKinaSnapshot Daily,
        NetworkAbyssSnapshot Absolute, DateTimeOffset At, long Stamp) : Command;
    private sealed record Tick : Command;
    private sealed record Barrier(TaskCompletionSource Completion) : Command;
    private sealed record Delete(string Id, TaskCompletionSource Completion) : Command;
    private enum GainChannel { MonsterKina, AbyssKina, AbyssBoundKina, Drop, Harvest, AbyssPoints, RankPoints, Combat }

    private OwnCharacterContext? CurrentOwn => _farm.OwnCharacter ?? _gathering.OwnCharacter ?? _abyss.OwnCharacter ?? _kina.OwnCharacter;
    private bool Running => _farm.Running || _gathering.Running || _abyss.Running || _kina.Running;
    private Observation Capture() { var own = CurrentOwn; return new(own, own is null ? null : _bind(own),
        _world(), Running, _farm.DailyMonsterKinaSnapshot, _abyss.AbyssSnapshot, _time.GetUtcNow(), _time.GetTimestamp()); }
    private void SourceChanged() => Enqueue(Capture());
    private void Enqueue(Command command)
    {
        if (Volatile.Read(ref _disposed) == 0 && !KeepEarly(command) && !_commands.Writer.TryWrite(command)) Interlocked.Exchange(ref _overflow, 1);
    }

    /// <summary>
    /// Converting a large history can take minutes on a slow disk. Until the worker has caught up, commands wait here, where no
    /// limit ends the recording: every find keeps its place, while repeated states only replace the one before them.
    /// </summary>
    private bool KeepEarly(Command command)
    {
        if (Volatile.Read(ref _early) is null) return false;
        if (command is Tick) command = Capture();
        lock (_earlyGate)
        {
            if (_early is not { } early) return false;
            // The first state of a stretch stays, because an Abyss visit starts with it; of the later ones only the newest counts.
            if (command is Observation state)
            {
                var repeated = _earlyStretch is { } first && SameStretch(first, state);
                if (repeated && early.Count > 0 && early[^1] is Observation last && !ReferenceEquals(last, _earlyStretch))
                { early[^1] = state; return true; }
                if (!repeated) _earlyStretch = state;
            }
            early.Add(command);
            return true;
        }
    }

    private static bool SameStretch(Observation a, Observation b) => ReferenceEquals(a.Own, b.Own)
        && a.Character?.ProfileId == b.Character?.ProfileId && a.Running == b.Running
        && a.World.Generation == b.World.Generation && a.World.Status == b.World.Status;

    private async IAsyncEnumerable<Command> Received()
    {
        while (NextEarly() is { } command) yield return command;
        await foreach (var command in _commands.Reader.ReadAllAsync().ConfigureAwait(false)) yield return command;
    }

    /// <summary>After the last early command the queue takes over; whatever it holds is newer.</summary>
    private Command? NextEarly()
    {
        lock (_earlyGate)
        {
            if (_early is not { Count: > 0 } early) { Volatile.Write(ref _early, null); _earlyStretch = null; return null; }
            var next = early[0]; early.RemoveAt(0);
            return next;
        }
    }

    private bool MoreReceived
    {
        get { lock (_earlyGate) if (_early is { Count: > 0 }) return true; return _commands.Reader.TryPeek(out _); }
    }

    private async Task Run()
    {
        try
        {
            var unifiedRead = false; var legacyRead = _readLegacy is null;
            try
            {
                var saved = _store.Read(_historyReading.Token);
                _history.AddRange(saved.Sessions); _uncertainHistory.UnionWith(saved.Damaged);
                _storageIssue = saved.Issues.Count > 0; _cleanupPending = saved.CleanupPending; unifiedRead = true;
                Volatile.Write(ref _storage, new(saved.Converted, saved.OldFormat));
            }
            catch (OperationCanceledException) { } // Closing: only the receipts queued meanwhile are still recorded.
            catch (Exception error) when (StorageFailure(error)) { _storageIssue = true; }
            try
            {
                if (!_historyReading.IsCancellationRequested && _readLegacy?.Invoke() is { } legacy)
                {
                    _history.AddRange(legacy.Sessions.Where(session => session.UnifiedVersion == 0).Select(InterruptLegacy));
                    _uncertainHistory.UnionWith(legacy.Damaged);
                    _storageIssue |= legacy.Incomplete; legacyRead = true;
                }
            }
            catch (Exception error) when (StorageFailure(error)) { _storageIssue = true; }
            _historyComplete = unifiedRead && legacyRead;
            OpenLifetimeTotals();
            await SweepSessionsAsync().ConfigureAwait(false);
            await foreach (var command in Received().ConfigureAwait(false))
            {
                if (Interlocked.Exchange(ref _overflow, 0) != 0)
                    Stop(new InvalidOperationException("Loot recording command queue overflowed."), LootRecordingFaultStage.CommandQueue);
                Exception? completionError = null;
                try
                {
                    switch (command)
                    {
                        case Observation observation: Observe(observation); break;
                        case Tick: Observe(Capture()); break;
                        case Activity activity: Accept(activity); break;
                        case Delete delete: completionError = await DeleteSession(delete, deferCompletion: true).ConfigureAwait(false); break;
                    }
                }
                catch (Exception error)
                {
                    completionError = error;
                    Stop(error, command is Activity ? LootRecordingFaultStage.Activity : LootRecordingFaultStage.Observation);
                }
                try { ExpireNow(); await SweepSessionsAsync().ConfigureAwait(false); Publish(); }
                catch (Exception error) { completionError ??= error; Stop(error, LootRecordingFaultStage.Publication); }
                // Public mutations complete only after their snapshot/status publication. Internal
                // retention deletes keep their immediate worker-local completion to avoid self-waiting.
                if (command is Delete completedDelete)
                {
                    if (completionError is null) completedDelete.Completion.TrySetResult();
                    else completedDelete.Completion.TrySetException(completionError);
                }
                if (command is Barrier barrier) barrier.Completion.TrySetResult();
            }
        }
        finally
        {
            try { Finish(LootTrackerSessionStatus.Interrupted); }
            catch (Exception error) when (StorageFailure(error)) { Stop(error, LootRecordingFaultStage.Shutdown); }
            Publish();
        }
    }

    // A damaged or unqualified gathering stream must not join positions across the faulty stretch.
    private void ObserveGatheringWarning()
    {
        var version = _gathering.GatheringWarningVersion;
        var warning = _settings.Current.LifeskillTrackingEnabled ? _gathering.GatheringWarning : null;
        if (version != _gatheringWarningVersion)
        {
            _gatheringWarningVersion = version;
            if (warning is not null) BreakRoute();
        }
        _gatheringWarning = warning;
    }

    private void Observe(Observation observation, (DateTimeOffset At, long Stamp)? startReceipt = null)
    {
        // Qualification precedes even lifecycle side effects: a delayed old capture must not
        // close the current session as if its superseded own/world binding were a fresh port.
        if (!ReferenceEquals(CurrentOwn, observation.Own) || _world().Generation != observation.World.Generation) return;
        var character = ValidCharacter(observation.Character);
        var transition = observation.World.Status == WorldContextStatus.Transitioning;
        if (_active is not null && character is not null && (_active.Character?.ProfileId != character.ProfileId
            || _activeIdentity is not null && observation.Own is not null && !SameCharacter(_activeIdentity, observation.Own.Identity)))
            Finish(LootTrackerSessionStatus.Completed);
        // An observed entry/loading boundary or a confirmed map change closes only outside sessions.
        // Repeated timers/absolute updates on the same world are not teleport evidence.
        if (_active is { Kind: LootTrackerSessionKind.Mixed } && (transition
            || _own is not null && observation.Own is not null && !ReferenceEquals(_own, observation.Own)
            || _observedWorld is { Status: WorldContextStatus.Confirmed } priorWorld
                && observation.World.Status == WorldContextStatus.Confirmed
                && (priorWorld.MapDataId is { } previousMap && observation.World.MapDataId is { } nextMap && previousMap != nextMap
                    || priorWorld.SoulcrestMapId is { } previousId && observation.World.SoulcrestMapId is { } nextId && previousId != nextId
                    || QualifiedWorld(priorWorld, _own, observation.At) != QualifiedWorld(observation.World, observation.Own, observation.At))))
            Finish(LootTrackerSessionStatus.Completed);
        if (!ReferenceEquals(_own, observation.Own)) BreakRoute();
        ObserveGatheringWarning();
        UpdateDaily(observation, character);
        _own = observation.Own;
        _character = character ?? (transition ? _active?.Character : null);
        _absolute = QualifiedAbsolute(observation.Absolute, observation.Own, observation.At)
            ? observation.Absolute : NetworkAbyssSnapshot.Empty;
        if (_observedWorld is null || observation.World.Generation >= _observedWorld.Generation)
            _observedWorld = observation.World;
        if (!_settings.Current.LootTrackingEnabled || !observation.Running || Volatile.Read(ref _fatal) != 0)
        { Finish(LootTrackerSessionStatus.Interrupted); return; }
        if (_active?.Kind == LootTrackerSessionKind.Abyss && !_settings.Current.AbyssTrackingEnabled
            || _active?.Kind == LootTrackerSessionKind.Mixed && !_settings.Current.MonsterLootTrackingEnabled && !_settings.Current.LifeskillTrackingEnabled)
        { Finish(LootTrackerSessionStatus.Interrupted); return; }
        if (transition)
        {
            BreakRoute();
            if (_active?.Kind == LootTrackerSessionKind.Abyss && _settings.Current.AbyssTrackingEnabled)
                Presence(observation.At, observation.Stamp);
            else Expire(observation.At, observation.Stamp);
            return;
        }
        if (character is null)
        { Finish(LootTrackerSessionStatus.Interrupted); return; }
        if (!QualifiedWorld(observation.World, observation.Own, observation.At)
            && !QualifiedApWorld(observation.World, observation.Own, observation.At))
        {
            var confirmedExit = observation.Own is not null && observation.World.Status == WorldContextStatus.Confirmed
                && observation.World.BindingGeneration == observation.Own.Generation && observation.World.ObservedAt <= observation.At;
            if (confirmedExit) _suppressedAbyssProfile = null;
            Finish(confirmedExit ? LootTrackerSessionStatus.Completed : LootTrackerSessionStatus.Interrupted); return;
        }
        // A queued old positive observation must never roll a newer world/own binding backwards.
        if (!ReferenceEquals(CurrentOwn, observation.Own) || _world().Generation != observation.World.Generation) return;
        var abyss = IsAbyss(observation.World);
        if (!abyss) _suppressedAbyssProfile = null;
        if (_active is not null && (_active.Kind == LootTrackerSessionKind.Abyss) != abyss)
            Finish(LootTrackerSessionStatus.Completed);
        if (abyss)
        {
            if (!_settings.Current.AbyssTrackingEnabled) { Finish(LootTrackerSessionStatus.Interrupted); return; }
            if (_character is not null && _suppressedAbyssProfile != _character.ProfileId)
            {
                if (_active is null)
                {
                    // A queued AP receipt may precede this fresh lifecycle observation. Only the
                    // new residence start uses its original times; later facts keep their own times.
                    var start = startReceipt ?? (observation.At, observation.Stamp);
                    Start(_character, observation.Own!, observation.World, start.At, start.Stamp);
                    Save(_active!);
                }
                Presence(observation.At, observation.Stamp);
                UpdateAbyssObservation(observation.At, observation.Stamp);
                RecordPosition(_position(), observation.World, observation.Own!, observation.At, observation.Stamp, false);
            }
        }
        else
        {
            if (!_settings.Current.MonsterLootTrackingEnabled && !_settings.Current.LifeskillTrackingEnabled)
                Finish(LootTrackerSessionStatus.Interrupted);
            Expire(observation.At, observation.Stamp);
            UpdateDailyMode(observation);
            if (_active is not null) RecordPosition(_position(), observation.World, observation.Own!, observation.At, observation.Stamp, false);
        }
    }

    private void Start(LootTrackerCharacterSnapshot character, OwnCharacterContext own, WorldContextSnapshot world,
        DateTimeOffset at, long stamp)
    {
        _startStamp = _lastActivityStamp = _lastPresenceSave = stamp; _lastActivityElapsedTicks = _pausedElapsedTicks = 0;
        _activeIdentity = own.Identity; _durable = null; _announcedSession = null; BreakRoute(); _gatherSection = 0;
        _locationResolved = _routeStartsAfterPause = false;
        _sessionShown = _startAfter <= TimeSpan.Zero;
        _active = new()
        {
            Id = Guid.NewGuid().ToString("N"), Kind = IsAbyss(world) ? LootTrackerSessionKind.Abyss : LootTrackerSessionKind.Mixed,
            UnifiedVersion = 1, TimelineVersion = 1, Status = LootTrackerSessionStatus.Live,
            StartedAt = at, LastLootAt = IsAbyss(world) ? null : at, LastPresenceAt = IsAbyss(world) ? at : null,
            FarmDay = LootFarmDay.Get(at), Character = character,
            Location = (_settings.Current.LootNameLanguage == "de" ? world.NameDe ?? world.NameEn : world.NameEn ?? world.NameDe) ?? "",
            ItemCount = 0, SoulCount = 0, CoverageLimited = true
        };
        _active = Availability(_active, at, TimeSpan.Zero);
    }

    /// <summary>Waiting commands carry their own times. Only when none is left does the current time say how long nothing came.</summary>
    private void ExpireNow() { if (!MoreReceived) Expire(_time.GetUtcNow(), _time.GetTimestamp()); }

    private void Expire(DateTimeOffset at, long stamp)
    {
        if (_active is not { Kind: LootTrackerSessionKind.Mixed } active) return;
        var idle = _time.GetElapsedTime(_lastActivityStamp, stamp);
        if (active.FarmDay != LootFarmDay.Get(at) || idle >= TimeSpan.FromSeconds(LootTrackerPresentation.IdleCloseSeconds))
            Finish(LootTrackerSessionStatus.Completed);
        else if (!active.IsPaused && idle >= TimeSpan.FromSeconds(LootTrackerPresentation.IdlePauseSeconds))
        {
            var elapsed = TimeSpan.FromTicks(_lastActivityElapsedTicks);
            var paused = active with { IsPaused = true, Elapsed = elapsed,
                RouteSegments = UnifiedLootSessionStore.TrimRoute(active, active.LastLootAt ?? active.StartedAt, elapsed) };
            Save(paused); BreakRoute(); _routeStartsAfterPause = true;
        }
    }

    private void Presence(DateTimeOffset at, long stamp)
    {
        if (_active is not { Kind: LootTrackerSessionKind.Abyss } active) return;
        _active = active with { LastPresenceAt = Later(active.LastPresenceAt, at), Elapsed = MaxElapsed(active.Elapsed, Elapsed(stamp)) };
        if (ShowSession(_active.Elapsed >= _startAfter) || _time.GetElapsedTime(_lastPresenceSave, stamp) >= TimeSpan.FromSeconds(10))
        { Save(_active); _lastPresenceSave = stamp; }
    }

    /// <summary>
    /// User decision 2027-01-01: a single find or a short pass through the Abyss is no session yet. It is recorded from the
    /// start, so nothing is lost; windows and the session list follow once it has lasted long enough.
    /// </summary>
    /// <returns>True when this call makes the session visible.</returns>
    private bool ShowSession(bool lastedLongEnough)
    {
        if (_sessionShown || !lastedLongEnough) return false;
        return _sessionShown = true;
    }

    private void Save(LootTrackerSession next)
    {
        // Visual observations can arrive after the packet's UTC fact time or after its queued
        // monotonic receipt. The saved snapshot ends at the last confirmed fact.
        var durable = next.Kind == LootTrackerSessionKind.Mixed
            ? next with { RouteSegments = UnifiedLootSessionStore.TrimRoute(next, next.LastLootAt ?? next.StartedAt, next.Elapsed) }
            : next;
        _store.Save(durable);
        _active = next.Kind == LootTrackerSessionKind.Mixed
            ? next with { RouteSegments = RetainPendingRouteTail(next) } : next;
        _durable = durable;
        if (_sessionShown && _announcedSession != next.Id)
        {
            _announcedSession = next.Id;
            // Session callbacks may enable the HUD and accept the first receipt before
            // the regular command publication. They must already see this committed session.
            Publish(notify: false);
            SafeEvent.Raise(SessionStarted, next.Id, "Neue Loot-Session");
        }
    }

    private void Finish(LootTrackerSessionStatus status)
    {
        if (_active is not { } active) return;
        var abyss = active.Kind == LootTrackerSessionKind.Abyss;
        var end = (abyss ? active.LastPresenceAt : active.LastLootAt) ?? active.StartedAt;
        var elapsed = abyss ? active.Elapsed : TimeSpan.FromTicks(_lastActivityElapsedTicks);
        var finished = active with { Status = status, IsPaused = false, EndedAt = end, Elapsed = elapsed,
            RouteSegments = UnifiedLootSessionStore.TrimRoute(active, end, elapsed) };
        if (_durable is not null && !DropEmptyAbyssVisit(finished))
        {
            if (Volatile.Read(ref _fatal) == 0) _store.Save(finished);
            _history.Insert(0, finished); _retentionSettled = null; _retentionWaitsUntil = default;
        }
        _active = _durable = null; _activeIdentity = null; BreakRoute(); ResetRankObservation();
    }

    /// <summary>
    /// A visit without a single own fact says nothing and would only fill the list (user decision 2027-01-01). Without facts
    /// there are no price receipts either, so nothing else has to follow. A visit that cannot be removed is kept.
    /// </summary>
    private bool DropEmptyAbyssVisit(LootTrackerSession finished)
    {
        if (finished.Kind != LootTrackerSessionKind.Abyss || Volatile.Read(ref _fatal) != 0 || !finished.CombatEvents.IsEmpty
            || finished.TimelineEvents.Any(fact => fact.Kind != LootTrackerTimelineEventKind.Availability)) return false;
        try { _cleanupPending |= _store.Delete(finished.Id); }
        catch (Exception error) when (StorageFailure(error)) { return false; }
        Interlocked.Increment(ref _emptyAbyssVisits);
        return true;
    }

    // The single worker must survive every command: a dead reader would silently stop recording
    // and leave pending deletes and flushes waiting forever.
    private void Stop(Exception error, LootRecordingFaultStage stage)
    {
        var fault = LootRecordingFaults.Create(error, stage, _time.GetUtcNow());
        if (Interlocked.CompareExchange(ref _recordingFault, fault, null) is null)
            LogFile.Error("Loot-Aufzeichnung", error);
        try { Fail(); }
        catch (Exception failure) when (StorageFailure(failure)) { }
    }

    private void Fail()
    {
        Interlocked.Exchange(ref _fatal, 1); _storageIssue = true;
        if (_durable is { } saved)
        {
            _active = saved;
            Finish(LootTrackerSessionStatus.Interrupted);
        }
        else _active = null;
    }

    private void Publish(bool notify = true)
    {
        var now = _time.GetUtcNow(); var world = _world(); var own = CurrentOwn;
        var boundSource = Volatile.Read(ref _fatal) == 0 && _settings.Current.LootTrackingEnabled && Running
            && ValidCharacter(own is null ? null : _bind(own)) is not null;
        _available = boundSource && (QualifiedWorld(world, own, now)
            && (IsAbyss(world) ? _settings.Current.AbyssTrackingEnabled && _abyss.Running
                : _settings.Current.MonsterLootTrackingEnabled && _farm.Running
                    || _settings.Current.LifeskillTrackingEnabled && _gathering.Running && _gathering.GatheringVerified)
            || !IsAbyss(world) && QualifiedApWorld(world, own, now)
                && _settings.Current.MonsterLootTrackingEnabled && _abyss.Running);
        // User request 2026-11-10: distinguish missing map evidence from an idle/paused session or unsupported area.
        // Reuse this publication's existing observations; never acquire another source for the editor hint.
        var confirmedOwnWorld = own is not null && world.Status == WorldContextStatus.Confirmed
            && world.BindingGeneration == own.Generation && world.ObservedAt is { } worldAt && worldAt != default && worldAt <= now;
        var waitingForWorldContext = boundSource && !confirmedOwnWorld
            && (_settings.Current.MonsterLootTrackingEnabled && _farm.Running
                || _settings.Current.LifeskillTrackingEnabled && _gathering.Running && _gathering.GatheringVerified
                || _settings.Current.AbyssTrackingEnabled && _abyss.Running);
        var overlayCandidate = _available && _active is not null && _sessionShown && ReferenceEquals(own, _own)
            && (_active.Kind == LootTrackerSessionKind.Abyss) == IsAbyss(world);
        var sessions = _history.ToImmutableArray();
        _startPending = _active is not null && !_sessionShown;
        var running = _active is { } active ? active with { Elapsed = Elapsed(_time.GetTimestamp()) } : null;
        if (running is not null && _sessionShown) sessions = sessions.Insert(0, running);
        Volatile.Write(ref _snapshot, new(sessions, now) { NotShownYet = _startPending ? running : null, Deleted = _lifetime.Totals });
        _dailyConfirmed = _daily.Character is not null && ReferenceEquals(_daily.Character, own) && _daily.At is { } at
            && _daily.Total is >= 0 && at <= now && LootFarmDay.Get(at) == LootFarmDay.Get(now)
            && _settings.Current.LootTrackingEnabled && _farm.Running;
        var currentProfile = own is null ? null : ValidCharacter(_bind(own))?.ProfileId;
        var overlayDaily = own is not null && ReferenceEquals(_daily.Character, own) ? _daily : new(null, null, null, 0);
        Volatile.Write(ref _overlayState, new(overlayCandidate ? _active! with { Elapsed = Elapsed(_time.GetTimestamp()) } : null,
            _available, overlayDaily, _cachedDaily?.ProfileId == currentProfile ? _cachedDaily : null, _dailyConfirmed, now)
            { WaitingForWorldContext = waitingForWorldContext });
        _statusError = _storageIssue || _lifetimeIssue || Volatile.Read(ref _fatal) != 0 || _gatheringWarning is not null;
        _status = Volatile.Read(ref _fatal) != 0 ? RecordingFault?.Status ?? "Loot-Aufzeichnung wegen eines internen Fehlers unterbrochen."
            : _lifetimeIssue ? "Der Zähler gelöschter Sessions ist nicht lesbar. Es werden keine Sessions gelöscht."
            : _storageIssue ? "Loot-Verlauf ist unvollständig."
            : !_settings.Current.LootTrackingEnabled ? "Loot-Aufzeichnung ist ausgeschaltet."
            : !_available ? "Warte auf einen bestätigten eigenen Weltkontext."
            : _cleanupPending ? "Session gelöscht; Dateibereinigung ausstehend."
            : _gatheringWarning is { } warning ? warning
            : _active is null || !_sessionShown ? "Loot-Aufzeichnung bereit." : _active.IsPaused ? "Loot-Session pausiert." : "Loot-Session läuft.";
        if (notify) SafeEvent.Raise(Changed, "Loot-Verlauf");
    }

    private async Task<Exception?> DeleteSession(Delete command, bool deferCompletion = false)
    {
        try
        {
            var session = _active?.Id == command.Id ? _active : _history.FirstOrDefault(row => row.Id == command.Id);
            if (session is null) { if (!deferCompletion) command.Completion.TrySetResult(); return null; }
            var pending = session.UnifiedVersion == 0
                ? (_deleteLegacy ?? throw new InvalidOperationException("Legacy history is read-only."))(session)
                : _store.Delete(command.Id);
            // The session deletion has committed. Cancel/tombstone dependent price work before
            // publishing completion, so a late HTTP response cannot recreate deleted sidecars.
            SafeEvent.Raise(SessionDeleted, command.Id, "Gelöschte Loot-Session");
            _cleanupPending |= pending;
            if (_active?.Id == command.Id)
            {
                if (_active.Kind == LootTrackerSessionKind.Abyss) _suppressedAbyssProfile = _active.Character?.ProfileId;
                _active = _durable = null; _activeIdentity = null; BreakRoute(); ResetRankObservation();
            }
            _history.RemoveAll(row => row.Id == command.Id);
            if (!deferCompletion) command.Completion.TrySetResult();
            return null;
        }
        catch (Exception error) when (StorageFailure(error) || error is InvalidOperationException or KeyNotFoundException)
        {
            _storageIssue = true;
            if (!deferCompletion) command.Completion.TrySetException(error);
            return error;
        }
    }

    public async Task DeleteSessionAsync(string sessionId)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await SendAsync(new Delete(sessionId, completion)).ConfigureAwait(false);
        await completion.Task.ConfigureAwait(false);
    }
    /// <summary>
    /// The app closes: stop reading and deleting old sessions. They stay untouched on disk; loot already received is still saved.
    /// The update installer waits only about 30 seconds for the exit (user report 2026-12-25).
    /// </summary>
    public void StopReadingHistory()
    {
        if (Volatile.Read(ref _disposed) == 0) _historyReading.Cancel();
    }

    public async Task FlushAsync()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await SendAsync(new Barrier(completion)).ConfigureAwait(false); await completion.Task.ConfigureAwait(false);
    }
    private ValueTask SendAsync(Command command) => KeepEarly(command) ? ValueTask.CompletedTask : _commands.Writer.WriteAsync(command);
    internal Task DrainAsync() => FlushAsync();
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _timer.Dispose(); foreach (var detach in _detach) detach();
        _farm.MonsterKinaGained -= MonsterKina; _farm.FarmDropGained -= FarmDrop;
        _kina.KinaGained -= AbyssKina; _gathering.GatheringCompleted -= Gathered;
        _abyss.AbyssPointsGained -= PointsGained; _abyss.RankPointsChanged -= RankChanged;
        if (_combat is not null) _combat.CombatEvent -= CombatObserved;
        _historyReading.Cancel();
        _commands.Writer.TryComplete(); await _worker.ConfigureAwait(false);
        _historyReading.Dispose();
    }

    private TimeSpan Elapsed(long stamp)
    {
        if (_active is { Kind: LootTrackerSessionKind.Mixed, IsPaused: true })
            return TimeSpan.FromTicks(_lastActivityElapsedTicks);
        var raw = _time.GetElapsedTime(_startStamp, stamp);
        return TimeSpan.FromTicks(Math.Max(0, raw.Ticks - _pausedElapsedTicks));
    }

    private void ResumeForLoot(long stamp)
    {
        if (_active is not { Kind: LootTrackerSessionKind.Mixed, IsPaused: true } active) return;
        // The entire idle stretch, including the initial twenty-second grace window, is removed.
        // Original UTC facts remain unchanged and may span longer than this productive session clock.
        var skipped = _time.GetElapsedTime(_lastActivityStamp, stamp);
        if (skipped < TimeSpan.Zero) return;
        _pausedElapsedTicks = checked(_pausedElapsedTicks + skipped.Ticks);
        _active = active with { IsPaused = false };
    }
    private static TimeSpan MaxElapsed(TimeSpan first, TimeSpan second) => first >= second ? first : second;
    private static DateTimeOffset Later(DateTimeOffset? previous, DateTimeOffset next) => previous > next ? previous.Value : next;
    private static bool StorageFailure(Exception error) => error is IOException or UnauthorizedAccessException or InvalidDataException;
    private static bool SameCharacter(OwnCharacterIdentity a, OwnCharacterIdentity b) => a.CharacterId == b.CharacterId && a.ServerId == b.ServerId;
    private static LootTrackerCharacterSnapshot? ValidCharacter(LootTrackerCharacterSnapshot? value) => value is not null
        && Guid.TryParse(value.ProfileId, out var id) && id != Guid.Empty && !string.IsNullOrWhiteSpace(value.Name)
        ? value with { ProfileId = id.ToString("N") } : null;
    private static LootTrackerSession InterruptLegacy(LootTrackerSession value) => value.Status != LootTrackerSessionStatus.Live ? value
        : value with { Status = LootTrackerSessionStatus.Interrupted, IsPaused = false, EndedAt = value.LastPresenceAt ?? value.LastLootAt ?? value.StartedAt };
}
