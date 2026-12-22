using System.Collections.Immutable;
using Soulcrest.App.Network;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

public sealed record CharacterStatMaximum(long Value, DateTimeOffset ObservedAt, string Source);

/// <summary>Raw own observations. Display values are always derived again, so later qualified formulas also apply to saved profiles.</summary>
public sealed record CharacterStatHistory(string ClassId, DateTimeOffset ObservedAt, string Source,
    ImmutableDictionary<ushort, int> Values, CharacterStatMaximum? HpMaximum = null, CharacterStatMaximum? MpMaximum = null,
    int? CharacterLevel = null, long? CombatScore = null);

public sealed partial class ExplorationService
{
    // Stats change constantly in combat, so they stay out of the large profile file and are written at most this often.
    private static readonly TimeSpan StatWriteInterval = TimeSpan.FromSeconds(30);
    private Dictionary<string, CharacterStatHistory>? _stats;
    private (object Stats, object Hp, object Mp, long? Score, int? Level) _statEvidence;
    private string? _statProfile;
    private long _statGeneration = -1, _statWrittenAt;
    private bool _statsDirty;
    // The saved score that the first observed score of an entry replaced; needed when that one belonged to the next login.
    private (string Id, long? Score)? _replacedScore;
    internal string StatPath => Path.Combine(Path.GetDirectoryName(_path)!, Path.GetFileNameWithoutExtension(_path) + "-stats.json");
    internal bool StatStorageError { get; private set; }
    internal int SavedStatProfiles { get { lock (_gate) return _state.Characters.Count(c => Stats.ContainsKey(c.Id)); } }

    private Dictionary<string, CharacterStatHistory> Stats => _stats ??= JsonFile.Load<Dictionary<string, CharacterStatHistory>>(StatPath)
        .Where(pair => ValidStats(pair.Value)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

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
                && evidence.CharacterLevel == _statEvidence.Level) return false;
            var previous = Stats.GetValueOrDefault(owner.Id);
            if (previous?.ObservedAt > at) return false;
            if (previous?.ClassId != job) previous = null;
            var next = new CharacterStatHistory(job, at, state.NativeStats.Source, values,
                Maximum(state.HpMaximum) ?? previous?.HpMaximum, Maximum(state.MpMaximum) ?? previous?.MpMaximum,
                state.CharacterLevel ?? previous?.CharacterLevel, state.CurrentCombatScore ?? previous?.CombatScore);
            if (!ValidStats(next)) return false;
            if (state.CurrentCombatScore is null) _replacedScore = null;
            else if (entered || _statEvidence.Score is null) _replacedScore = (owner.Id, previous?.CombatScore);
            (_statProfile, _statGeneration, _statEvidence) = (owner.Id, expected.Generation, evidence);
            Stats[owner.Id] = next;
            _statsDirty = true;
            if (entered || Environment.TickCount64 - _statWrittenAt >= StatWriteInterval.TotalMilliseconds) WriteStats();
            return true;
        }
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

    private static bool ValidStats(CharacterStatHistory? history) => history is { ClassId.Length: > 0, Values.Count: > 0 and <= 4096 }
        && history.ObservedAt != default && history.Source is "own-full-stat-list" or "own-stat-update";
}
