using System.Text;
using PacketDotNet;
using SharpPcap;
using SharpPcap.LibPcap;
using Soulcrest.App.Services;
using Soulcrest.Core.Network;
using Soulcrest.Core.Progress;

namespace Soulcrest.App.Network;

public interface INetworkLootSource
{
    bool Running { get; }
    string Status { get; }
    bool StatusIsError { get; }
    string? Connection { get; }
    long Packets { get; }
    long Messages { get; }
    IReadOnlyList<int> UnknownPets { get; }
    event Action? Changed;
    event Action<NetworkSoul>? SoulGained;
    void Start();
    void Stop();
}

/// <summary>A soul pickup read from the game's network stream.</summary>
public sealed record NetworkSoul(DateTimeOffset At, int PetNumber, string PetId, string Name, int Souls);

/// <summary>Accepted sources for the currently bound own-character session, read atomically by the UI.</summary>
public sealed record NetworkProgressSources(bool IdentityIsLive, string? Character, DateTimeOffset? PetBaselineAt,
    DateTimeOffset? QuestBaselineAt, DateTimeOffset? TeleportBaselineAt, DateTimeOffset? PetActivityAt, string Status,
    bool PetFormatRejected = false, bool QuestFormatRejected = false, bool TeleportFormatRejected = false,
    DateTimeOffset? DungeonActivityAt = null, bool DungeonFormatRejected = false,
    DateTimeOffset? KibeliskActivityAt = null, bool KibeliskFormatRejected = false)
{
    public bool PetCanCount { get; init; } = IdentityIsLive;
    public bool HasAnyBaseline => PetBaselineAt is not null || QuestBaselineAt is not null || TeleportBaselineAt is not null;
    public bool HasAllBaselines => PetBaselineAt is not null && QuestBaselineAt is not null && TeleportBaselineAt is not null;
    public bool InitialProgressConfirmed => IdentityIsLive && HasAllBaselines && !PetFormatRejected
        && !QuestFormatRejected && !TeleportFormatRejected && !DungeonFormatRejected && !KibeliskFormatRejected;
}

