using System.Collections.Immutable;
using System.Diagnostics;
using Soulcrest.App.Network;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

public sealed record CharacterCombatPointPoolSnapshot(DaevanionBudgetPool Pool, int? Free = null,
    int? Spent = null, int? Total = null, int? Bonus = null, int? Capacity = null,
    NetworkCombatSourceStatus Status = NetworkCombatSourceStatus.Unknown, string Source = "unknown");

/// <summary>Immutable RAM projection. Local ProfileId is the only character identifier exposed to consumers.</summary>
public sealed record CharacterCombatSnapshot
{
    public string? ProfileId { get; init; }
    public string? ClassId { get; init; }
    public int? CharacterLevel { get; init; }
    public int? CombatLevel { get; init; }
    public int? ConquerorLevel { get; init; }
    public long? CurrentCombatScore { get; init; }
    public bool IsFresh { get; init; }
    public long Generation { get; init; }
    public long Sequence { get; init; }
    public DateTimeOffset? ObservedAt { get; init; }
    public NetworkCombatDomain<ImmutableDictionary<ushort, int>> NativeStats { get; init; } = NetworkCombatDomain<ImmutableDictionary<ushort, int>>.Unknown;
    public ImmutableDictionary<int, OwnSkillLevel> Skills { get; init; } = ImmutableDictionary<int, OwnSkillLevel>.Empty;
    public NetworkCombatSourceStatus SkillStatus { get; init; } = NetworkCombatSourceStatus.Unknown;
    public DateTimeOffset? SkillsObservedAt { get; init; }
    public NetworkCombatDomain<NetworkCharacterResourceMaximum> HpMaximum { get; init; } = NetworkCombatDomain<NetworkCharacterResourceMaximum>.Unknown;
    public NetworkCombatDomain<NetworkCharacterResourceMaximum> MpMaximum { get; init; } = NetworkCombatDomain<NetworkCharacterResourceMaximum>.Unknown;
    public CharacterDisplayStats DisplayStats { get; init; } = CharacterDisplayStatProjection.Evaluate(new());
    public NetworkCombatDomain<CharacterDaevanionState> ActivatedBoards { get; init; } = NetworkCombatDomain<CharacterDaevanionState>.Unknown;
    public NetworkCombatDomain<CharacterDaevanionPointState> NativePoints { get; init; } = NetworkCombatDomain<CharacterDaevanionPointState>.Unknown;
    public NetworkCombatDomain<CharacterTitleState> Titles { get; init; } = NetworkCombatDomain<CharacterTitleState>.Unknown;
    public NetworkCombatDomain<ImmutableHashSet<int>> TitleOwnership { get; init; } = NetworkCombatDomain<ImmutableHashSet<int>>.Unknown;
    public NetworkCombatDomain<CharacterWingOwnership> WingOwnership { get; init; } = NetworkCombatDomain<CharacterWingOwnership>.Unknown;
    public NetworkCombatDomain<CharacterWingEquipment> EquippedWing { get; init; } = NetworkCombatDomain<CharacterWingEquipment>.Unknown;
    public NetworkCombatDomain<CharacterAchievementState> Achievements { get; init; } = NetworkCombatDomain<CharacterAchievementState>.Unknown;
    public NetworkCombatDomain<CharacterEquipmentState> Equipment { get; init; } = NetworkCombatDomain<CharacterEquipmentState>.Unknown;
    public NetworkCombatDomain<CharacterArcanaPresets> ArcanaPresets { get; init; } = NetworkCombatDomain<CharacterArcanaPresets>.Unknown;
    public NetworkCombatDomain<PetProgressSnapshot> Pets { get; init; } = NetworkCombatDomain<PetProgressSnapshot>.Unknown;
    public NetworkCombatDomain<CharacterAbnormalState> Abnormals { get; init; } = NetworkCombatDomain<CharacterAbnormalState>.Unknown;
    public IReadOnlyList<CharacterCombatPointPoolSnapshot> PointPools { get; init; } = [];
    /// <summary>All own Marchutan points, spent and free. Kept out of the three pools of the CP optimizer.</summary>
    public int? MarchutanPoints { get; init; }
    public CombatSourceGraph? Graph { get; init; }
    public CombatEvaluation? Breakdown { get; init; }
    public IReadOnlyList<string> MissingRequirements { get; init; } = [];
    public static CharacterCombatSnapshot Empty { get; } = new();
}

