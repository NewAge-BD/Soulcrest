using Google.OrTools.Sat;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.Core.Combat;

public sealed class SkillLimitException(string message) : InvalidOperationException(message);

public static class SkillPlanner
{
    public const int Budget = 383;
    private static readonly long[] Costs = Enumerable.Range(0, 10)
        .Select(rank => (long)CombatSkillPointEfficiency.Calculate(null, rank + 1).InvestedPoints!.Value).ToArray();
    public static int Cost(int rank) => (int)Costs[rank];

    private sealed record Variables(IntVar Rank, IntVar Board, IntVar Arcana, IntVar Gear, IntVar Total);
    private sealed record Piece(string Key, int[] Lines, Dictionary<int, BoolVar> Options);

    // A maximum is a separate solve. Release only the selected end target or Arcana contribution.
    public static SkillSolution? Solve(string job, SkillBuild build, int? maximize = null,
        CancellationToken token = default, bool maximizeArcana = false)
    {
        token.ThrowIfCancellationRequested();
        var pool = ArcanaPools.ForClass(job);
        if (pool.Count == 0 || build.Skills == null || build.Gear == null ||
            build.Skills.Any(x => !pool.ContainsKey(x.Key) || x.Value == null) ||
            maximize.HasValue && !pool.ContainsKey(maximize.Value)) return null;
        var model = new CpModel();
        var cards = new Dictionary<ArcanaCard, Dictionary<int, IntVar>>();
        foreach (var card in Enum.GetValues<ArcanaCard>())
        {
            var levels = cards[card] = [];
            var present = new List<BoolVar>();
            foreach (var (id, group) in pool)
            {
                if (card != group && card is not (ArcanaCard.Chalice or ArcanaCard.Scale)) continue;
                var slot = model.NewBoolVar("");
                var level = levels[id] = model.NewIntVar(0, 4, "");
                model.Add(level >= slot);
                model.Add(level <= 4 * slot);
                present.Add(slot);
            }
            model.Add(LinearExpr.Sum(present) == 4);
            model.Add(LinearExpr.Sum(levels.Values) == 9);
        }

        // Interchangeable automatic slots need just one binary decision per piece and skill.
        var pieces = new List<Piece>();
        foreach (var (key, item) in build.Gear.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            bool active = SkillGear.Active.Contains(key);
            if (!active && !SkillGear.Passive.Contains(key) || item?.Lines == null || item.Lines.Length > 6 ||
                item.Item == null || item.Item != "" && !SkillGear.For(job, key).Any(i =>
                    i.Name == item.Item && i.Slots == item.Lines.Length)) return null;
            var lines = item.All.ToArray();
            if (lines.Where(x => x is not ("" or "-" or "Other")).GroupBy(x => x).Any(g => g.Count() > 1)) return null;
            var fixedIds = new int[lines.Length];
            var eligible = pool.Where(x => (x.Value is ArcanaCard.Parchment or ArcanaCard.Compass) == active)
                .Select(x => x.Key).ToArray();
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i] is "" or "-" || SkillGear.Attributes.Contains(lines[i])) continue;
                if (!int.TryParse(lines[i], out int id) || !eligible.Contains(id) || fixedIds.Contains(id)) return null;
                fixedIds[i] = id;
            }
            var options = new Dictionary<int, BoolVar>();
            int capacity = lines.Count(line => line == "");
            if (capacity > 0)
            {
                foreach (int id in eligible.Except(fixedIds))
                    if (id == maximize || build.For(id) is { Target: not null } or { Gear: > 0 })
                        options[id] = model.NewBoolVar("");
                model.Add(LinearExpr.Sum(options.Values) <= capacity);
            }
            pieces.Add(new(key, fixedIds, options));
        }

        var variables = new Dictionary<int, Variables>();
        var costs = new List<IntVar>();
        foreach (int id in pool.Keys)
        {
            var pin = build.For(id);
            if (pin.Target is < 1 or > 40 || pin.Ranks is < 0 or > 9 || pin.Board is < 0 or > 4 ||
                pin.Arcana is < 0 or > 12 || pin.Gear is < 0 or > 10) return null;
            bool wanted = maximize == id || pin.Target.HasValue;
            IntVar Source(int? value, int limit) => model.NewIntVar(value ?? 0, value ?? limit, "");
            var ranks = Source(pin.Ranks, wanted ? 9 : 0);
            var board = Source(pin.Board, wanted ? 4 : 0);
            var arcana = Source(maximizeArcana && maximize == id ? null : pin.Arcana, 12);
            var gear = Source(pin.Gear, 10);
            var level = Source(!maximizeArcana && maximize == id ? null : pin.Target, 40);
            model.Add(arcana == LinearExpr.Sum(cards.Values.Where(c => c.ContainsKey(id)).Select(c => c[id])));
            var options = pieces.Where(p => p.Options.ContainsKey(id)).Select(p => p.Options[id]);
            model.Add(gear == LinearExpr.Sum(options) + pieces.Count(p => p.Lines.Contains(id)));
            model.Add(level == 1 + ranks + board + arcana + gear);
            var cost = model.NewIntVar(0, 21, "");
            // Convex rank prices. Only the budget upper bound consumes cost, so the
            // three supporting lines are exact and expose the bound to the LP relaxation.
            model.Add(cost >= ranks);
            model.Add(cost >= 2 * ranks - 3);
            model.Add(cost >= 4 * ranks - 15);
            costs.Add(cost);
            variables[id] = new(ranks, board, arcana, gear, level);
        }
        model.Add(LinearExpr.Sum(costs) <= Budget);
        if (maximize is int skill) model.Maximize(maximizeArcana ? variables[skill].Arcana : variables[skill].Total);
        else model.Minimize(LinearExpr.Sum(variables.Values.Select(v => v.Gear)));

        using var solver = new CpSolver { StringParameters = "num_search_workers:1 random_seed:0 linearization_level:2 max_time_in_seconds:5" };
        using var cancel = token.Register(solver.StopSearch);
        token.ThrowIfCancellationRequested();
        var status = solver.Solve(model);
        token.ThrowIfCancellationRequested();
        if (status == CpSolverStatus.Infeasible) return null;
        if (status != CpSolverStatus.Optimal) throw new SkillLimitException($"Skill planner: {status}");
        int Value(IntVar variable) => (int)solver.Value(variable);
        foreach (var piece in pieces)
        {
            var auto = new Queue<int>(piece.Options.Where(x => solver.BooleanValue(x.Value)).Select(x => x.Key));
            int i = 0;
            foreach (var line in build.Gear[piece.Key].All)
            {
                if (line == "" && auto.TryDequeue(out var id)) piece.Lines[i] = id;
                i++;
            }
        }
        return new(variables.ToDictionary(x => x.Key, x => new SkillAllocation(Value(x.Value.Rank),
            Value(x.Value.Board), Value(x.Value.Arcana), Value(x.Value.Gear))),
            pieces.ToDictionary(p => p.Key, p => p.Lines),
            cards.ToDictionary(c => c.Key, c => c.Value.Where(x => Value(x.Value) > 0)
                .Select(x => new ArcanaLine(x.Key, Value(x.Value))).ToArray()));
    }
}
