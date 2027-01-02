using System.Collections.Immutable;

namespace Soulcrest.App.Services;

/// <summary>A local committed timeline fact and the market assumptions captured with its own activity.</summary>
public sealed record CommittedLootFact(string CanonicalSessionId, string ProfileId,
    LootTrackerTimelineEvent Fact, ExchangeMarketProfileSettings MarketProfile);

public interface ICommittedLootFactSource
{
    LootTrackerSnapshot Snapshot { get; }
    event Action? Changed;
    event Action<CommittedLootFact>? LootFactCommitted;
    event Action<string>? SessionDeleted;
    /// <summary>Called once as soon as all saved receipts are read. Before that no session may be deleted automatically.</summary>
    void UseFinalMarketValues(Func<LootTrackerSession, LootSessionMarketValue?> value) { }
}

public enum ExchangeLootValueStatus { Pending, Estimated, ReferenceOnly, Unknown }

/// <summary>External item-template estimate; never an own observed sale or wallet transaction.</summary>
public sealed record ExchangeLootValuationEntry(string SessionId, string ProfileId, string FactId,
    int ItemId, long Quantity, DateTimeOffset DroppedAt, ExchangeMarketProfileSettings Model,
    ExchangeLootValueStatus Status)
{
    public const string Provider = "aion2.exchange";
    public string Source { get; init; } = Provider;
    public string? ServerName { get; init; }
    public decimal? UnitPrice { get; init; }
    /// <summary>
    /// What an expensive equipment offer counts after the comparison with its usual price, frozen once (user decision 2027-01-01).
    /// Null before the comparison and for everything that needs none; such receipts keep their former file format.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CheckedUnitPrice { get; init; }
    public long? GrossKina { get; init; }
    public long? NetKina { get; init; }
    public int? Listings { get; init; }
    public DateTimeOffset? SourceCapturedAt { get; init; }
    public DateTimeOffset? FetchedAt { get; init; }
    public DateTimeOffset? ValuedAt { get; init; }
    public string? UnknownReason { get; init; }
    public DateTimeOffset? NextAttemptAt { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key => FactId + ":" + ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record ExchangeLootValuationSnapshot(ImmutableArray<ExchangeLootValuationEntry> Entries,
    string Status, bool StatusIsError, bool OnlineEnabled, int PendingCount)
{
    /// <summary>Sessions with a final value, whose receipts are therefore not part of <see cref="Entries"/>.</summary>
    public int SettledSessions { get; init; }
    public int SettledReceipts { get; init; }
}

public static class ExchangeLootValuation
{
    public static bool Eligible(LootTrackerLoot row) => row.Kind == LootTrackerLootKind.Item && row.Quantity > 0
        && LootKey.TryItem(row.Id, out var id) && !MonsterLootItemCatalog.Default.IsUnsellable(id);

    public static ExchangeLootValuationEntry? Evaluate(ExchangeLootValuationEntry entry,
        ExchangeMarketQuote quote, DateTimeOffset now, string? serverName = null)
    {
        if (entry.Status != ExchangeLootValueStatus.Pending || !entry.Model.HasServerSelection || !entry.Model.HasValidFees
            || quote.ServerId != entry.Model.ServerId || quote.ItemId != entry.ItemId || quote.UnitPrice <= 0
            || quote.Listings <= 0 || !ExchangeMarketCache.IsUsable(quote, now) || entry.Quantity <= 0) return null;
        try
        {
            var gross = checked((long)decimal.Floor(quote.UnitPrice * entry.Quantity));
            var reference = MonsterLootItemCatalog.Default.IsGear(entry.ItemId);
            var net = entry.Model.Net(quote.UnitPrice, entry.Quantity);
            return entry with
            {
                Status = reference ? ExchangeLootValueStatus.ReferenceOnly : ExchangeLootValueStatus.Estimated,
                ServerName = serverName, UnitPrice = quote.UnitPrice, GrossKina = gross, NetKina = net,
                Listings = quote.Listings, SourceCapturedAt = quote.CapturedAt, FetchedAt = quote.FetchedAt,
                ValuedAt = now, UnknownReason = null, NextAttemptAt = null,
            };
        }
        catch (OverflowException) { return null; }
    }
}
