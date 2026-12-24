namespace Soulcrest.Core.Daevanion;

/// <summary>Board levels the Skill Planner needs. Exact levels come from an explicit board pin.</summary>
public sealed record DaevanionSkillDemand(int Level, bool Exact = false);

public sealed record DaevanionStatPlan(IReadOnlySet<int> NodeIds, int Cost, bool SkillsReached,
    IReadOnlyDictionary<(int BoardId, string StatId), int> Counts)
{
    /// <summary>Selected nodes of this kind (see <see cref="DaevanionStatPlanner.KeyOf"/>), including nodes that merely lie on a path.</summary>
    public int Count(string stat, int? board = null) =>
        Counts.Where(c => c.Key.StatId == stat && (board is null || c.Key.BoardId == board)).Sum(c => c.Value);
}

/// <summary>
/// Connected routes for wanted numbers of stat and skill nodes in one point pool. Skill demands always come first, then the
/// wanted numbers of skill nodes, then the stat targets, then the lowest cost. A seeded local search answers within a fraction of a second; every returned
/// route is valid, but the lowest cost and the maxima are the best ones found, not mathematically proven.
/// </summary>
public sealed class DaevanionStatPlanner
{
    // Far apart, so that a lower goal can never buy a higher one. A whole pool costs less than 1000 points.
    private const long SkillWeight = 1_000_000_000_000, SkillNodeWeight = 1_000_000_000, StatWeight = 1_000_000, ExtraWeight = 1_000;
    // The search itself moves on a smoother scale: about what such a node may cost including its path.
    private const int SkillPull = 40, SkillNodePull = 25, StatPull = 14, ExtraPull = 4;
    private const double Hot = 5, Cold = .3;
    private const int Seeds = 3, PlanRounds = 5000, MostRounds = 2000;
    private const int Unreached = int.MaxValue;

    private sealed record Demand(int Level, int Limit, long Weight, int Pull);

    private readonly DaevanionBoard[] _boards;
    private readonly DaevanionNodeRule[] _nodes;
    private readonly int[][] _next;
    private readonly int[] _cost, _boardOf, _roots;

    public DaevanionStatPlanner(IEnumerable<DaevanionBoard> boards)
    {
        _boards = boards.ToArray();
        _nodes = _boards.SelectMany(DaevanionRuleCatalog.NodesOf).ToArray();
        var index = _nodes.Select((n, i) => (n.Node.Id, i)).ToDictionary(x => x.Id, x => x.i);
        _next = _nodes.Select(n => n.NeighborIds.Select(id => index[id]).ToArray()).ToArray();
        _cost = _nodes.Select(n => n.Cost).ToArray();
        _boardOf = _boards.SelectMany((b, i) => b.Nodes.Select(_ => i)).ToArray();
        _roots = Enumerable.Range(0, _nodes.Length).Where(i => _nodes[i].Node.Kind == DaevanionNodeKind.Start).ToArray();
        MaximumCost = _cost.Sum();
    }

    public IReadOnlyList<DaevanionBoard> Boards => _boards;
    public int MaximumCost { get; }
    public int Available(string stat, int? board = null) => StatNodes(stat, board).Count();

    /// <summary>What a node counts for: its stat, or all stats of a combination node joined by "+". Combinations are planned separately.</summary>
    public static string? KindOf(DaevanionNode node) => node.Effects.Any(e => e.StatId != null)
        ? string.Join("+", node.Effects.Select(e => e.StatId).OfType<string>().Order(StringComparer.Ordinal)) : null;

    private const string SkillPrefix = "skill:";
    /// <summary>The key under which the nodes of one skill are wanted and counted, beside the stats.</summary>
    public static string SkillKey(int skill) => SkillPrefix + skill.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static int? SkillOf(string key) => key.StartsWith(SkillPrefix, StringComparison.Ordinal)
        && int.TryParse(key.AsSpan(SkillPrefix.Length), System.Globalization.CultureInfo.InvariantCulture, out int skill) ? skill : null;
    /// <summary>What a node can be wanted for: its stats, see <see cref="KindOf"/>, or its skill.</summary>
    public static string? KeyOf(DaevanionNode node) => KindOf(node)
        ?? (node.Effects.FirstOrDefault(e => e.SkillId.HasValue)?.SkillId is int skill ? SkillKey(skill) : null);

