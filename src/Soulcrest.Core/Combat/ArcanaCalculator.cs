namespace Soulcrest.Core.Combat;

public readonly record struct ArcanaLine(int SkillId, int Level);

public sealed record ArcanaPlan(IReadOnlyDictionary<ArcanaCard, ArcanaLine[]> Cards,
    IReadOnlyDictionary<int, int[]> Allowed);

// Only the player's exact goals constrain the search. Automatically filled lines are disposable.
public sealed class ArcanaCalculator
{
    private readonly IReadOnlyDictionary<int, ArcanaCard> _groups;
    private static readonly ArcanaCard[] Cards = Enum.GetValues<ArcanaCard>();

    public ArcanaCalculator(string classId)
    {
        _groups = ArcanaPools.ForClass(classId);
        if (_groups.Count == 0) throw new ArgumentException("Unknown class", nameof(classId));
    }

    public ArcanaPlan? Calculate(IReadOnlyDictionary<int, int> goals)
    {
        if (goals.Any(p => !_groups.ContainsKey(p.Key) || p.Value is < 0 or > 12)) return null;
        var result = Cards.ToDictionary(card => card, _ => new ArcanaLine[4]);
        if (!Solve(goals, result)) return null;

        var trial = new Dictionary<int, int>(goals);
        var allowed = new Dictionary<int, int[]>();
        // Skills in the same specialist pool with the same goal are interchangeable.
        var cache = new Dictionary<(ArcanaCard, int), int[]>();
        foreach (var (id, group) in _groups)
        {
            var original = goals.GetValueOrDefault(id, -1);
            if (!cache.TryGetValue((group, original), out var levels))
            {
                var valid = new List<int>();
                for (int level = 0; level <= 12; level++)
                {
                    trial[id] = level;
                    if (Solve(trial, null)) valid.Add(level);
                }
                if (original < 0) trial.Remove(id);
                else trial[id] = original;
                levels = cache[(group, original)] = valid.ToArray();
            }
            allowed[id] = levels;
        }
        return new(result, allowed);
    }

    private readonly record struct Used(int Slots, int Upgrades)
    {
        public Used Add(int level) => level == 0 ? this : new(Slots + 1, Upgrades + level - 1);
        public bool Fits => Slots <= 4 && Upgrades <= 5 && 5 - Upgrades <= 3 * (4 - Slots);
        public bool Complete(int free) => Fits && Slots + free >= 4;
    }

    private bool Solve(IReadOnlyDictionary<int, int> goals, Dictionary<ArcanaCard, ArcanaLine[]>? result)
    {
        int total = goals.Values.Sum();
        if (total > 54 || total + 12 * (_groups.Count - goals.Count) < 54) return false;
        var free = new int[6];
        var targets = _groups.Where(p => goals.GetValueOrDefault(p.Key) > 0)
            .OrderBy(p => p.Value).ThenByDescending(p => goals[p.Key]).ThenBy(p => p.Key).ToArray();
        foreach (var (id, group) in _groups)
        {
            if (goals.ContainsKey(id)) continue;
            free[(int)group]++;
            free[0]++;
            free[5]++;
        }
        foreach (var card in Cards)
            if (card is not (ArcanaCard.Chalice or ArcanaCard.Scale) &&
                !targets.Any(p => p.Value == card) && free[(int)card] < 4) return false;

        // Finish each specialist card before moving on. Only the two universal cards
        // cross group boundaries. Failed suffixes depend on capacity, not skill identities.
        var failed = new HashSet<(int, Used, Used, Used)>();
        bool Search(int index, Used chalice, Used scale, Used local)
        {
            if (index == targets.Length) return chalice.Complete(free[0]) && scale.Complete(free[5]);
            if (!failed.Add((index, chalice, scale, local))) return false;
            var (id, card) = targets[index];
            var goal = goals[id];
            bool last = index + 1 == targets.Length || targets[index + 1].Value != card;
            for (int l = Math.Min(4, goal); l >= Math.Max(0, goal - 8); l--)
            {
                var next = local.Add(l);
                if (!next.Fits || last && !next.Complete(free[(int)card])) continue;
                for (int c = Math.Min(4, goal - l); c >= Math.Max(0, goal - l - 4); c--)
                {
                    int s = goal - l - c;
                    var a = chalice.Add(c);
                    var b = scale.Add(s);
                    if (!a.Fits || !b.Fits || !Search(index + 1, a, b, last ? default : next)) continue;
                    if (result != null)
                    {
                        if (l > 0) result[card][local.Slots] = new(id, l);
                        if (c > 0) result[ArcanaCard.Chalice][chalice.Slots] = new(id, c);
                        if (s > 0) result[ArcanaCard.Scale][scale.Slots] = new(id, s);
                    }
                    return true;
                }
            }
            return false;
        }

        if (!Search(0, default, default, default)) return false;
        if (result is null) return true;
        foreach (var (card, lines) in result)
        {
            int slot = lines.Count(line => line.Level > 0);
            int upgrades = 5 - (lines.Sum(line => line.Level) - slot);
            foreach (var (id, group) in _groups)
            {
                if (slot == 4) break;
                if (goals.ContainsKey(id) || card != group && card is not (ArcanaCard.Chalice or ArcanaCard.Scale)) continue;
                int add = Math.Min(3, upgrades);
                lines[slot++] = new(id, 1 + add);
                upgrades -= add;
            }
        }
        return true;
    }
}