/// <summary>
/// Meaning of the game's network messages (default enabled, docs/SAFETY.md, docs/NETWORK_LOOT.md). GameTrafficCapture
/// delivers them; every soul message (0d90) adds its souls to the progress. Facts only count for the own character
/// bound to the same uninterrupted connection.
/// </summary>
public sealed partial class NetworkLootService : INetworkLootSource, INetworkMerchantSource,
    INetworkGatheringSource, INetworkKinaSource, INetworkFarmSource, INetworkAbyssSource, INetworkAbyssCombatSource,
    INetworkSkillSource, INetworkCharacterCombatSource, INetworkAchievementSource, INetworkGenusInsightSource, IGameTrafficSink, IDisposable
{
    private readonly ProgressService _progress;
    private readonly ExplorationService? _exploration;
    internal readonly object _gate = new();
    /// <summary>Reception. Shares the gate, so a revoked connection can never be interpreted afterwards.</summary>
    internal GameTrafficCapture Capture { get; }

    public NetworkLootService(ProgressService progress, ExplorationService? exploration = null, WorldContextService? worldContext = null)
    {
        _progress = progress;
        _exploration = exploration;
        WorldContext = worldContext ?? new();
        Capture = new(_gate, this);
    }

    public WorldContextService WorldContext { get; }
    public NetworkDiagnosticRecorder DiagnosticRecorder => Capture.DiagnosticRecorder;
    private readonly List<NetworkSoul> _recent = [];
    private static readonly TimeSpan EntryCandidateLifetime = TimeSpan.FromMinutes(2);
    // A tentative login transaction, never an identity. Only a matching complete Own after one
    // Prepare can authorize its fresh full snapshots; unrelated/unanchored prefixes are discarded.
    private sealed class EntryCandidate(string stream, long characterId, int entityKey, DateTimeOffset startedAt)
    {
        public string Stream { get; } = stream;
        public long CharacterId { get; } = characterId;
        public int EntityKey { get; } = entityKey;
        public DateTimeOffset StartedAt { get; } = startedAt;
        public bool Prepared { get; set; }
        public DateTimeOffset? PreparedAt { get; set; }
        public List<(byte[] Message, DateTimeOffset At)> Baselines { get; } = [];
        public HashSet<ushort> Sources { get; } = [];
        public HashSet<ushort> RejectedSources { get; } = [];
        public CurrencyInventoryList? KinaList { get; set; }
        public DateTimeOffset? KinaAt { get; set; }
        public bool KinaSeen { get; set; }
        public bool FarmInventoryRejected { get; set; }
        public bool KinaRejected { get; set; }
        public DailyMonsterKinaObservation? DailyKina { get; set; }
        public DateTimeOffset? DailyKinaAt { get; set; }
        public bool DailyKinaSeen { get; set; }
        public bool DailyKinaRejected { get; set; }
        public NetworkDailyGatheringLimitSnapshot? GatheringLimit { get; set; }
        public bool GatheringLimitRejected { get; set; }
        public OwnSkillList? Skills { get; set; }
        public DateTimeOffset? SkillsAt { get; set; }
        public bool SkillsSeen { get; set; }
        public bool SkillRejected { get; set; }
        public NetworkCombatDomain<CharacterPantheonState> Pantheon { get; set; } = NetworkCombatDomain<CharacterPantheonState>.Unknown;
        public bool PantheonSeen { get; set; }
        public DateTimeOffset? PantheonAt { get; set; }
        public NetworkCharacterCombatSnapshot Combat { get; set; } = NetworkCharacterCombatSnapshot.Empty;
        public HashSet<ushort> CombatSources { get; } = [];
        public int CombatBytes { get; set; }
        public int CombatMessages { get; set; }
        public int Bytes { get; set; }
    }
    private EntryCandidate? _entryCandidate;
    private bool _pendingProgressOverflow;
    private string? _identityStream;
    private OwnCharacterIdentity? _identity;
    private OwnCharacterContext? _ownCharacter;

    /// <summary>Atomic live own identity/class binding; null on every network context boundary.</summary>
    public OwnCharacterContext? OwnCharacter { get { lock (_gate) return _ownCharacter; } }
    /// <summary>Immutable authority pointer for commit guards; never takes the transport lock.</summary>
    public OwnCharacterContext? OwnCharacterSnapshot => Volatile.Read(ref _ownCharacter);
    private long _progressGeneration, _merchantGeneration;
    private long _progressSequence;
    private long _petGeneration, _petSequence;
    private readonly HashSet<string> _petStreams = new(StringComparer.Ordinal);
    private readonly HashSet<string> _merchantStreams = new(StringComparer.Ordinal);
    private bool _petDispatching;
    private readonly Queue<PendingPetMessage> _petDispatchQueue = new();
    private int _petDispatchBytes;
    private const int MaxQueuedPetMessages = 128, MaxQueuedPetBytes = 512 * 1024;
    private sealed record PendingPetMessage(string Stream, ushort Opcode, byte[] Message, DateTimeOffset At,
        long CaptureGeneration, long PetGeneration);
    // Monotone source revisions also cover rejected messages. Reentrant service/Own callbacks
    // must never let an older login-prefix snapshot overwrite a newer observation of that source.
    private readonly long[] _sourceRevisions = new long[3];
    private bool _petFormatRejected, _questFormatRejected, _teleportFormatRejected, _dungeonFormatRejected, _kibeliskFormatRejected;
    private DateTimeOffset? _dungeonActivityAt, _kibeliskActivityAt;
    private long _identityBindings, _contextResets, _rejectedProgressMessages, _acceptedSoulMessages, _acceptedSoulPoints;
    private readonly Queue<NetworkProgressDiagnosticEvent> _progressEvents = new();
    private string _lastResetReason = "none";
    private DateTimeOffset? _lastResetAt, _lastRejectedAt, _lastSoulAt;
    private ushort? _lastRejectedOpcode;

    /// <summary>Anonymous, process-lifetime counters; no identities, endpoint keys or payloads.</summary>
    internal NetworkProgressDiagnostics ProgressDiagnostics
    {
        get
        {
            lock (_gate) return new(_identity is not null, _identityBindings, _contextResets, _lastResetReason, _lastResetAt,
                _rejectedProgressMessages, _lastRejectedOpcode, _lastRejectedAt, _acceptedSoulMessages, _acceptedSoulPoints,
                _lastSoulAt, _entryCandidate?.Baselines.Count ?? 0, _entryCandidate?.Bytes ?? 0, _pendingProgressOverflow)
            { Events = _progressEvents.ToArray(), UnboundSoulMessages = 0, UnboundSoulPoints = 0 };
        }
    }

    public DateTimeOffset? PetBaselineAt { get; internal set; }
    public DateTimeOffset? QuestBaselineAt { get; internal set; }
    public DateTimeOffset? TeleportBaselineAt { get; internal set; }
    private DateTimeOffset? _petActivityAt;
    /// <summary>A baseline remains current during its uninterrupted bound session; it is not a periodic heartbeat.</summary>
    public NetworkProgressSources ProgressSources
    {
        get
        {
            lock (_gate) return new(Running && _identity is not null, Character, PetBaselineAt,
                QuestBaselineAt, TeleportBaselineAt, _petActivityAt, ProgressStatus,
                _petFormatRejected, _questFormatRejected, _teleportFormatRejected, _dungeonActivityAt, _dungeonFormatRejected,
                _kibeliskActivityAt, _kibeliskFormatRejected) { PetCanCount = Running };
        }
    }
    public bool ProgressIsLive => ProgressSources is { PetCanCount: true, PetBaselineAt: not null } or
        { IdentityIsLive: true, HasAnyBaseline: true };
    public string ProgressStatus { get; private set; } = "Warte auf die eigene Charaktererkennung.";

    public bool Running { get => Capture.Running; internal set => Capture.Running = value; }
    public string Status { get => Capture.Status; internal set => Capture.Status = value; }
    public bool StatusIsError { get => Capture.StatusIsError; internal set => Capture.StatusIsError = value; }
    public string? Connection => Capture.Connection;
    public long Packets { get => Capture.Packets; internal set => Capture.Packets = value; }
    public long Messages { get => Capture.Messages; internal set => Capture.Messages = value; }
    public int Resyncs => Capture.Resyncs;
    public IReadOnlyList<int> UnknownPets { get; private set; } = [];

    public event Action? Changed;

    /// <summary>A soul was counted (also for the session totals of the loot tracker).</summary>
    public event Action<NetworkSoul>? SoulGained;

    /// <summary>The own character entered the world (after a loading screen): its name.</summary>
    public event Action<string>? CharacterEntered;
    public event Action<OwnCharacterIdentity>? OwnCharacterEntered;
    /// <summary>Own identity/class was bound or invalidated; read OwnCharacter atomically in the handler.</summary>
    public event Action? OwnCharacterChanged;

    /// <summary>Only unencrypted clock/boss messages; the stream key is transient and never persisted.</summary>
    public event Action<string, byte[]>? BossMessageReceived;
    public event Action<MerchantNetworkMessage>? MerchantMessageReceived;
    public event Action? MerchantSessionReset;
    public event Action? BossSessionReset;
    public event Action<string>? BossStreamGap;

    /// <summary>The own character seen last after a loading screen, null before the first one.</summary>
    public string? Character { get; private set; }

    public IReadOnlyList<NetworkSoul> Recent
    {
        get { lock (_gate) return [.. _recent]; }
    }

    /// <summary>Whether Npcap is installed (its wpcap.dll in System32\Npcap).</summary>
    public static bool NpcapInstalled => GameTrafficCapture.NpcapInstalled;

    public void Start() => Capture.Start();
    public void Stop() => Capture.Stop();

    /// <summary>Reads a recorded capture file (diagnosis/tests); returns the souls found, changes nothing.</summary>
    public static List<(DateTimeOffset At, SoulGain Gain)> ReadCaptureFile(string path, IReadOnlySet<int> serverPorts)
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
            {
                if (LootMessage.TryParse(received.Data) is { } gains)
                    found.AddRange(gains.Select(g => (at, g)));
            }
        }
        return found;
    }

    void IGameTrafficSink.MessageReceived(string stream, byte[] message, DateTimeOffset at)
    {
        ProcessProgressMessage(stream, message, at);
        if (message.Length >= 2 && (message[0] == 0 && message[1] == 0x36 || message[0] == 1 && message[1] == 0x91))
            BossMessageReceived?.Invoke(stream, message);
    }

    void IGameTrafficSink.StreamBroken(string stream, string reason, DateTimeOffset? capturedAtUtc) => ProcessProgressGap(stream, reason, capturedAtUtc);
    void IGameTrafficSink.CaptureClosed(string reason) => ResetProgressContext(reason);
    void IGameTrafficSink.CaptureEnded() => BossSessionReset?.Invoke();
    void IGameTrafficSink.CaptureEvent(NetworkProgressDiagnosticEvent entry) => RecordProgressEvent(entry);
    void IGameTrafficSink.StatusChanged() => Changed?.Invoke();

    /// <summary>Invalidates the bound stream immediately and refreshes the passive status card.</summary>
    internal void ProcessProgressGap(string stream, string reason = "stream-gap", DateTimeOffset? capturedAtUtc = null)
    {
        lock (_gate)
        {
            if (stream == "*" || _walletContinuity?.Stream == stream) RevokeWalletContinuity();
            var titleOwnershipAffected = InvalidateTitleOwnershipForGap(stream);
            InvalidateUnprefixedGatheringEntry(stream);
            InvalidateAbyssFarmEntry(stream);
            InvalidateLoginLists(stream);
            var characterAffected = stream == "*" || _identityStream == stream || _entryCandidate?.Stream == stream;
            var characterGeneration = _progressGeneration;
            var ownCharacterChanged = characterAffected && _ownCharacter is not null;
            var petAffected = stream == "*" || _petStreams.Remove(stream);
            var merchantAffected = stream == "*" || _merchantStreams.Remove(stream);
            // Revoke the entity proof before any service event can reenter with a broadcast.
            if (characterAffected)
            {
                Volatile.Write(ref _ownCharacter, null);
                _identity = null;
                ResetSkillContext();
                ResetCombatContext(at: capturedAtUtc);
                ResetGatheringContext();
                ResetAbyssCombatContext();
                ResetKinaContext();
                ResetAbyssContext();
                ResetDailyKinaContext();
                ResetFarmDropContext();
                _identityStream = null;
                Character = null;
                _entryCandidate = null;
                // Revoke world authority before any pet/merchant callback can reenter.
                WorldContext.Invalidate(WorldContextStatus.Stale, _progressGeneration + 1, DiagnosticResetReason(reason), capturedAtUtc);
            }
            if (petAffected) ResetPetContext(forgetStreams: stream == "*");
            // A nested new Own has already reset and rebound the character sources.
            if (characterAffected && characterGeneration == _progressGeneration)
                ResetProgressContext(DiagnosticResetReason(reason));
            else if (!characterAffected && merchantAffected) ResetMerchantContext();
            if (ownCharacterChanged) SafeEvent.Raise(OwnCharacterChanged, "Eigener Charakter");
            if (characterAffected || petAffected || titleOwnershipAffected) SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
        }
        // Boss schedules can belong to a different stream; notify only after revoking stale Own authority.
        BossStreamGap?.Invoke(stream);
    }

    /// <summary>Pure message dispatch used by the live source and isolated integration tests.</summary>
    internal void ProcessProgressMessage(string stream, byte[] message, DateTimeOffset at)
    {
        lock (_gate)
        {
            ExpireWalletContinuity(stream, at);
            ExpireEntryCandidate(at);
            if (message.Length < 2) return;
            var opcode = (ushort)(message[0] | message[1] << 8);
            CountAchievementIngress(opcode, message);
            if (opcode == 0x8AAF)
            {
                if (ProcessOwnPantheonMessage(stream, message, at))
                    SafeEvent.Raise(Changed, "Eigene Dekorationen");
                return;
            }
            if (opcode is 0x3649 or 0x364A or 0x3656 or 0x8D00 or 0xE226 or 0xE228 or 0xE22B or 0xE22E or 0xE503 or 0x5672 or 0x5676 or 0x5679 or 0x5683 or 0x5684 or 0x5686 or 0x9018 or 0x901A
                or CharacterArcanaPresetMessage.ListOpcode or CharacterArcanaPresetMessage.UpdateOpcode or CharacterArcanaPresetMessage.SwitchOpcode)
            {
                var genusChanged = ProcessGenusInsightDelta(stream, opcode, message, at);
                var combatChanged = ProcessOwnCombatMessage(stream, opcode, message, at);
                // Both sources finish their transaction before a subscriber can rebind or invalidate it.
                if (genusChanged) NotifyGenusInsightChanged();
                if (combatChanged || genusChanged)
                    SafeEvent.Raise(Changed, "Eigene Charakterwerte");
                return;
            }
            if (_identityStream == stream && (_gatheringCompletions.Count + _gatheringWitnesses.Count + _ambiguousGatherings.Count > 0))
            {
                var ownBeforeExpiry = _ownCharacter;
                ExpireGatheringPairs(at);
                // A status subscriber can synchronously bind another character. This old message
                // may still carry global pet data, but cannot gain authority over the new profile.
                if (!ReferenceEquals(ownBeforeExpiry, _ownCharacter)
                    && opcode is not (0x9000 or 0x900D or 0x900E or 0x9014)) return;
            }
            if (opcode is DailyGatheringLimitMessage.InitialOpcode or DailyGatheringLimitMessage.UpdateOpcode)
            {
                ProcessDailyGatheringLimitMessage(stream, opcode, message, at);
                return;
            }
            if (opcode is DailyMonsterKinaMessage.InitialOpcode or DailyMonsterKinaMessage.UpdateOpcode)
            {
                ProcessDailyKinaMessage(stream, opcode, message, at);
                return;
            }
            if (opcode == 0x9011)
            {
                ProcessFarmCrystalMessage(stream, message, at);
                return;
            }
            if (opcode is 0x5611 or 0x561B)
            {
                var combatChanged = ProcessOwnCombatMessage(stream, opcode, message, at);
                ProcessKinaMessage(stream, opcode, message, at);
                if (combatChanged) SafeEvent.Raise(Changed, "Eigene Ausrüstung");
                return;
            }
            if (opcode == 0xE273)
            {
                ProcessAbyssRankMessage(stream, message, at);
                return;
            }
            if (opcode == 0x3804)
            {
                ProcessOwnAssistParticipation(stream, message, at);
                return;
            }
            if (opcode == 0x8D04)
            {
                ProcessAbyssCombatMessage(stream, message, at);
                return;
            }
            if (opcode == 0x3645)
            {
                ProcessAbyssPlayerAppearance(stream, message, at);
                return;
            }
            if (opcode is 0x3641 or 0x3642 or 0x3647)
            {
                ProcessAbyssActorRevocation(stream, message, at);
                return;
            }
            if (opcode == AbyssFarmTotalMessage.Opcode)
            {
                ProcessAbyssFarmMessage(stream, message, at);
                return;
            }
            if (opcode is 0x5691 or 0x5693)
            {
                _merchantStreams.Add(stream);
                // Native socket ownership is verified by the shared capture path. The pet collection
                // no longer needs the merchant connection to supply a character or server binding.
                SafeEvent.Raise(MerchantMessageReceived, new MerchantNetworkMessage(stream, _merchantGeneration,
                    _identityStream == stream ? _identity?.ServerId : null, at, message.ToArray()), "Händler-Netzwerkdaten");
                return;
            }
            if (opcode is 0x9000 or 0x9009 or 0x900D or 0x900E or 0x9014)
            {
                var combatChanged = ProcessOwnCombatMessage(stream, opcode, message, at);
                ProcessPetMessage(stream, opcode, message, at);
                if (combatChanged) SafeEvent.Raise(Changed, "Eigene Petwerte");
                return;
            }
            if (opcode is 0x3634 or 0x3635 or 0x8D33 or 0x8D34)
            {
                ProcessGatheringMessage(stream, opcode, message, at);
                return;
            }
            if (opcode is 0x5100 or 0x380F or 0x3813)
            {
                ProcessOwnSkillMessage(stream, opcode, message, at);
                return;
            }
            if (opcode == 0x3620)
            {
                // An unknown entry shape also suspends old authority on this same stream. It must
                // never let the next character's snapshots mutate the previously bound profile.
                if (_identity is not null && _identityStream != stream ||
                    _entryCandidate is { } other && other.Stream != stream ||
                    _walletContinuity is { } otherContinuity && otherContinuity.Stream != stream) return;
                var captureGeneration = Capture.Generation;
                var candidateGeneration = _progressGeneration + 1;
                var tentative = OwnIdentityMessage.TryParseEntryCandidate(message);
                var continuity = BeginWalletCandidate(stream, tentative, at);
                ResetProgressContextCore("world-entry-candidate", at, continuity,
                    tentative is null ? null : new(stream, tentative.CharacterId, null));
                CompleteWalletTransitionReset(continuity);
                if (Capture.Generation != captureGeneration || _progressGeneration != candidateGeneration || _identity is not null) return;
                if (tentative is not null)
                    _entryCandidate = new(stream, tentative.CharacterId, tentative.EntityKey, at);
                else
                {
                    RecordProgressRejection(opcode, at);
                    ProgressStatus = "Netzwerkformat nicht unterstützt. Gespeicherter Fortschritt bleibt erhalten.";
                }
                SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
                return;
            }
            if (OwnIdentityMessage.IsWorldEntryPreparation(message))
            {
                if (_identity is not null && _identityStream != stream ||
                    _entryCandidate is { } other && other.Stream != stream ||
                    _walletContinuity is { } otherContinuity && otherContinuity.Stream != stream) return;
                var candidate = _entryCandidate;
                var captureGeneration = Capture.Generation;
                var preparedGeneration = _progressGeneration + 1;
                var kinaRevision = _kinaMessageRevision;
                var dailyKinaRevision = _dailyKinaMessageRevision;
                var dailyGatheringRevision = _dailyGatheringMessageRevision;
                var lists = candidate == null && _loginLists is { Prepared: null } held && held.Stream == stream &&
                    at >= held.Last && at - held.Last <= LoginListGap ? held with { Prepared = at } : null;
                var unprefixedGathering = PrepareUnprefixedGatheringEntry(stream, at);
                var abyssFarm = PrepareAbyssFarmEntry(stream, at);
                var unprefixedSkills = candidate is null ? PrepareUnprefixedSkillEntry(stream, at, login: lists is not null) : null;
                var continuity = PrepareWalletContinuity(stream, at);
                ResetProgressContextCore("world-entry-preparation", at, continuity,
                    candidate is not null ? new(stream, candidate.CharacterId, null)
                        : _ownCharacter is { } currentOwn
                            ? new(stream, currentOwn.Identity.CharacterId, currentOwn.Identity.ServerId) : null);
                CompleteWalletTransitionReset(continuity);
                if (Capture.Generation != captureGeneration || _progressGeneration != preparedGeneration || _identity is not null) return;
                _loginLists = lists;
                _unprefixedSkillEntry = unprefixedSkills;
                _abyssFarmEntry = abyssFarm;
                if (candidate is { Prepared: false })
                {
                    if (_kinaMessageRevision != kinaRevision)
                    {
                        candidate.KinaRejected = true;
                        candidate.KinaList = null;
                    }
                    if (_dailyKinaMessageRevision != dailyKinaRevision)
                    {
                        candidate.DailyKinaRejected = true;
                        candidate.DailyKina = null;
                    }
                    if (_dailyGatheringMessageRevision != dailyGatheringRevision)
                        candidate.GatheringLimitRejected = true;
                    candidate.Prepared = true;
                    candidate.PreparedAt = at;
                    _entryCandidate = candidate;
                }
                else if (_dailyGatheringMessageRevision == dailyGatheringRevision)
                    _unprefixedGatheringEntry = unprefixedGathering;
                BossSessionReset?.Invoke();
                SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
                return;
            }
            if (OwnIdentityMessage.TryParseWorld(message) is { } world)
            {
                ObserveIdentityCore(stream, world.Identity, at, world.MapDataId, world.CombatScore, world.GearScore,
                    world.AbyssRankPoints, world.HasPositiveHealth, skillsQualified: true, world);
                return;
            }
            if (opcode is 0x3633 or 0x3621)
            {
                InvalidateUnprefixedGatheringEntry(stream);
                InvalidateAbyssFarmEntry(stream);
                InvalidateLoginLists(stream);
                if (_identityStream == stream || _entryCandidate?.Stream == stream || _walletContinuity?.Stream == stream)
                {
                    RecordProgressRejection(opcode, at);
                    var rejectedGeneration = _progressGeneration + 1;
                    ResetProgressContext("unsupported-own-entry", at);
                    if (_progressGeneration != rejectedGeneration || _identity is not null) return;
                    ProgressStatus = "Netzwerkformat nicht unterstützt. Gespeicherter Fortschritt bleibt erhalten.";
                    SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
                }
                return;
            }
            if (opcode == 0x6100)
            {
                // No pre-Own buffering and no exploration/source counters: this only refines location.
                if (_identity is not null && _identityStream == stream)
                {
                    if (DungeonProgressMessage.TryParseState(message) is { } state)
                        WorldContext.ObserveDungeon(state, _progressGeneration, at);
                    else WorldContext.RejectDungeonRefinement(_progressGeneration, at);
                }
                return;
            }
            if (opcode is not (0x9232 or 0x9233 or 0x8D09 or 0x6101)) return;
            if (_identity is null)
            {
                BufferEntryBaseline(stream, opcode, message, at);
                return;
            }
            if (_identityStream != stream)
                return;
            var sourceIndex = ProgressSourceIndex(opcode);
            if (sourceIndex >= 0) _sourceRevisions[sourceIndex]++;
            var context = new NetworkProgressContext(_identity, _progressGeneration, ++_progressSequence, at);
            var accepted = false;
            var parsed = false;
            switch (opcode)
            {
                case 0x9232 when ExplorationProgressMessage.TryParseTeleports(message) is { } teleports:
                    parsed = true;
                    accepted = _exploration?.ApplyNetworkTeleports(teleports, context) == true;
                    if (accepted) { TeleportBaselineAt = at; _teleportFormatRejected = false; }
                    break;
                case 0x9233 when ExplorationProgressMessage.TryParseTeleportBinding(message) is { } teleportId:
                    parsed = true;
                    accepted = _exploration?.ApplyNetworkTeleportBinding(teleportId, context) == true;
                    if (accepted) _kibeliskActivityAt = at;
                    break;
                case 0x8D09 when ExplorationProgressMessage.TryParseQuests(message) is { } quests:
                    parsed = true;
                    accepted = _exploration?.ApplyNetworkQuests(quests, context) == true;
                    if (accepted) { QuestBaselineAt = at; _questFormatRejected = false; }
                    break;
                case 0x6101 when DungeonProgressMessage.TryParseCompletion(message) is { } completion:
                    parsed = true;
                    accepted = _exploration?.ApplyNetworkDungeonCompletion(completion, context) == true;
                    if (accepted) _dungeonActivityAt = at;
                    break;
            }
            if (!parsed)
            {
                // Reject an unknown domain schema without losing the independently verified own
                // identity. Only this source's confirmation is invalid; later valid gains still count.
                RecordProgressRejection(opcode, at);
                switch (opcode)
                {
                    case 0x8D09:
                        QuestBaselineAt = null;
                        _questFormatRejected = true;
                        _exploration?.MarkNetworkQuestSourceStale();
                        break;
                    case 0x9232:
                        TeleportBaselineAt = null;
                        _teleportFormatRejected = true;
                        _exploration?.MarkNetworkTeleportSourceStale();
                        break;
                    case 0x9233:
                        // An unsupported singleton cannot undo confirmed bindings or a full list.
                        _kibeliskFormatRejected = true;
                        break;
                    case 0x6101:
                        // A rejected result cannot undo a previously proven one-time completion.
                        _dungeonFormatRejected = true;
                        break;
                    default:
                        PetBaselineAt = null;
                        _petFormatRejected = true;
                        _progress.MarkNetworkPetSourceStale();
                        break;
                }
                UpdateProgressStatus();
                SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
                return;
            }
            if (accepted)
            {
                UpdateProgressStatus();
                SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
            }
        }
    }

    private void ResetPetContext(bool forgetStreams = true)
    {
        _petGeneration++;
        _petSequence = 0;
        if (forgetStreams) _petStreams.Clear();
        PetBaselineAt = null;
        _petActivityAt = null;
        _petFormatRejected = false;
        InvalidateGenusInsight();
        _progress.MarkPetNetworkStale();
        NotifyGenusInsightChanged();
    }

    /// <summary>Entity-free own-pet messages belong to one collection, independently of character/realm.</summary>
    private void ProcessPetMessage(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        if (IgnoreAcquisition(stream, opcode, message)) return;
        _petStreams.Add(stream);
        if (_petDispatching)
        {
            if (_petDispatchQueue.Count >= MaxQueuedPetMessages || message.Length > MaxQueuedPetBytes - _petDispatchBytes)
            {
                _petDispatchQueue.Clear();
                _petDispatchBytes = 0;
                ResetPetContext();
                RecordProgressEvent(new(at, NetworkProgressEventKind.Reset, ResetReason: "other"));
                return;
            }
            _petDispatchQueue.Enqueue(new(stream, opcode, message.ToArray(), at, Capture.Generation, _petGeneration));
            _petDispatchBytes += message.Length;
            return;
        }
        _petDispatching = true;
        try
        {
            DispatchPetMessage(stream, opcode, message, at);
            while (_petDispatchQueue.TryDequeue(out var pending))
            {
                _petDispatchBytes -= pending.Message.Length;
                if (pending.CaptureGeneration == Capture.Generation && pending.PetGeneration == _petGeneration &&
                    Capture.Owns(pending.Stream))
                    DispatchPetMessage(pending.Stream, pending.Opcode, pending.Message, pending.At);
            }
        }
        finally
        {
            _petDispatching = false;
            _petDispatchQueue.Clear();
            _petDispatchBytes = 0;
        }
    }

    private void DispatchPetMessage(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        if (IgnoreAcquisition(stream, opcode, message)) return;
        var farmOwn = _identityStream == stream ? _ownCharacter : null;
        var revision = ++_sourceRevisions[0];
        var generation = _petGeneration;
        var captureGeneration = Capture.Generation;
        _petStreams.Add(stream); // Bind/apply notify synchronously; a reentrant gap must already see its scope.
        if (!_progress.BindPetSession(new(generation, 0, at)) || generation != _petGeneration) return;
        var context = new PetProgressContext(generation, ++_petSequence, at);
        var parsed = false;
        var accepted = false;
        switch (opcode)
        {
            case 0x9000 when PetProgressMessage.TryParseSnapshot(message) is { } snapshot:
                parsed = true;
                accepted = _progress.ApplyPetSnapshot(snapshot, context);
                if (accepted && generation == _petGeneration && revision == _sourceRevisions[0])
                {
                    PetBaselineAt = at;
                    _petFormatRejected = false;
                    RecordProgressEvent(new(at, NetworkProgressEventKind.Snapshot, opcode,
                        Count: snapshot.Levels.Keys.Concat(snapshot.AvailableSouls.Keys).Distinct().Count()));
                    PublishAcceptedGenusInsight(stream, snapshot, at, generation, captureGeneration, revision);
                }
                break;
            case 0x9009 when PetProgressMessage.TryParseAcquired(message) is { } acquired:
                parsed = true;
                // CharRideAcquire is broadcast: the entity still needs its own independent proof.
                if (_identityStream == stream && _identity?.EntityKey == acquired.EntityKey)
                    accepted = _progress.ApplyPetAcquisition(acquired, context);
                if (accepted) RecordProgressEvent(new(at, NetworkProgressEventKind.Acquired, opcode, acquired.PetNumber, acquired.Level));
                break;
            case 0x9014 when PetProgressMessage.TryParseUpgrade(message) is { } upgrade:
                parsed = true;
                accepted = _progress.ApplyPetUpgrade(upgrade, context);
                if (accepted) RecordProgressEvent(new(at, NetworkProgressEventKind.Upgraded, opcode, upgrade.PetNumber, upgrade.Level));
                break;
            case 0x900D when LootMessage.TryParse(message) is { } gains:
                parsed = true;
                accepted = _progress.ApplyPetGain(gains, context);
                if (accepted)
                {
                    _acceptedSoulMessages++;
                    _acceptedSoulPoints += gains.Sum(gain => (long)gain.Souls);
                    _lastSoulAt = at;
                    foreach (var gain in gains) RecordProgressEvent(new(at, NetworkProgressEventKind.Gained, opcode, gain.PetNumber, Souls: gain.Souls));
                    foreach (var gain in gains)
                        if (farmOwn is not null && ReferenceEquals(farmOwn, _ownCharacter))
                            ProcessFarmPetSoulGain(stream, gain.PetNumber, gain.Souls, at);
                    Count(gains, at);
                }
                break;
            case 0x900E when PetProgressMessage.TryParseSpent(message) is { } spent:
                parsed = true;
                accepted = _progress.ApplyPetSpent(spent, context);
                if (accepted)
                    foreach (var spend in spent) RecordProgressEvent(new(at, NetworkProgressEventKind.Spent, opcode, spend.PetNumber, Souls: spend.Souls));
                break;
        }
        if (generation != _petGeneration) return;
        if (!parsed)
        {
            RecordProgressRejection(opcode, at);
            PetBaselineAt = null;
            _petFormatRejected = true;
            InvalidateGenusInsight(NetworkCombatSourceStatus.Conflict);
            _progress.MarkNetworkPetSourceStale();
            NotifyGenusInsightChanged();
        }
        else if (accepted)
        {
            if (revision == _sourceRevisions[0]) _petActivityAt = at;
        }
        UpdateProgressStatus();
        SafeEvent.Raise(Changed, "Pet-Netzwerkfortschritt");
    }

    private bool IgnoreAcquisition(string stream, ushort opcode, byte[] message) => opcode == 0x9009 &&
        (_identityStream != stream || _identity is null || PetProgressMessage.TryParseAcquired(message) is { } broadcast &&
            broadcast.EntityKey != _identity.EntityKey);

    private static int ProgressSourceIndex(ushort opcode) => opcode switch
    {
        0x9000 or 0x9009 or 0x900D or 0x900E or 0x9014 => 0,
        0x8D09 => 1,
        0x9232 or 0x9233 => 2,
        _ => -1,
    };

    private void RecordProgressRejection(int opcode, DateTimeOffset at)
    {
        _rejectedProgressMessages++;
        _lastRejectedOpcode = (ushort)opcode;
        _lastRejectedAt = at;
        RecordProgressEvent(new(at, NetworkProgressEventKind.Rejected, (ushort)opcode));
    }

    private void RecordProgressEvent(NetworkProgressDiagnosticEvent entry)
    {
        lock (_gate)
        {
            if (_progressEvents.Count >= 128) _progressEvents.Dequeue();
            _progressEvents.Enqueue(entry with { At = entry.At.ToUniversalTime() });
        }
    }

    private static string DiagnosticResetReason(string reason) => reason switch
    {
        "manual" or "capture-closed" or "capture-stopped" or "stream-gap" or "world-entry-candidate" or
        "tcp-start" or "tcp-pending-overflow" or "tcp-reset" or "tcp-finished" or "stream-limit" or
        "framing-gap" or "ownership-removed" or "incoming-dropped" or "capture-handle-error" or
        "world-entry-preparation" or "unsupported-own-entry" or "entry-candidate-expired" or
        "duplicate-entry-baseline" or "unsupported-entry-baseline" or "world-entry" or "identity-bind-rejected" or
        "pet-continuity-expired" or "pet-continuity-unread" => reason,
        _ => "other",
    };

    private void UpdateProgressStatus()
    {
        // A delta/other source cannot repair an unknown full baseline.
        ProgressStatus = _petFormatRejected
            ? "Pet-Netzwerkformat nicht unterstützt. Neue Soul-Gewinne werden weiter erfasst; der vollständige Pet-Stand muss erneut empfangen werden."
            : _questFormatRejected
                ? "Quest-Netzwerkformat nicht unterstützt. Pet-Erkennung läuft weiter."
                : _teleportFormatRejected
                    ? "Teleport-Netzwerkformat nicht unterstützt. Pet-Erkennung läuft weiter."
                    : _dungeonFormatRejected
                        ? "Netzwerkformat für Instanzabschlüsse nicht unterstützt. Bereits bestätigte Abschlüsse bleiben erhalten."
                        : _kibeliskFormatRejected
                            ? "Netzwerkformat für Kibelisk-Bindungen nicht unterstützt. Bereits bestätigte Bindungen bleiben erhalten."
                            : PetBaselineAt is not null && QuestBaselineAt is not null && TeleportBaselineAt is not null
                                ? "Die gemeinsame Pet-Sammlung und die verfügbaren Erkundungsdaten dieses Charakters wurden eingelesen."
                                : PetBaselineAt is not null || QuestBaselineAt is not null || TeleportBaselineAt is not null
                                    ? "Ein Teil der Netzwerkdaten wurde empfangen. Weitere Quellen stehen noch aus."
                                    : _kibeliskActivityAt is not null
                                        ? "Kibelisk-Bindung über das Netzwerk erfasst. Weitere Erkundungsdaten stehen noch aus."
                                        : _dungeonActivityAt is not null
                                            ? "Instanzabschluss über das Netzwerk erfasst. Weitere Erkundungsdaten stehen noch aus."
                                            : "Pet-Daten empfangen. Der vollständige Pet-Stand steht noch aus.";
    }

    private void ExpireEntryCandidate(DateTimeOffset at)
    {
        if (_entryCandidate is not { } candidate || at >= candidate.StartedAt && at - candidate.StartedAt <= EntryCandidateLifetime) return;
        ResetProgressContext("entry-candidate-expired", at);
        SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
    }

    private void BufferEntryBaseline(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        if (_entryCandidate is not { } candidate || candidate.Stream != stream || _pendingProgressOverflow ||
            opcode is not (0x8D09 or 0x9232)) return;
        // One candidate globally and one packet per full source are stricter than the former
        // eight-stream/256-message/4 MiB caps; keep the former 2 MiB per-stream bound as well.
        if (candidate.Baselines.Count >= 256 || message.Length > 2 * 1024 * 1024 - candidate.Bytes ||
            message.Length > 4 * 1024 * 1024 - candidate.Bytes)
        {
            OverflowPending();
            return;
        }
        var decoded = opcode switch
        {
            0x8D09 => ExplorationProgressMessage.TryParseQuests(message) is not null,
            0x9232 => ExplorationProgressMessage.TryParseTeleports(message) is not null,
            _ => false,
        };
        if (!decoded)
        {
            RecordProgressRejection(opcode, at);
            // A schema failure is source-specific. It cannot invalidate the independent identity
            // correlation or discard another fully decoded source; this source never gets replayed.
            RemoveEntryBaseline(candidate, opcode);
            candidate.RejectedSources.Add(opcode); // only the three bounded full-source opcodes enter here
            ProgressStatus = "Netzwerkformat nicht unterstützt. Gespeicherter Fortschritt bleibt erhalten.";
            SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
            return;
        }
        if (candidate.Sources.Contains(opcode))
        {
            ResetProgressContext("duplicate-entry-baseline", at);
            SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
            return;
        }
        candidate.RejectedSources.Remove(opcode);
        candidate.Baselines.Add((message.ToArray(), at));
        candidate.Sources.Add(opcode);
        candidate.Bytes += message.Length;
        SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
    }

    private static void RemoveEntryBaseline(EntryCandidate candidate, ushort opcode)
    {
        if (!candidate.Sources.Remove(opcode)) return;
        for (var index = candidate.Baselines.Count - 1; index >= 0; index--)
        {
            var item = candidate.Baselines[index];
            if (item.Message.Length < 2 || item.Message[0] != (byte)(opcode & 0xFF) || item.Message[1] != (byte)(opcode >> 8)) continue;
            candidate.Bytes -= item.Message.Length;
            candidate.Baselines.RemoveAt(index);
        }
    }

    private void OverflowPending()
    {
        RevokeWalletContinuity();
        _entryCandidate = null;
        _pendingProgressOverflow = true;
        ProgressStatus = "Charakter noch unbekannt. Bitte einmal die Charakterauswahl öffnen und den Charakter erneut betreten oder den Charakter wechseln.";
        SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
    }

    private bool OwnBindingMatches(string stream, OwnCharacterIdentity identity, NetworkProgressContext context, long captureGeneration) =>
        Capture.Generation == captureGeneration && _progressGeneration == context.Generation && _identity == identity && _identityStream == stream;

    internal void ObserveIdentity(string stream, OwnCharacterIdentity identity, DateTimeOffset at, int? mapDataId = null,
        long? combatScore = null, int? gearScore = null, long? abyssRankPoints = null)
        => ObserveIdentityCore(stream, identity, at, mapDataId, combatScore, gearScore, abyssRankPoints, null, skillsQualified: false);

    // Preserve the identity-only offline hook: only the complete native Own path supplies health.
    private void ObserveIdentityCore(string stream, OwnCharacterIdentity identity, DateTimeOffset at, int? mapDataId,
        long? combatScore, int? gearScore, long? abyssRankPoints, bool? hasPositiveHealth, bool skillsQualified,
        OwnWorldObservation? combatObservation = null)
    {
        lock (_gate)
        {
            ExpireWalletContinuity(stream, at);
            ExpireEntryCandidate(at);
            var captureGeneration = Capture.Generation;
            var transaction = _entryCandidate is { Prepared: true } candidate && candidate.Stream == stream &&
                candidate.CharacterId == identity.CharacterId && candidate.EntityKey == identity.EntityKey ? candidate : null;
            var lists = transaction == null && combatObservation != null && _loginLists is { Prepared: {} prepared } held &&
                held.Stream == stream && at >= prepared && at - held.At <= EntryCandidateLifetime ? held : null;
            var pending = transaction?.Baselines.ToArray() ?? [];
            var rejectedSources = transaction?.RejectedSources.ToArray() ?? [];
            var ownGeneration = _progressGeneration + 1;
            var kinaRevision = _kinaMessageRevision;
            var dailyKinaRevision = _dailyKinaMessageRevision;
            var dailyGatheringRevision = _dailyGatheringMessageRevision;
            var gatheringLimit = transaction is { GatheringLimitRejected: false } ? transaction.GatheringLimit : null;
            if (transaction is null && combatObservation is not null)
                gatheringLimit = ReadUnprefixedGatheringBaseline(stream, identity, at);
            var skillRevision = _skillMessageRevision;
            var skillEntry = transaction is null && combatObservation is not null ? _unprefixedSkillEntry : null;
            var abyssFarm = ReadAbyssFarmEntry(stream, identity, at);
            var continuity = BeginWalletRebind(stream, identity, at);
            ResetProgressContextCore("world-entry", at, continuity, new(stream, identity.CharacterId, identity.ServerId));
            CompleteWalletTransitionReset(continuity);
            if (Capture.Generation != captureGeneration || _progressGeneration != ownGeneration || _identity is not null) return;
            _identity = identity;
            Volatile.Write(ref _ownCharacter, new OwnCharacterContext(identity, ownGeneration)
            {
                CombatScore = combatScore is >= 0 ? combatScore : null,
                GearScore = gearScore is >= 0 ? gearScore : null,
                ObservedAt = at,
                HasPositiveHealth = hasPositiveHealth,
            });
            _identityStream = stream;
            _skillOwnQualified = skillsQualified;
            BindSkillBaseline(null);
            BindCombatBaseline(transaction, combatObservation, lists);
            BindAbyssCombatOwnTransport(stream);
            if (transaction is not null && _kinaMessageRevision != kinaRevision)
            {
                transaction.KinaRejected = true;
                transaction.KinaList = null;
            }
            // Most logins, and every entry over a new connection, send the list without an entry prefix.
            var wallets = transaction is not null
                ? transaction.KinaRejected ? null : transaction.KinaList is { } list ? (List: list, At: transaction.KinaAt) : null
                : _kinaMessageRevision == kinaRevision ? lists?.Wallets : ((CurrencyInventoryList List, DateTimeOffset? At)?)null;
            if (transaction?.KinaRejected == true) _kinaFormatRejected = true;
            BindKinaBaseline(wallets?.List, wallets?.At);
            if (transaction is not { FarmInventoryRejected: true }) BindAbyssBaseline(wallets?.List, wallets?.At, stream);
            BindWalletContinuity(continuity, stream, at);
            BindAbyssRankBaseline(abyssRankPoints, at);
            BindAbyssFarmBaseline(abyssFarm);
            BindFarmDropBaseline(transaction is { KinaRejected: false, FarmInventoryRejected: false } ? transaction.KinaList : null);
            if (transaction is not null && _dailyKinaMessageRevision != dailyKinaRevision)
            {
                transaction.DailyKinaRejected = true;
                transaction.DailyKina = null;
            }
            BindDailyKinaBaseline(transaction);
            if (_dailyGatheringMessageRevision == dailyGatheringRevision
                && gatheringLimit is not null && gatheringLimit.At <= at)
                _dailyGatheringLimit = gatheringLimit;
            Character = identity.Name;
            _questFormatRejected = rejectedSources.Contains((ushort)0x8D09);
            _teleportFormatRejected = rejectedSources.Contains((ushort)0x9232);
            var sourceRevisions = _sourceRevisions.ToArray();
            var context = new NetworkProgressContext(identity, ownGeneration, 0, at);
            _exploration?.BindNetworkContext(context);
            if (!OwnBindingMatches(stream, identity, context, captureGeneration)) return;
            if (_skillMessageRevision == skillRevision)
            {
                BindSkillBaseline(transaction);
                if (skillEntry is not null) BindUnprefixedSkillEntry(skillEntry);
            }
            WorldContext.ObserveOwn(mapDataId, ownGeneration, at);
            if (!OwnBindingMatches(stream, identity, context, captureGeneration)) return;
            _identityBindings++;
            SafeEvent.Raise(OwnCharacterChanged, "Eigener Charakter");
            if (!OwnBindingMatches(stream, identity, context, captureGeneration)) return;
            UpdateProgressStatus();
            BossSessionReset?.Invoke();
            OwnCharacterEntered?.Invoke(identity);
            CharacterEntered?.Invoke(identity.Name);
            foreach (var item in pending)
            {
                if (!OwnBindingMatches(stream, identity, context, captureGeneration)) break;
                var sourceIndex = ProgressSourceIndex((ushort)(item.Message[0] | item.Message[1] << 8));
                if (sourceIndex >= 0 && _sourceRevisions[sourceIndex] != sourceRevisions[sourceIndex]) continue;
                ProcessProgressMessage(stream, item.Message, item.At);
            }
            SafeEvent.Raise(Changed, "Netzwerk-Fortschritt");
        }
    }

    internal void ResetProgressContext(string reason = "manual", DateTimeOffset? at = null) =>
        ResetProgressContextCore(reason, at, null);

    private void ResetProgressContextCore(string reason, DateTimeOffset? at, WalletContinuity? continuity,
        TitleOwnershipEntry? titleEntry = null)
    {
        lock (_gate)
        {
            // Default resets are hard. Only the explicit validated soft entry paths retain
            // their same, still live RAM ticket; nested hard resets can never resurrect it.
            if (continuity is null || !ReferenceEquals(_walletContinuity, continuity)) RevokeWalletContinuity();
            else continuity.Resetting = true;
            if (reason == "manual") Capture.DropUnprovenPackets();
            _contextResets++;
            _lastResetReason = reason;
            _lastResetAt = at ?? DateTimeOffset.UtcNow;
            RecordProgressEvent(new(_lastResetAt.Value, NetworkProgressEventKind.Reset, ResetReason: DiagnosticResetReason(reason)));
            _questFormatRejected = _teleportFormatRejected = _dungeonFormatRejected = _kibeliskFormatRejected = false;
            _dungeonActivityAt = _kibeliskActivityAt = null;
            _progressGeneration++;
            _progressSequence = 0;
            _identity = null;
            ResetSkillContext();
            ResetCombatContext(reason is "world-entry-candidate" or "world-entry-preparation" or "world-entry", at, titleEntry);
            ResetGatheringContext();
            ResetAbyssCombatContext();
            ResetKinaContext();
            ResetAbyssContext();
            ResetDailyKinaContext();
            ResetFarmDropContext();
            var ownCharacterChanged = _ownCharacter is not null;
            Volatile.Write(ref _ownCharacter, null);
            _identityStream = null;
            Character = null;
            _entryCandidate = null;
            _pendingProgressOverflow = false;
            QuestBaselineAt = TeleportBaselineAt = null;
            ProgressStatus = "Warte auf die eigene Charaktererkennung.";
            var resetGeneration = _progressGeneration;
            var worldStatus = reason is "world-entry-candidate" or "world-entry-preparation" or "world-entry"
                ? WorldContextStatus.Transitioning : WorldContextStatus.Stale;
            WorldContext.Invalidate(worldStatus, resetGeneration, DiagnosticResetReason(reason), at);
            if (_progressGeneration != resetGeneration) return;
            if (reason is "manual" or "capture-closed" or "capture-stopped")
            {
                _merchantStreams.Clear();
                ResetPetContext();
                if (_progressGeneration != resetGeneration) return;
            }
            ResetMerchantContext();
            if (_progressGeneration != resetGeneration) return;
            _exploration?.MarkNetworkStale();
            if (ownCharacterChanged && _progressGeneration == resetGeneration)
                SafeEvent.Raise(OwnCharacterChanged, "Eigener Charakter");
        }
    }

    private void ResetMerchantContext()
    {
        _merchantGeneration++;
        SafeEvent.Raise(MerchantSessionReset, "Händler-Sitzung");
    }

    private void Count(IReadOnlyList<SoulGain> gains, DateTimeOffset at)
    {
        var unknown = new List<int>();
        foreach (var gain in gains)
        {
            var entry = PetIdTable.Find(gain.PetNumber);
            var name = entry?.En ?? $"Pet #{gain.PetNumber}";
            var petId = entry is not null ? _progress.EnsureNetworkPet(entry) : null;
            if (petId is null)
            {
                unknown.Add(gain.PetNumber);
                continue;
            }
            var soul = new NetworkSoul(at, gain.PetNumber, petId, name, gain.Souls);
            lock (_gate)
            {
                _recent.Insert(0, soul);
                if (_recent.Count > 100)
                    _recent.RemoveAt(_recent.Count - 1);
            }
            SoulGained?.Invoke(soul);
        }
        if (unknown.Count > 0)
            UnknownPets = [.. UnknownPets.Union(unknown)];
        SafeEvent.Raise(Changed, "Loot-Tracker");
    }

    /// <summary>Soulcrest-style id for a pet missing in the map data ("Elite Ursus" → "elite-ursus").</summary>
    internal static string Slug(string name)
    {
        var builder = new StringBuilder();
        foreach (var c in name.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
                builder.Append(c);
            else if (builder.Length > 0 && builder[^1] != '-')
                builder.Append('-');
        }
        return builder.ToString().Trim('-');
    }

    public void Dispose() => Capture.Dispose();
}
