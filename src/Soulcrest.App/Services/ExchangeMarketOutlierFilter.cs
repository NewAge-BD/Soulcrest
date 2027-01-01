namespace Soulcrest.App.Services;

/// <summary>
/// User request 2026-12-31: single absurd equipment offers (real-money transfers) must not count as session value.
/// Thirty days are used because such an offer can stay listed longer than half a week and then dominates a 7-day median.
/// </summary>
internal static class ExchangeMarketOutlierFilter
{
    /// <summary>Cheaper offers cannot distort a session noticeably and need no history request.</summary>
    internal const decimal MinimumCheckedPrice = 100_000m;
    internal const decimal MaximumFactor = 3m;
    /// <summary>The provider observes hourly: less than one listed day proves no usual price.</summary>
    internal const int MinimumSamples = 24;
    /// <summary>
    /// One long-standing offer keeps one price and must never confirm itself. Twelve real histories of 2026-12-31,
    /// also of rare equipment listed for only two days, had at least five.
    /// </summary>
    internal const int MinimumPrices = 4;

    internal readonly record struct Result(decimal? UnitPrice, bool Replaced);

    internal static bool NeedsReference(bool equipment, decimal unitPrice) => equipment && unitPrice >= MinimumCheckedPrice;

    internal static bool Sufficient(ExchangeMarketReferencePrice? reference) => reference is
        { Samples: >= MinimumSamples, Prices: >= MinimumPrices, MedianUnitPrice: > 0 };

    /// <summary>Null means an expensive offer without enough history: unknown, never counted.</summary>
    internal static Result Check(bool equipment, decimal unitPrice, ExchangeMarketReferencePrice? reference)
    {
        if (!NeedsReference(equipment, unitPrice)) return new(unitPrice, false);
        if (!Sufficient(reference)) return new(null, false);
        return unitPrice / MaximumFactor > reference!.MedianUnitPrice ? new(reference.MedianUnitPrice, true) : new(unitPrice, false);
    }
}
