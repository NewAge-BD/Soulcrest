using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class SkillPlannerTests
{
    [Fact]
    public void GlobalDaevaEquipmentResolvesByItemIdAndUsesFourNormalSlots()
    {
        (int Id, string Piece, string Icon)[] items =
        [
            (100530001, "weapon", "307c37bd8a7e4146"), (115030118, "guard", "d1a5f2e5de63461c"),
            (210330133, "helm", "ece9ba487a769ea0"), (210430133, "pauldrons", "fae433390bdd95ad"),
            (210130134, "top", "77003ee438db499d"), (210230133, "legs", "6f1d37baefedb0b1"),
            (210530133, "gloves", "bf5b12249926d909"), (210630133, "shoes", "91c75bf2ba10fd1b"),
            (210730133, "cloak", "7560ddffaec548d3"), (310130135, "necklace", "116a4ca7ba873495"),
            (310230137, "earrings1", "db8f85cf1eb7de2b"), (310330137, "ring1", "4e21e92864970442")
        ];
        foreach (var (id, piece, icon) in items)
        {
            var item = Assert.IsType<SkillGearItem>(SkillGear.Identify(id));
            Assert.Contains(item, SkillGear.For("Sorcerer", piece));
            Assert.Equal(icon, item.Icon);
            Assert.Equal(4, item.Slots);
            Assert.Equal(piece == "weapon" ? 70 : 86, item.Level);
        }
    }

    // Season 2 crafted gear: bought and bound variants of all ten weapon-type pieces, armour and jewellery.
    [Theory]
    [InlineData(110120001, "Noble Dragon Lord Greatsword", 118, 5)]
    [InlineData(110120002, "Horned Dragon Lord Greatsword", 118, 5)]
    [InlineData(110120022, "Horned Dragon Lord Greatsword", 118, 5)]
    [InlineData(110120007, "Splendent Horned Dragon Lord Greatsword", 126, 5)]
    [InlineData(110120024, "Splendent Horned Dragon Lord Greatsword", 126, 5)]
    [InlineData(110920002, "Horned Dragon Lord Fist", 118, 5)]
    [InlineData(115020002, "Horned Dragon Lord Guard", 118, 6)]
    [InlineData(210120002, "Horned Dragon Lord Breastplate", 118, 6)]
    [InlineData(310320002, "Horned Dragon Lord Ring", 118, 6)]
    [InlineData(110120011, "Ancient Spirit Greatsword", 110, 4)]
    [InlineData(110120003, "Ludra's Blade of Extinction", 102, 3)]
    [InlineData(110930002, "Wisdom Fist", 36, 4)]
    public void SeasonTwoGearHasItsGlobalNameLevelAndSlots(int id, string name, int level, int slots)
    {
        var item = SkillGear.Identify(id)!;
        Assert.Equal((name, level, slots), (item.Name, item.Level, item.Slots));
    }

    [Fact]
    public void SeasonTwoWeaponsExistForEveryClass()
    {
        foreach (var job in DaevanionCatalog.Default.Classes)
            foreach (var (prefix, level) in new[] { ("Noble", 118), ("Horned", 118), ("Splendent Noble", 126), ("Splendent Horned", 126) })
            {
                var item = Assert.Single(SkillGear.For(job.Id, "weapon"), x => x.Name.StartsWith(prefix + " Dragon Lord ", StringComparison.Ordinal));
                Assert.Equal(("Heroic", level, 5), (item.Grade, item.Level, item.Slots));
                Assert.True(item.Ids.Length >= 2);
            }
        // The planner stores a model by name, so a name must stay unique per piece and class.
        Assert.DoesNotContain(SkillGear.Items.GroupBy(x => (x.Type, x.Job, x.Name)), group => group.Count() > 1);
    }

    [Fact]
    public void SavedPlansFollowRenamedModelsAndKeepTheirTargets()
    {
        var job = SkillGear.Identify(110120001)!.Job;
        var saved = new GearBinding("Yinglong Dragon Lord Greatsword", ["Attack", "-", "Might", "", "Block", "HP"], "MP");
        var current = SkillGear.Upgrade(job, "weapon", saved);
        Assert.Equal("Noble Dragon Lord Greatsword", current.Item);
        Assert.Equal(["Attack", "Might", "", "Block", "HP"], current.Lines);
        Assert.Equal("MP", current.Philosopher);
        Assert.Same(current, SkillGear.Upgrade(job, "weapon", current));
        var unknown = new GearBinding("Unknown Greatsword", ["-"]);
        Assert.Same(unknown, SkillGear.Upgrade(job, "weapon", unknown));
        var build = SkillBuild.Empty;
        build.Gear["weapon"] = saved;
        Assert.Null(SkillPlanner.Solve(job, build));
        build.Gear["weapon"] = current;
        Assert.NotNull(SkillPlanner.Solve(job, build));
    }

    [Fact]
    public void ChestChancesMatchInGameWithThreeStatsAndOneSkillReserved()
    {
        string[] held = ["Attack", "Accuracy", "Double Resist", "17740000"];
        decimal Rate(string key) => Math.Round(SkillGear.Chance("top", key, held, 10)!.Value, 3);
        Assert.Equal(2.673m, Rate("Damage Boost"));
        Assert.Equal(1.069m, Rate("Perfect Chance"));
        Assert.Equal(2.222m, Rate("17800000"));
        Assert.Equal(0m, Rate("Attack"));
        Assert.Contains("Perfect Chance", SkillGear.Identify(210130053)!.Attributes);
        Assert.Null(SkillPlanner.Solve("Cleric", Ring() with { Gear = new() { ["ring1"] = new("", ["Attack"], "Attack") } }));
        foreach (var id in new[] { 215230001, 311030001 })
        {
            Assert.Equal("Unique", SkillGear.Identify(id)!.Grade);
            Assert.Equal(65, SkillGear.Identify(id)!.Level);
        }
    }

    [Fact]
    public void PhilosopherTargetSwapsWithTheNormalSlotThatHeldIt()
    {
        var moved = GearTargets.SetPhilosopher(new("", ["Attack", "Might"], "HP"), "Might");
        Assert.Equal(["Attack", "HP", "Might"], moved.All);
        moved = GearTargets.SetPhilosopher(new("", ["Attack", "Might"]), "Might");
        Assert.Equal(["Attack", "-", "Might"], moved.All);
        // An empty text would be an automatic skill slot, which the solver fills again.
        foreach (var target in new[] { moved.Philosopher, "", null })
        {
            var cleared = GearTargets.Clear(moved with { Philosopher = target });
            Assert.Equal(["-", "-"], cleared.All);
            Assert.True(GearTargets.PhilosopherActive(cleared, worn: true));
            Assert.False(GearTargets.PhilosopherActive(cleared, worn: false));
        }
        Assert.Equal("-", GearTargets.Clear(moved with { Philosopher = "-" }).Philosopher);
    }

    private const int Aura = 17150000, Bolt = 17060000;
    private static SkillBuild Ring() => new(new()
    {
        [Aura] = new(null, 9, 4, 5), [Bolt] = new(null, 9, 4, 5)
    }, new() { ["ring1"] = new("", ["Might", "Attack", ""]) });

    [Fact]
    public void OneSlotCanFundEitherMilestoneButNotBoth()
    {
        var b = Ring();
        Assert.Equal(0, SkillPlanner.Solve("Cleric", b)!.Bindings());
        Assert.Equal(20, SkillPlanner.Solve("Cleric", b, Bolt)!.Levels[Bolt].Total);
        var pin = b.Set(Aura, b.For(Aura) with { Target = 20 });
        Assert.Equal(19, SkillPlanner.Solve("Cleric", pin, Bolt)!.Levels[Bolt].Total);
        Assert.Equal(new[] { 0, 0, Aura }, SkillPlanner.Solve("Cleric", pin)!.Gear["ring1"]);
        Assert.Null(SkillPlanner.Solve("Cleric", pin.Set(Bolt, pin.For(Bolt) with { Target = 20 })));
    }

    [Fact]
    public void BudgetIsSharedAndOnlyPurchasedRanksCostPoints()
    {
        Assert.Equal(new[] { 0, 1, 2, 3, 5, 7, 9, 13, 17, 21 }, Enumerable.Range(0, 10).Select(SkillPlanner.Cost));
        var ids = ArcanaPools.ForClass("Cleric").Keys.ToArray();
        var build = new SkillBuild(ids.Take(18).ToDictionary(id => id, _ => new SkillInput(Ranks: 9)), [])
            .Set(ids[18], new(Ranks: 4));
        Assert.Equal(383, SkillPlanner.Solve("Cleric", build)!.Points);
        Assert.Null(SkillPlanner.Solve("Cleric", build.Set(ids[19], new(Ranks: 1))));
    }

    [Fact]
    public void PhilosopherIsOptionalAndFixedRollsCountOnce()
    {
        var b = Ring();
        var name = "Splendent Ebony Dragon Lord Ring";
        var item = SkillGear.For("Cleric", "ring1").Single(i => i.Name == name);
        Assert.Equal(5, item.Slots);
        var piece = new GearBinding(name, ["Might", "Attack", "17120000", "17150000", "17060000"], "17040000");
        b.Gear["ring1"] = piece;
        Assert.Equal(4, SkillPlanner.Solve("Cleric", b)!.Bindings());
        b.Gear["ring1"] = piece with { Philosopher = "-" };
        Assert.Equal(3, SkillPlanner.Solve("Cleric", b)!.Bindings());
        b.Gear["ring1"] = piece with { Philosopher = "17150000" };
        Assert.Null(SkillPlanner.Solve("Cleric", b));
        b.Gear["ring1"] = piece with { Philosopher = "17740000" };
        Assert.Null(SkillPlanner.Solve("Cleric", b));
    }

    [Fact]
    public void AllEquipmentSlotsRespectClassKindAndReservedAttributes()
    {
        var gear = SkillGear.Active.Concat(SkillGear.Passive)
            .ToDictionary(piece => piece, _ => new GearBinding("", ["Attack", "Might", "", "", ""]));
        var plan = new SkillBuild(new() { [Aura] = new(27) }, gear);
        var solution = SkillPlanner.Solve("Cleric", plan)!;
        Assert.Equal(1, solution.Bindings());
        Assert.Equal(30, SkillPlanner.Solve("Cleric", plan, Aura)!.Levels[Aura].Total);
        Assert.Equal(36, SkillPlanner.Solve("Cleric", SkillBuild.Empty with { Gear = gear }, 17740000)!.Levels[17740000].Total);
        Assert.All(solution.Gear.Values, lines => Assert.Equal(new[] { 0, 0 }, lines.Take(2)));
        gear["top"] = new("", ["17150000"]);
        Assert.Null(SkillPlanner.Solve("Cleric", plan));
        gear["top"] = GearBinding.Empty;
        gear["weapon"] = new("Archon High Commander Mace", [""]);
        Assert.Null(SkillPlanner.Solve("Cleric", plan));
        gear["weapon"] = new("Archon High Commander Mace", ["", "", "", "", ""]);
        Assert.Null(SkillPlanner.Solve("Fighter", new([], gear)));
    }

    [Fact]
    public void BalancedPassivesAndFullGearStillYieldExactMaxima()
    {
        int[] ids = [1604, 1610, 1611, 1630, 1633, 1671, 1673, 1676, 1678];
        int[] goals = [20, 20, 16, 20, 12, 36, 28, 30, 21];
        var gear = SkillGear.Passive.Concat(["ring1", "ring2"]).ToDictionary(k => k, k => new GearBinding("", ["", "", ""]));
        var build = new SkillBuild(ids.Zip(goals).ToDictionary(p => p.First * 10000, p => new SkillInput(p.Second)), gear);
        var plan = SkillPlanner.Solve("Elementalist", build)!;
        Assert.Equal(36, plan.Bindings());
        foreach (var id in plan.Levels.Keys)
        {
            var max = SkillPlanner.Solve("Elementalist", build, id)!;
            Assert.InRange(max.Points, 0, SkillPlanner.Budget);
            Assert.True(max.Levels[id].Total >= plan.Levels[id].Total);
            foreach (var (other, target) in build.Skills.Where(p => p.Key != id))
                Assert.Equal(target.Target, max.Levels[other].Total);
        }
    }

    [Fact]
    public void AllClassesSupportExactTargetsAndFullCards()
    {
        foreach (var job in DaevanionCatalog.Default.Classes)
        {
            Assert.NotEmpty(SkillGear.For(job.Id, "weapon"));
            var pool = ArcanaPools.ForClass(job.Id);
            var id = pool.Keys.First();
            var build = SkillBuild.Empty.Set(id, new(20));
            var plan = SkillPlanner.Solve(job.Id, build)!;
            Assert.Equal(20, plan.Levels[id].Total);
            Assert.Equal(6, plan.Cards.Count);
            foreach (var (card, lines) in plan.Cards)
            {
                Assert.Equal(4, lines.Select(l => l.SkillId).Distinct().Count());
                Assert.Equal(9, lines.Sum(l => l.Level));
                Assert.All(lines, l =>
                {
                    Assert.InRange(l.Level, 1, 4);
                    Assert.True(card is ArcanaCard.Scale or ArcanaCard.Chalice || pool[l.SkillId] == card);
                });
            }
            Assert.Equal(26, SkillPlanner.Solve(job.Id, build, id)!.Levels[id].Total);
            Assert.Null(SkillPlanner.Solve(job.Id, build.Set(id, new(1, Arcana: 1))));
        }
    }
}