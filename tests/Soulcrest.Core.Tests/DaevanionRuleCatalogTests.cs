using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class DaevanionRuleCatalogTests
{
    [Fact]
    public void QualifiedRulesKeepAllBoardsCostsLevelsAndSymmetricOrthogonalEdges()
    {
        var catalog = DaevanionRuleCatalog.Default;
        Assert.Equal(54, catalog.Boards.Count);
        foreach (var classId in DaevanionCatalog.Default.Classes.Select(row => row.Id))
        {
            var boards = catalog.ForClass(classId);
            Assert.Equal(new[] { 12, 20, 30, 40, 45, 45 }, boards.Select(board => board.MinimumLevel));
            Assert.Equal(new[] { 134, 134, 134, 168, 232, 232 }, boards.Select(board => board.MaximumCost));
            Assert.Equal(570, boards.Where(board => board.Pool == DaevanionBudgetPool.Normal).Sum(board => board.MaximumCost));
            foreach (var board in boards)
            {
                Assert.Same(board, catalog.GetBoardRules(board.Board.Id));
                var byId = board.Nodes.ToDictionary(node => node.Node.Id);
                Assert.Equal(0, board.Nodes.Single(node => node.Node.Kind == DaevanionNodeKind.Start).Cost);
                foreach (var node in board.Nodes)
                    foreach (var next in node.NeighborIds)
                    {
                        Assert.Contains(node.Node.Id, byId[next].NeighborIds);
                        Assert.Equal(1, Math.Abs(node.Node.Row - byId[next].Node.Row) + Math.Abs(node.Node.Column - byId[next].Node.Column));
                    }
            }
        }
    }
}
