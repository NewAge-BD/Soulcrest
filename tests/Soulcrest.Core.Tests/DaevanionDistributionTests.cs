using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class DaevanionDistributionTests
{
    // S 1 2 3 4   (row 2), 5 below 1, 6 below 5, 7 below 3
    private static DaevanionBoard Board(int id = 71, int offset = 0)
    {
        DaevanionNode Node(int n, int row, int column, DaevanionNodeQuality quality = DaevanionNodeQuality.Common) => new()
        { Id = offset + n, Row = row, Column = column, Quality = quality, Kind = n == 100 ? DaevanionNodeKind.Start : DaevanionNodeKind.Stat };
        return new()
        {
            Id = id, ClassId = "Cleric", FamilyId = "nezekan",
            Nodes = [Node(100, 2, 1), Node(1, 2, 2), Node(2, 2, 3), Node(3, 2, 4), Node(4, 2, 5, DaevanionNodeQuality.Legend),
                Node(5, 3, 2), Node(6, 4, 2), Node(7, 3, 4, DaevanionNodeQuality.Rare)]
        };
    }
    private static HashSet<int> Set(params int[] ids) => [.. ids];

    [Fact]
    public void PurchasesFollowThePathToSkillNodesFirst()
    {
        var result = DaevanionDistribution.Calculate([Board()], Set(1, 2, 3, 4, 5, 6), Set(100), 20, Set(4));
        Assert.Equal([1, 2, 3, 4, 5, 6], result.Purchases);
        Assert.Equal(1, result.NextPurchase); Assert.Equal([1], result.Buyable); Assert.Null(result.NextRefund);
        Assert.Equal(8, result.OpenCost); Assert.Equal(0, result.Shortage); Assert.False(result.Done);
        // The player may start elsewhere; the next step adapts.
        result = DaevanionDistribution.Calculate([Board()], Set(1, 2, 3, 4, 5, 6), Set(1, 5), 18, Set(4));
        Assert.Equal(2, result.NextPurchase); Assert.Equal(Set(2, 6), result.Buyable);
    }

    [Fact]
    public void NodesOutsideThePlanStayWhileThePointsSuffice()
    {
        var result = DaevanionDistribution.Calculate([Board()], Set(1, 2), Set(1, 5, 6), 1);
        Assert.Empty(result.Refunds); Assert.Equal([5, 6], result.Outside); Assert.Equal(2, result.NextPurchase);
        result = DaevanionDistribution.Calculate([Board()], Set(1, 2), Set(1, 2, 5, 6), 0);
        Assert.True(result.Done); Assert.Empty(result.Refunds);
    }

    [Fact]
    public void OnlyNecessaryRefundsAreSuggestedFromTheOutsideInwards()
    {
        var result = DaevanionDistribution.Calculate([Board()], Set(1, 2), Set(1, 5, 6), 0);
        Assert.Equal([6], result.Refunds); Assert.Equal(6, result.NextRefund); Assert.Null(result.NextPurchase); Assert.Empty(result.Buyable);
        result = DaevanionDistribution.Calculate([Board()], Set(1, 2, 3), Set(1, 5, 6), 0);
        Assert.Equal([6, 5], result.Refunds);
        // One large refund replaces several small ones.
        result = DaevanionDistribution.Calculate([Board()], Set(1, 5, 6), Set(1, 2, 3, 7), 0);
        Assert.Equal([7], result.Refunds);
    }

    [Fact]
    public void APlannedNodeHangingOnAnUnplannedOneIsRefundedAndBoughtAgain()
    {
        // 3 is planned through 7's side only in theory: here 2 is unplanned but carries 3.
        var ring = Board() with { Nodes = [.. Board().Nodes, new DaevanionNode { Id = 8, Row = 1, Column = 1, Quality = DaevanionNodeQuality.Common, Kind = DaevanionNodeKind.Stat },
            new DaevanionNode { Id = 9, Row = 1, Column = 2, Quality = DaevanionNodeQuality.Common, Kind = DaevanionNodeKind.Stat },
            new DaevanionNode { Id = 10, Row = 1, Column = 3, Quality = DaevanionNodeQuality.Common, Kind = DaevanionNodeKind.Stat }] };
        var target = Set(8, 9, 10, 2);
        var active = Set(1, 2);
        int free = 2, steps = 0;
        while (true)
        {
            var result = DaevanionDistribution.Calculate([ring], target, active, free);
            if (result.Done) break;
            Assert.True(++steps < 20);
            Assert.Equal(0, result.Shortage);
            if (result.NextRefund is int refund) { Assert.True(active.Remove(refund)); free++; }
            else { Assert.True(active.Add(result.NextPurchase!.Value)); free--; }
        }
        Assert.Equal(target, active); Assert.Equal(0, free);
    }

    [Fact]
    public void ANodeBesideOneThatHasToGoWaitsForItsPlannedConnection()
    {
        // S X   X has to go; B touches X and the planned A.
        // A B
        DaevanionNode Node(int id, int row, int column) => new() { Id = id, Row = row, Column = column,
            Quality = DaevanionNodeQuality.Common, Kind = id == 100 ? DaevanionNodeKind.Start : DaevanionNodeKind.Stat };
        var board = Board() with { Nodes = [Node(100, 1, 1), Node(1, 1, 2), Node(2, 2, 1), Node(3, 2, 2)] };
        var result = DaevanionDistribution.Calculate([board], Set(2, 3), Set(1), 1);
        Assert.Equal([1], result.Refunds); Assert.Equal(Set(2), result.Buyable); Assert.Equal(Set(3), result.Held);
        // Once nothing has to go, both ways are fine.
        result = DaevanionDistribution.Calculate([board], Set(2, 3), Set(1), 2);
        Assert.Empty(result.Refunds); Assert.Equal(Set(2, 3), result.Buyable); Assert.Empty(result.Held);
    }

    [Fact]
    public void ConnectionsAreBoughtFirstInsteadOfRefundingPlannedNodes()
    {
        // Zikel as reported on 2026-12-24: 16 planned nodes hung on unplanned ones and were all marked for a refund.
        var board = DaevanionCatalog.Default.GetBoard("Cleric", "zikel")!;
        int top = board.Nodes.Min(n => n.Row), left = board.Nodes.Min(n => n.Column);
        HashSet<int> Nodes(params int[][] rows) => rows.SelectMany((columns, row) => columns.Select(column =>
            board.Nodes.Single(n => n.Row == top + row && n.Column == left + column - 1).Id)).ToHashSet();
        var active = Nodes([1, 2, 8, 9, 10, 11], [1, 3, 5, 11], [1, 2, 3, 5, 6, 7, 11], [1, 3, 4, 5, 7, 9, 11], [2, 3, 5, 9, 10, 11], [2, 5, 6, 7, 10],
            [1, 2, 5, 7, 9, 10, 11], [1, 7, 8, 9], [4, 5, 6, 7, 9, 10, 11], [4, 9, 11], [1, 2, 3, 4, 5, 6, 8, 9, 11]);
        var target = Nodes([1, 2, 3, 8, 9, 10, 11], [1, 3, 11], [1, 5, 6, 7, 11], [1, 3, 4, 5, 7, 9, 11], [1, 2, 3, 5, 9, 10, 11], [2, 5, 6, 7, 10],
            [1, 2, 5, 7, 9, 10, 11], [1, 5, 7, 8, 9], [4, 5, 9, 10, 11], [4, 9, 11], [1, 2, 3, 4, 6, 7, 8, 9, 11]);
        var cost = DaevanionRuleCatalog.NodesOf(board).ToDictionary(r => r.Node.Id, r => r.Cost);
        var outside = active.Except(target).ToHashSet();
        var missing = target.Except(active).ToHashSet();
        Assert.Equal(6, outside.Count); Assert.Equal(4, missing.Count);
        int free = Math.Max(0, missing.Sum(id => cost[id]) - outside.Sum(id => cost[id])), steps = 0, temporary = 0;
        var first = DaevanionDistribution.Calculate([board], target, active, free, shown: board.Id);
        Assert.Equal(missing, first.Purchases.ToHashSet()); Assert.Equal(0, first.Shortage);
        Assert.Subset(outside, first.Refunds.ToHashSet());
        while (DaevanionDistribution.Calculate([board], target, active, free, shown: board.Id) is { Done: false } result)
        {
            Assert.True(++steps <= 12);
            if (result.Temporary) temporary++;
            if (result.NextRefund is int refund) { Assert.True(result.Temporary || outside.Contains(refund)); active.Remove(refund); free += cost[refund]; }
            else { active.Add(result.NextPurchase!.Value); free -= cost[result.NextPurchase.Value]; }
            Assert.True(free >= 0);
        }
        // One dearer connection cannot be paid with the unplanned nodes of this board alone.
        Assert.InRange(temporary, 0, 1);
        Assert.Subset(active, target);
    }

    [Fact]
    public void MissingAndUnknownPointsAreNeverGuessed()
    {
        var result = DaevanionDistribution.Calculate([Board()], Set(1, 2, 3, 4), Set(1, 5), 1);
        Assert.Equal(3, result.Shortage); Assert.Equal(5, result.NextRefund);
        result = DaevanionDistribution.Calculate([Board()], Set(1, 2, 3, 4), Set(1), 0);
        Assert.Null(result.NextPurchase); Assert.Empty(result.Buyable); Assert.Equal(5, result.Shortage);
        result = DaevanionDistribution.Calculate([Board()], Set(1, 2, 3, 4), Set(1, 5), null);
        Assert.Empty(result.Refunds); Assert.Equal(2, result.NextPurchase); Assert.Equal(0, result.Shortage); Assert.Null(result.Free);
    }

    [Fact]
    public void TheOpenBoardComesFirstUnlessPointsAreShort()
    {
        DaevanionBoard[] boards = [Board(), Board(72, 200)];
        var target = Set(1, 2, 201, 202);
        Assert.Equal(1, DaevanionDistribution.Calculate(boards, target, Set(), 9, Set(2), 71).NextPurchase);
        Assert.Equal(201, DaevanionDistribution.Calculate(boards, target, Set(), 9, Set(2), 72).NextPurchase);
        Assert.Equal(1, DaevanionDistribution.Calculate(boards, target, Set(), 2, Set(2), 72).NextPurchase);
        Assert.Equal(1, DaevanionDistribution.Calculate(boards, target, Set(201, 202), 9, null, 72).NextPurchase);
    }

    [Fact]
    public void FollowingEverySuggestionReachesRealPlans()
    {
        var random = new Random(4);
        foreach (var classId in new[] { "Cleric", "Fighter" })
        {
            var boards = DaevanionCatalog.Default.Boards.Where(b => b.ClassId == classId && b.FamilyId is "nezekan" or "zikel" && b.ClassId == classId).ToArray();
            var rules = boards.SelectMany(DaevanionRuleCatalog.NodesOf).ToDictionary(r => r.Node.Id);
            HashSet<int> Route(int budget)
            {
                var nodes = rules.Values.Where(r => r.Node.Kind == DaevanionNodeKind.Start).Select(r => r.Node.Id).ToHashSet();
                while (nodes.SelectMany(id => rules[id].NeighborIds).Where(id => !nodes.Contains(id) && rules[id].Cost <= budget).ToArray() is { Length: > 0 } next)
                { int id = next[random.Next(next.Length)]; nodes.Add(id); budget -= rules[id].Cost; }
                return nodes;
            }
            for (int run = 0; run < 6; run++)
            {
                var active = Route(60);
                var target = Route(60);
                // Every second run leaves no point to spare, as in the game once all points are assigned.
                int free = (run % 2 == 0 ? 62 : 60) - active.Sum(id => rules[id].Cost), steps = 0;
                while (DaevanionDistribution.Calculate(boards, target, active, free, shown: boards[run % 2].Id) is { Done: false } result)
                {
                    Assert.True(++steps < 200);
                    Assert.DoesNotContain(result.Refunds, target.Contains);
                    Assert.Equal(result.Temporary, result.NextRefund is int back && target.Contains(back));
                    int id = result.NextRefund ?? result.NextPurchase!.Value;
                    if (result.NextRefund is null) { Assert.True(active.Add(id)); free -= rules[id].Cost; }
                    else { Assert.True(active.Remove(id)); free += rules[id].Cost; }
                    Assert.True(free >= 0);
                    var seen = active.Where(i => rules[i].Node.Kind == DaevanionNodeKind.Start).ToHashSet();
                    var queue = new Queue<int>(seen);
                    while (queue.TryDequeue(out int at)) foreach (int n in rules[at].NeighborIds) if (active.Contains(n) && seen.Add(n)) queue.Enqueue(n);
                    Assert.Equal(active.Count, seen.Count);
                }
                Assert.True(target.IsSubsetOf(active));
            }
        }
    }
}
