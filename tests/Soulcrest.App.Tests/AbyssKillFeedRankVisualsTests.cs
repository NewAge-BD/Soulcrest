using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class AbyssKillFeedRankVisualsTests
{
    [Fact]
    public void ExplicitNativeGradesHaveStrictlyIncreasingStrengthAndMovementTowardsGradeOne()
    {
        var previousStrength = 0d;
        var previousMotion = 0d;
        for (var grade = 19; grade >= 1; grade--)
        {
            var treatment = Assert.IsType<AbyssKillFeedRankVisuals.Treatment>(AbyssKillFeedRankVisuals.ForGrade(grade));
            Assert.InRange(treatment.Strength, .01, 1);
            Assert.InRange(treatment.MotionIntensity, .01, 1);
            Assert.True(treatment.Strength > previousStrength);
            Assert.True(treatment.MotionIntensity > previousMotion);
            previousStrength = treatment.Strength;
            previousMotion = treatment.MotionIntensity;
        }
    }

    [Theory]
    [InlineData(19, LootItemRarity.Unique)] [InlineData(10, LootItemRarity.Unique)]
    [InlineData(9, LootItemRarity.Epic)] [InlineData(5, LootItemRarity.Epic)]
    [InlineData(4, LootItemRarity.Mythic)] [InlineData(2, LootItemRarity.Mythic)]
    [InlineData(1, LootItemRarity.Special)]
    public void RankColorGroupsAreAnOverlayPaletteIndependentOfItemOrPointsClassification(int grade, LootItemRarity palette)
    {
        var treatment = Assert.IsType<AbyssKillFeedRankVisuals.Treatment>(AbyssKillFeedRankVisuals.ForGrade(grade));
        Assert.Equal(LootRarityVisuals.Accent(palette), treatment.Accent);
    }

    [Theory]
    [InlineData(null)] [InlineData(0)] [InlineData(-1)] [InlineData(20)] [InlineData(int.MaxValue)]
    public void UnknownOrUnsupportedGradeNeverProducesRankLighting(int? grade) =>
        Assert.Null(AbyssKillFeedRankVisuals.ForGrade(grade));
}
