using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class DaevanionStatPlannerTests
{
    private const int Aura = 17150000, Bolt = 17060000;
    private static readonly DaevanionBoard[] Cleric = DaevanionCatalog.Default.Boards.Where(b => b.ClassId == "Cleric").OrderBy(b => b.Id).ToArray();
    private static DaevanionStatPlanner Normal => new(Cleric.Where(b => b.FamilyId is not ("ariel" or "azphel")));
    private static readonly Dictionary<int, DaevanionSkillDemand> NoSkills = [];
    private static readonly Dictionary<string, int> NoStats = [];

    private static void Valid(DaevanionStatPlanner planner, DaevanionStatPlan plan)
    {
        int cost = 0;
        foreach (var board in planner.Boards)
        {
            var rules = DaevanionRuleCatalog.NodesOf(board).ToDictionary(n => n.Node.Id);
            var reached = new HashSet<int> { rules.Values.Single(n => n.Node.Kind == DaevanionNodeKind.Start).Node.Id };
            var open = new Queue<int>(reached);
            while (open.TryDequeue(out int at))
                foreach (int next in rules[at].NeighborIds)
                    if (plan.NodeIds.Contains(next) && reached.Add(next)) open.Enqueue(next);
            Assert.True(reached.SetEquals(rules.Keys.Where(plan.NodeIds.Contains)), "Route on " + board.FamilyId + " is not connected.");
            cost += reached.Sum(id => rules[id].Cost);
        }
        Assert.Equal(cost, plan.Cost);
    }

    private static int Level(DaevanionStatPlanner planner, DaevanionStatPlan plan, int skill) => planner.Boards.SelectMany(b => b.Nodes)
        .Count(n => plan.NodeIds.Contains(n.Id) && n.Effects.Any(e => e.SkillId == skill));

    private static string Common(DaevanionStatPlanner planner) => planner.Boards.SelectMany(b => b.Nodes).Select(DaevanionStatPlanner.KindOf)
        .OfType<string>().GroupBy(k => k).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;

    [Fact]
    public void ARouteByHandStaysConnectedAndUsesTheCheapestWay()
    {
        var planner = Normal;
        var rules = planner.Boards.SelectMany(DaevanionRuleCatalog.NodesOf).ToDictionary(n => n.Node.Id);
        var empty = planner.Manual(new HashSet<int>());
        Assert.Equal((0, planner.Boards.Count), (empty.Cost, empty.NodeIds.Count));
        foreach (int far in planner.Boards.Select(b => b.Nodes[^1].Id))
        {
            var route = planner.Manual(planner.With(empty.NodeIds, far));
            Valid(planner, route);
            Assert.Contains(far, route.NodeIds);
            // Independent check of the price: repeated relaxation over all nodes.
            var price = rules.ToDictionary(r => r.Key, r => empty.NodeIds.Contains(r.Key) ? 0 : 1_000_000);
            for (bool changed = true; changed;)
            {
                changed = false;
                foreach (var (id, rule) in rules)
                    foreach (int next in rule.NeighborIds)
                        if (price[id] + rules[next].Cost < price[next]) { price[next] = price[id] + rules[next].Cost; changed = true; }
            }
            Assert.Equal(price[far], route.Cost);
            // Every node of the way is needed: without any of them the far one is cut off.
            foreach (int id in route.NodeIds.Except(empty.NodeIds))
            {
                var cut = planner.Manual(route.NodeIds.Where(own => own != id).ToHashSet());
                Valid(planner, cut);
                Assert.DoesNotContain(far, cut.NodeIds);
            }
            Assert.True(route.NodeIds.SetEquals(planner.With(route.NodeIds, far)));
        }
        // Start fields cannot be removed, and unknown nodes change nothing.
        Assert.True(empty.NodeIds.SetEquals(planner.Manual(new HashSet<int> { -1 }).NodeIds));
        Assert.True(empty.NodeIds.SetEquals(planner.With(empty.NodeIds, -1)));
        Assert.False(planner.Manual(empty.NodeIds, new Dictionary<int, DaevanionSkillDemand> { [Aura] = new(1) }).SkillsReached);
    }

    [Fact]
    public void NothingWantedCostsNothing()
    {
        var plan = Normal.Plan(NoSkills, NoStats, 100);
        Assert.Equal(0, plan.Cost);
        Assert.True(plan.SkillsReached);
        Assert.Equal(4, plan.NodeIds.Count);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 0)]
    [InlineData(0, 4)]
    public void SkillsAloneMatchTheExactMinimum(int aura, int bolt)
    {
        var levels = new Dictionary<int, int> { [Aura] = aura, [Bolt] = bolt };
        var planner = Normal;
        // A zero only excludes a skill in the exact calculation; the same demand is an exact pin here.
        var plan = planner.Plan(levels.ToDictionary(l => l.Key, l => new DaevanionSkillDemand(l.Value, true)), NoStats, 200);
        Valid(planner, plan);
        Assert.True(plan.SkillsReached);
        Assert.Equal(DaevanionMinimum.Points("Cleric", levels), plan.Cost);
    }

    [Fact]
    public void SkillsComeBeforeStatsAndAreReachedEvenWithoutEnoughPoints()
    {
        var planner = Normal;
        var skills = new Dictionary<int, DaevanionSkillDemand> { [Aura] = new(4), [Bolt] = new(4) };
        var stats = new Dictionary<string, int> { [Common(planner)] = 30 };
        int minimum = DaevanionMinimum.Points("Cleric", new Dictionary<int, int> { [Aura] = 4, [Bolt] = 4 })!.Value;
        foreach (int budget in new[] { 10, minimum + 3, 150 })
        {
            var plan = planner.Plan(skills, stats, budget);
            Valid(planner, plan);
            Assert.True(plan.SkillsReached);
            Assert.True(Level(planner, plan, Aura) >= 4 && Level(planner, plan, Bolt) >= 4);
            Assert.InRange(plan.Cost, minimum, Math.Max(budget, minimum));
        }
    }

    [Fact]
    public void ExactBoardLevelsAreNeverExceededByAStatRoute()
    {
        var planner = Normal;
        var skills = new Dictionary<int, DaevanionSkillDemand> { [Aura] = new(0, true), [Bolt] = new(2, true) };
        var plan = planner.Plan(skills, new Dictionary<string, int> { [Common(planner)] = 20 }, 200);
        Valid(planner, plan);
        Assert.Equal(0, Level(planner, plan, Aura));
        Assert.Equal(2, Level(planner, plan, Bolt));
    }

    [Fact]
    public void AWantedNumberOfSkillNodesIsFreeToUseAnyBoard()
    {
        var planner = Normal;
        string aura = DaevanionStatPlanner.SkillKey(Aura);
        Assert.Equal((Aura, null), (DaevanionStatPlanner.SkillOf(aura), DaevanionStatPlanner.SkillOf("Critical")));
        int all = planner.Available(aura);
        var skills = new Dictionary<int, DaevanionSkillDemand> { [Aura] = new(2, true) };
        var before = planner.Plan(skills, NoStats, 200);
        Assert.Equal(2, before.Count(aura));
        // The number counts in total, may exceed an exact level and comes before stats.
        var plan = planner.Plan(skills, new Dictionary<string, int> { [aura] = 3, [Common(planner)] = 200 }, 200, [before.NodeIds]);
        Valid(planner, plan);
        Assert.InRange(plan.Cost, 1, 200);
        Assert.True(plan.SkillsReached);
        Assert.Equal((3, 3), (plan.Count(aura), Level(planner, plan, Aura)));
        // Any choice of single nodes costs at least as much as letting the search pick them.
        var free = planner.Plan(NoSkills, new Dictionary<string, int> { [aura] = 2 }, 400);
        Assert.Equal(2, free.Count(aura));
        Assert.InRange(free.Cost, 1, before.Cost);
        // The most possible is not limited by an exact level either.
        Assert.Equal(all, planner.Most(skills, NoStats, 400, aura, null, [before.NodeIds]).Count(aura));
        // Without enough points the Skill Planner's levels stay.
        plan = planner.Plan(skills, new Dictionary<string, int> { [aura] = all }, before.Cost, [before.NodeIds]);
        Assert.True(plan.SkillsReached);
        Assert.InRange(plan.Cost, 1, before.Cost);
        Assert.InRange(plan.Count(aura), 2, all - 1);
    }

    [Fact]
    public void AShownMaximumCanBeChosenAndKeepsTheOtherInputs()
    {
        var planner = Normal;
        var skills = new Dictionary<int, DaevanionSkillDemand> { [Aura] = new(2) };
        var stats = new Dictionary<string, int> { ["Accuracy"] = 2 };
        if (planner.Available("Accuracy") == 0) stats = [];
        string stat = Common(planner);
        var plan = planner.Plan(skills, stats, 80);
        var most = planner.Most(skills, stats, 80, stat, null, [plan.NodeIds]);
        Valid(planner, most);
        Assert.InRange(most.Cost, 0, 80);
        Assert.True(most.SkillsReached);
        Assert.InRange(most.Count(stat), plan.Count(stat) + 1, planner.Available(stat));
        stats[stat] = most.Count(stat);
        var chosen = planner.Plan(skills, stats, 80, [plan.NodeIds, most.NodeIds]);
        Valid(planner, chosen);
        Assert.InRange(chosen.Cost, 0, 80);
        Assert.All(stats, s => Assert.True(chosen.Count(s.Key) >= s.Value));
    }

    [Fact]
    public void TheRouteBehindAMaximumCountsAtAnyPositionOfTheStarts()
    {
        var planner = new DaevanionStatPlanner([MarchutanBoard.For(Cleric[0])]);
        var kinds = planner.Boards[0].Nodes.Select(DaevanionStatPlanner.KindOf).OfType<string>().Distinct().ToArray();
        foreach (string stat in kinds)
        {
            var most = planner.Most(NoSkills, NoStats, 45, stat);
            var poor = Enumerable.Repeat(planner.Plan(NoSkills, NoStats, 45).NodeIds, 5);
            var plan = planner.Plan(NoSkills, new Dictionary<string, int> { [stat] = most.Count(stat) }, 45, [.. poor, most.NodeIds]);
            Valid(planner, plan);
            Assert.True(plan.Count(stat) >= most.Count(stat), stat);
        }
    }

    [Fact]
    public void EveryPoolIsPlannedAloneAndTheResultIsRepeatable()
    {
        foreach (var board in Cleric.Where(b => b.FamilyId is "ariel" or "azphel").Append(MarchutanBoard.For(Cleric[0])))
        {
            var planner = new DaevanionStatPlanner([board]);
            string stat = Common(planner);
            var first = planner.Plan(NoSkills, new Dictionary<string, int> { [stat] = 3 }, 60);
            Valid(planner, first);
            Assert.True(first.Count(stat) >= 3, board.FamilyId);
            Assert.True(first.NodeIds.SetEquals(planner.Plan(NoSkills, new Dictionary<string, int> { [stat] = 3 }, 60).NodeIds));
            // With enough points for the whole board, every node is possible.
            Assert.Equal(planner.Available(stat), planner.Most(NoSkills, NoStats, planner.MaximumCost, stat).Count(stat));
        }
    }

    [Fact]
    public void CombinationNodesAreCountedApartFromTheirSingleStats()
    {
        foreach (var board in Cleric.Where(b => b.FamilyId is "ariel" or "azphel").Append(MarchutanBoard.For(Cleric[0])))
        {
            var planner = new DaevanionStatPlanner([board]);
            var kinds = board.Nodes.Select(DaevanionStatPlanner.KindOf).OfType<string>().Distinct().ToArray();
            Assert.Equal(board.Nodes.Count(n => n.Kind == DaevanionNodeKind.Stat), kinds.Sum(k => planner.Available(k)));
            var combination = kinds.First(k => k.Contains('+'));
            var plan = planner.Plan(NoSkills, new Dictionary<string, int> { [combination] = 1 }, 60);
            Valid(planner, plan);
            Assert.True(plan.Count(combination) >= 1);
            string single = combination.Split('+')[0];
            Assert.Equal(board.Nodes.Count(n => plan.NodeIds.Contains(n.Id) && n.Effects.Count == 1 && n.Effects[0].StatId == single), plan.Count(single));
        }
    }

    [Fact]
    public void CancelledSearchesStop() => Assert.ThrowsAny<OperationCanceledException>(() =>
        Normal.Most(NoSkills, NoStats, 50, Common(Normal), token: new CancellationToken(true)));
}
