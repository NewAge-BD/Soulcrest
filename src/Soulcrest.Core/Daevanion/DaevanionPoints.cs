using System.Collections.Frozen;
using Soulcrest.Core.Network;

namespace Soulcrest.Core.Daevanion;

/// <summary>Costs and point types of all native board nodes, including Marchutan.</summary>
public static class DaevanionPoints
{
    private static readonly FrozenDictionary<int, (DaevanionBoard Board, int Cost)> Nodes = DaevanionCatalog.Default.Boards
        .GroupBy(board => board.ClassId).SelectMany(boards => boards.Append(MarchutanBoard.For(boards.First())))
        .SelectMany(board => DaevanionRuleCatalog.NodesOf(board).Select(rule => (rule.Node.Id, Value: (board, rule.Cost))))
        .ToFrozenDictionary(row => row.Id, row => row.Value);

    public static int? BoardOf(int nodeId) => Nodes.TryGetValue(nodeId, out var row) ? row.Board.Id : null;

    public static (byte Type, int Cost)? CostOf(int nodeId) =>
        Nodes.TryGetValue(nodeId, out var row) ? (TypeOf(row.Board.FamilyId), row.Cost) : null;

    /// <summary>Native point type of 0xE22E: the first four boards share type 1.</summary>
    public static byte TypeOf(string family) => family switch { "ariel" => 2, "azphel" => 3, "marchutan" => 4, _ => 1 };

    /// <summary>All boards of a class that spend this point type.</summary>
    public static IReadOnlyList<int> BoardsOf(string classId, byte type)
    {
        var boards = DaevanionCatalog.Default.Boards.Where(b => b.ClassId == classId).ToArray();
        return boards.Length == 0 ? [] : [.. boards.Append(MarchutanBoard.For(boards[0])).Where(b => TypeOf(b.FamilyId) == type).Select(b => b.Id)];
    }

    /// <summary>Adds the boards the game did not list as empty when the listed nodes already cost every spent point of their type.</summary>
    public static System.Collections.Immutable.ImmutableDictionary<int, System.Collections.Immutable.ImmutableHashSet<int>> WithEmpty(
        System.Collections.Immutable.ImmutableDictionary<int, System.Collections.Immutable.ImmutableHashSet<int>> boards, CharacterDaevanionPointState? points, string? classId)
    {
        if (classId is null || points is null) return boards;
        var result = boards;
        foreach (var type in points.Used.Keys)
        {
            var missing = BoardsOf(classId, type).Where(id => !boards.ContainsKey(id)).ToArray();
            if (missing.Length > 0 && Matches(boards, points, missing[0])) result = result.SetItems(missing.Select(id => KeyValuePair.Create(id, System.Collections.Immutable.ImmutableHashSet<int>.Empty)));
        }
        return result;
    }

    /// <summary>True when every node of the board can be reached from its start node, as the game requires.</summary>
    public static bool IsConnected(int boardId, IReadOnlySet<int> active)
    {
        if (Nodes.Values.FirstOrDefault(row => row.Board.Id == boardId).Board is not { } board) return false;
        var rules = DaevanionRuleCatalog.NodesOf(board).ToDictionary(r => r.Node.Id);
        int start = board.Nodes.Single(n => n.Kind == DaevanionNodeKind.Start).Id;
        var seen = new HashSet<int> { start };
        var queue = new Queue<int>(seen);
        while (queue.TryDequeue(out int id))
            foreach (int next in rules[id].NeighborIds) if (active.Contains(next) && seen.Add(next)) queue.Enqueue(next);
        return active.All(seen.Contains);
    }

    /// <summary>True when the listed nodes cost exactly the spent points of the pool that <paramref name="boardId"/> uses.</summary>
    public static bool Matches(IReadOnlyDictionary<int, System.Collections.Immutable.ImmutableHashSet<int>> boards,
        CharacterDaevanionPointState? points, int boardId)
    {
        var family = Nodes.Values.FirstOrDefault(row => row.Board.Id == boardId).Board?.FamilyId;
        if (family is null || points is null || !points.Used.TryGetValue(TypeOf(family), out var used)) return false;
        int cost = 0;
        foreach (var id in boards.Values.SelectMany(ids => ids))
        {
            if (!Nodes.TryGetValue(id, out var node)) return false;
            if (TypeOf(node.Board.FamilyId) == TypeOf(family)) cost += node.Cost;
        }
        return cost == used;
    }
}
