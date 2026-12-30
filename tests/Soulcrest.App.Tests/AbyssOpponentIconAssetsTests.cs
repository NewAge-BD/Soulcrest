using System.Drawing;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class AbyssOpponentIconAssetsTests
{
    [Theory]
    [InlineData("Gladiator")] [InlineData("Templar")] [InlineData("Ranger")] [InlineData("Assassin")]
    [InlineData("Elementalist")] [InlineData("Sorcerer")] [InlineData("Cleric")] [InlineData("Chanter")] [InlineData("Fighter")]
    public void KnownClassKeysUseExistingBundledOriginalIcons(string classId)
    {
        var asset = AbyssOpponentIconAssets.ClassAsset(classId);
        Assert.Equal($"class-icons/{classId}.png", asset);
        using var cache = new LootOverlayIconCache();
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        Assert.True(cache.Draw(graphics, asset, new(0, 0, 32, 32)));
    }

    [Theory]
    [InlineData(1, "Supreme Commander")] [InlineData(2, "Commander")] [InlineData(3, "Marshal")]
    [InlineData(4, "General")] [InlineData(5, "5-Star Officer")] [InlineData(6, "4-Star Officer")]
    [InlineData(7, "3-Star Officer")] [InlineData(8, "2-Star Officer")] [InlineData(9, "1-Star Officer")]
    [InlineData(10, "First-Class Soldier")] [InlineData(11, "Second-Class Soldier")]
    [InlineData(12, "Third-Class Soldier")] [InlineData(13, "Fourth-Class Soldier")]
    [InlineData(14, "Fifth-Class Soldier")] [InlineData(15, "Sixth-Class Soldier")]
    [InlineData(16, "Seventh-Class Soldier")] [InlineData(17, "Eighth-Class Soldier")]
    [InlineData(18, "Ninth-Class Soldier")] [InlineData(19, "Trainee")]
    public void ActualNativeGradeUsesTheOriginalOrdinalRatherThanThePointsStageIndex(int grade, string label)
    {
        var asset = AbyssOpponentIconAssets.RankAsset(grade);
        Assert.Equal($"abyss-rank-icons/rank-{grade:00}.png", asset);
        Assert.Equal(label, Assert.Single(AbyssRankCatalog.Default.Stages, stage => stage.IconAsset == asset).NameEn);
        using var cache = new LootOverlayIconCache();
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        Assert.True(cache.Draw(graphics, asset, new(0, 0, 32, 32)));
    }

    [Theory]
    [InlineData(null, null)] [InlineData("", 0)] [InlineData("Brawler", 20)]
    [InlineData("cleric", -1)] [InlineData("../Cleric", int.MaxValue)]
    public void UnknownMetadataNeverInventsAClassOrRankIcon(string? classId, int? grade)
    {
        Assert.Null(AbyssOpponentIconAssets.ClassAsset(classId));
        Assert.Null(AbyssOpponentIconAssets.RankAsset(grade));
    }
}
