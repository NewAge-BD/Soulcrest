using System.Diagnostics;
using Soulcrest.Core.Pantheon;
using Xunit;
using Xunit.Abstractions;

namespace Soulcrest.Core.Tests;

public sealed class PantheonPlannerTests(ITestOutputHelper output)
{
    private static readonly PantheonDecor[] Pool = PantheonCatalog.Default.Items.Where(item => item.IncludesFaction("asmodian")).ToArray();
    private static Dictionary<string, int> Goals(params (string Stat, int Value)[] goals) => goals.ToDictionary(g => g.Stat, g => g.Value);

    [Fact]
    public void WithoutGoalsEveryLimitIsTheSumOfTheBestItemsPerCategory()
    {
        var plan = PantheonPlanner.Solve(Pool, Goals());
        Assert.True(plan.Reachable);
        foreach (var stat in PantheonPlanner.Stats)
            Assert.Equal(PantheonCatalog.Default.Slots.GroupBy(slot => slot.Category).Sum(slots =>
                Pool.Where(item => item.Category == slots.Key).Select(item => item.EffectAmount(stat)).OrderDescending().Take(slots.Count()).Sum()),
                plan.Limits[stat]);
    }

    [Fact]
    public void PlanFillsOneColossusFourStatuesAndTwelveDistinctArtworks()
    {
        var plan = PantheonPlanner.Solve(Pool, Goals());
        Assert.Equal(17, plan.Items.Select(item => item.Id).Distinct().Count());
        Assert.Equal(new[] { 1, 4, 12 }, plan.Items.GroupBy(item => item.Category).OrderBy(group => group.Key).Select(group => group.Count()));
        foreach (var stat in PantheonPlanner.Stats) Assert.Equal(plan.Items.Sum(item => item.EffectAmount(stat)), plan.Totals[stat]);
    }

    [Theory]
    [InlineData("Wisdom", "Illusion")]
    [InlineData("Destiny", "Life")]
    [InlineData("Freedom", "Death")]
    public void FixingOneStatLowersWhatTheOtherCanStillReachAndThatRestIsReallyReachable(string first, string second)
    {
        var open = PantheonPlanner.Solve(Pool, Goals());
        var fixedFirst = PantheonPlanner.Solve(Pool, Goals((first, open.Limits[first])));
        Assert.Equal(open.Limits[first], fixedFirst.Totals[first]);
        Assert.Equal(open.Limits[first], fixedFirst.Limits[first]);
        Assert.True(fixedFirst.Limits[second] < open.Limits[second]);
        var both = PantheonPlanner.Solve(Pool, Goals((first, open.Limits[first]), (second, fixedFirst.Limits[second])));
        Assert.True(both.Reachable);
        Assert.False(PantheonPlanner.Solve(Pool, Goals((first, open.Limits[first]), (second, fixedFirst.Limits[second] + 1))).Reachable);
    }

    [Fact]
    public void SmallPoolsMatchAnExhaustiveSearch()
    {
        var random = new Random(7);
        for (var round = 0; round < 12; round++)
        {
            // Fourteen artworks leave 91 full placements, so every one of them can be compared.
            var pool = Pool.Where(item => item.Category == PantheonDecorCategory.Artwork).OrderBy(_ => random.Next()).Take(14)
                .Concat(Pool.Where(item => item.Category == PantheonDecorCategory.Colossus)).ToArray();
            var artworks = pool.Where(item => item.Category == PantheonDecorCategory.Artwork).ToArray();
            var placements = (from a in Enumerable.Range(0, 14) from b in Enumerable.Range(a + 1, 13 - a)
                from colossus in pool.Except(artworks)
                select artworks.Where((_, i) => i != a && i != b).Append(colossus).ToArray()).ToArray();
            int Sum(PantheonDecor[] items, string stat) => items.Sum(item => item.EffectAmount(stat));
            var goal = placements.Max(items => Sum(items, "Life")) - 1;
            var valid = placements.Where(items => Sum(items, "Life") >= goal).ToArray();
            var plan = PantheonPlanner.Solve(pool, Goals(("Life", goal)));
            foreach (var stat in PantheonPlanner.Stats.Where(stat => stat != "Life"))
                Assert.Equal(valid.Max(items => Sum(items, stat)), plan.Limits[stat]);
            Assert.Equal(valid.Max(items => items.Sum(item => item.Effects.Sum(effect => effect.Amount))), plan.Totals.Values.Sum());
        }
    }

