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

/// <summary>Counts a session again only after its loot, its market values or the filter changed, not on every clock update.</summary>
public sealed class LootTabSessions
{
    private readonly Dictionary<string, LootTabSession> _kept = new(StringComparer.Ordinal);
    private LootTabFilter? _filter;

    public LootTabSession[] Sessions { get; private set; } = [];
    /// <summary>All counted items, one row each. Replaced only when one of them changed.</summary>
    public LootTrackerLoot[] Items { get; private set; } = [];
    public LootTrackerItemTotals ItemTotals { get; private set; } = new(0, 0, 0);
    public LootTrackerKinaTotals KinaTotals { get; private set; } = new(null, null, 0);

    public void Read(LootTrackerSnapshot snapshot, IReadOnlyDictionary<string, LootSessionMarketValue>? market, LootTabFilter filter)
    {
        var gearChanged = _filter is null || _filter with { MinimumMinutes = filter.MinimumMinutes } != filter;
        _filter = filter;
        var sessions = snapshot.Sessions.IsDefaultOrEmpty ? [] : snapshot.Sessions.OrderByDescending(session => session.StartedAt).ToArray();
        var itemsChanged = gearChanged || sessions.Length != _kept.Count;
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
        if (itemsChanged) Items = LootTrackerPresentation.OrderedItems(rows.SelectMany(row => row.Items));
        ItemTotals = new(rows.Sum(row => Math.Max(0, row.ItemCount ?? 0)), rows.Length, rows.Count(row => row.ItemCount is null));
        KinaTotals = new(rows.Aggregate((long?)null, (sum, row) => LootTrackerPresentation.AddKnown(sum, row.UnboundKina)),
            rows.Aggregate((long?)null, (sum, row) => LootTrackerPresentation.AddKnown(sum, row.Session.KinaBound)), rows.Count(row => row.Kina is null))
            { Market = rows.Aggregate((long?)null, (sum, row) => LootTrackerPresentation.AddKnown(sum, row.MarketKina)) };
    }
}
