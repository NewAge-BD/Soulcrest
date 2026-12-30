using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class DaevanionPointPoolsTests
{
    [Fact]
    public void FreeAndSpentPointsAddUpAndAConfirmedZeroStaysZero()
    {
        Assert.Equal(17, DaevanionPointPools.OwnedPoints(Pool(free: 5, spent: 12)));
        Assert.Equal(17, DaevanionPointPools.OwnedPoints(Pool(free: 5, spent: 12, total: 17)));
        Assert.Equal(0, DaevanionPointPools.OwnedPoints(Pool(free: 0, spent: 0, total: 0)));
    }

    [Fact]
    public void UnconfirmedOrContradictoryPoolsStayUnknown()
    {
        Assert.Null(DaevanionPointPools.OwnedPoints(null));
        Assert.Null(DaevanionPointPools.OwnedPoints(Pool(spent: 17))); // Capacity and spent points alone are no budget.
        foreach (var status in new[] { NetworkCombatSourceStatus.Partial, NetworkCombatSourceStatus.Stale, NetworkCombatSourceStatus.Conflict })
            Assert.Null(DaevanionPointPools.OwnedPoints(Pool(total: 17) with { Status = status }));
        Assert.Null(DaevanionPointPools.OwnedPoints(Pool(total: 17, free: -1)));
        Assert.Null(DaevanionPointPools.OwnedPoints(Pool(total: 17, spent: -1)));
        Assert.Null(DaevanionPointPools.OwnedPoints(Pool(total: -1)));
        Assert.Null(DaevanionPointPools.OwnedPoints(Pool(free: 5, spent: 12, total: 18)));
        Assert.Null(DaevanionPointPools.OwnedPoints(Pool(total: 841)));
        Assert.Null(DaevanionPointPools.OwnedPoints(Pool(free: int.MaxValue, spent: int.MaxValue)));
    }

    private static CharacterCombatPointPoolSnapshot Pool(int? free = null, int? spent = null, int? total = null) =>
        new(DaevanionBudgetPool.Normal, free, spent, total, Capacity: 840, Status: NetworkCombatSourceStatus.Complete);
}
