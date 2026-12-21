using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class ArcanaCalculatorTests
{
    [Fact]
    public void EveryClassHasCompleteDisjointPoolsAndLegalCards()
    {
        foreach (var character in DaevanionCatalog.Default.Classes)
        {
            var pools = ArcanaPools.ForClass(character.Id);
            var calculator = new ArcanaCalculator(character.Id);
            Assert.Equal(22, pools.Count);
            Assert.Equal(6, pools.Values.Count(c => c == ArcanaCard.Parchment));
            Assert.Equal(6, pools.Values.Count(c => c == ArcanaCard.Compass));
            Assert.Equal(5, pools.Values.Count(c => c == ArcanaCard.Bell));
            Assert.Equal(5, pools.Values.Count(c => c == ArcanaCard.Mirror));
            foreach (var (id, card) in pools)
            {
                var skill = DaevanionCatalog.Default.GetSkill(id)!;
                Assert.Equal(character.Id, skill.ClassId);
                Assert.NotNull(DaevanionCatalog.Default.GetAsset(skill.ImageAssetId));
                Assert.Equal(card is ArcanaCard.Parchment or ArcanaCard.Compass, skill.Kind == DaevanionSkillKind.Active);
            }
            var goals = new Dictionary<int, int>();
            var plan = calculator.Calculate(goals)!;
            Assert.All(plan.Allowed.Values, values => Assert.Equal(Enumerable.Range(0, 13), values));
            foreach (var pair in pools.GroupBy(p => p.Value))
            {
                goals[pair.First().Key] = 5;
                goals[pair.Last().Key] = 0;
            }
            plan = calculator.Calculate(goals)!;
            Assert.Equal(Enum.GetValues<ArcanaCard>(), plan.Cards.Keys);
            foreach (var (card, lines) in plan.Cards)
            {
                Assert.Equal(4, lines.Length);
                Assert.Equal(4, lines.DistinctBy(line => line.SkillId).Count());
                Assert.Equal(9, lines.Sum(line => line.Level));
                foreach (var line in lines)
                {
                    Assert.InRange(line.Level, 1, 4);
                    Assert.True(card is ArcanaCard.Chalice or ArcanaCard.Scale || pools[line.SkillId] == card);
                }
            }
            foreach (var (id, level) in goals)
                Assert.Equal(level, plan.Cards.Values.SelectMany(x => x).Where(l => l.SkillId == id).Sum(l => l.Level));
            var reversed = calculator.Calculate(goals.Reverse().ToDictionary())!;
            Assert.Equal(plan.Cards.Values.SelectMany(x => x), reversed.Cards.Values.SelectMany(x => x));
        }
    }

    [Fact]
    public void ACompleteSetOfExactGoalsCannotTradeAnySingleLevel()
    {
        var calculator = new ArcanaCalculator("Ranger");
        var groups = ArcanaPools.ForClass("Ranger").GroupBy(p => p.Value).ToArray();
        var goals = new Dictionary<int, int>();
        // Each specialist uses levels 4, 3, 1, 1. Distribute the two universal cards
        // over the remaining six skills, repeating one skill from each active group.
        foreach (var group in groups)
            foreach (var (skill, level) in group.Zip(new[] { 4, 3, 1, 1, 4, 3 }))
                goals[skill.Key] = level;
        foreach (var group in groups.Take(2)) goals[group.First().Key]++;
        foreach (var group in groups.Skip(2)) goals[group.Last().Key] = 1;
        Assert.Equal(54, goals.Values.Sum());
        var plan = calculator.Calculate(goals)!;
        foreach (var (id, values) in plan.Allowed)
            Assert.Equal(goals[id], Assert.Single(values));
    }

    [Fact]
    public void TwoTargetsSharingThreeCardsMatchIndependentEnumeration()
    {
        var pairs = (from x in Enumerable.Range(0, 5)
                     from y in Enumerable.Range(0, 5)
                     where x + y <= 7
                     select (x, y)).ToArray();
        var totals = (from a in pairs from b in pairs from c in pairs
                      select (first: a.x + b.x + c.x, second: a.y + b.y + c.y)).ToHashSet();
        var calculator = new ArcanaCalculator("Gladiator");
        for (int i = 0; i <= 12; i++)
        {
            var plan = calculator.Calculate(new Dictionary<int, int> { [11020000] = i })!;
            Assert.Equal(totals.Where(p => p.first == i).Select(p => p.second).Order(), plan.Allowed[11190000]);
        }
    }

    [Fact]
    public void ExclusionsMustLeaveFourDifferentPassivesAndEnoughUpgradeCapacity()
    {
        var calculator = new ArcanaCalculator("Gladiator");
        var goals = new Dictionary<int, int> { [11710000] = 0, [11730000] = 1, [11750000] = 1 };
        var plan = calculator.Calculate(goals)!;
        Assert.DoesNotContain(0, plan.Allowed[11770000]);
        Assert.DoesNotContain(1, plan.Allowed[11770000]);
        goals[11770000] = 1;
        Assert.Null(calculator.Calculate(goals));
        goals[11770000] = 0;
        Assert.Null(calculator.Calculate(goals));
    }
}
