namespace Soulcrest.Core.Daevanion;

/// <summary>
/// Remaining steps from the active nodes to a planned route within one point pool. Everything is derived from the
/// current nodes, so any order the player chooses is fine. Purchases and refunds are only suggested, never made.
/// </summary>
public sealed record DaevanionDistribution
{
    /// <summary>
    /// Active nodes outside the plan whose points the plan needs. Never a planned node: those stay wherever possible.
    /// </summary>
    public IReadOnlyList<int> Refunds { get; private init; } = [];
    /// <summary>Planned nodes that are not active yet, in a possible order.</summary>
    public IReadOnlyList<int> Purchases { get; private init; } = [];
    /// <summary>Planned nodes that can be bought right now.</summary>
    public IReadOnlySet<int> Buyable { get; private init; } = new HashSet<int>();
    /// <summary>Planned nodes the points would cover, but that have to wait for a connection or a refund.</summary>
    public IReadOnlySet<int> Held { get; private init; } = new HashSet<int>();
    /// <summary>Active nodes that are not planned; they may stay as long as the points suffice.</summary>
    public IReadOnlyList<int> Outside { get; private init; } = [];
    public int? NextRefund { get; private init; }
    /// <summary>The next refund is a planned node that has to be bought again; only when nothing else frees points.</summary>
    public bool Temporary { get; private init; }
    public int? NextPurchase { get; private init; }
    /// <summary>Points that are missing even after all refunds.</summary>
    public int Shortage { get; private init; }
    public int? Free { get; private init; }
    public int PlannedCost { get; private init; }
    public int OpenCost { get; private init; }
    public bool Done => Purchases.Count == 0;