/// <summary>One profile-bound adapter over the existing passive stream. Never reads game files or starts a capture.</summary>
public sealed class CharacterCombatStateService : IDisposable
{
    public const string DerivedPointBudgetSource = "derived-level-base-plus-own-bonus-minus-used-v1";
    private readonly INetworkCharacterCombatSource _source;
    private readonly OwnSkillStateService _skills;
    private readonly ExplorationService? _exploration;
    private readonly CombatEffectCatalog _catalog;
    private readonly Action<Action> _runProjection;
    private readonly Func<OwnCharacterContext, LootTrackerCharacterSnapshot?> _resolve;
    private readonly object _gate = new();
    private CharacterCombatSnapshot _snapshot = CharacterCombatSnapshot.Empty;
    private NetworkCharacterCombatSnapshot? _evidence;
    private OwnSkillStateSnapshot? _skillEvidence;
    private (CharacterCombatSnapshot Snapshot, long Revision)? _pending;
    private long _revision;
    private bool _workerRunning, _disposed;
    public event Action? Changed;

    /// <summary>Current own profile authority only; independent of cached skill/graph projections.</summary>
    internal string? ResolveCurrentOwnProfileId(NetworkCharacterCombatSnapshot expected)
    {
        if (Volatile.Read(ref _disposed) || !_source.Running || expected.Character is not { } own
            || own.Generation <= 0 || expected.Generation != own.Generation
            || !ReferenceEquals(expected, _source.CombatSnapshot)) return null;
        // A new native owner must have reached our own publication boundary. CP-only
        // network revisions keep this same OwnContext and need no graph/skill refresh.
        lock (_gate)
            if (_disposed || _evidence is not { } published || !ReferenceEquals(published.Character, own)
                || published.Generation != own.Generation) return null;
        var profileId = _resolve(own)?.ProfileId;
        if (string.IsNullOrWhiteSpace(profileId) || Volatile.Read(ref _disposed) || !_source.Running
            || !ReferenceEquals(expected, _source.CombatSnapshot) || !ReferenceEquals(expected.Character, own)
            || expected.Generation != own.Generation) return null;
        bool publishedOwn;
        lock (_gate)
            publishedOwn = !_disposed && _evidence is { } witness && ReferenceEquals(witness.Character, own)
                && witness.Generation == own.Generation;
        return publishedOwn && !Volatile.Read(ref _disposed) && _source.Running
            && ReferenceEquals(expected, _source.CombatSnapshot) ? profileId : null;
    }

