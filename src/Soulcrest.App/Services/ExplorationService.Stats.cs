using System.Collections.Immutable;
using Soulcrest.App.Network;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

public sealed record CharacterStatMaximum(long Value, DateTimeOffset ObservedAt, string Source);

/// <summary>Raw own observations. Display values are always derived again, so later qualified formulas also apply to saved profiles.</summary>
public sealed record CharacterStatHistory(string ClassId, DateTimeOffset ObservedAt, string Source,
    ImmutableDictionary<ushort, int> Values, CharacterStatMaximum? HpMaximum = null, CharacterStatMaximum? MpMaximum = null,
    int? CharacterLevel = null, long? CombatScore = null)
{
    /// <summary>What was worn and learned with these values; null in profiles saved before 2026-12-29.</summary>
    public CharacterStatSourceHistory? Sources { get; init; }
}

/// <summary>
/// Sources of the values the game reports only while the character is logged in, kept together with them (user request 2026-12-29).
/// Gear, title and wing ownership, Pantheon and Genus Insight have their own history. Null means never observed.
/// </summary>
public sealed record CharacterStatSourceHistory
{
    /// <summary>Worn title by slot; zero is an empty slot.</summary>
    public ImmutableDictionary<byte, int>? WornTitles { get; init; }
    /// <summary>Zero when no wings are worn.</summary>
    public int? WornWing { get; init; }
    public ImmutableDictionary<int, ImmutableHashSet<int>>? Boards { get; init; }
    public ImmutableDictionary<int, OwnSkillLevel>? Skills { get; init; }
    /// <summary>Worn Arcana cards with their real points.</summary>
    public ImmutableArray<CharacterEquipmentItem>? Arcana { get; init; }
}

public sealed partial class ExplorationService
{
    // Stats change constantly in combat, so they stay out of the large profile file and are written at most this often.
    private static readonly TimeSpan StatWriteInterval = TimeSpan.FromSeconds(30);
    private Dictionary<string, CharacterStatHistory>? _stats;
    private (object Stats, object Hp, object Mp, long? Score, int? Level) _statEvidence;
    private object[] _sourceEvidence = [];
    private string? _statProfile;
    private long _statGeneration = -1, _statWrittenAt;
    private bool _statsDirty;
    // The saved score that the first observed score of an entry replaced; needed when that one belonged to the next login.
    private (string Id, long? Score)? _replacedScore;
    internal string StatPath => Path.Combine(Path.GetDirectoryName(_path)!, Path.GetFileNameWithoutExtension(_path) + "-stats.json");
    internal bool StatStorageError { get; private set; }
    /// <summary>Profiles whose saved values know every source the game reports only at login.</summary>
    internal int SavedSourceProfiles { get { lock (_gate) return _state.Characters.Count(c => Stats.GetValueOrDefault(c.Id)?.Sources is
        { WornTitles: not null, WornWing: not null, Boards: not null, Skills: not null, Arcana: not null }); } }
    internal int SavedStatProfiles { get { lock (_gate) return _state.Characters.Count(c => Stats.ContainsKey(c.Id)); } }

    private Dictionary<string, CharacterStatHistory> Stats => _stats ??= JsonFile.Load<Dictionary<string, CharacterStatHistory>>(StatPath)
        .Where(pair => ValidStats(pair.Value)).ToDictionary(pair => pair.Key, pair => ValidSources(pair.Value.Sources) ? pair.Value : pair.Value with { Sources = null }, StringComparer.Ordinal);

    public CharacterStatHistory? TryGetSavedStats(string profileId)
    {
        lock (_gate) return _state.Characters.Any(c => c.Id == profileId) ? Stats.GetValueOrDefault(profileId) : null;
    }

