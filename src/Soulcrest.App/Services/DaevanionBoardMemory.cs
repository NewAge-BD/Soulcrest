using System.Collections.Immutable;
using System.Text.Json;
using Soulcrest.App.Network;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

/// <summary>
/// The game sends the board list only at login. This keeps the last certain nodes per character, so that Soulcrest can be
/// restarted during a game session. The network source decides whether they still fit; a contradiction deletes them.
/// </summary>
public sealed class DaevanionBoardMemory : IDisposable
{
    private readonly CharacterCombatStateService _character;
    private readonly INetworkCharacterCombatSource _network;
    private readonly string? _path;
    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<byte, int[]>> _saved = [];
    private OwnCharacterContext? _offered;
    private object? _seen;

    public bool StorageError { get; private set; }
    public int Characters { get { lock (_gate) return _saved.Count; } }

    public DaevanionBoardMemory(CharacterCombatStateService character, INetworkCharacterCombatSource network, string? path = null)
    {
        _character = character; _network = network; _path = path;
        if (path is not null && File.Exists(path))
            try
            {
                var saved = JsonSerializer.Deserialize<Dictionary<string, Dictionary<byte, int[]>>>(File.ReadAllText(path));
                if (saved is null || saved.Values.Any(v => v is null || v.Values.Any(nodes => nodes is null))) throw new InvalidDataException();
                _saved = saved;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                // Never replace a file we could not read.
                _path = null;
                StorageError = true;
            }
        character.Changed += Follow;
        network.Changed += Follow;
        Follow();
    }

    private void Follow()
    {
        var evidence = _network.CombatSnapshot;
        if (evidence.Character is not { } own || evidence.ClassId is not { Length: > 0 } job) return;
        lock (_gate) if (ReferenceEquals(_offered, own) && ReferenceEquals(_seen, evidence.DaevanionBoards)) return;
        if (_character.ResolveCurrentOwnProfileId(evidence) is not { } profile) return;
        var key = profile + "/" + job;
        Dictionary<byte, ImmutableHashSet<int>>? offer = null;
        lock (_gate)
        {
            if (!ReferenceEquals(_offered, own))
            {
                if (!evidence.DaevanionPoints.IsFresh) return;
                _offered = own;
                offer = _saved.GetValueOrDefault(key)?.ToDictionary(p => p.Key, p => p.Value.ToImmutableHashSet());
            }
        }
        // Never call the source while holding the own lock; its events come back here.
        if (offer is { Count: > 0 } && _network.ResumeDaevanionBoards(own, offer)) return;
        lock (_gate)
        {
            _seen = evidence.DaevanionBoards;
            bool changed = false;
            if (evidence.DaevanionBoards.Status == NetworkCombatSourceStatus.Conflict) changed = _saved.Remove(key);
            else if (evidence.DaevanionBoards is { IsFresh: true, Value: { } state } && evidence.DaevanionPoints is { IsFresh: true, Value: { } points })
                foreach (var (type, _) in points.Used)
                {
                    var boards = DaevanionPoints.BoardsOf(job, type);
                    // Only a pool whose nodes cost exactly the spent points is certain.
                    if (boards.Count == 0 || !boards.Any(state.Boards.ContainsKey) || !DaevanionPoints.Matches(state.Boards, points, boards[0])) continue;
                    int[] nodes = [.. boards.SelectMany(b => state.Boards.GetValueOrDefault(b) ?? []).Order()];
                    if (!_saved.TryGetValue(key, out var pools)) _saved[key] = pools = [];
                    if (pools.TryGetValue(type, out var old) && old.SequenceEqual(nodes)) continue;
                    pools[type] = nodes;
                    changed = true;
                }
            if (!changed || _path is null) return;
            try { JsonFile.Save(_path, _saved); StorageError = false; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { StorageError = true; }
        }
    }

    public void Dispose() { _character.Changed -= Follow; _network.Changed -= Follow; }
}
