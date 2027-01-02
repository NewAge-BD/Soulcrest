using System.Collections.Immutable;

namespace Soulcrest.Core.Network;

public enum StockCompleteness { Unknown, Partial, Complete }
public enum StockScope { Bag, CharacterStorage, ServerStorage }

public sealed record StockInventorySnapshot(ImmutableDictionary<int, long> Items, bool Available,
    DateTimeOffset? ObservedAt)
{
    public static StockInventorySnapshot Empty { get; } = new(ImmutableDictionary<int, long>.Empty, false, null);
}

/// <summary>
/// Absolute observed records only. Container 1 is the qualified bag; other container numbers have no
/// invented storage meaning. The observed envelope never establishes absent-item or scope completeness.
/// Instance keys remain inside this RAM reducer and never appear in its public snapshots.
/// </summary>
public sealed class StockInventoryReducer
{
    private const int MaximumStacks = 10000;
    private const int MaximumObservedItems = 50000;
    private Dictionary<long, CurrencyInventoryItem> _stacks = [];
    private HashSet<int> _observedBagItems = [];
    public StockInventorySnapshot Snapshot { get; private set; } = StockInventorySnapshot.Empty;

    public void Reset()
    {
        _stacks.Clear(); _observedBagItems.Clear(); Snapshot = StockInventorySnapshot.Empty;
    }

    public bool Baseline(CurrencyInventoryList? list, DateTimeOffset at)
    {
        Reset();
        if (list is null || list.AllItems.Count > MaximumStacks) return false;
        var next = new Dictionary<long, CurrencyInventoryItem>();
        foreach (var item in list.AllItems)
            if (item.InstanceKey <= 0 || item.ItemId <= 0 || item.Count < 0 || !next.TryAdd(item.InstanceKey, item)) return false;
        try
        {
            _observedBagItems = next.Values.Where(item => item.Container == 1).Select(item => item.ItemId).ToHashSet();
            Snapshot = new(Aggregate(next, _observedBagItems), true, at);
            _stacks = next;
            return true;
        }
        catch (OverflowException) { Reset(); return false; }
    }

    public void Apply(CurrencyInventoryChanges? changes, DateTimeOffset at)
    {
        if (changes is null || changes.AllChanges.Count > MaximumStacks || Snapshot.ObservedAt > at) { Reset(); return; }
        var next = new Dictionary<long, CurrencyInventoryItem>(_stacks);
        var known = new HashSet<int>(_observedBagItems);
        var seen = new HashSet<long>();
        try
        {
            foreach (var change in changes.AllChanges)
            {
                var item = change.Item;
                if (item.InstanceKey <= 0 || item.ItemId <= 0 || item.Count < 0 || change.ModificationType > 2
                    || !seen.Add(item.InstanceKey)) { Reset(); return; }
                next.TryGetValue(item.InstanceKey, out var previous);
                if (previous is not null && previous.ItemId != item.ItemId) { Reset(); return; }
                if (previous?.Container == 1) known.Add(previous.ItemId);
                if (item.Container == 1) known.Add(item.ItemId);
                if (change.ModificationType == 2) { next.Remove(item.InstanceKey); continue; }
                if (change.ModificationType == 0 && previous is not null && previous != item) { Reset(); return; }
                next[item.InstanceKey] = item;
            }
            if (next.Count > MaximumStacks || known.Count > MaximumObservedItems) { Reset(); return; }
            Snapshot = new(Aggregate(next, known), true, at);
            _stacks = next; _observedBagItems = known;
        }
        catch (OverflowException) { Reset(); }
    }

    private static ImmutableDictionary<int, long> Aggregate(Dictionary<long, CurrencyInventoryItem> stacks, HashSet<int> known)
    {
        var quantities = known.ToDictionary(id => id, _ => 0L);
        foreach (var item in stacks.Values.Where(item => item.Container == 1))
            quantities[item.ItemId] = checked(quantities.GetValueOrDefault(item.ItemId) + item.Count);
        return quantities.ToImmutableDictionary();
    }
}
