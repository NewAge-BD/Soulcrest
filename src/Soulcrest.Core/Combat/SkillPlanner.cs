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
    private sealed record Piece(string Key, int[] Lines, Dictionary<int, BoolVar> Options, int[] Held);

    // Worn cards only choose between plans with the same minimal Gear; they never relax or add a target.
    // A maximum is a separate solve. Release only the selected end target or Arcana contribution.
    public static SkillSolution? Solve(string job, SkillBuild build, int? maximize = null,
        CancellationToken token = default, bool maximizeArcana = false,
        IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? worn = null)
    {
        token.ThrowIfCancellationRequested();
        var pool = ArcanaPools.ForClass(job);
        if (pool.Count == 0 || build.Skills == null || build.Gear == null ||
            build.Skills.Any(x => !pool.ContainsKey(x.Key) || x.Value == null) ||
            maximize.HasValue && !pool.ContainsKey(maximize.Value)) return null;
        var model = new CpModel();
        var cards = new Dictionary<ArcanaCard, Dictionary<int, IntVar>>();
        var slots = new Dictionary<(ArcanaCard Card, int Skill), BoolVar>();
        foreach (var card in Enum.GetValues<ArcanaCard>())
        {
            var levels = cards[card] = [];
            var present = new List<BoolVar>();
            foreach (var (id, group) in pool)
            {
                if (card != group && card is not (ArcanaCard.Chalice or ArcanaCard.Scale)) continue;
                var slot = slots[(card, id)] = model.NewBoolVar("");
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
        var holds = new List<BoolVar>();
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
            // Held choices of automatic lines; anything a changed file could contain besides is ignored.
            var held = build.Held?.GetValueOrDefault(key) is { } saved && saved.Length == lines.Length
                ? saved.Select((id, i) => lines[i] == "" && eligible.Contains(id) && !fixedIds.Contains(id) ? id : 0).ToArray()
                : new int[lines.Length];
            var options = new Dictionary<int, BoolVar>();
            int capacity = lines.Count(line => line == "");
            if (capacity > 0)
            {
                foreach (int id in eligible.Except(fixedIds))
                    if (id == maximize || build.For(id) is { Target: not null } or { Gear: > 0 } || held.Contains(id))
                        options[id] = model.NewBoolVar("");
                model.Add(LinearExpr.Sum(options.Values) <= capacity);
            }
            pieces.Add(new(key, fixedIds, options, held));
            holds.AddRange(options.Where(o => held.Contains(o.Key)).Select(o => o.Value));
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
        // Keeping a held soulbind outweighs any saving, but it still gives way to an input that needs the slot.
        else model.Minimize(LinearExpr.Sum(variables.Values.Select(v => v.Gear)) - 1000 * LinearExpr.Sum(holds));

        using var solver = new CpSolver { StringParameters = "num_search_workers:1 random_seed:0 linearization_level:2 max_time_in_seconds:5" };
        using var cancel = token.Register(solver.StopSearch);
        token.ThrowIfCancellationRequested();
        var status = solver.Solve(model);
        token.ThrowIfCancellationRequested();
        if (status == CpSolverStatus.Infeasible) return null;
        if (status != CpSolverStatus.Optimal) throw new SkillLimitException($"Skill planner: {status}");
        using var nearest = new CpSolver { StringParameters = "num_search_workers:1 random_seed:0 linearization_level:2 max_time_in_seconds:2" };
        var chosen = solver;
        // The worn cards enter the model only now, so the first solution depends on the inputs alone.
        var kept = new List<LinearExpr>();
        if (maximize is null && worn != null)
            foreach (var (card, lines) in worn)
                foreach (var line in lines)
                {
                    if (!slots.TryGetValue((card, line.SkillId), out var slot)) continue;
                    // One kept skill outweighs every level shift, at most 54 together.
                    var same = model.NewIntVar(0, line.Level, "");
                    model.Add(same <= cards[card][line.SkillId]);
                    kept.Add(1000 * slot + same);
                }
        if (kept.Count > 0)
        {
            // User decision 2026-12-22: wearing other cards never changes gear, ranks, boards or the Arcana
            // total of a target. Only the place of the skills on the cards and automatic fillers may follow.
            void Keep(IntVar variable) => model.Add(variable == solver.Value(variable));
            foreach (var (id, row) in variables)
            {
                foreach (var part in new[] { row.Rank, row.Board, row.Gear }) Keep(part);
                if (build.For(id).Target.HasValue) Keep(row.Arcana);
            }
            foreach (var option in pieces.SelectMany(p => p.Options.Values)) Keep(option);
            model.Maximize(LinearExpr.Sum(kept));
            using var stop = token.Register(nearest.StopSearch);
            // Every feasible answer here is a valid plan, so a time limit only costs closeness.
            var found = nearest.Solve(model);
            token.ThrowIfCancellationRequested();
            if (found is CpSolverStatus.Optimal or CpSolverStatus.Feasible) chosen = nearest;
        }
        int Value(IntVar variable) => (int)chosen.Value(variable);
        foreach (var piece in pieces)
        {
            var used = piece.Options.Where(x => chosen.BooleanValue(x.Value)).Select(x => x.Key).ToList();
            for (int line = 0; line < piece.Held.Length; line++)
                if (piece.Held[line] > 0 && used.Remove(piece.Held[line])) piece.Lines[line] = piece.Held[line];
            var auto = new Queue<int>(used);
            int i = 0;
            foreach (var line in build.Gear[piece.Key].All)
            {
                if (line == "" && piece.Lines[i] == 0 && auto.TryDequeue(out var id)) piece.Lines[i] = id;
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
