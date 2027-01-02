using System.Collections.Immutable;

namespace Soulcrest.App.Services;

/// <summary>Why a tradeable drop has no value. For several drops of one item the last applicable reason is named.</summary>
public enum LootValueGap { None, Pending, NotRecorded, NoServer, TradeUnknown, NoOffer, Unverified }

/// <summary>Net market estimate of one item in one session; a gap says that some of its drops are not included.</summary>
public sealed record LootItemMarketValue(long? NetKina, long MissingQuantity, LootValueGap Gap);

/// <summary>Only items that can be sold have a row; bound items, currencies and Common gear have none.</summary>
public sealed record LootSessionMarketValue(ImmutableDictionary<string, LootItemMarketValue> Items,
    DateTimeOffset? OldestPriceAt, DateTimeOffset? NewestPriceAt)
{
    /// <summary>Whether another 30-day reference price could change these values.</summary>
    internal bool DependsOnEvidence { get; init; }
}

/// <summary>
/// Market values of saved sessions from their frozen receipts. Receipts hold the raw offer and, for expensive equipment, the
/// price it counts after its one comparison with the usual price. Until that comparison exists the RMT filter applies when
/// reading, like the rule for Common gear (user decisions 2026-12-31, 2027-01-01). A drop without an offer at its time stays
/// unknown, because old loot is never repriced with later prices.
/// A session keeps its result until its own loot, its receipts or the reference prices it asked for change.
/// </summary>
internal sealed class LootSessionMarketValues(Func<int, int, ExchangeMarketReferencePrice?> referenceFor, ExchangeLootValuationStore? store = null)
{
    private sealed record Kept(LootTrackerSession Session, ExchangeLootValuationEntry[] Receipts, SettledReceipts? Settled, LootSessionMarketValue Value);
    private readonly object _gate = new();
    private readonly Dictionary<string, Kept> _kept = new(StringComparer.Ordinal);
    private Dictionary<string, ExchangeLootValuationEntry[]> _receipts = new(StringComparer.Ordinal);
    private ImmutableArray<ExchangeLootValuationEntry> _entries = [];
    private IReadOnlyDictionary<string, LootSessionMarketValue> _values = ImmutableDictionary<string, LootSessionMarketValue>.Empty;
    private long _evidence;

