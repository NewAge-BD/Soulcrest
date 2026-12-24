using System.Text.Json;
using Soulcrest.App.Network;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Services;

/// <summary>Combat score one node adds. Several values of the same node differ by the rounding of the game.</summary>
/// <param name="Level">Skill level the node leads to; null for stat nodes.</param>
/// <param name="Estimated">Calculated or from the community table, not measured on this character.</param>
public sealed record DaevanionNodeScore(long Min, long Max, int? Level = null, bool Estimated = false)
{
    public string Text(string language) => (Estimated ? "≈ " : "") + Format(Min, language) + (Max > Min ? " – " + Format(Max, language) : "");
    public static string Format(long value, string language) =>
        value.ToString("+#,0;−#,0;0", System.Globalization.CultureInfo.GetCultureInfo(language.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? "de" : "en"));
}

/// <summary>
/// User request 2026-12-22: every single bought or refunded node shows what it is worth. Values are kept per character
/// and count for all nodes with the same effect. Skill nodes follow the confirmed level steps instead.
/// </summary>
public sealed class DaevanionNodeScoreService : IDisposable
{
    private const int Kept = 6;
    private readonly CharacterCombatStateService _character;
    private readonly INetworkCharacterCombatSource _network;
    private readonly string? _path;
    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<string, List<long>>> _values = [];
    private DaevanionNodeScoreObservation? _last;

    public event Action? Changed;
    public bool StorageError { get; private set; }
    public int Measured { get { lock (_gate) return _values.Values.Sum(v => v.Count); } }

    public DaevanionNodeScoreService(CharacterCombatStateService character, INetworkCharacterCombatSource network, string? path = null)
    {
        _character = character; _network = network; _path = path;
        if (path is not null && File.Exists(path))
            try
            {
                var saved = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, List<long>>>>(File.ReadAllText(path));
                if (saved is null || saved.Values.Any(v => v is null || v.Values.Any(list => list is not { Count: > 0 }))) throw new InvalidDataException();
                _values = saved;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                // Never replace a file we could not read.
                _path = null;
                StorageError = true;
            }
        network.Changed += Observe;
    }

    // Marchutan has its own stats, some with the same spelling as others.
    private static string KindOf(DaevanionNode node) => (DaevanionPoints.CostOf(node.Id)?.Type == 4 ? "marchutan:" : "")
        + string.Join("+", node.Effects.Select(e => e.StatId + "=" + e.Amount).Order(StringComparer.Ordinal));

    private void Observe()
    {
        var evidence = _network.CombatSnapshot;
        // A bought node never lowers the score; anything else is another change in the same moment.
        if (evidence.NodeScore is not { Score: > 0 } seen || ReferenceEquals(seen, _last)
            || evidence.ClassId is not { Length: > 0 } job || _character.ResolveCurrentOwnProfileId(evidence) is not { } profile) return;
        lock (_gate)
        {
            if (ReferenceEquals(seen, _last)) return;
            _last = seen;
            if (Find(job, seen.NodeId) is not { } node || node.Effects.Any(e => e.StatId is null)) return;
            var key = profile + "/" + job;
            if (!_values.TryGetValue(key, out var own)) _values[key] = own = [];
            var kind = KindOf(node);
            if (!own.TryGetValue(kind, out var list)) own[kind] = list = [];
            list.Add(seen.Score);
            // Equipment and levels change the worth over time; only the latest values count.
            if (list.Count > Kept) list.RemoveAt(0);
            if (_path is not null)
                try { JsonFile.Save(_path, _values); StorageError = false; }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { StorageError = true; }
        }
        SafeEvent.Raise(Changed, "Daevanion-Combat-Score");
    }

    // Another change can reach the score in the same moment. From three values on, those far from the median do not count.
    private static DaevanionNodeScore Range(List<long> values)
    {
        long median = values.Order().ElementAt((values.Count - 1) / 2);
        var usual = values.Count < 3 ? values : [.. values.Where(v => v * 2 >= median && v * 10 <= median * 14)];
        return new(usual.Min(), usual.Max());
    }

    private static DaevanionNode? Find(string job, int id)
    {
        var boards = DaevanionCatalog.Default.Boards.Where(b => b.ClassId == job).ToArray();
        return boards.Length == 0 ? null : boards.Append(MarchutanBoard.For(boards[0])).SelectMany(b => b.Nodes).FirstOrDefault(n => n.Id == id);
    }

    /// <summary>Null while unknown. <paramref name="key"/> is the plan key "profile/class".</summary>
    public DaevanionNodeScore? For(string key, DaevanionNode node)
    {
        if (node.Effects.Count == 0) return null;
        if (node.Effects.All(e => e.StatId is not null))
        {
            lock (_gate)
                if (_values.GetValueOrDefault(key)?.GetValueOrDefault(KindOf(node)) is { } list) return Range(list);
            // Marchutan stats have no own weights, even where the spelling is the same.
            return DaevanionPoints.CostOf(node.Id)?.Type != 4 && CombatScoreWeights.NodeEstimate(node) is { } estimate
                ? new(estimate.Min, estimate.Max, Estimated: true) : null;
        }
        var snapshot = _character.Snapshot;
        if (node.Effects is not [{ SkillId: { } id, LevelIncrement: 1 }] || snapshot.ProfileId + "/" + snapshot.ClassId != key
            || snapshot.Skills.GetValueOrDefault(id) is not { OriginalLevel: > 0 } skill || DaevanionCatalog.Default.GetSkill(id) is not { } data) return null;
        // An active node already is part of the level, so it is worth the last step.
        bool active = snapshot.ActivatedBoards.IsFresh && snapshot.ActivatedBoards.Value?.Boards.Values.Any(b => b.Contains(node.Id)) == true;
        int level = active ? skill.TotalLevel : skill.TotalLevel + 1;
        return CombatScoreWeights.SkillStepOrEstimate(data.Kind, level) is { } step ? new(step.Score, step.Score, level, step.Estimated) : null;
    }

    public void Dispose() => _network.Changed -= Observe;
}