    /// <param name="boards">All boards of the pool that the route uses.</param>
    /// <param name="free">Unspent points of the pool; null when unknown, which suggests no refunds.</param>
    /// <param name="first">Nodes the Skill Planner needs. They are reached before all others.</param>
    /// <param name="shown">Board currently open in the game. Its steps come first when the points suffice.</param>
    public static DaevanionDistribution Calculate(IEnumerable<DaevanionBoard> boards, IReadOnlySet<int> target,
        IReadOnlySet<int> active, int? free, IReadOnlySet<int>? first = null, int? shown = null)
    {
        var rules = new Dictionary<int, DaevanionNodeRule>();
        var boardOf = new Dictionary<int, int>();
        foreach (var board in boards)
            foreach (var rule in DaevanionRuleCatalog.NodesOf(board)) { rules[rule.Node.Id] = rule; boardOf[rule.Node.Id] = board.Id; }
        var roots = rules.Values.Where(r => r.Node.Kind == DaevanionNodeKind.Start).Select(r => r.Node.Id).ToArray();
        var have = active.Where(rules.ContainsKey).Concat(roots).ToHashSet();
        var wanted = target.Where(rules.ContainsKey).Concat(roots).ToHashSet();
        var outside = have.Where(id => !wanted.Contains(id)).Order().ToArray();
        int open = wanted.Where(id => !have.Contains(id)).Sum(id => rules[id].Cost);

        List<int> Order(IReadOnlySet<int> nodes, int? without = null)
        {
            var seen = new HashSet<int>(roots);
            var order = new List<int>(roots);
            for (int i = 0; i < order.Count; i++)
                foreach (int next in rules[order[i]].NeighborIds)
                    if (next != without && nodes.Contains(next) && seen.Add(next)) order.Add(next);
            return order;
        }
        bool Removable(int id) => Order(have, id).Count == have.Count - 1;

        // Which unplanned nodes have to go. Start with all of them and keep whatever the points allow: first those
        // that carry planned nodes, because taking them away costs an extra connection, then cheap ones.
        var refunds = new List<int>();
        if (free is int points && open > points)
        {
            var final = have.Union(wanted).Except(outside).ToHashSet();
            var remove = outside.ToHashSet();
            var carries = outside.Where(id => { var rest = Order(have, id).ToHashSet(); return have.Any(n => wanted.Contains(n) && !rest.Contains(n)); }).ToHashSet();
            int spare = points + remove.Sum(id => rules[id].Cost) - open;
            for (bool changed = true; changed;)
            {
                changed = false;
                foreach (int id in outside.Where(remove.Contains).OrderBy(id => !carries.Contains(id)).ThenBy(id => rules[id].Cost).ThenBy(id => id).ToArray())
                    if (rules[id].Cost <= spare && rules[id].NeighborIds.Any(final.Contains))
                    { remove.Remove(id); final.Add(id); spare -= rules[id].Cost; changed = true; }
            }
            // From the outer ends inwards.
            refunds = [.. Order(have).Where(remove.Contains).Reverse()];
        }
        int? available = free + refunds.Sum(id => rules[id].Cost);
        int shortage = available is int most ? Math.Max(0, open - most) : 0;

        // Each round takes the whole path to the nearest wanted node: skills first, then the rest.
        var bought = have.Where(id => !refunds.Contains(id)).ToHashSet();
        var purchases = new List<int>();
        while (true)
        {
            var price = bought.ToDictionary(id => id, _ => 0);
            var from = new Dictionary<int, int>();
            var queue = new PriorityQueue<int, int>(bought.Select(id => (id, 0)));
            while (queue.TryDequeue(out int id, out int cost))
            {
                if (cost != price[id]) continue;
                foreach (int next in rules[id].NeighborIds)
                    if (wanted.Contains(next) && cost + rules[next].Cost is var sum && sum < price.GetValueOrDefault(next, int.MaxValue))
                    { price[next] = sum; from[next] = id; queue.Enqueue(next, sum); }
            }
            var goals = price.Keys.Where(id => !bought.Contains(id)).ToArray();
            if (goals.Length == 0) break;
            int goal = goals.OrderBy(id => shortage == 0 && boardOf[id] != shown).ThenBy(id => first?.Contains(id) != true)
                .ThenBy(id => boardOf[id] != shown).ThenBy(id => price[id]).ThenBy(id => id).First();
            var path = new Stack<int>();
            for (int at = goal; !bought.Contains(at); at = from[at]) path.Push(at);
            foreach (int id in path) { purchases.Add(id); bought.Add(id); }
        }
        var payable = purchases.Where(id => !have.Contains(id) && !(free < rules[id].Cost) && rules[id].NeighborIds.Any(have.Contains)).ToHashSet();
        // A node bought beside one that has to go would only keep that one from being refunded.
        var buyable = payable.Where(id => rules[id].NeighborIds.Any(n => have.Contains(n) && !refunds.Contains(n))).ToHashSet();
        int? nextRefund = null, nextPurchase = purchases.Where(buyable.Contains).Select(id => (int?)id).FirstOrDefault();
        bool temporary = false;
        if (refunds.Count > 0) (nextRefund, nextPurchase, temporary) = Exchange();
        return new()
        {
            Refunds = refunds, Purchases = purchases, Buyable = buyable, Held = payable.Except(buyable).ToHashSet(), Outside = outside, Shortage = shortage, Free = free,
            NextRefund = nextRefund, NextPurchase = nextPurchase, Temporary = temporary,
            OpenCost = open, PlannedCost = wanted.Sum(id => rules[id].Cost)
        };

        // Points come from unplanned nodes. Where one of them still carries planned nodes, their planned connection is
        // bought first; then only the unplanned node has to go. Steps on the open board come before a change of board.
        (int? Refund, int? Purchase, bool Temporary) Exchange()
        {
            var keep = have.Union(wanted).Except(refunds).ToHashSet();
            var secured = Order(have.Where(keep.Contains).ToHashSet()).ToHashSet();
            var hanging = have.Where(id => keep.Contains(id) && !secured.Contains(id)).ToHashSet();
            // Any other purchase could use up the points for such a connection.
            if (hanging.Count > 0) buyable.Clear();
            var removable = refunds.Where(Removable).ToArray();
            bool Here(int id) => shown is null || boardOf[id] == shown;
            int? refund = removable.Where(Here).Select(id => (int?)id).FirstOrDefault();
            if (refund is not null) return (refund, null, false);

            // The cheapest planned way from the secured nodes to each hanging one.
            var price = secured.ToDictionary(id => id, _ => 0);
            var from = new Dictionary<int, int>();
            var queue = new PriorityQueue<int, int>(secured.Select(id => (id, 0)));
            while (hanging.Count > 0 && queue.TryDequeue(out int id, out int cost))
            {
                if (cost != price[id] || hanging.Contains(id)) continue;
                foreach (int next in rules[id].NeighborIds)
                    if (keep.Contains(next) && cost + (have.Contains(next) ? 0 : rules[next].Cost) is var sum && sum < price.GetValueOrDefault(next, int.MaxValue))
                    { price[next] = sum; from[next] = id; queue.Enqueue(next, sum); }
            }
            var ends = hanging.Where(price.ContainsKey).OrderBy(id => price[id]).ThenBy(id => id).ToArray();
            int? link = ends.Where(id => price[id] <= free).OrderBy(id => !Here(id)).Select(id => (int?)id).FirstOrDefault();
            if (link is int end)
            {
                int first = end;
                for (int at = end; !secured.Contains(at); at = from[at]) if (!have.Contains(at)) first = at;
                link = first;
            }
            if (link is int near && Here(near)) { buyable.Add(near); return (null, near, false); }
            int? purchase = purchases.Where(id => buyable.Contains(id) && Here(id)).Select(id => (int?)id).FirstOrDefault();
            if (purchase is not null) return (null, purchase, false);
            if (removable.Length > 0) return (removable[0], null, false);
            if (link is int far) { buyable.Add(far); return (null, far, false); }
            if (shortage > 0 || ends.Length == 0) return (null, null, false);
            // Nothing else frees points: take back the end of a hanging branch, not the node the connection leads to.
            var last = hanging.Where(Removable).OrderBy(wanted.Contains).ThenBy(id => id == ends[0]).ThenBy(id => !Here(id)).ThenBy(id => id)
                .Select(id => (int?)id).FirstOrDefault();
            return (last, null, last is int planned && wanted.Contains(planned));
        }
    }
}
