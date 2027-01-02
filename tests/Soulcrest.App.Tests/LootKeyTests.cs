using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class LootKeyTests
{
    [Theory]
    [InlineData(NetworkFarmDropKind.Item, 210350009, "Item:210350009")]
    [InlineData(NetworkFarmDropKind.SoulCrystal, 2, "SoulCrystal:2")]
    [InlineData(NetworkFarmDropKind.UniversalSoulCrystal, 930500001, "UniversalSoulCrystal:930500001")]
    [InlineData(NetworkFarmDropKind.PetSoul, 17, "PetSoul:17")]
    public void TheSavedTextStaysAsItIsAndCanBeReadAgain(NetworkFarmDropKind kind, int id, string text)
    {
        Assert.Equal(text, new LootKey(kind, id).ToString());
        Assert.Equal(new LootKey(kind, id), LootKey.Parse(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Item:")]
    [InlineData("Item:0")]
    [InlineData("Item: 5")]
    [InlineData("Item:+5")]
    [InlineData("ITEM:5")]
    [InlineData("Kina:5")]
    [InlineData("SoulCrystal:0")]
    [InlineData("SoulCrystal:6")]
    [InlineData("UniversalSoulCrystal:531900009")]
    public void AnythingElseIsNoKey(string? text) => Assert.Null(LootKey.Parse(text));

    [Theory]
    [InlineData("SoulCrystal:1", "en")]
    [InlineData("SoulCrystal:5", "de")]
    public void ACrystalIsNamedLikeItsItem(string text, string language)
    {
        var key = LootKey.Parse(text)!.Value;
        Assert.Equal(MonsterLootItemCatalog.Default.Name(key.Id == 1 ? 531900005 : 531900008, language), key.Name(language));
    }

    [Theory]
    [InlineData("Item:1999999999")]
    [InlineData("PetSoul:999999")]
    public void AnUnknownDropHasNoInventedName(string text) => Assert.Null(LootKey.Parse(text)!.Value.Name("en"));
}