    private IEnumerable<int> StatNodes(string stat, int? board) => Enumerable.Range(0, _nodes.Length)
        .Where(i => (board is null || _boards[_boardOf[i]].Id == board) && KeyOf(_nodes[i].Node) == stat);

    /// <summary>
    /// The route for all inputs. <paramref name="stats"/> holds the least number of nodes per <see cref="KeyOf"/>; for a skill
    /// this number includes the nodes of its demand and may exceed an exact one. Without enough points for the skills alone the budget is exceeded for them, never for
    /// a stat. <paramref name="starts"/> are earlier
    /// routes to continue from; a start that already meets every input is never made worse.
    /// </summary>
    public DaevanionStatPlan Plan(IReadOnlyDictionary<int, DaevanionSkillDemand> skills,
        IReadOnlyDictionary<string, int> stats, int budget, IReadOnlyList<IReadOnlySet<int>>? starts = null, CancellationToken token = default)
    {
        var plan = Search(skills, stats, budget, null, null, starts, PlanRounds, token);
        if (plan.SkillsReached) return plan;
        var needed = Search(skills, new Dictionary<string, int>(), int.MaxValue, null, null, starts, 2 * PlanRounds, token);
        return needed.Cost > budget ? needed : Search(skills, stats, budget, null, null, [needed.NodeIds], PlanRounds, token);
    }

    /// <summary>Best route for as many nodes of one stat as possible, on all boards or on one, with the other inputs kept.</summary>
    public DaevanionStatPlan Most(IReadOnlyDictionary<int, DaevanionSkillDemand> skills, IReadOnlyDictionary<string, int> stats,
        int budget, string stat, int? board = null, IReadOnlyList<IReadOnlySet<int>>? starts = null, CancellationToken token = default) =>
        Search(skills, stats.Where(s => s.Key != stat).ToDictionary(s => s.Key, s => s.Value), budget, stat, board, starts, MostRounds, token);

    private DaevanionStatPlan Search(IReadOnlyDictionary<int, DaevanionSkillDemand> skills, IReadOnlyDictionary<string, int> stats,
        int budget, string? most, int? board, IReadOnlyList<IReadOnlySet<int>>? starts, int rounds, CancellationToken token)
    {
        var demands = new List<Demand>();
        var gives = _nodes.Select(_ => new List<int>()).ToArray();
        void Need(IEnumerable<int> sources, int level, int limit, long weight, int pull)
        {
            foreach (int i in sources) gives[i].Add(demands.Count);
            demands.Add(new(level, limit, weight, pull));
        }
        foreach (var (skill, demand) in skills.OrderBy(s => s.Key))
            if (demand.Level > 0 || demand.Exact)
                Need(Enumerable.Range(0, _nodes.Length).Where(i => _nodes[i].Node.Effects.Any(e => e.SkillId == skill)), demand.Level,
                    demand.Exact && most != SkillKey(skill) ? Math.Max(demand.Level, stats.GetValueOrDefault(SkillKey(skill))) : int.MaxValue, SkillWeight, SkillPull);
        int skillDemands = demands.Count;
        foreach (var (stat, wanted) in stats.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            var sources = StatNodes(stat, null).ToArray();
            if (Math.Min(wanted, sources.Length) is > 0 and var level)
                Need(sources, level, int.MaxValue, SkillOf(stat).HasValue ? SkillNodeWeight : StatWeight, SkillOf(stat).HasValue ? SkillNodePull : StatPull);
        }
        if (most != null)
        {
            var sources = StatNodes(most, board).ToArray();
            Need(sources, sources.Length, int.MaxValue, ExtraWeight, ExtraPull);
        }
        var needs = demands.ToArray();
        var givers = gives.Select(g => g.ToArray()).ToArray();
        var runs = new (bool[] On, long Loss)[most is null ? Seeds : 1];
        if (runs.Length == 1) runs[0] = new Run(this, needs, givers, budget, 1).Improve(starts?.FirstOrDefault(), rounds, token);
        else
        {
            // Every start is judged, but only the best ones are worth a full search.
            var first = (starts ?? []).Select(s => new Run(this, needs, givers, budget, 1).Improve(s, 0, token)).OrderBy(r => r.Loss).Take(Seeds)
                .Select(r => Enumerable.Range(0, _nodes.Length).Where(i => r.On[i]).Select(i => _nodes[i].Node.Id).ToHashSet()).ToArray();
            Parallel.For(0, runs.Length, i => runs[i] = new Run(this, needs, givers, budget, i + 1).Improve(
                first.Length > 0 ? first[i % first.Length] : null, rounds, token));
        }
        var best = runs.MinBy(r => r.Loss).On;
        var chosen = Enumerable.Range(0, _nodes.Length).Where(i => best[i]).ToArray();
        return Describe(chosen, Enumerable.Range(0, skillDemands).All(d => chosen.Count(i => gives[i].Contains(d)) >= demands[d].Level));
    }

