namespace Soulcrest.App.Services;

/// <summary>One tradeable item whose drops are not or only partly part of the session value.</summary>
public sealed record LootTabGap(LootTrackerLoot Item, long MissingQuantity, LootValueGap Reason);

/// <summary>One saved session as the loot tab counts it.</summary>
public sealed record LootTabSession(LootTrackerSession Session, LootTrackerLoot[] Items, long? ItemCount,
    LootSessionMarketValue? Market, long? MarketKina, LootTabGap[] Gaps)
{
    /// <summary>User decision 2027-01-01: sold loot brings unbound Kina, so the market estimate belongs to it.</summary>
    public long? UnboundKina => LootTrackerPresentation.AddKnown(Session.KinaUnbound, MarketKina);
    public long? Kina => LootTrackerPresentation.AddKnown(UnboundKina, Session.KinaBound);
    public long? RankPoints => LootTrackerPresentation.NetRankPoints(Session);
    /// <summary>User decision 2027-01-01: always in the Abyss, where a missing amount is unknown; elsewhere only if some occurred.</summary>
    public bool ShowsAbyssPoints => Session.Kind == LootTrackerSessionKind.Abyss || Session.AbyssPoints > 0;
    public bool ShowsRankPoints => Session.Kind == LootTrackerSessionKind.Abyss || Session.RankPointsGained > 0 || Session.RankPointsLost > 0;

    public static LootTabSession From(LootTrackerSession session, LootSessionMarketValue? market, LootTabFilter filter)
    {
        var all = LootTrackerPresentation.OrderedItems(session.Loot);
        var items = all.Where(filter.Counts).ToArray();
        var ignored = items.Length == all.Length ? 0 : all.Where(item => !filter.Counts(item)).Aggregate(0L, (sum, item) => LootTrackerPresentation.AddKnown(sum, item.Quantity)!.Value);
        var valued = items.Select(item => (Item: item, Value: market?.Items.GetValueOrDefault(item.Id))).Where(row => row.Value is not null).ToArray();
        return new(session, items, session.ItemCount is { } count ? Math.Max(0, count - ignored) : null, market,
            valued.Aggregate((long?)null, (sum, row) => LootTrackerPresentation.AddKnown(sum, row.Value!.NetKina)),
            [.. valued.Where(row => row.Value!.Gap != LootValueGap.None).Select(row => new LootTabGap(row.Item, row.Value!.MissingQuantity, row.Value.Gap))]);
    }
}

/// <summary>
/// All saved sessions plus the sums of the deleted ones (user request 2027-01-01). Counts a session again only after its loot, its market values or the filter changed,
/// not on every clock update.
/// </summary>
public sealed class LootTabSessions
{
    private readonly Dictionary<string, LootTabSession> _kept = new(StringComparer.Ordinal);
    private LootTabFilter? _filter;
    private LootLifetimeTotals? _deleted;

    public LootTabSession[] Sessions { get; private set; } = [];
    /// <summary>All counted items, one row each. Replaced only when one of them changed.</summary>
    public LootTrackerLoot[] Items { get; private set; } = [];
    public LootTrackerItemTotals ItemTotals { get; private set; } = new(0, 0, 0);
    public LootTrackerKinaTotals KinaTotals { get; private set; } = new(null, null, 0);

    private LootLifetimeItem[] _deletedItems = [];
    private static LootTrackerLoot AsLoot(LootLifetimeItem item) => new(item.Id, item.Name, LootTrackerLootKind.Item, item.Quantity);
    private static long? Sum<T>(IEnumerable<T> rows, Func<T, long?> value) =>
        rows.Aggregate((long?)null, (sum, row) => LootTrackerPresentation.AddKnown(sum, value(row)));

    public void Read(LootTrackerSnapshot snapshot, IReadOnlyDictionary<string, LootSessionMarketValue>? market, LootTabFilter filter)
    {
        var gearChanged = _filter is null || _filter with { MinimumMinutes = filter.MinimumMinutes } != filter;
        _filter = filter;
        var sessions = snapshot.Sessions.IsDefaultOrEmpty ? [] : snapshot.Sessions.OrderByDescending(session => session.StartedAt).ToArray();
        var itemsChanged = gearChanged || sessions.Length != _kept.Count || !ReferenceEquals(_deleted, snapshot.Deleted);
        _deleted = snapshot.Deleted;
        var rows = new LootTabSession[sessions.Length];
        for (var index = 0; index < sessions.Length; index++)
        {
            var session = sessions[index];
            var value = market?.GetValueOrDefault(session.Id);
            var known = _kept.GetValueOrDefault(session.Id);
            var sameLoot = !gearChanged && known is not null && known.Session.Loot == session.Loot && known.Session.ItemCount == session.ItemCount;
            itemsChanged |= !sameLoot;
            rows[index] = !sameLoot || !ReferenceEquals(known!.Market, value) ? LootTabSession.From(session, value, filter)
                : ReferenceEquals(known.Session, session) ? known : known with { Session = session };
        }
        _kept.Clear();
        foreach (var row in rows) _kept[row.Session.Id] = row;
        Sessions = rows;
        if (itemsChanged)
        {
            _deletedItems = [.. _deleted.Loot.Where(item => filter.Counts(AsLoot(item)))];
            Items = LootTrackerPresentation.OrderedItems(rows.SelectMany(row => row.Items).Concat(_deletedItems.Select(AsLoot)));
        }
        var ignored = _deleted.Loot.Sum(item => (decimal)item.Quantity) - _deletedItems.Sum(item => (decimal)item.Quantity);
        ItemTotals = new(rows.Sum(row => Math.Max(0, row.ItemCount ?? 0)) + (long)Math.Max(0, _deleted.Items - ignored), rows.Length,
            rows.Count(row => row.ItemCount is null) + _deleted.SessionsWithoutItemCount) { DeletedSessions = _deleted.Sessions };
        var deletedMarket = Sum(_deletedItems, item => item.MarketKina);
        KinaTotals = new(Sum([Sum(rows, row => row.UnboundKina), _deleted.KinaUnbound, deletedMarket], part => part),
            LootTrackerPresentation.AddKnown(Sum(rows, row => row.Session.KinaBound), _deleted.KinaBound),
            rows.Count(row => row.Kina is null) + _deleted.SessionsWithoutKina)
            { Market = LootTrackerPresentation.AddKnown(Sum(rows, row => row.MarketKina), deletedMarket) };
    }
}