    public CharacterCombatSnapshot Snapshot
    {
        get
        {
            // Source callbacks can publish a newer adapter revision while a producer read
            // waits for its dispatch gate. Retry that coherent revision instead of rendering
            // Empty from the old local references. Actual loss of authority still returns Empty.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                NetworkCharacterCombatSnapshot? evidence;
                OwnSkillStateSnapshot? skillEvidence;
                CharacterCombatSnapshot result;
                long revision;
                lock (_gate)
                {
                    if (_disposed) return CharacterCombatSnapshot.Empty;
                    evidence = _evidence; skillEvidence = _skillEvidence; result = _snapshot; revision = _revision;
                }
                var valid = _source.Running && evidence?.Character is { } own
                    && ReferenceEquals(evidence, _source.CombatSnapshot)
                    && _resolve(own)?.ProfileId == result.ProfileId && skillEvidence == _skills.Snapshot;
                var sourceStillCurrent = ReferenceEquals(evidence, _source.CombatSnapshot) && _source.Running;
                lock (_gate)
                {
                    if (_disposed) return CharacterCombatSnapshot.Empty;
                    if (revision != _revision || !ReferenceEquals(result, _snapshot)) continue;
                }
                return valid && sourceStillCurrent ? result : CharacterCombatSnapshot.Empty;
            }
            return CharacterCombatSnapshot.Empty;
        }
    }

    public bool GearStorageError => _exploration?.GearStorageError == true;
    /// <summary>User request 2026-12-22: another saved profile can be opened while a character is logged in.</summary>
    public string? LiveProfile => _source.Running && _source.CombatSnapshot.Character is { } own ? _resolve(own)?.ProfileId : null;
    private string? OtherProfile => _exploration?.ViewedId is { } viewed && LiveProfile is { Length: > 0 } live && live != viewed ? viewed : null;
    /// <summary>What the character pages show. Overlays and calculations keep using <see cref="Snapshot"/>.</summary>
    public CharacterCombatSnapshot ViewSnapshot => OtherProfile is null ? Snapshot : CharacterCombatSnapshot.Empty;
    /// <summary>
    /// Values for the stat overview: complete live values first, otherwise the last saved ones of the viewed character
    /// (user request 2026-12-22). Saved values stay marked as not fresh and never reach overlays or calculations.
    /// </summary>
    public (CharacterCombatSnapshot Snapshot, bool Saved) StatOverview
    {
        get
        {
            var view = ViewSnapshot;
            if (view.IsFresh && view.NativeStats is { IsFresh: true, Status: NetworkCombatSourceStatus.Complete }) return (view, false);
            var id = view.IsFresh ? view.ProfileId : SelectedProfile ?? LiveProfile;
            if (id is null || _exploration?.TryGetSavedStats(id) is not { } saved
                || view.IsFresh && view.ClassId is not null && view.ClassId != saved.ClassId) return (view, false);
            static NetworkCombatDomain<NetworkCharacterResourceMaximum> Resource(CharacterStatMaximum? maximum) => maximum is null
                ? NetworkCombatDomain<NetworkCharacterResourceMaximum>.Unknown
                : new(new(maximum.Value), NetworkCombatSourceStatus.Complete, true, maximum.ObservedAt, 1, maximum.Source);
            var evidence = new NetworkCharacterCombatSnapshot
            {
                ClassId = saved.ClassId, Generation = 1,
                Stats = new(saved.Values, NetworkCombatSourceStatus.Complete, true, saved.ObservedAt, 1, saved.Source),
                HpMaximum = Resource(saved.HpMaximum), MpMaximum = Resource(saved.MpMaximum),
            };
            // A partial live stat list never hides the values the own entry already confirmed.
            if (view.IsFresh) evidence = evidence with
            {
                HpMaximum = view.HpMaximum is { IsFresh: true, Status: NetworkCombatSourceStatus.Complete, Value: not null } ? view.HpMaximum : evidence.HpMaximum,
                MpMaximum = view.MpMaximum is { IsFresh: true, Status: NetworkCombatSourceStatus.Complete, Value: not null } ? view.MpMaximum : evidence.MpMaximum,
            };
            return (new()
            {
                ProfileId = id, ClassId = saved.ClassId, CharacterLevel = view.CharacterLevel ?? saved.CharacterLevel,
                CurrentCombatScore = view.CurrentCombatScore ?? saved.CombatScore,
                ObservedAt = saved.ObservedAt, DisplayStats = ProjectDisplayStats(evidence),
                NativeStats = evidence.Stats with { IsFresh = false, Status = NetworkCombatSourceStatus.Stale },
                Titles = Kept(saved.Sources?.WornTitles is { } titles ? new CharacterTitleState([], titles) : null, saved),
                EquippedWing = Kept(saved.Sources?.WornWing is { } wing ? new CharacterWingEquipment(wing, null, null) : null, saved),
                ActivatedBoards = Kept(saved.Sources?.Boards is { } boards ? new CharacterDaevanionState(boards) : null, saved),
                Equipment = Kept(saved.Sources?.Arcana is { } arcana ? new CharacterEquipmentState(arcana) : null, saved),
                Skills = saved.Sources?.Skills ?? ImmutableDictionary<int, OwnSkillLevel>.Empty,
                SkillStatus = saved.Sources?.Skills is null ? NetworkCombatSourceStatus.Unknown : NetworkCombatSourceStatus.Stale,
            }, true);
        }
    }
    private static NetworkCombatDomain<T> Kept<T>(T? value, CharacterStatHistory saved) where T : class => value is null ? NetworkCombatDomain<T>.Unknown
        : new(value, NetworkCombatSourceStatus.Stale, false, saved.ObservedAt, 1, "saved-character-profile");
    // Without a login or with another chosen profile, only show the explicitly labelled local history.
    public string? SelectedProfile => OtherProfile ??
        (_source.Running && _source.CombatSnapshot.Character != null ? null : _exploration?.ViewedId);
    public string? SelectedGearClass => SelectedProfile is {} id ? _exploration?.SavedGear(id)?.ClassId : null;

    public CharacterEquipmentItem[] ReadGear(CharacterCombatSnapshot state)
    {
        if (state.IsFresh)
        {
            var current = _exploration == null ? state : Snapshot;
            if (current.ProfileId != state.ProfileId || current.Generation != state.Generation) return [];
            if (GearHistory.Current(current)) return GearHistory.Equipped(current);
        }
        var id = state.IsFresh ? state.ProfileId : SelectedProfile;
        if (id == null || _exploration?.SavedGear(id) is not { Items: not null } saved ||
            (state.IsFresh ? saved.ClassId != state.ClassId : SelectedProfile != id) ||
            !GearHistory.Compatible(saved.ClassId, saved.Items)) return [];
        return saved.Items;
    }

    public CharacterCombatStateService(INetworkCharacterCombatSource source, OwnSkillStateService skills, ExplorationService exploration)
        : this(source, skills, exploration.TryGetBoundCharacter, exploration: exploration) { }

    internal CharacterCombatStateService(INetworkCharacterCombatSource source, OwnSkillStateService skills,
        Func<OwnCharacterContext, LootTrackerCharacterSnapshot?> resolve, CombatEffectCatalog? catalog = null,
        ExplorationService? exploration = null, Action<Action>? runProjection = null)
    {
        _source = source; _skills = skills; _resolve = resolve; _catalog = catalog ?? CombatEffectCatalog.Default;
        _exploration = exploration;
        _runProjection = runProjection ?? (work => _ = Task.Run(work));
        source.Changed += Refresh; source.OwnCharacterChanged += Refresh; skills.Changed += Refresh;
        if (exploration is not null) exploration.Changed += ProfileChanged;
        Refresh();
    }

    /// <summary>Saved observations for the bound own profile, otherwise the selected local profile; always historical.</summary>
    public ProfileTitleSnapshot? SavedTitles
    {
        get
        {
            lock (_gate) if (_disposed) return null;
            if (_exploration is null) return null;
            if (OtherProfile is { } other) return _exploration.TryGetSavedTitles(other);
            var running = _source.Running;
            var evidence = _source.CombatSnapshot;
            var own = evidence.Character;
            var profile = running && own is not null ? _resolve(own) : null;
            var profileId = profile?.ProfileId is { Length: > 0 } id && _source.Running
                && ReferenceEquals(evidence, _source.CombatSnapshot) ? id : null;
            var result = _exploration.TryGetSavedTitles(profileId ?? _exploration.ViewedId);
            // Neither producer is called under our lock. A character/profile transition
            // during the historical read must not return the previous character's history.
            if (profileId is not null && (own is null || _resolve(own)?.ProfileId != profileId)
                || profileId is null && result is not null && _exploration.ViewedId != result.ProfileId) return null;
            lock (_gate) if (_disposed) return null;
            return ReferenceEquals(evidence, _source.CombatSnapshot) && _source.Running == running ? result : null;
        }
    }

    /// <summary>Saved observations for the bound own profile, otherwise the selected local profile; always historical.</summary>
    public ProfileWingSnapshot? SavedWings
    {
        get
        {
            lock (_gate) if (_disposed) return null;
            if (_exploration is null) return null;
            if (OtherProfile is { } other) return _exploration.TryGetSavedWings(other);
            var running = _source.Running;
            var evidence = _source.CombatSnapshot;
            var own = evidence.Character;
            var profile = running && own is not null ? _resolve(own) : null;
            var profileId = profile?.ProfileId is { Length: > 0 } id && _source.Running
                && ReferenceEquals(evidence, _source.CombatSnapshot) ? id : null;
            var result = _exploration.TryGetSavedWings(profileId ?? _exploration.ViewedId);
            // Neither producer is called under our lock. A character/profile transition
            // during the historical read must not return the previous character's history.
            if (profileId is not null && (own is null || _resolve(own)?.ProfileId != profileId)
                || profileId is null && result is not null && _exploration.ViewedId != result.ProfileId) return null;
            lock (_gate) if (_disposed) return null;
            return ReferenceEquals(evidence, _source.CombatSnapshot) && _source.Running == running ? result : null;
        }
    }

    /// <summary>Shared saved rolls with exactly the bound or selected profile's active preset. Never a live domain.</summary>
    public ProfileGenusInsightSnapshot? SavedGenusInsight
    {
        get
        {
            lock (_gate) if (_disposed) return null;
            if (_exploration is null) return null;
            var running = _source.Running;
            var evidence = _source.CombatSnapshot;
            var own = evidence.Character;
            var profile = running && own is not null ? _resolve(own) : null;
            if (running && own is not null && profile is null) return null;
            var profileId = profile?.ProfileId is { Length: > 0 } id && _source.Running
                && ReferenceEquals(evidence, _source.CombatSnapshot) ? id : null;
            var result = _exploration.TryGetSavedGenusInsight(profileId);
            if (profileId is not null && (own is null || _resolve(own)?.ProfileId != profileId)
                || profileId is null && result is not null && _exploration.ActiveId != result.ProfileId) return null;
            lock (_gate) if (_disposed) return null;
            return ReferenceEquals(evidence, _source.CombatSnapshot) && _source.Running == running ? result : null;
        }
    }

    /// <summary>Another saved profile opened on the character pages; the live character and its overlay stay untouched.</summary>
    internal bool TryViewOtherGenusInsight(out ProfileGenusInsightSnapshot? saved)
    {
        saved = null;
        lock (_gate) if (_disposed) return false;
        if (_exploration is null) return false;
        var viewed = _exploration.ViewedId;
        if (viewed == (LiveProfile is { Length: > 0 } live ? live : _exploration.ActiveId)) return false;
        saved = _exploration.TryGetSavedGenusInsight(viewed);
        return true;
    }

    internal bool PersistObservedGenusPreset(CharacterCombatSnapshot expected, byte preset, Func<bool>? sourceStillCurrent = null)
    {
        lock (_gate) if (_disposed) return false;
        if (_exploration is null || !expected.IsFresh || string.IsNullOrWhiteSpace(expected.ProfileId)) return false;
        var evidence = _source.CombatSnapshot;
        if (!_source.Running || evidence.Character is not { } own || own.Generation != expected.Generation
            || evidence.Generation != expected.Generation || evidence.Sequence != expected.Sequence
            || _resolve(own)?.ProfileId != expected.ProfileId
            || !ReferenceEquals(evidence, _source.CombatSnapshot)) return false;
        if (sourceStillCurrent?.Invoke() == false || !ReferenceEquals(evidence, _source.CombatSnapshot)
            || _resolve(own)?.ProfileId != expected.ProfileId) return false;
        return _exploration.ApplyObservedGenusPreset(own, expected.ProfileId, preset, DateTimeOffset.UtcNow);
    }

    /// <summary>Persist already accepted shared rolls only while both their source and this own binding still agree.</summary>
    internal bool PersistObservedSharedGenus(CharacterCombatSnapshot expected, NetworkCombatDomain<PetProgressSnapshot> domain,
        Func<bool> sourceStillCurrent)
    {
        lock (_gate) if (_disposed) return false;
        if (_exploration is null || !expected.IsFresh || string.IsNullOrWhiteSpace(expected.ProfileId)) return false;
        var evidence = _source.CombatSnapshot;
        if (!_source.Running || evidence.Character is not { } own || own.Generation != expected.Generation
            || evidence.Generation != expected.Generation || evidence.Sequence != expected.Sequence
            || _resolve(own)?.ProfileId != expected.ProfileId || !ReferenceEquals(evidence, _source.CombatSnapshot)) return false;
        if (!sourceStillCurrent() || !ReferenceEquals(evidence, _source.CombatSnapshot)
            || _resolve(own)?.ProfileId != expected.ProfileId) return false;
        // Global collection evidence deliberately has no character-local preset authority.
        var shared = domain.Value is { } value ? domain with { Value = value with { SelectedGenusPanel = null } } : domain;
        return _exploration.ApplyNetworkGenusInsight(own, expected.ProfileId, shared);
    }

    private void ProfileChanged()
    {
        lock (_gate) if (_disposed) return;
        Refresh();
        SafeEvent.Raise(Changed, "Gespeicherter Titelbesitz");
    }

    private void Refresh()
    {
        var evidence = _source.CombatSnapshot;
        var own = evidence.Character;
        var profile = _source.Running && own is not null ? _resolve(own) : null;
        var skills = _skills.Snapshot;
        var bound = profile?.ProfileId is { Length: > 0 } && own is not null && ReferenceEquals(evidence, _source.CombatSnapshot);
        if (evidence.RevokedCombatScore is { } revoked)
            _exploration?.RestoreSavedCombatScore(revoked.Own.Identity, revoked.Score);
        CharacterCombatSnapshot next;
        if (!bound) next = CharacterCombatSnapshot.Empty;
        else
        {
            var skillMatches = skills.ProfileId == profile!.ProfileId && skills.Generation == own!.Generation
                && skills.ClassId == evidence.ClassId;
            next = new()
            {
                ProfileId = profile.ProfileId, ClassId = evidence.ClassId, CharacterLevel = evidence.CharacterLevel,
                CombatLevel = evidence.CombatLevel, ConquerorLevel = evidence.ConquerorLevel,
                CurrentCombatScore = evidence.CurrentCombatScore, IsFresh = true, Generation = evidence.Generation,
                Sequence = evidence.Sequence, ObservedAt = evidence.ObservedAt, NativeStats = WithFreshness(evidence.Stats),
                HpMaximum = WithFreshness(evidence.HpMaximum), MpMaximum = WithFreshness(evidence.MpMaximum),
                DisplayStats = ProjectDisplayStats(evidence),
                Skills = skillMatches ? skills.Skills : ImmutableDictionary<int, OwnSkillLevel>.Empty,
                SkillStatus = skillMatches && skills.IsKnown ? skills.IsFresh ? NetworkCombatSourceStatus.Complete : NetworkCombatSourceStatus.Stale : NetworkCombatSourceStatus.Unknown,
                SkillsObservedAt = skillMatches ? skills.ObservedAt : null,
                ActivatedBoards = WithFreshness(evidence.DaevanionBoards), NativePoints = WithFreshness(evidence.DaevanionPoints),
                Titles = WithFreshness(evidence.Titles), TitleOwnership = WithFreshness(evidence.TitleOwnership),
                WingOwnership = WithFreshness(evidence.WingOwnership), EquippedWing = WithFreshness(evidence.EquippedWing),
                Achievements = WithFreshness(evidence.Achievements), Equipment = WithFreshness(evidence.Equipment), ArcanaPresets = WithFreshness(evidence.ArcanaPresets), Pets = WithFreshness(evidence.Pets),
                Abnormals = WithFreshness(evidence.Abnormals),
                PointPools = ProjectPoints(evidence), MarchutanPoints = ProjectMarchutan(evidence),
                MissingRequirements = Array.AsReadOnly(new[] { "Quellen werden ausgewertet." })
            };
        }
        var startWorker = false;
        lock (_gate)
        {
            if (_disposed || ReferenceEquals(_evidence, evidence) && _skillEvidence == skills && _snapshot.IsFresh == next.IsFresh && _snapshot.ProfileId == next.ProfileId) return;
            _evidence = evidence; _skillEvidence = skills; _snapshot = next;
            var revision = ++_revision;
            _pending = next.IsFresh ? (next, revision) : null;
            if (_pending is not null && !_workerRunning) { _workerRunning = true; startWorker = true; }
        }
        if (_exploration is not null && next.IsFresh && own is not null && evidence.Generation == own.Generation
            && next.ProfileId is { } profileId
            && _source.Running && ReferenceEquals(evidence, _source.CombatSnapshot)
            && _resolve(own)?.ProfileId == profileId)
        {
            _exploration.ApplyNetworkGear(own, next);
            _exploration.ApplyNetworkStats(own, next);
            _exploration.ApplyNetworkTitleOwnership(own, profileId, next.TitleOwnership);
            // The title callback can reentrantly publish a later source/profile revision.
            if (_source.Running && ReferenceEquals(evidence, _source.CombatSnapshot)
                && _resolve(own)?.ProfileId == profileId)
                _exploration.ApplyNetworkWingOwnership(own, profileId, next.WingOwnership);
            if (_source.Running && ReferenceEquals(evidence, _source.CombatSnapshot)
                && _resolve(own)?.ProfileId == profileId)
                _exploration.ApplyNetworkGenusInsight(own, profileId, next.Pets);
        }
        SafeEvent.Raise(Changed, "Charakterwerte");
        if (startWorker) _runProjection(ProjectPending);
    }

    private void ProjectPending()
    {
        while (true)
        {
            (CharacterCombatSnapshot Snapshot, long Revision) work;
            lock (_gate)
            {
                if (_disposed || _pending is null) { _workerRunning = false; return; }
                work = _pending.Value; _pending = null;
            }
            CharacterCombatSnapshot projected;
            try
            {
                var snapshot = work.Snapshot;
                var graph = CombatSourceGraphBuilder.Build(new()
                {
                    ClassId = snapshot.ClassId ?? "", CharacterLevel = snapshot.CharacterLevel,
                    NativeStats = new(snapshot.NativeStats.Value, Status(snapshot.NativeStats)),
                    Skills = new(Array.AsReadOnly(snapshot.Skills.Values.OrderBy(skill => skill.SkillId).ToArray()), Status(snapshot.SkillStatus)),
                    Titles = new(snapshot.Titles.Value, Status(snapshot.Titles)), Equipment = new(snapshot.Equipment.Value, Status(snapshot.Equipment)),
                    TitleOwnership = new(snapshot.TitleOwnership.Value, Status(snapshot.TitleOwnership)),
                    Achievements = new(snapshot.Achievements.Value, Status(snapshot.Achievements)), Boards = new(snapshot.ActivatedBoards.Value, Status(snapshot.ActivatedBoards)),
                    ActiveAbnormals = new(snapshot.Abnormals.Value is { } abnormals ? (IReadOnlyList<CharacterAbnormal>)abnormals.Abnormals : null, Status(snapshot.Abnormals)),
                    Pets = new(snapshot.Pets.Value, Status(snapshot.Pets))
                });
                var breakdown = CombatScoreModel.Evaluate(graph);
                projected = snapshot with { Graph = graph, Breakdown = breakdown,
                    MissingRequirements = Array.AsReadOnly(breakdown.MissingRequirements.Distinct(StringComparer.Ordinal).ToArray()) };
            }
            catch (Exception error) when (error is ArgumentException or InvalidDataException or InvalidOperationException or OverflowException)
            {
                Trace.TraceWarning("Character combat projection: {0}", error.GetType().Name);
                projected = work.Snapshot with { MissingRequirements = Array.AsReadOnly(new[] { "Die Charakterquellen konnten noch nicht vollständig ausgewertet werden." }) };
            }
            lock (_gate)
            {
                if (_disposed) { _workerRunning = false; return; }
                if (work.Revision != _revision) continue;
                _snapshot = projected;
            }
            SafeEvent.Raise(Changed, "Charakterwerte");
        }
    }

    private CharacterDisplayStats ProjectDisplayStats(NetworkCharacterCombatSnapshot evidence) =>
        CharacterDisplayStatProjection.Evaluate(new()
        {
            ClientBuild = _catalog.ClientBuild, ClassId = evidence.ClassId, Generation = evidence.Generation,
            NativeStats = evidence.Stats.Value is { } values
                ? new(values, Status(evidence.Stats), evidence.Stats.IsFresh, evidence.Generation,
                    evidence.Stats.ObservedAt, evidence.Stats.Source)
                {
                    OmitsZeroKeys = evidence.Stats.Status == NetworkCombatSourceStatus.Complete
                        && evidence.Stats.Source is "own-full-stat-list" or "own-stat-update"
                } : null,
            HpMaximum = MaximumFact(evidence.HpMaximum, evidence.Generation),
            MpMaximum = MaximumFact(evidence.MpMaximum, evidence.Generation)
        });

    private static CharacterDisplayMaximumFact? MaximumFact(NetworkCombatDomain<NetworkCharacterResourceMaximum> domain, long generation) =>
        domain.Value is { } maximum ? new(maximum.Value, Status(domain), domain.IsFresh, generation,
            domain.ObservedAt, domain.Source, domain.Source switch
            {
                "own-entry-resource-maxima" => CharacterDisplayVitalSourceKind.Own,
                "own-resource-maxima-update" => CharacterDisplayVitalSourceKind.StateUpdate8D00,
                _ => CharacterDisplayVitalSourceKind.Unknown
            }) : null;

    // Own logins of 2026-12-19/22: type 4 went from 0 to used 45 and bonus 45 with the first Marchutan nodes,
    // matching the game's 0/45 and the cost of the 29 active nodes. Like Ariel and Azphel there is no level base.
    private int? ProjectMarchutan(NetworkCharacterCombatSnapshot evidence)
    {
        var points = evidence.DaevanionPoints;
        return points.IsFresh && points.Status is NetworkCombatSourceStatus.Complete or NetworkCombatSourceStatus.Partial
            && SpecialPointsQualified(evidence)
            && points.Value is { } value && value.Used.TryGetValue(4, out var used) && value.Bonus.TryGetValue(4, out var total)
            && used <= total && total <= MarchutanBoard.MaximumPoints ? total : null;
    }

    private bool PointScopeQualified(NetworkCharacterCombatSnapshot evidence)
    {
        var qualification = _catalog.NativeExpPointQualification;
        return _catalog.ClientBuild == 26262663 && qualification.ClientBuild == _catalog.ClientBuild
            && qualification.BudgetContractStatus == CombatBudgetContractStatus.QualifiedBoundedInitialGrowth45
            && !qualification.IsNativeFreeWallet && evidence.CharacterLevel is not null
            && qualification.RequiredCombatLevel is { } combatLevel && evidence.CombatLevel == combatLevel
            && qualification.RequiredConquerorLevel is { } conquerorLevel && evidence.ConquerorLevel == conquerorLevel;
    }

    private bool SpecialPointsQualified(NetworkCharacterCombatSnapshot evidence) => PointScopeQualified(evidence)
        && _catalog.NativeExpPointQualification is { SpecialBudgetContractVersion: "special-budget-26262663-level45-v1",
            SpecialPoolsStatus: CombatKnowledgeStatus.Complete } qualification
        && qualification.SpecialBudgetQualifiedLevels.Contains(evidence.CharacterLevel!.Value);

    private IReadOnlyList<CharacterCombatPointPoolSnapshot> ProjectPoints(NetworkCharacterCombatSnapshot evidence) =>
        Array.AsReadOnly(Enum.GetValues<DaevanionBudgetPool>().Select(pool =>
        {
            var points = WithFreshness(evidence.DaevanionPoints);
            // Types 1/2/3 are qualified paid node costs. The level/growth contract below
            // establishes a bounded derived budget, never a native free-wallet reading.
            var type = pool switch { DaevanionBudgetPool.Normal => (byte)1, DaevanionBudgetPool.Ariel => (byte)2, _ => (byte)3 };
            var usable = points.IsFresh && points.Status is NetworkCombatSourceStatus.Complete or NetworkCombatSourceStatus.Partial;
            int? spent = usable && points.Value?.Used.TryGetValue(type, out var used) == true ? used : null;
            int? bonus = usable && points.Value?.Bonus.TryGetValue(type, out var extra) == true ? extra : null;
            var capacity = pool == DaevanionBudgetPool.Normal ? 840 : 232;
            var status = points.Status is NetworkCombatSourceStatus.Stale or NetworkCombatSourceStatus.Conflict ? points.Status
                : spent is not null || bonus is not null ? NetworkCombatSourceStatus.Partial : NetworkCombatSourceStatus.Unknown;
            var source = usable ? points.Source : "capacity-catalog; point-balances-unconfirmed";
            int? total = null, free = null;
            var qualification = _catalog.NativeExpPointQualification;
            var normal = pool == DaevanionBudgetPool.Normal;
            var qualifiedPool = normal
                ? PointScopeQualified(evidence)
                    && qualification.NormalBudgetContractVersion == "normal-budget-26262663-level45-v1"
                    && qualification.NormalBudgetQualifiedLevels.Contains(evidence.CharacterLevel!.Value)
                : SpecialPointsQualified(evidence);
            var basePoints = normal && evidence.CharacterLevel is { } currentLevel ? _catalog.NormalBasePointsAt(currentLevel) : 0;
            if (qualifiedPool && spent is { } observedSpent && bonus is { } observedBonus && basePoints is { } basis)
            {
                source = DerivedPointBudgetSource;
                var candidateTotal = basis + observedBonus;
                var candidateFree = candidateTotal - observedSpent;
                if (candidateFree < 0 || candidateTotal > capacity || observedSpent > capacity)
                    status = NetworkCombatSourceStatus.Conflict;
                else { total = candidateTotal; free = candidateFree; status = NetworkCombatSourceStatus.Complete; }
            }
            else if (spent is { } actualSpent && actualSpent > capacity) status = NetworkCombatSourceStatus.Conflict;
            return new CharacterCombatPointPoolSnapshot(pool, free, spent, total, bonus, capacity, status, source);
        }).ToArray());

    private static CombatKnowledgeStatus Status<T>(NetworkCombatDomain<T> domain) where T : class =>
        !domain.IsFresh && domain.Status is NetworkCombatSourceStatus.Complete or NetworkCombatSourceStatus.Partial
            ? CombatKnowledgeStatus.Stale : Status(domain.Status);
    private static NetworkCombatDomain<T> WithFreshness<T>(NetworkCombatDomain<T> domain) where T : class =>
        !domain.IsFresh && domain.Status is NetworkCombatSourceStatus.Complete or NetworkCombatSourceStatus.Partial
            ? domain with { Status = NetworkCombatSourceStatus.Stale } : domain;
    private static CombatKnowledgeStatus Status(NetworkCombatSourceStatus status) => status switch
    {
        NetworkCombatSourceStatus.Complete => CombatKnowledgeStatus.Complete, NetworkCombatSourceStatus.Partial => CombatKnowledgeStatus.Partial,
        NetworkCombatSourceStatus.Stale => CombatKnowledgeStatus.Stale, NetworkCombatSourceStatus.Conflict => CombatKnowledgeStatus.Conflict,
        _ => CombatKnowledgeStatus.Unknown
    };

    public void Dispose()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; _pending = null; _snapshot = CharacterCombatSnapshot.Empty; ++_revision; }
        _source.Changed -= Refresh; _source.OwnCharacterChanged -= Refresh; _skills.Changed -= Refresh;
        if (_exploration is not null) { _exploration.Changed -= ProfileChanged; _exploration.FlushStats(); }
    }
}