    private DaevanionStatPlan Describe(int[] chosen, bool skillsReached) => new(chosen.Select(i => _nodes[i].Node.Id).ToHashSet(),
        chosen.Sum(i => _cost[i]), skillsReached, chosen.Where(i => KeyOf(_nodes[i].Node) != null)
            .Select(i => (_boards[_boardOf[i]].Id, KeyOf(_nodes[i].Node)!)).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count()));

    /// <summary>A route chosen by hand: the start fields and every given node that is still connected to one.</summary>
    public DaevanionStatPlan Manual(IReadOnlySet<int> nodes, IReadOnlyDictionary<int, DaevanionSkillDemand>? skills = null)
    {
        var on = new bool[_nodes.Length];
        var open = new Stack<int>(_roots);
        foreach (int root in _roots) on[root] = true;
        while (open.TryPop(out int at))
            foreach (int to in _next[at])
                if (!on[to] && nodes.Contains(_nodes[to].Node.Id)) { on[to] = true; open.Push(to); }
        var plan = Describe(Enumerable.Range(0, _nodes.Length).Where(i => on[i]).ToArray(), true);
        return plan with { SkillsReached = skills is null || skills.All(s => plan.Count(SkillKey(s.Key)) >= s.Value.Level) };
    }

    /// <summary>The route with one more node and the cheapest way to it; of equally cheap ways the shortest.</summary>
    public IReadOnlySet<int> With(IReadOnlySet<int> nodes, int node)
    {
        var route = Manual(nodes).NodeIds.ToHashSet();
        var price = _nodes.Select(n => route.Contains(n.Node.Id) ? 0 : int.MaxValue).ToArray();
        var from = Enumerable.Repeat(-1, _nodes.Length).ToArray();
        var open = new PriorityQueue<int, int>(Enumerable.Range(0, _nodes.Length).Where(i => price[i] == 0).Select(i => (i, 0)));
        while (open.TryDequeue(out int at, out int spent))
        {
            if (spent > price[at]) continue;
            if (_nodes[at].Node.Id == node)
            {
                for (int i = at; i >= 0; i = from[i]) route.Add(_nodes[i].Node.Id);
                break;
            }
            foreach (int to in _next[at])
            {
                int next = spent + _cost[to] * 1000 + 1;
                if (next >= price[to]) continue;
                price[to] = next;
                from[to] = at;
                open.Enqueue(to, next);
            }
        }
        return route;
    }

    /// <summary>Repeatedly tears a part out of the route and grows it back along the most useful paths.</summary>
    private sealed class Run(DaevanionStatPlanner map, Demand[] demands, int[][] gives, int budget, int seed)
    {
        private readonly Random _random = new(seed);
        private readonly int _size = map._nodes.Length;
        private bool[] _on = new bool[map._nodes.Length];
        private int[] _have = new int[demands.Length];
        private int _spent;
        private readonly bool _most = demands.Any(d => d.Weight == ExtraWeight);
        private readonly int[] _length = new int[map._nodes.Length], _price = new int[map._nodes.Length], _from = new int[map._nodes.Length];
        private readonly int[] _gain = new int[map._nodes.Length];
        private readonly PriorityQueue<int, int> _queue = new();
        private readonly int[] _mark = new int[map._nodes.Length], _stack = new int[map._nodes.Length];
        private int _stamp;

        private long Loss()
        {
            long loss = _spent;
            for (int d = 0; d < demands.Length; d++)
                if (_have[d] < demands[d].Level) loss += demands[d].Weight * (demands[d].Level - _have[d]);
            return loss;
        }

        private double Energy()
        {
            double energy = _most ? _spent * .5 : _spent;
            for (int d = 0; d < demands.Length; d++)
                if (_have[d] < demands[d].Level) energy += demands[d].Pull * (demands[d].Level - _have[d]);
            return energy;
        }

        private void Set(int i, bool on)
        {
            if (_on[i] == on) return;
            _on[i] = on;
            int sign = on ? 1 : -1;
            _spent += sign * map._cost[i];
            foreach (int d in gives[i]) _have[d] += sign;
        }

        private bool Full(int i)
        {
            foreach (int d in gives[i]) if (_have[d] >= demands[d].Limit) return true;
            return false;
        }

        private int Worth(int i)
        {
            int worth = 0;
            foreach (int d in gives[i]) if (_have[d] < demands[d].Level) worth += demands[d].Pull;
            return worth;
        }

        public (bool[] On, long Loss) Improve(IReadOnlySet<int>? start, int rounds, CancellationToken token)
        {
            foreach (int root in map._roots) Set(root, true);
            if (start != null)
                for (int i = 0; i < _size; i++)
                    if (start.Contains(map._nodes[i].Node.Id) && !Full(i)) Set(i, true);
            KeepConnected();
            Prune();
            // An earlier route may be too long for new points; drop everything rather than guess what to keep.
            if (_spent > budget) for (int i = 0; i < _size; i++) if (map._cost[i] > 0) Set(i, false);
            Grow();
            Prune();
            var best = (bool[])_on.Clone();
            long bestLoss = Loss();
            double current = Energy();
            var kept = (On: (bool[])_on.Clone(), Have: (int[])_have.Clone(), Spent: _spent);
            for (int round = 0; round < rounds; round++)
            {
                // Nothing is missing any more; the price does not matter for a maximum.
                if (_most && bestLoss < ExtraWeight) break;
                if ((round & 15) == 0) token.ThrowIfCancellationRequested();
                Tear();
                Grow();
                Prune();
                long loss = Loss();
                if (loss < bestLoss) { bestLoss = loss; Array.Copy(_on, best, _size); }
                double energy = Energy();
                // Worse routes are allowed early on, to leave dead ends.
                double heat = Hot * Math.Pow(Cold / Hot, round / (double)rounds);
                if (energy <= current || _random.NextDouble() < Math.Exp((current - energy) / heat))
                {
                    current = energy;
                    Array.Copy(_on, kept.On, _size); Array.Copy(_have, kept.Have, _have.Length); kept.Spent = _spent;
                }
                else
                {
                    Array.Copy(kept.On, _on, _size); Array.Copy(kept.Have, _have, _have.Length); _spent = kept.Spent;
                }
            }
            return (best, bestLoss);
        }

        private void Tear()
        {
            int centre;
            do centre = _random.Next(_size); while (!_on[centre] && _random.Next(4) > 0);
            var rule = map._nodes[centre].Node;
            int radius = _random.Next(1, 5);
            for (int i = 0; i < _size; i++)
                if (_on[i] && map._cost[i] > 0 && map._boardOf[i] == map._boardOf[centre] &&
                    Math.Abs(map._nodes[i].Node.Row - rule.Row) + Math.Abs(map._nodes[i].Node.Column - rule.Column) <= radius)
                    Set(i, false);
            // A second small gap elsewhere lets points move between boards.
            if (_random.Next(2) == 0)
            {
                int other = _random.Next(_size);
                if (map._cost[other] > 0) Set(other, false);
            }
            KeepConnected();
        }

        private int Mark(int root)
        {
            int top = 0, seen = 0;
            _mark[root] = _stamp;
            _stack[top++] = root;
            while (top > 0)
            {
                int at = _stack[--top];
                seen++;
                foreach (int next in map._next[at])
                    if (_on[next] && _mark[next] != _stamp) { _mark[next] = _stamp; _stack[top++] = next; }
            }
            return seen;
        }

        private void KeepConnected()
        {
            _stamp++;
            foreach (int root in map._roots) Mark(root);
            for (int i = 0; i < _size; i++) if (_on[i] && _mark[i] != _stamp) Set(i, false);
        }

        private void Grow()
        {
            while (true)
            {
                int left = budget == int.MaxValue ? int.MaxValue : budget - _spent;
                if (left <= 0) return;
                bool open = false;
                for (int d = 0; d < demands.Length && !open; d++) open = _have[d] < demands[d].Level;
                if (!open) return;
                _queue.Clear();
                for (int i = 0; i < _size; i++)
                {
                    _length[i] = _on[i] ? 0 : Unreached;
                    _price[i] = 0; _gain[i] = 0; _from[i] = -1;
                    if (_on[i]) _queue.Enqueue(i, 0);
                }
                int best = -1;
                double bestRate = 0;
                while (_queue.TryDequeue(out int at, out int length))
                {
                    if (length != _length[at]) continue;
                    if (!_on[at] && _gain[at] > 0)
                    {
                        double rate = _gain[at] / (double)_price[at] * (.75 + .5 * _random.NextDouble());
                        if (rate > bestRate) { bestRate = rate; best = at; }
                    }
                    foreach (int next in map._next[at])
                    {
                        if (_on[next] || Full(next)) continue;
                        int price = _price[at] + map._cost[next];
                        if (price > left) continue;
                        int worth = Worth(next);
                        int step = length + map._cost[next] * 8 - (worth > 0 ? 5 : 0) + _random.Next(3);
                        if (step >= _length[next]) continue;
                        _length[next] = step; _price[next] = price; _gain[next] = _gain[at] + worth; _from[next] = at;
                        _queue.Enqueue(next, step);
                    }
                }
                if (best < 0) return;
                var path = new Stack<int>();
                for (int at = best; at >= 0 && !_on[at]; at = _from[at]) path.Push(at);
                bool grown = false;
                foreach (int i in path)
                {
                    // Two nodes of one exact skill can share a path; it ends before the second one.
                    if (Full(i)) break;
                    Set(i, true);
                    grown = true;
                }
                if (!grown) return;
            }
        }

        private void Prune()
        {
            var spare = new List<int>();
            for (int i = 0; i < _size; i++) if (_on[i] && map._cost[i] > 0 && Spare(i)) spare.Add(i);
            for (int i = spare.Count - 1; i > 0; i--)
            {
                int j = _random.Next(i + 1);
                (spare[i], spare[j]) = (spare[j], spare[i]);
            }
            bool again = true;
            while (again)
            {
                again = false;
                foreach (int i in spare.OrderByDescending(i => map._cost[i]))
                {
                    if (!_on[i] || !Spare(i)) continue;
                    int links = 0;
                    foreach (int next in map._next[i]) if (_on[next]) links++;
                    if (links > 1 && Splits(i)) continue;
                    Set(i, false);
                    again = true;
                }
            }
        }

        private bool Spare(int i)
        {
            foreach (int d in gives[i]) if (_have[d] <= demands[d].Level) return false;
            return true;
        }

        private bool Splits(int i)
        {
            _on[i] = false;
            _stamp++;
            int first = -1;
            foreach (int next in map._next[i]) if (_on[next]) { first = next; break; }
            Mark(first);
            bool split = false;
            foreach (int next in map._next[i]) if (_on[next] && _mark[next] != _stamp) split = true;
            _on[i] = true;
            return split;
        }
    }
}