    /// <summary>Only an exact current own binding with a complete own list may replace the saved values.</summary>
    internal bool ApplyNetworkStats(OwnCharacterContext expected, CharacterCombatSnapshot state)
    {
        if (state.Generation != expected.Generation || state.ClassId is not { Length: > 0 } job || job != expected.Identity.ClassId
            || state.NativeStats is not { IsFresh: true, Status: NetworkCombatSourceStatus.Complete, Value: { } values, ObservedAt: { } at }) return false;
        lock (_gate)
        {
            if (_networkContext is not { } current || current.Generation != expected.Generation
                || expected.Generation <= _invalidatedGeneration || current.Identity != expected.Identity
                || _state.Characters.SingleOrDefault(c => c.Id == _networkCharacter) is not { } owner
                || owner.Id != state.ProfileId || owner.NetworkCharacterId != current.CharacterId
                || owner.ServerId != current.ServerId) return false;
            var entered = _statProfile != owner.Id || _statGeneration != expected.Generation;
            var evidence = ((object)state.NativeStats, (object)state.HpMaximum, (object)state.MpMaximum,
                state.CurrentCombatScore, state.CharacterLevel);
            if (!entered && ReferenceEquals(evidence.Item1, _statEvidence.Stats) && ReferenceEquals(evidence.Item2, _statEvidence.Hp)
                && ReferenceEquals(evidence.Item3, _statEvidence.Mp) && evidence.CurrentCombatScore == _statEvidence.Score
                && evidence.CharacterLevel == _statEvidence.Level && SameSources(state)) return false;
            var previous = Stats.GetValueOrDefault(owner.Id);
            if (previous?.ObservedAt > at) return false;
            if (previous?.ClassId != job) previous = null;
            var next = new CharacterStatHistory(job, at, state.NativeStats.Source, values,
                Maximum(state.HpMaximum) ?? previous?.HpMaximum, Maximum(state.MpMaximum) ?? previous?.MpMaximum,
                state.CharacterLevel ?? previous?.CharacterLevel, state.CurrentCombatScore ?? previous?.CombatScore)
            { Sources = ReadSources(state, previous?.Sources) };
            if (!ValidStats(next)) return false;
            if (state.CurrentCombatScore is null) _replacedScore = null;
            else if (entered || _statEvidence.Score is null) _replacedScore = (owner.Id, previous?.CombatScore);
            (_statProfile, _statGeneration, _statEvidence) = (owner.Id, expected.Generation, evidence);
            _sourceEvidence = SourceEvidence(state);
            Stats[owner.Id] = next;
            _statsDirty = true;
            if (entered || Environment.TickCount64 - _statWrittenAt >= StatWriteInterval.TotalMilliseconds) WriteStats();
            return true;
        }
    }

    private static object[] SourceEvidence(CharacterCombatSnapshot state) =>
        [state.Titles, state.EquippedWing, state.ActivatedBoards, state.NativePoints, state.Equipment, state.Skills, state.SkillStatus];
    private bool SameSources(CharacterCombatSnapshot state) => _sourceEvidence.Length > 0
        && SourceEvidence(state).Zip(_sourceEvidence).All(pair => ReferenceEquals(pair.First, pair.Second) || pair.First is NetworkCombatSourceStatus && pair.First.Equals(pair.Second));

    /// <summary>A source that was not reported yet keeps its last state; a contradicting one is forgotten.</summary>
    private CharacterStatSourceHistory ReadSources(CharacterCombatSnapshot state, CharacterStatSourceHistory? previous)
    {
        static T? Read<TDomain, T>(NetworkCombatDomain<TDomain> domain, Func<TDomain, T?> read, T? kept) where TDomain : class => domain switch
        {
            { Status: NetworkCombatSourceStatus.Conflict } => default,
            { IsFresh: true, Status: NetworkCombatSourceStatus.Complete or NetworkCombatSourceStatus.Partial, Value: { } value } => read(value) ?? kept,
            _ => kept
        };
        return new()
        {
            WornTitles = Read(state.Titles, titles => titles.EquippedByCategory, previous?.WornTitles),
            WornWing = Read(state.EquippedWing, wing => wing.WingId, previous?.WornWing),
            Boards = Read(state.ActivatedBoards, boards => Merge(boards.Boards, state, previous?.Boards), previous?.Boards),
            Skills = state.SkillStatus == NetworkCombatSourceStatus.Complete ? state.Skills : previous?.Skills,
            Arcana = Read<CharacterEquipmentState, ImmutableArray<CharacterEquipmentItem>?>(state.Equipment, equipment =>
                [.. equipment.Items.Where(item => item.Detail.EquipSlot >= 41).Select(item => item with { InstanceKey = 0 }).OrderBy(item => item.Detail.EquipSlot)], previous?.Arcana)
        };
    }

