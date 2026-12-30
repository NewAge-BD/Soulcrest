using Soulcrest.Core.Pantheon;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class PantheonCatalogTests
{
    [Fact]
    public void DisplayCollectionHasExactly136GlobalAnd114PerKnownFactionWithoutInternalRows()
    {
        var catalog = PantheonCatalog.Default;
        Assert.Equal(26425393, catalog.MetadataBuild);
        Assert.Equal(136, catalog.Items.Count);
        Assert.Equal(136, catalog.Items.Select(item => item.Id).Distinct().Count());
        Assert.Equal(105, catalog.Items.Count(item => item.Category == PantheonDecorCategory.Artwork));
        Assert.Equal(26, catalog.Items.Count(item => item.Category == PantheonDecorCategory.Statue));
        Assert.Equal(5, catalog.Items.Count(item => item.Category == PantheonDecorCategory.Colossus));
        foreach (var faction in new[] { "elyos", "asmodian" })
        {
            var own = catalog.Items.Where(item => item.IncludesFaction(faction)).ToArray();
            Assert.Equal(114, own.Length);
            Assert.Equal(88, own.Count(item => item.Category == PantheonDecorCategory.Artwork));
            Assert.Equal(22, own.Count(item => item.Category == PantheonDecorCategory.Statue));
            Assert.Equal(4, own.Count(item => item.Category == PantheonDecorCategory.Colossus));
        }
        Assert.DoesNotContain(catalog.Items, item => item.IncludesFaction(null));
        Assert.DoesNotContain(catalog.Items, item => item.IncludesFaction("unknown"));
        Assert.Null(catalog.Find(1)); Assert.Null(catalog.Find(2)); Assert.Null(catalog.Find(-1));
    }

    [Theory]
    [InlineData(53, 514310053, 4, "Artwork: Dying Dramata's Nest", "Illusion", "Life", "Wisdom")]
    [InlineData(122, 514310122, 4, "Artwork: Cradle of Nihility", "Destiny", "Life", "Wisdom")]
    [InlineData(144, 514310126, 4, "Artwork: Executioner Dramos", "Destiny", "Illusion", "Life")]
    [InlineData(145, 514310127, 4, "Artwork: Turncoat Ducal", "Illusion", "Life", "Wisdom")]
    [InlineData(146, 514310128, 4, "Artwork: Ravager Marakha", "Destiny", "Illusion", "Wisdom")]
    [InlineData(202, 514310202, 5, "Artwork: Wrathful Ferocious Horn Den", "Destiny", "Illusion", "Wisdom")]
    [InlineData(203, 514310203, 5, "Artwork: Wrathful Fire Temple", "Destiny", "Life", "Wisdom")]
    [InlineData(204, 503700137, 5, "Artwork: Wrathful Cradle of Nihility", "Destiny", "Life", "Wisdom")]
    [InlineData(205, 503700138, 5, "Artwork: Wrathful Dying Dramata's Nest", "Illusion", "Life", "Wisdom")]
    public void Season2DungeonArtworksAreInTheCollection(int id, int itemId, int grade, string name, params string[] gods)
    {
        var item = PantheonCatalog.Default.Find(id)!;
        Assert.Equal((itemId, grade, name), (item.ItemId, item.Grade, item.NameEn));
        Assert.Equal(gods.Select(god => new PantheonGodEffect(god, grade)), item.Effects);
        Assert.True(item.IncludesFaction("elyos")); Assert.True(item.IncludesFaction("asmodian"));
    }

    [Theory]
    [InlineData(1025, 534320026, 2, 8, "Statue: Soulreaper Rathman", "Death", "Freedom")]
    [InlineData(1027, 534320028, 2, 8, "Statue: Sealed Sura", "Death", "Space")]
    [InlineData(1033, 534320034, 2, 8, "Statue: Sharp Aulak", "Freedom", "Space")]
    [InlineData(1035, 534320036, 2, 8, "Statue: Mutated Ulgorn", "Death", "Space")]
    [InlineData(1056, 534320057, 3, 10, "Statue: Enraged Reda", "Freedom", "Space")]
    [InlineData(1057, 534320058, 3, 10, "Statue: Warden Santras", "Death", "Space")]
    public void StatuesOfTheDecemberClientAreInTheCollection(int id, int itemId, int grade, int amount, string name, params string[] gods)
    {
        var item = PantheonCatalog.Default.Find(id)!;
        Assert.Equal((itemId, grade, name, PantheonDecorCategory.Statue), (item.ItemId, item.Grade, item.NameEn, item.Category));
        Assert.Equal(gods.Select(god => new PantheonGodEffect(god, amount)), item.Effects);
        Assert.True(item.IncludesFaction("elyos")); Assert.True(item.IncludesFaction("asmodian"));
    }

    [Fact]
    public void NativeSlotsKeepTheExactCategoryMembershipAnd12Artwork4Statue1ColossusCapacity()
    {
        var slots = PantheonCatalog.Default.Slots;
        Assert.Equal(Enumerable.Range(1, 17), slots.Select(slot => slot.Id));
        Assert.Equal(Enumerable.Range(1, 12), slots.Where(slot => slot.Category == PantheonDecorCategory.Artwork).Select(slot => slot.Id));
        Assert.Equal(Enumerable.Range(13, 4), slots.Where(slot => slot.Category == PantheonDecorCategory.Statue).Select(slot => slot.Id));
        Assert.Equal(17, Assert.Single(slots, slot => slot.Category == PantheonDecorCategory.Colossus).Id);
    }

    [Fact]
    public void ReciprocalItemIdentityAndNamedDisplayEffectsRemainSeparateFromPossession()
    {
        var artwork = PantheonCatalog.Default.Find(10)!;
        Assert.Equal(534310010, artwork.ItemId); Assert.Equal("Artwork: Quai Merchants", artwork.Name("en"));
        Assert.Equal(PantheonDecorCategory.Artwork, artwork.Category); Assert.Equal(2, artwork.Grade);
        Assert.True(artwork.IncludesFaction("asmodian")); Assert.False(artwork.IncludesFaction("elyos"));
        Assert.Equal(new[] { new PantheonGodEffect("Illusion", 2), new PantheonGodEffect("Life", 2) }, artwork.Effects);
        var shulak = PantheonCatalog.Default.Find(11)!;
        Assert.Equal(3, shulak.EffectAmount("Illusion")); Assert.Equal(3, shulak.EffectAmount("Destiny"));
        var colossus = PantheonCatalog.Default.Find(5010)!;
        Assert.Equal(534330011, colossus.ItemId); Assert.Equal(4, colossus.Grade);
        Assert.Equal(PantheonDecorCategory.Colossus, colossus.Category);
        Assert.Equal(new[] { new PantheonGodEffect("Destruction", 45), new PantheonGodEffect("Justice", 45), new PantheonGodEffect("Time", 45) }, colossus.Effects);
        Assert.Equal(0, colossus.EffectAmount("Attack")); Assert.Equal(0, colossus.EffectAmount("Light"));
    }

    [Fact]
    public void MetadataHasOnlyNamedGodPointEffectsAndNeverNativeWireOrCombatConversionRules()
    {
        var gods = new[] { "Justice", "Freedom", "Illusion", "Life", "Time", "Destruction", "Death", "Wisdom", "Destiny", "Space" };
        var catalog = PantheonCatalog.Default;
        Assert.All(catalog.Items, item =>
        {
            Assert.NotEmpty(item.Effects); Assert.True(item.ItemId > 0);
            Assert.All(item.Effects, effect => { Assert.Contains(effect.StatId, gods); Assert.True(effect.Amount > 0); });
            Assert.Equal(item.Effects.Count, item.Effects.Select(effect => effect.StatId).Distinct().Count());
            Assert.DoesNotContain('\uFFFD', item.NameDe); Assert.DoesNotContain('\uFFFD', item.NameEn);
            Assert.False(string.IsNullOrWhiteSpace(item.NameDe)); Assert.False(string.IsNullOrWhiteSpace(item.NameEn));
        });
        Assert.Equal(gods.OrderBy(id => id), catalog.Items.SelectMany(item => item.Effects).Select(effect => effect.StatId).Distinct().OrderBy(id => id));
    }

    [Fact]
    public void EveryDecorationHasItsOwnImageAndCatalogCollectionsAreFrozen()
    {
        var catalog = PantheonCatalog.Default;
        Assert.All(catalog.Items, item =>
        {
            Assert.StartsWith("pantheon/p-", item.IconPath); Assert.EndsWith(".png", item.IconPath);
            Assert.DoesNotContain("..", item.IconPath); Assert.DoesNotContain(':', item.IconPath);
        });
        Assert.Throws<NotSupportedException>(() => ((IList<PantheonDecor>)catalog.Items).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<PantheonDecorSlot>)catalog.Slots).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<PantheonGodEffect>)catalog.Find(5010)!.Effects).Clear());
    }
}
