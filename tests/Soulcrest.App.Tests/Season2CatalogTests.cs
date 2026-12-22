using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class Season2CatalogTests
{
    [Theory]
    [InlineData(30202000)]
    [InlineData(40202000)]
    public void DeadEgoWingsCarryTheirOwnBaseEffectsForBothFactions(int id)
    {
        var wing = CombatWingDisplayCatalog.Default.Find(id)!;
        Assert.Equal(("Dead Ego Wings", "Flügel des erloschenen Egos", "Unique"), (wing.NameEn, wing.NameDe, wing.Grade));
        Assert.Equal(new[] { "DefensePierce:500:Points", "HardHit:3:Percent", "Restoration:3:Percent", "IronWall:3:Percent" }, Facts(wing.EquippedEffects));
        Assert.Equal(new[] { "FPMax:200:Points", "Defense:100:Points", "Accuracy:20:Points", "PvEDecreaseDamage:1:Percent" }, Facts(wing.OwnedEffects));
    }

    [Theory]
    [InlineData(13051015, 340102700, 340102708)]
    [InlineData(23051015, 440102700, 440102708)]
    public void HerosPathMatchesTheIngameTooltipAndTheEighthFootstepsStage(int titleId, int familyId, int stageId)
    {
        var title = CombatTitleDisplayCatalog.Default.Find(titleId)!;
        Assert.Equal(("Hero's Path", "Weg des Helden", "Unique", "Defense"), (title.NameEn, title.NameDe, title.Grade, title.EquipCategory));
        Assert.Equal(new[] { "IronWall:3:Percent", "DecreaseDamage:4:Percent", "HPMax:1000:Points" }, Facts(title.EquippedEffects));
        Assert.Equal(new[] { "PvEDecreaseDamage:1:Percent" }, Facts(title.OwnedEffects));
        var family = CombatAchievementDisplayCatalog.Default.Find(familyId)!;
        Assert.Equal(8, family.Stages.Count);
        var stage = family.Stages[^1];
        Assert.Equal(stageId, stage.Id);
        Assert.Equal("Hero's Footsteps VIII", stage.NameEn);
        Assert.Equal("Title: Hero's Path", Assert.Single(stage.Rewards).NameEn);
        Assert.False(stage.HasCompleteRewards);
        Assert.Equal(115000, family.TotalRewards.Single(reward => reward.NameEn == "Kina (Bound)").Quantity);
        Assert.True(CombatAchievementRewardScopes.Default.Allows(familyId, 8));
        Assert.False(CombatAchievementRewardScopes.Default.Allows(familyId, 9));
    }

    [Theory]
    [InlineData(13030037, 322101403)]
    [InlineData(23030037, 422101403)]
    public void WalkingOnAirComesFromTheThirdThinIceStage(int titleId, int stageId)
    {
        var title = CombatTitleDisplayCatalog.Default.Find(titleId)!;
        Assert.Equal(new[] { "BattleMPRegen:27:Points" }, Facts(title.EquippedEffects));
        Assert.Equal(new[] { "MPRegen:5:Points" }, Facts(title.OwnedEffects));
        var route = Assert.Single(CombatTitleUnlockCatalog.Default.Find(titleId)!.Routes);
        Assert.Equal((stageId, "On Thin Ice III"), (route.StageId!.Value, route.NameEn));
    }

    [Fact]
    public void TheObservedThinIceStageHasItsGoalAndRewardWhileLaterStagesStayOpen()
    {
        var family = CombatAchievementDisplayCatalog.Default.Find(422101400)!;
        Assert.Equal(new[] { true, false, false }, family.Stages.Select(stage => stage.HasCompleteRewards));
        Assert.Equal(new[] { 2000L, 20L }, family.Stages[0].Rewards.Select(reward => (long)reward.Quantity!.Value));
        var goals = AchievementProgressThresholdCatalog.Default.FindFamily(422101400)!;
        Assert.True(goals.ModelCurrentState);
        Assert.Equal(new[] { 1L, 2L, 3L }, goals.Stages.Select(stage => stage.Target));
        Assert.Null(AchievementProgressThresholdCatalog.Default.FindFamily(322101400));
    }

    [Fact]
    public void NewDungeonFamiliesHaveBothFactionsThresholdsAndTitleRoutes()
    {
        var display = CombatAchievementDisplayCatalog.Default;
        foreach (var side in new[] { 300000000, 400000000 })
        {
            foreach (var suffix in new[] { 37100100, 37100200, 37100300, 38100100, 38100200, 38100300, 34101500, 35101300 })
            {
                var family = display.Find(side + suffix)!;
                var goals = AchievementProgressThresholdCatalog.Default.FindFamily(family.Id)!;
                Assert.Equal(family.Stages.Select(stage => stage.Id), goals.Stages.Select(stage => stage.Id));
                Assert.Contains(CombatTitleUnlockCatalog.Default.Titles.Values, title => title.Routes.Any(route => route.SourceId == family.Id));
            }
            Assert.Equal(8, display.Achievements.Count(row => row.GroupId == side + 900408));
            Assert.Equal(8, display.Achievements.Count(row => row.GroupId == side + 900409));
        }
    }

    [Fact]
    public void UnknownStageRewardsAreNeverPresentedAsComplete()
    {
        foreach (var family in CombatAchievementDisplayCatalog.Default.Achievements)
        {
            Assert.Equal(family.TotalRewards.Count > 0, family.Stages.Any(stage => !stage.HasCompleteRewards));
            Assert.All(family.Stages.Where(stage => !stage.HasCompleteRewards),
                stage => Assert.All(stage.Rewards, reward => Assert.StartsWith("Title: ", reward.NameEn, StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void OwningANewTitleKeepsTheRosterEstimateAvailable()
    {
        var result = CombatTitleRosterEstimate.Default.Estimate([11010001, 13051015], ownershipComplete: true);
        Assert.True(result.IsEstimated);
        Assert.Contains(13051014, result.MissingIds);
    }

    private static string[] Facts(IEnumerable<CombatTitleDisplayEffect>? effects) => effects!
        .Select(effect => FormattableString.Invariant($"{effect.StatId}:{effect.Value:0.##}:{effect.Unit}")).ToArray();
}
