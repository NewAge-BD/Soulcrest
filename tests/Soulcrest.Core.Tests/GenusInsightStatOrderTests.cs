using Soulcrest.Core.GenusInsight;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class GenusInsightStatOrderTests
{
    private static readonly GenusInsightCatalog Catalog = GenusInsightCatalog.Default;

    [Fact]
    public void EverySlotListsEachStatOnceByHighestRarityThenName()
    {
        foreach (var slot in Catalog.Slots)
        {
            var rows = GenusInsightStatOrder.Rows(Catalog, slot.Genus, slot.Slot, _ => false, stat => stat.LabelEn, StringComparer.Ordinal);
            Assert.Equal(slot.Options.Select(option => option.StatId).Distinct().Order(StringComparer.Ordinal), rows.Select(row => row.StatId).Order(StringComparer.Ordinal));
            var keys = rows.Select(row => (Best: Catalog.Options(slot.Genus, slot.Slot, row.StatId).Max(option => option.Rank), row.LabelEn)).ToArray();
            Assert.Equal(keys.OrderByDescending(key => key.Best).ThenBy(key => key.LabelEn, StringComparer.Ordinal), keys);
        }
    }

    [Fact]
    public void FavoritesLeadUntilPlayerCountsDecideTheOrder()
    {
        var plain = GenusInsightStatOrder.Rows(Catalog, "cogni", 4, _ => false, stat => stat.LabelEn, StringComparer.Ordinal);
        var last = plain[^1].StatId;
        Assert.Equal(last, GenusInsightStatOrder.Rows(Catalog, "cogni", 4, id => id == last, stat => stat.LabelEn, StringComparer.Ordinal)[0].StatId);

        var used = new Dictionary<string, int> { [plain[5].StatId] = 80, [plain[^2].StatId] = 90 };
        var counted = GenusInsightStatOrder.Rows(Catalog, "cogni", 4, id => id == last, stat => stat.LabelEn, StringComparer.Ordinal, used);
        Assert.Equal([plain[^2].StatId, plain[5].StatId, last], counted.Take(3).Select(row => row.StatId));
    }
}