    /// <summary>The same dictionary again as long as no value changed.</summary>
    internal IReadOnlyDictionary<string, LootSessionMarketValue> Read(ImmutableArray<LootTrackerSession> sessions,
        ImmutableArray<ExchangeLootValuationEntry> entries, long evidence)
    {
        if (sessions.IsDefault) sessions = [];
        lock (_gate)
        {
            if (_entries != entries)
            {
                _entries = entries;
                _receipts = entries.GroupBy(entry => entry.SessionId, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
            }
            var changed = false;
            foreach (var session in sessions)
            {
                var receipts = _receipts.GetValueOrDefault(session.Id) ?? [];
                var settled = receipts.Length == 0 ? store?.Settled(session.Id) : null;
                if (_kept.TryGetValue(session.Id, out var kept) && SameLoot(kept.Session, session)
                    && ReferenceEquals(kept.Settled, settled) && kept.Receipts.AsSpan().SequenceEqual(receipts, ReferenceEqualityComparer.Instance)
                    && (evidence == _evidence || !kept.Value.DependsOnEvidence)) continue;
                _kept[session.Id] = new(session, receipts, settled, Value(session, settled) ?? Project(session, receipts));
                changed = true;
            }
            _evidence = evidence;
            if (_kept.Count != sessions.Length)
            {
                var saved = sessions.Select(session => session.Id).ToHashSet(StringComparer.Ordinal);
                foreach (var id in _kept.Keys.Where(id => !saved.Contains(id)).ToArray()) changed |= _kept.Remove(id);
            }
            if (changed) _values = _kept.ToDictionary(pair => pair.Key, pair => pair.Value.Value, StringComparer.Ordinal);
            return _values;
        }
    }

    // A running session is a new object on every clock update while its loot stays the same array.
    private static bool SameLoot(LootTrackerSession left, LootTrackerSession right) => left.TimelineEvents == right.TimelineEvents
        && left.Loot == right.Loot && left.TimelineVersion == right.TimelineVersion && left.Character?.ProfileId == right.Character?.ProfileId;

    /// <summary>The remembered value, if it still belongs to this loot; otherwise it is calculated again from the receipts.</summary>
    internal LootSessionMarketValue? Value(LootTrackerSession session, SettledReceipts? settled) => settled is null ? null
        : settled.Loot == SettledReceipts.LootOf(session) ? settled.Market : Project(session, store!.Read(session.Id));

    private sealed class Sum { public long? Net; public long Missing; public LootValueGap Gap; }

    internal LootSessionMarketValue Project(LootTrackerSession session, IReadOnlyCollection<ExchangeLootValuationEntry> receipts)
    {
        var byKey = receipts.ToDictionary(receipt => (receipt.FactId, receipt.ItemId));
        var seen = new HashSet<(string, int)>();
        var items = new Dictionary<string, Sum>(StringComparer.Ordinal);
        DateTimeOffset? oldest = null, newest = null;
        var evidence = false;
        foreach (var (fact, row) in session.TimelineVersion > 0 ? RecordedDrops(session) : ReceiptDrops(session, receipts))
        {
            if (row.Kind != LootTrackerLootKind.Item || row.Quantity <= 0 || !LootKey.TryItem(row.Id, out var id)) continue;
            var item = OverlayEditorMarketItemFacts.ForItem(id);
            if (item.Excluded || fact is not null && !seen.Add((fact.Id, id))) continue;
            var receipt = fact is not null && byKey.TryGetValue((fact.Id, id), out var saved) && saved.Quantity == row.Quantity
                && saved.ProfileId == session.Character?.ProfileId && saved.DroppedAt == fact.At ? saved : null;
            var (net, gap, at) = Value(receipt, item, ref evidence);
            if (!items.TryGetValue(row.Id, out var sum)) items.Add(row.Id, sum = new());
            if (net is null)
            {
                sum.Missing = LootTrackerPresentation.AddKnown(sum.Missing, row.Quantity)!.Value;
                if (gap > sum.Gap) sum.Gap = gap;
                continue;
            }
            sum.Net = LootTrackerPresentation.AddKnown(sum.Net, net);
            oldest = oldest is null || at < oldest ? at : oldest;
            newest = newest is null || at > newest ? at : newest;
        }
        return new(items.ToImmutableDictionary(pair => pair.Key, pair => new LootItemMarketValue(pair.Value.Net, pair.Value.Missing, pair.Value.Gap),
            StringComparer.Ordinal), oldest, newest) { DependsOnEvidence = evidence };
    }

    private static IEnumerable<(LootTrackerTimelineEvent? Fact, LootTrackerLoot Row)> RecordedDrops(LootTrackerSession session) =>
        session.TimelineEvents.Where(fact => fact.Kind is LootTrackerTimelineEventKind.Drop or LootTrackerTimelineEventKind.HarvestSuccess
            && !fact.Loot.IsDefaultOrEmpty).SelectMany(fact => fact.Loot.Select(row => ((LootTrackerTimelineEvent?)fact, row)));

    /// <summary>
    /// A session read from disk has no single drops. Its receipts were written from them, so they stand in for the drops they
    /// belong to; whatever they do not cover was never recorded.
    /// </summary>
    private static IEnumerable<(LootTrackerTimelineEvent? Fact, LootTrackerLoot Row)> ReceiptDrops(LootTrackerSession session,
        IReadOnlyCollection<ExchangeLootValuationEntry> receipts)
    {
        var byItem = receipts.Where(receipt => receipt.ProfileId == session.Character?.ProfileId).ToLookup(receipt => receipt.ItemId);
        foreach (var row in session.Loot.IsDefaultOrEmpty ? [] : session.Loot)
        {
            var rest = row.Quantity;
            if (LootKey.TryItem(row.Id, out var id))
                foreach (var receipt in byItem[id])
                {
                    if (receipt.Quantity > rest) continue;
                    rest -= receipt.Quantity;
                    yield return (new(receipt.FactId, LootTrackerTimelineEventKind.Drop, receipt.DroppedAt, TimeSpan.Zero),
                        row with { Quantity = receipt.Quantity });
                }
            if (rest > 0) yield return (null, row with { Quantity = rest });
        }
    }

    private (long? Net, LootValueGap Gap, DateTimeOffset? At) Value(ExchangeLootValuationEntry? receipt, OverlayEditorMarketItemFacts item, ref bool evidence)
    {
        if (receipt is null) return (null, LootValueGap.NotRecorded, null);
        if (receipt.Status == ExchangeLootValueStatus.Pending) return (null, LootValueGap.Pending, null);
        if (!receipt.Model.HasServerSelection || !receipt.Model.HasValidFees) return (null, LootValueGap.NoServer, null);
        if (receipt.UnitPrice is not { } offer || receipt.NetKina is not { } frozen)
            return (null, item.TradeKnown ? LootValueGap.NoOffer : LootValueGap.TradeUnknown, null);
        if (!ExchangeMarketOutlierFilter.NeedsReference(item.Equipment, offer)) return (frozen, LootValueGap.None, receipt.SourceCapturedAt);
        if (receipt.CheckedUnitPrice is not { } price)
        {
            evidence = true;
            var check = ExchangeMarketOutlierFilter.Check(item.Equipment, offer, referenceFor(receipt.Model.ServerId!.Value, receipt.ItemId));
            if (check.UnitPrice is not { } found) return (null, LootValueGap.Unverified, null);
            price = found;
        }
        if (price == offer) return (frozen, LootValueGap.None, receipt.SourceCapturedAt);
        try { return (receipt.Model.Net(price, receipt.Quantity), LootValueGap.None, receipt.SourceCapturedAt); }
        catch (OverflowException) { return (null, LootValueGap.Unverified, null); }
    }
}
