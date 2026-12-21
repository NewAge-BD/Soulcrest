using Google.OrTools.LinearSolver;

namespace Soulcrest.Core.Daevanion;

/// <summary>Cost of the smallest connected selection for exact skill contributions, independent
/// of score, weights, optional board priorities and the player's current node selection.</summary>
public static class DaevanionMinimum
{
    private sealed record Link(int From, int To, Variable Used);

    // All skill effects currently belong to the shared normal pool. Null means proven infeasible.
    public static int? Points(string job, IReadOnlyDictionary<int, int> levels,
        int characterLevel = int.MaxValue, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (levels.Values.Any(level => level < 0 || level > 4)) return null;
        if (levels.Values.All(level => level == 0)) return 0;
        var boards = DaevanionRuleCatalog.Default.ForClass(job)
            .Where(b => b.Pool == DaevanionBudgetPool.Normal && b.MinimumLevel <= characterLevel).ToArray();
        var skills = boards.SelectMany(b => b.Nodes).Where(n => n.Node.Kind == DaevanionNodeKind.Skill)
            .ToDictionary(n => n.Node.Id, n => n.Node.Effects.Single().SkillId!.Value);
        if (levels.Any(pair => skills.Values.Count(id => id == pair.Key) < pair.Value)) return null;

        using var solver = Solver.CreateSolver("SCIP") ?? throw new InvalidOperationException("SCIP unavailable.");
        solver.SetNumThreads(1);
        var selected = new Dictionary<int, Variable>();
        foreach (var board in boards)
        {
            token.ThrowIfCancellationRequested();
            var nodes = board.Nodes.ToDictionary(n => n.Node.Id);
            var root = board.Nodes.Single(n => n.Node.Kind == DaevanionNodeKind.Start).Node.Id;
            var terminals = nodes.Keys.Where(id => skills.TryGetValue(id, out int skill) && levels.ContainsKey(skill)).ToHashSet();
            if (terminals.Count == 0) continue;

            // Contract paths without choices or targets. Their costs are paid once on entering.
            var junctions = nodes.Keys.Where(id => id == root || nodes[id].NeighborIds.Count != 2 || terminals.Contains(id)).ToHashSet();
            var links = new List<Link>();
            foreach (var from in junctions)
            {
                foreach (var next in nodes[from].NeighborIds)
                {
                    int prior = from, to = next, cost = nodes[to].Cost;
                    while (!junctions.Contains(to))
                    {
                        var neighbors = nodes[to].NeighborIds;
                        (prior, to) = (to, neighbors[0] == prior ? neighbors[1] : neighbors[0]);
                        cost += nodes[to].Cost;
                    }
                    if (to == root || to == from) continue;
                    var used = solver.MakeBoolVar("");
                    links.Add(new(from, to, used));
                    solver.Objective().SetCoefficient(used, cost);
                }
            }

            // Orient the selected tree away from its free start. Each node has at most one parent.
            foreach (int id in junctions.Where(id => id != root))
            {
                var node = selected[id] = solver.MakeBoolVar("");
                var parent = solver.MakeConstraint(0, 0);
                parent.SetCoefficient(node, -1);
                foreach (var link in links.Where(l => l.To == id)) parent.SetCoefficient(link.Used, 1);
            }

            // Strengthen the relaxation: a junction must be connected before any branch
            // can leave it. Non-target leaves can always be pruned from a minimum tree.
            foreach (int id in junctions.Where(id => id != root))
            {
                var outgoing = links.Where(l => l.From == id).ToArray();
                var children = solver.MakeConstraint(0, outgoing.Length);
                if (!terminals.Contains(id)) children.SetCoefficient(selected[id], -1);
                foreach (var link in outgoing)
                {
                    children.SetCoefficient(link.Used, 1);
                    var connected = solver.MakeConstraint(-1, 0);
                    connected.SetCoefficient(link.Used, 1);
                    connected.SetCoefficient(selected[id], -1);
                    foreach (var back in links.Where(l => l.From == link.To && l.To == id))
                        connected.SetCoefficient(back.Used, 1);
                }
            }

            // A selected target must be reachable from the start. Independent unit flows may
            // share any selected link, so a common prefix is never charged twice.
            foreach (int target in terminals.Where(id => levels[skills[id]] > 0))
            {
                token.ThrowIfCancellationRequested();
                var balance = junctions.Where(id => id != root).ToDictionary(id => id, _ => solver.MakeConstraint(0, 0));
                balance[target].SetCoefficient(selected[target], -1);
                foreach (var link in links)
                {
                    if (link.From == target) continue;
                    var flow = solver.MakeNumVar(0, 1, "");
                    var capacity = solver.MakeConstraint(-1, 0);
                    capacity.SetCoefficient(flow, 1);
                    capacity.SetCoefficient(link.Used, -1);
                    balance[link.To].SetCoefficient(flow, 1);
                    if (link.From != root) balance[link.From].SetCoefficient(flow, -1);
                }
            }
        }
        foreach (var (skill, level) in levels)
        {
            var count = solver.MakeConstraint(level, level);
            foreach (var (id, value) in skills)
                if (skill == value) count.SetCoefficient(selected[id], 1);
        }
        solver.Objective().SetMinimization();
        using var stop = token.Register(() => solver.InterruptSolve());
        token.ThrowIfCancellationRequested();
        var status = solver.Solve();
        token.ThrowIfCancellationRequested();
        if (status == Solver.ResultStatus.INFEASIBLE) return null;
        if (status != Solver.ResultStatus.OPTIMAL) throw new InvalidOperationException($"Board minimum: {status}");
        return (int)Math.Round(solver.Objective().Value());
    }
}
