using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class DaevanionMinimumTests
{
    private const int Aura = 17150000, Bolt = 17060000;

    [Fact]
    public void SharedPathsAreChargedOnceAndLockedBoardsAreExcluded()
    {
        Assert.Equal(0, DaevanionMinimum.Points("Cleric", new Dictionary<int, int>()));
        Assert.Equal(7, DaevanionMinimum.Points("Cleric", new Dictionary<int, int> { [Aura] = 1 }, 12));
        Assert.Equal(8, DaevanionMinimum.Points("Cleric", new Dictionary<int, int> { [Bolt] = 1 }, 12));
        Assert.Equal(11, DaevanionMinimum.Points("Cleric", new Dictionary<int, int> { [Aura] = 1, [Bolt] = 1 }, 12));
        Assert.Equal(6, DaevanionMinimum.Points("Cleric", new Dictionary<int, int> { [Aura] = 1 }));
        Assert.Null(DaevanionMinimum.Points("Cleric", new Dictionary<int, int> { [Aura] = 4 }, 39));
        Assert.Equal(35, DaevanionMinimum.Points("Cleric", new Dictionary<int, int> { [Aura] = 4 }));
        Assert.Equal(37, DaevanionMinimum.Points("Cleric", new Dictionary<int, int> { [Bolt] = 4 }));
    }

    [Fact]
    public void ExcludedSkillsForceADetourAndRepeatedNodesCountOnOneBoard()
    {
        var levels = new Dictionary<int, int> { [17350000] = 1 };
        Assert.Equal(9, DaevanionMinimum.Points("Cleric", levels, 12));
        levels[17750000] = 0;
        Assert.Equal(10, DaevanionMinimum.Points("Cleric", levels, 12));
        var repeated = new Dictionary<int, int> { [17760000] = 2 };
        Assert.Null(DaevanionMinimum.Points("Cleric", repeated, 12));
        Assert.NotNull(DaevanionMinimum.Points("Cleric", repeated, 20));
        Assert.Throws<OperationCanceledException>(() =>
            DaevanionMinimum.Points("Cleric", repeated, 20, new CancellationToken(true)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void PartialTargets(int level)
    {
        var levels = DaevanionCatalog.Default.Skills.Where(s => s.ClassId == "Cleric").ToDictionary(s => s.Id, _ => level);
        var points = DaevanionMinimum.Points("Cleric", levels);
        Assert.InRange(points!.Value, 56 * level, 570);
    }

    [Fact]
    public void AllSkillLevelsUseTheSharedPool()
    {
        var levels = DaevanionCatalog.Default.Skills.Where(s => s.ClassId == "Cleric").ToDictionary(s => s.Id, _ => 4);
        var points = DaevanionMinimum.Points("Cleric", levels);
        Assert.InRange(points!.Value, 224, 570);
    }
}
