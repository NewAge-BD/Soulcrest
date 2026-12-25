namespace Soulcrest.Core.GenusInsight;

/// <summary>Row order of the stats one slot can roll (user decision 2026-12-25): favorites, then highest rarity, then name.</summary>
public static class GenusInsightStatOrder
{
    /// <param name="usage">
    /// Players per stat for this slot. No public source shows other players' Genus rolls yet; once counts exist, they
    /// decide the order of all rows, the most used stat first and stats nobody uses last.
    /// </param>
    public static IReadOnlyList<GenusInsightStatDefinition> Rows(GenusInsightCatalog catalog, string genus, int slot,
        Func<string, bool> isFavorite, Func<GenusInsightStatDefinition, string> label, IComparer<string> names,
        IReadOnlyDictionary<string, int>? usage = null) =>
        catalog.Options(genus, slot).GroupBy(option => option.StatId, StringComparer.Ordinal)
            .Select(group => (Stat: catalog.FindStat(group.Key)!, Best: group.Max(option => option.Rank)))
            .OrderByDescending(row => usage?.GetValueOrDefault(row.Stat.StatId) ?? 0)
            .ThenByDescending(row => isFavorite(row.Stat.StatId))
            .ThenByDescending(row => row.Best)
            .ThenBy(row => label(row.Stat), names)
            .Select(row => row.Stat).ToArray();
}