    [Fact]
    public void OwnedPoolIsNeverExtendedAndUnreachableGoalsReportTheClosestPlan()
    {
        var owned = Pool.Where(item => item.Category == PantheonDecorCategory.Artwork && item.EffectAmount("Wisdom") > 0).Take(3).ToArray();
        var plan = PantheonPlanner.Solve(owned, Goals(("Wisdom", 500), ("Life", 1)));
        Assert.False(plan.Reachable);
        Assert.Equal(owned.Sum(item => item.EffectAmount("Wisdom")), plan.Totals["Wisdom"]);
        Assert.Subset(owned.Select(item => item.Id).ToHashSet(), plan.Items.Select(item => item.Id).ToHashSet());
        Assert.False(plan.Limits.ContainsKey("Life"));
        Assert.Empty(PantheonPlanner.Solve([], Goals()).Items);
    }

    [Fact]
    public void EqualPlansPreferOwnedDecorationsWithoutLosingPoints()
    {
        var open = PantheonPlanner.Solve(Pool, Goals(("Wisdom", 40)));
        var owned = Pool.Except(open.Items).Select(item => item.Id).ToHashSet();
        var preferred = PantheonPlanner.Solve(Pool, Goals(("Wisdom", 40)), owned);
        Assert.Equal(open.Totals.Values.Sum(), preferred.Totals.Values.Sum());
        Assert.Contains(preferred.Items, item => owned.Contains(item.Id));
    }

    [Fact]
    public void InGamePlacementHasTheShownTotalsAndNeverBeatsThePlanner()
    {
        // All 17 places and the nine totals of the game window "Pantheon Display Effect".
        int[] placement = [201, 205, 118, 119, 202, 54, 120, 52, 188, 192, 198, 199, 1000, 1020, 1021, 1023, 5001];
        var shown = Goals(("Life", 27), ("Wisdom", 96), ("Destiny", 22), ("Illusion", 47), ("Freedom", 32), ("Death", 32), ("Space", 32), ("Time", 45), ("Destruction", 45));
        var placed = placement.Select(id => PantheonCatalog.Default.Find(id)!).ToArray();
        foreach (var stat in PantheonPlanner.Stats) Assert.Equal(shown.GetValueOrDefault(stat), placed.Sum(item => item.EffectAmount(stat)));
        var faction = new[] { "asmodian", "elyos" }.First(name => placed.All(item => item.IncludesFaction(name)));
        var plan = PantheonPlanner.Solve(PantheonCatalog.Default.Items.Where(item => item.IncludesFaction(faction)).ToArray(), shown);
        Assert.True(plan.Reachable);
        foreach (var (stat, value) in shown) Assert.True(plan.Limits[stat] >= value);
        Assert.True(plan.Totals.Values.Sum() >= shown.Values.Sum());
        // From exactly these items the planner finds exactly this placement.
        Assert.Equal(placement.Order(), PantheonPlanner.Solve(placed, shown).Items.Select(item => item.Id).Order());
    }

    [Fact]
    public void LiveCalculationStaysShort()
    {
        PantheonPlanner.Solve(Pool, Goals());
        foreach (var goals in new[] { Goals(), Goals(("Wisdom", 60)), Goals(("Wisdom", 70), ("Illusion", 20), ("Destiny", 15), ("Death", 20)) })
        {
            var watch = Stopwatch.StartNew();
            var plan = PantheonPlanner.Solve(Pool, goals);
            output.WriteLine($"{watch.ElapsedMilliseconds} ms · {string.Join(", ", plan.Limits)} · {plan.Reachable}");
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        }
    }
}
