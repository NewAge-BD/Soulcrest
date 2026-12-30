using System.Collections.Frozen;

namespace Soulcrest.Core.Daevanion;

public enum DaevanionBudgetPool { Normal, Ariel, Azphel }

public sealed record DaevanionNodeRule(DaevanionNode Node, int Cost, IReadOnlyList<int> NeighborIds);
public sealed record DaevanionBoardRules(DaevanionBoard Board, DaevanionBudgetPool Pool,
    int MinimumLevel, IReadOnlyList<DaevanionNodeRule> Nodes)
{
    public int MaximumCost => Nodes.Sum(node => node.Cost);
}

/// <summary>Offline planning rules qualified separately from display/observed activation data.</summary>
public sealed class DaevanionRuleCatalog
{
    private readonly FrozenDictionary<int, DaevanionBoardRules> _byId;
    public static DaevanionRuleCatalog Default { get; } = new();

    public IReadOnlyList<DaevanionBoardRules> Boards { get; }

    private DaevanionRuleCatalog()
    {
        var catalog = DaevanionCatalog.Default;
        Boards = Array.AsReadOnly(catalog.Boards.Select(board =>
        {
            var nodes = NodesOf(board);
            return new DaevanionBoardRules(board, board.FamilyId switch
            {
                "ariel" => DaevanionBudgetPool.Ariel,
                "azphel" => DaevanionBudgetPool.Azphel,
                _ => DaevanionBudgetPool.Normal
            }, board.FamilyId switch { "nezekan" => 12, "zikel" => 20, "vaizel" => 30,
                "triniel" => 40, "ariel" or "azphel" => 45, _ => throw new InvalidDataException("Unknown board family.") },
                nodes);
        }).ToArray());
        _byId = Boards.ToFrozenDictionary(board => board.Board.Id);
    }

    /// <summary>Costs and neighbors of any board, also of Marchutan, whose unlock level is not qualified.</summary>
    public static IReadOnlyList<DaevanionNodeRule> NodesOf(DaevanionBoard board)
    {
        var positions = board.Nodes.ToDictionary(node => (node.Row, node.Column));
        return Array.AsReadOnly(board.Nodes.Select(node => new DaevanionNodeRule(node, Cost(node),
            Array.AsReadOnly(new[] { (node.Row - 1, node.Column), (node.Row, node.Column - 1),
                (node.Row, node.Column + 1), (node.Row + 1, node.Column) }
                .Where(positions.ContainsKey).Select(position => positions[position].Id).ToArray()))).ToArray());
    }

    public DaevanionBoardRules? GetBoardRules(int boardId) => _byId.GetValueOrDefault(boardId);
    public IReadOnlyList<DaevanionBoardRules> ForClass(string classId) => Boards
        .Where(board => board.Board.ClassId == classId).OrderBy(board =>
            Array.IndexOf(DaevanionCatalog.Families.ToArray(), board.Board.FamilyId)).ToArray();

    // User confirmation 2026-10-31: normal stats 1, green/passive 2, blue/active 3,
    // orange 4, including the green/blue/orange stat tiers on Ariel and Azphel.
    public static int Cost(DaevanionNode node) => node.Kind == DaevanionNodeKind.Start ? 0 : node.Quality switch
    {
        DaevanionNodeQuality.Common => 1,
        DaevanionNodeQuality.Rare => 2,
        DaevanionNodeQuality.Legend => 3,
        DaevanionNodeQuality.Unique => 4,
        _ => throw new InvalidDataException("Unqualified Daevanion node cost.")
    };
}
