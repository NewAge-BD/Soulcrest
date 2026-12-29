using Google.OrTools.Sat;

namespace Soulcrest.Core.Pantheon;

/// <summary>The best placement for the wanted God Stats and what every stat could still reach beside the other goals.</summary>
public sealed record PantheonPlan(IReadOnlyList<PantheonDecor> Items, IReadOnlyDictionary<string, int> Totals,
    IReadOnlyDictionary<string, int> Limits, bool Reachable);

/// <summary>Exact choice of one colossus, four statues and twelve artworks (user request 2026-12-29).</summary>
public static class PantheonPlanner
{
    public static IReadOnlyList<string> Stats { get; } = Array.AsReadOnly(new[]
        { "Justice", "Freedom", "Illusion", "Life", "Time", "Destruction", "Death", "Wisdom", "Destiny", "Space" });

    /// <summary>The highest value of one stat alone: the best items of every category.</summary>
    public static int OpenLimit(IReadOnlyList<PantheonDecor> pool, string stat) => PantheonCatalog.Default.Slots.GroupBy(slot => slot.Category)
        .Sum(slots => pool.Where(item => item.Category == slots.Key).Select(item => item.EffectAmount(stat)).OrderDescending().Take(slots.Count()).Sum());

    private const int TotalWeight = 1000;
    private const int MissingWeight = 10_000_000;

    /// <summary>
    /// Goals are minimum values. Limits hold the highest value of a stat while all other goals stay fulfilled;
    /// a stat is absent there when the other goals alone do not fit. Free slots go to the highest sum of all stats.
    /// </summary>
    public static PantheonPlan Solve(IReadOnlyList<PantheonDecor> pool, IReadOnlyDictionary<string, int> goals,
        IReadOnlySet<int>? owned = null, IReadOnlySet<int>? placed = null, CancellationToken token = default)
    {
        if (goals.Any(goal => !Stats.Contains(goal.Key) || goal.Value < 0))
            throw new ArgumentException("Unknown God Stat or negative goal.", nameof(goals));
        var limits = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var stat in Stats)
        {
            if (Limit(pool, goals, stat, token) is { } limit) limits[stat] = limit;
        }
        var items = Choose(pool, goals, null, owned, placed, token)!
            .OrderBy(item => item.Category).ThenByDescending(item => goals.Where(goal => goal.Value > 0).Sum(goal => item.EffectAmount(goal.Key)))
            .ThenByDescending(item => item.Effects.Sum(effect => effect.Amount)).ThenBy(item => item.Id).ToArray();
        var totals = Stats.ToDictionary(stat => stat, stat => items.Sum(item => item.EffectAmount(stat)), StringComparer.Ordinal);
        return new(Array.AsReadOnly(items), totals, limits, goals.All(goal => totals[goal.Key] >= goal.Value));
    }

    /// <summary>The highest value of a stat while all other goals stay fulfilled; null when those do not fit together.</summary>
    public static int? Limit(IReadOnlyList<PantheonDecor> pool, IReadOnlyDictionary<string, int> goals, string stat, CancellationToken token = default) =>
        Choose(pool, goals.Where(goal => goal.Key != stat).ToDictionary(), stat, null, null, token)?.Sum(item => item.EffectAmount(stat));

    // With a stat to maximize the goals are hard; the plan itself reports the smallest gap instead of failing.
    private static PantheonDecor[]? Choose(IReadOnlyList<PantheonDecor> pool, IReadOnlyDictionary<string, int> goals,
        string? maximize, IReadOnlySet<int>? owned, IReadOnlySet<int>? placed, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var model = new CpModel();
        var chosen = pool.Select(item => model.NewBoolVar("")).ToArray();
        foreach (var slots in PantheonCatalog.Default.Slots.GroupBy(slot => slot.Category))
            model.Add(LinearExpr.Sum(chosen.Where((_, i) => pool[i].Category == slots.Key)) <= slots.Count());
        LinearExpr Amount(string stat) => LinearExpr.WeightedSum(chosen, pool.Select(item => (long)item.EffectAmount(stat)));
        var missing = new List<IntVar>();
        foreach (var (stat, goal) in goals)
        {
            if (goal == 0) continue;
            if (maximize is not null) { model.Add(Amount(stat) >= goal); continue; }
            var gap = model.NewIntVar(0, goal, "");
            model.Add(Amount(stat) + gap >= goal);
            missing.Add(gap);
        }
        if (maximize is not null) model.Maximize(Amount(maximize));
        // Among equal sums prefer what is already owned, then what is already placed.
        else model.Maximize(LinearExpr.WeightedSum(chosen, pool.Select(item => (long)TotalWeight * item.Effects.Sum(effect => effect.Amount)
                + (owned?.Contains(item.Id) == true ? 20 : 0) + (placed?.Contains(item.Id) == true ? 1 : 0)))
            - MissingWeight * LinearExpr.Sum(missing));

        using var solver = new CpSolver { StringParameters = "num_search_workers:1 random_seed:0 linearization_level:2 max_time_in_seconds:5" };
        using var cancel = token.Register(solver.StopSearch);
        var status = solver.Solve(model);
        token.ThrowIfCancellationRequested();
        if (status == CpSolverStatus.Infeasible) return null;
        if (status != CpSolverStatus.Optimal) throw new InvalidOperationException($"Pantheon planner: {status}");
        return pool.Where((_, i) => solver.BooleanValue(chosen[i])).ToArray();
    }
}