    private (object? Live, object? Points, object? Previous, ImmutableDictionary<int, ImmutableHashSet<int>> Result)? _boards;
    // Checking the points walks over all nodes, so it runs only for new boards and not for every changed stat.
    private ImmutableDictionary<int, ImmutableHashSet<int>> Merge(ImmutableDictionary<int, ImmutableHashSet<int>> live, CharacterCombatSnapshot state,
        ImmutableDictionary<int, ImmutableHashSet<int>>? previous)
    {
        var points = state.NativePoints is { IsFresh: true, Status: NetworkCombatSourceStatus.Complete or NetworkCombatSourceStatus.Partial } own ? own.Value : null;
        if (_boards is { } kept && ReferenceEquals(kept.Live, live) && ReferenceEquals(kept.Points, points)
            && (ReferenceEquals(kept.Previous, previous) || ReferenceEquals(kept.Result, previous))) return kept.Result;
        var known = DaevanionPoints.WithEmpty(live, points, state.ClassId);
        // Boards the game did not list keep their last known nodes.
        var result = previous is null ? known : previous.SetItems(known);
        _boards = (live, points, previous, result);
        return result;
    }

    /// <summary>The last score already belonged to the next login; put the owner's previous one back.</summary>
    internal void RestoreSavedCombatScore(OwnCharacterIdentity identity, long? score)
    {
        lock (_gate)
        {
            if (_state.Characters.FirstOrDefault(c => c.NetworkCharacterId == identity.CharacterId && c.ServerId == identity.ServerId) is not { } owner
                || Stats.GetValueOrDefault(owner.Id) is not { } saved) return;
            // No own score was observed since the entry: only undo what the foreign one replaced.
            if (score is null) score = _replacedScore is { } replaced && replaced.Id == owner.Id ? replaced.Score : saved.CombatScore;
            if (saved.CombatScore == score) return;
            Stats[owner.Id] = saved with { CombatScore = score };
            _statsDirty = true;
        }
    }

    /// <summary>Writes the values that were still waiting for the next interval.</summary>
    internal void FlushStats() { lock (_gate) if (_statsDirty) WriteStats(); }

    private void RemoveStats(string profileId)
    {
        if (Stats.Remove(profileId)) WriteStats();
    }

    private void WriteStats()
    {
        _statWrittenAt = Environment.TickCount64;
        try { JsonFile.Save(StatPath, Stats); _statsDirty = false; StatStorageError = false; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!StatStorageError) LogFile.Error("Charakterwerte im Profil nicht gespeichert", error);
            StatStorageError = true;
        }
    }

    private static CharacterStatMaximum? Maximum(NetworkCombatDomain<NetworkCharacterResourceMaximum> domain) =>
        domain is { IsFresh: true, Status: NetworkCombatSourceStatus.Complete, Value: { Value: > 0 } value, ObservedAt: { } at }
            ? new(value.Value, at, domain.Source) : null;

    private static bool ValidSources(CharacterStatSourceHistory? sources) => sources is null
        || sources.Boards?.Values.Any(nodes => nodes is null) != true && sources.Skills?.Values.Any(skill => skill is null) != true
            && (sources.Arcana is not { } cards || !cards.IsDefault && cards.All(card => card?.Detail is not null));

    private static bool ValidStats(CharacterStatHistory? history) => history is { ClassId.Length: > 0, Values.Count: > 0 and <= 4096 }
        && history.ObservedAt != default && history.Source is "own-full-stat-list" or "own-stat-update";
}
