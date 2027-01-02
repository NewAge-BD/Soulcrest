using Soulcrest.App.Network;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Services;

/// <summary>
/// User request 2026-12-22: records what every single bought or refunded node was worth, per character and for all nodes with
/// the same effect. No view shows the values; they are evidence for the weights. Skill nodes follow the confirmed level steps.
/// </summary>
public sealed class DaevanionNodeScoreService : IDisposable
{
    private const int Kept = 6;
    private readonly CharacterCombatStateService _character;
    private readonly INetworkCharacterCombatSource _network;
    private readonly ProtectedFile _file;
    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<string, List<long>>> _values;
    private DaevanionNodeScoreObservation? _last;

    public bool StorageError => _file.Error;
    public int Measured { get { lock (_gate) return _values.Values.Sum(v => v.Count); } }

    public DaevanionNodeScoreService(CharacterCombatStateService character, INetworkCharacterCombatSource network, string? path = null)
    {
        _character = character; _network = network; _file = new(path);
        _values = _file.Load<Dictionary<string, Dictionary<string, List<long>>>>(saved => saved.Values.All(v => v is not null && v.Values.All(list => list is { Count: > 0 }))) ?? [];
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
            _file.Save(_values);
        }
    }

    private static DaevanionNode? Find(string job, int id)
    {
        var boards = DaevanionCatalog.Default.Boards.Where(b => b.ClassId == job).ToArray();
        return boards.Length == 0 ? null : boards.Append(MarchutanBoard.For(boards[0])).SelectMany(b => b.Nodes).FirstOrDefault(n => n.Id == id);
    }

    public void Dispose() => _network.Changed -= Observe;
}
