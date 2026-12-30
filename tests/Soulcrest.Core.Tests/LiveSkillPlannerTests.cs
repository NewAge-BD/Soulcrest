using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class LiveSkillPlannerTests
{
    private const int Aura = 17150000, Bolt = 17060000, Passive = 17730000;
    private static OwnedArcanaCard Card(ArcanaCard card, bool worn, params ArcanaLine[] lines) => new(card, "vigor", lines, worn);
    private static LiveEquipment Gear(Dictionary<int, int> gear, params OwnedArcanaCard[] cards) => new(gear, cards, 0, 0, true, DateTimeOffset.UnixEpoch);
    private static Dictionary<int, SkillInput> Targets(params (int Id, int Level)[] values) => values.ToDictionary(v => v.Id, v => new SkillInput(v.Level));

    [Fact]
    public void WornCardsStayUnlessAnOwnedCardBringsATargetCloser()
    {
        var worn = Card(ArcanaCard.Chalice, true, new ArcanaLine(Bolt, 4));
        var stored = Card(ArcanaCard.Chalice, false, new ArcanaLine(Aura, 3));
        var equipment = Gear(new() { [Aura] = 2 }, worn, stored);
        var easy = LiveSkillPlanner.Solve("Cleric", Targets((Aura, 16)), equipment)!;
        Assert.Same(worn, easy.Cards[ArcanaCard.Chalice]);
        Assert.Equal(16, easy.Levels[Aura].Total);
        Assert.Equal(2, easy.Levels[Aura].Gear);
        // 1 + 9 ranks + 4 boards + 2 gear = 16; one more level needs the stored card.
        var hard = LiveSkillPlanner.Solve("Cleric", Targets((Aura, 17)), equipment)!;
        Assert.Same(stored, hard.Cards[ArcanaCard.Chalice]);
        Assert.Equal((17, 3), (hard.Levels[Aura].Total, hard.Levels[Aura].Arcana));
        // The spare levels save boards first.
        Assert.Equal((9, 2), (hard.Levels[Aura].Ranks, hard.Levels[Aura].Board));
    }

    [Fact]
    public void AnUnreadableWornCardKeepsItsSlot()
    {
        CharacterEquipmentItem Item(byte slot, int skill) => new(810130001, new(5, 0, 0, 0, 0, 80, false, slot,
            [], 0, [], [], [], [], [new(skill, 3)], [], [], [], 0));
        // The worn card holds a skill of another class.
        var cards = EquippedArcana.ReadOwned("Cleric", new([Item(41, 11020000)]) { StoredArcana = [Item(0, Aura)] });
        Assert.Equal([(true, true), (false, false)], cards.Select(c => (c.Worn, c.Unread)));
        var plan = LiveSkillPlanner.Solve("Cleric", Targets((Aura, 20)), Gear([], cards))!;
        Assert.True(plan.Cards[ArcanaCard.Chalice].Unread);
        Assert.Equal((14, 0), (plan.Levels[Aura].Total, plan.Levels[Aura].Arcana));
    }

    [Fact]
    public void AnUnreachableTargetComesAsCloseAsPossibleAndNothingIsInvented()
    {
        var plan = LiveSkillPlanner.Solve("Cleric", Targets((Aura, 30), (Passive, 5)), Gear([]))!;
        Assert.Empty(plan.Cards);
        Assert.Equal(new SkillAllocation(9, 4, 0, 0), plan.Levels[Aura]);
        Assert.Equal(5, plan.Levels[Passive].Total);
        Assert.All(plan.Levels.Where(l => l.Key is not (Aura or Passive)), l => Assert.Equal(1, l.Value.Total));
    }

    [Fact]
    public void AllTargetsShareTheSkillPointBudgetAndMaximaKeepReachedLevels()
    {
        var pool = ArcanaPools.ForClass("Cleric").Keys;
        var targets = Targets(pool.Select(id => (id, 14)).ToArray());
        var equipment = Gear([], Card(ArcanaCard.Chalice, false, new(Aura, 4), new(Bolt, 1)), Card(ArcanaCard.Chalice, false, new(Aura, 1), new(Bolt, 4)));
        var plan = LiveSkillPlanner.Solve("Cleric", targets, equipment)!;
        Assert.InRange(plan.Points, 1, SkillPlanner.Budget);
        // 9 ranks cost 21 points. With the Aura card, Aura needs only 5 ranks (7 points) and Bolt 8 (17), so 383 points complete both and
        // 17 of the other 20. The last 2 points bring 2 of the 27 ranks the remaining three need.
        Assert.Equal(19, plan.Levels.Values.Count(l => l.Total >= 14));
        Assert.Equal(25, plan.Levels.Values.Sum(l => Math.Max(0, 14 - l.Total)));

        var few = Targets((Aura, 18));
        var close = LiveSkillPlanner.Solve("Cleric", few, equipment)!;
        Assert.Equal(18, close.Levels[Aura].Total);
        // The other chalice would give 4, but costs the reached target.
        Assert.Equal(15, LiveSkillPlanner.Maximum("Cleric", few, equipment, close, Bolt));
        Assert.Equal(18, LiveSkillPlanner.Maximum("Cleric", few, equipment, close, Aura));
    }

    [Fact]
    public void FixedRanksAndBoardsStayAndImpossibleInputsAreRefused()
    {
        var plan = LiveSkillPlanner.Solve("Cleric", new Dictionary<int, SkillInput> { [Aura] = new(20, 3, 1) }, Gear(new() { [Aura] = 1 }))!;
        Assert.Equal(new SkillAllocation(3, 1, 0, 1), plan.Levels[Aura]);
        Assert.Null(LiveSkillPlanner.Solve("Cleric", new Dictionary<int, SkillInput> { [Aura] = new(41) }, Gear([])));
        Assert.Null(LiveSkillPlanner.Solve("Cleric", new Dictionary<int, SkillInput> { [11020000] = new(5) }, Gear([])));
        Assert.False(LiveSkillPlanner.Valid("Cleric", ArcanaPools.ForClass("Cleric").Keys.ToDictionary(id => id, _ => new SkillInput(Ranks: 9))));
    }

    [Fact]
    public void AnEarlierTargetStaysAndTheLimitNamesIt()
    {
        const int Third = 17010000, Fourth = 17040000;
        // The levelled card reaches Aura; the fresh one would only bring three unreachable targets one level closer each.
        var levelled = Card(ArcanaCard.Chalice, true, new ArcanaLine(Aura, 2));
        var fresh = Card(ArcanaCard.Chalice, false, new ArcanaLine(Bolt, 1), new ArcanaLine(Third, 1), new ArcanaLine(Fourth, 1));
        var equipment = Gear([], levelled, fresh);
        var many = LiveSkillPlanner.Solve("Cleric", Targets((Bolt, 30), (Third, 30), (Fourth, 30), (Aura, 16)), equipment)!;
        Assert.Same(levelled, many.Cards[ArcanaCard.Chalice]);
        Assert.Equal(16, many.Levels[Aura].Total);
        // Either card reaches one of two targets; the first one stays.
        var targets = Targets((Fourth, 15), (Aura, 16));
        var plan = LiveSkillPlanner.Solve("Cleric", targets, equipment)!;
        Assert.Same(fresh, plan.Cards[ArcanaCard.Chalice]);
        Assert.Same(levelled, LiveSkillPlanner.Solve("Cleric", Targets((Aura, 16), (Fourth, 15)), equipment)!.Cards[ArcanaCard.Chalice]);
        Assert.Equal(14, LiveSkillPlanner.Maximum("Cleric", targets, equipment, plan, Aura));
        var limit = LiveSkillPlanner.Limit("Cleric", targets, equipment, plan, Aura, 14)!;
        Assert.Equal((16, Fourth), (limit.Level, Assert.Single(limit.Skills)));
        // Taking that level lowers only the named target, to the highest level that still fits, and keeps an open one last.
        var asked = Targets((Bolt, 10), (Fourth, 15), (Aura, 16), (Third, 30));
        var first = LiveSkillPlanner.Solve("Cleric", asked, equipment)!;
        var held = LiveSkillPlanner.Limit("Cleric", asked, equipment, first, Aura, 14)!;
        var next = LiveSkillPlanner.Prefer("Cleric", asked, equipment, first, Aura, held);
        Assert.Equal([(Aura, 16), (Bolt, 10), (Fourth, 14), (Third, 30)], next.Select(n => (n.Key, n.Value.Target!.Value)));
        var taken = LiveSkillPlanner.Solve("Cleric", next, equipment)!;
        Assert.Equal((16, 10, 14), (taken.Levels[Aura].Total, taken.Levels[Bolt].Total, taken.Levels[Fourth].Total));
        Assert.Equal(14, LiveSkillPlanner.Maximum("Cleric", next, equipment, taken, Fourth));
        // Nothing holds back a skill that no card or point could raise, and open targets never do.
        Assert.Null(LiveSkillPlanner.Limit("Cleric", targets, equipment, plan, Fourth, 15));
        var open = Targets((Bolt, 30), (Third, 30));
        var start = LiveSkillPlanner.Solve("Cleric", open, equipment)!;
        Assert.Equal(16, LiveSkillPlanner.Maximum("Cleric", open, equipment, start, Aura));
        Assert.Null(LiveSkillPlanner.Limit("Cleric", open, equipment, start, Aura, 16));
    }

    [Fact]
    public void OnlyFreedSlotsAreRerolledAndOnlyWhenATargetNeedsThem()
    {
        LiveEquipment Worn(params LiveSlot[] weapon) => Gear(new() { [Aura] = 1, [Bolt] = 1 }) with
        {
            Pieces = [new("weapon", 1, weapon), new("helm", 2, [new("HP", 0, 0, true), new("Passive", Passive + 10000, 1)])]
        };
        LiveSlot aura = new("a", Aura, 1), bolt = new("b", Bolt, 1), crit = new("Critical Hit", 0, 0), empty = new("-0", 0, 0);
        const int Third = 17010000, Fourth = 17040000;
        var targets = Targets((Aura, 15), (Third, 15), (Fourth, 15));
        // Nothing is free on the weapon, so both other targets miss one level.
        var fixedPlan = LiveSkillPlanner.Solve("Cleric", targets, Worn(aura, bolt, crit, empty))!;
        Assert.Equal((15, 14, 14), (fixedPlan.Levels[Aura].Total, fixedPlan.Levels[Third].Total, fixedPlan.Levels[Fourth].Total));
        Assert.Empty(fixedPlan.Rerolls);
        // The empty slot goes first, then the skill without a target; the attribute stays although it is free.
        var free = Worn(aura with { Free = true }, bolt with { Free = true }, crit with { Free = true }, empty with { Free = true });
        var plan = LiveSkillPlanner.Solve("Cleric", targets, free)!;
        Assert.Equal((15, 15, 15), (plan.Levels[Aura].Total, plan.Levels[Third].Total, plan.Levels[Fourth].Total));
        Assert.Equal(["-0", "b"], plan.Rerolls["weapon"].Keys.Order(StringComparer.Ordinal));
        Assert.Equal([Third, Fourth], plan.Rerolls["weapon"].Values.Order());
        Assert.Equal(0, plan.Levels[Bolt].Gear);
        // A passive piece never takes an active skill.
        Assert.DoesNotContain("helm", plan.Rerolls.Keys);
        // Reachable without rerolling: free slots keep what they hold, and their levels still count.
        var easy = LiveSkillPlanner.Solve("Cleric", Targets((Aura, 14), (Third, 14)), free)!;
        Assert.Empty(easy.Rerolls);
        Assert.Equal((1, 1), (easy.Levels[Aura].Gear, easy.Levels[Bolt].Gear));
        // One free slot can serve only one of the targets; the maximum tells what it would give.
        var one = Worn(aura, bolt with { Free = true }, crit, empty);
        var close = LiveSkillPlanner.Solve("Cleric", targets, one)!;
        Assert.Equal(29, close.Levels[Third].Total + close.Levels[Fourth].Total);
        Assert.Equal(15, LiveSkillPlanner.Maximum("Cleric", Targets((Aura, 15)), one, LiveSkillPlanner.Solve("Cleric", Targets((Aura, 15)), one)!, Third));
        Assert.False(LiveEquipment.Same(free, one));
        Assert.True(LiveEquipment.Same(one, Worn(aura, bolt with { Free = true }, crit, empty)));
    }

    [Theory]
    [InlineData(15, 1)]
    [InlineData(16, 0)]
    public void TwoFreedSlotsWithTheSameSkillGiveNoExtraLevel(int target, int rerolls)
    {
        const int Third = 17010000;
        var equipment = Gear(new() { [Aura] = 2 }) with { Pieces = [new("weapon", 1, [new("a", Aura, 1, true), new("+a", Aura, 1, true)])] };
        var plan = LiveSkillPlanner.Solve("Cleric", Targets((Aura, target), (Third, 15)), equipment)!;
        Assert.Equal(rerolls, plan.Rerolls.Values.Sum(p => p.Count));
        Assert.Equal((2 - rerolls, rerolls), (plan.Levels[Aura].Gear, plan.Levels[Third].Gear));
        Assert.Equal((target, 14 + rerolls), (plan.Levels[Aura].Total, plan.Levels[Third].Total));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void AFullInventoryWithFreedSlotsIsSolvedQuickly(int free)
    {
        var random = new Random(11);
        var pool = ArcanaPools.ForClass("Cleric");
        var cards = Enumerable.Range(0, 240).Select(i =>
        {
            var card = (ArcanaCard)(i % 6);
            var lines = pool.Where(p => p.Value == card || card is ArcanaCard.Chalice or ArcanaCard.Scale).Select(p => p.Key)
                .OrderBy(_ => random.Next()).Take(4).Select((id, n) => new ArcanaLine(id, n == 0 ? 3 : 2)).ToArray();
            return new OwnedArcanaCard(card, null, lines, i < 6);
        }).ToArray();
        var pieces = SkillGear.Active.Concat(SkillGear.Passive).Select((key, i) => new LivePiece(key, i + 1, pool
            .Where(p => (p.Value is ArcanaCard.Parchment or ArcanaCard.Compass) == SkillGear.Active.Contains(key)).OrderBy(_ => random.Next()).Take(3)
            .Select(p => new LiveSlot(p.Key.ToString(), p.Key, 1)).Concat(new[] { "HP", "MP", "Attack" }.Select(stat => new LiveSlot(stat, 0, 0)))
            .Select((slot, n) => slot with { Free = n < free }).ToArray())).ToArray();
        var gear = pieces.SelectMany(p => p.Slots).Where(s => s.Skill > 0).GroupBy(s => s.Skill).ToDictionary(g => g.Key, g => g.Count());
        var equipment = Gear(gear, cards) with { Pieces = pieces };
        foreach (int level in new[] { 16, 20, 24 })
        {
            var targets = Targets(pool.Keys.Take(14).Select((id, i) => (id, i % 3 == 0 ? level + 4 : level)).ToArray());
            // An unfinished search would throw instead of returning a worse plan.
            var plan = LiveSkillPlanner.Solve("Cleric", targets, equipment)!;
            foreach (int id in pool.Keys)
            {
                int maximum = LiveSkillPlanner.Maximum("Cleric", targets, equipment, plan, id);
                Assert.True(maximum >= Math.Min(plan.Levels[id].Total, targets.GetValueOrDefault(id)?.Target ?? 1));
                if (id % 3 != 0) continue;
                // Entering the maximum always works and keeps every reached target.
                var kept = targets.Where(t => t.Key != id && plan.Levels[t.Key].Total >= t.Value.Target).ToArray();
                var next = new Dictionary<int, SkillInput>(kept) { [id] = new(maximum) };
                foreach (var (key, rest) in targets) next.TryAdd(key, rest);
                var after = LiveSkillPlanner.Solve("Cleric", next, equipment)!;
                Assert.True(after.Levels[id].Total >= maximum);
                Assert.All(kept, t => Assert.True(after.Levels[t.Key].Total >= t.Value.Target));
                if (LiveSkillPlanner.Limit("Cleric", targets, equipment, plan, id, maximum) is { } limit)
                {
                    Assert.True(limit.Level > maximum);
                    Assert.NotEmpty(limit.Skills);
                    Assert.All(limit.Skills, skill => Assert.Contains(skill, kept.Select(t => t.Key)));
                }
            }
        }
    }

    [Fact]
    public void AFullInventoryIsSolvedQuickly()
    {
        var random = new Random(7);
        var pool = ArcanaPools.ForClass("Cleric");
        var cards = Enumerable.Range(0, 240).Select(i =>
        {
            var card = (ArcanaCard)(i % 6);
            var lines = pool.Where(p => p.Value == card || card is ArcanaCard.Chalice or ArcanaCard.Scale).Select(p => p.Key)
                .OrderBy(_ => random.Next()).Take(4).Select((id, n) => new ArcanaLine(id, n == 0 ? 3 : 2)).ToArray();
            return new OwnedArcanaCard(card, null, lines, i < 6);
        }).ToArray();
        var targets = Targets(pool.Keys.Take(14).Select((id, i) => (id, i % 3 == 0 ? 20 : 16)).ToArray());
        var equipment = Gear(pool.Keys.ToDictionary(id => id, id => id % 3), cards);
        // An unfinished search would throw instead of returning a worse plan.
        var plan = LiveSkillPlanner.Solve("Cleric", targets, equipment)!;
        Assert.Equal(6, plan.Cards.Count);
        foreach (int id in pool.Keys) Assert.True(LiveSkillPlanner.Maximum("Cleric", targets, equipment, plan, id) >= plan.Levels[id].Total);
    }

    [Fact]
    public void WornAndStoredCardsAreReadWithTheirCurrentLevels()
    {
        CharacterEquipmentItem Item(int id, byte slot, int skill, byte level, byte extra) => new(id, new(5, 0, 0, 0, 0, 80, false, slot,
            [], 0, [], [], [], [], [new(skill, level)], [new(skill, extra)], [], [], 0));
        var state = new CharacterEquipmentState([Item(810130001, 41, Aura, 1, 3)])
        {
            // The last one belongs to another class.
            StoredArcana = [Item(810630006, 0, Bolt, 1, 2), Item(810130005, 0, Bolt, 1, 1), Item(810130005, 0, 11020000, 1, 1)]
        };
        var cards = EquippedArcana.ReadOwned("Cleric", state);
        Assert.Equal([(ArcanaCard.Chalice, "vigor", true), (ArcanaCard.Chalice, "punishment", false), (ArcanaCard.Scale, "protection", false)],
            cards.Select(c => (c.Card, c.Set!, c.Worn)));
        Assert.Equal([4, 2, 3], cards.Select(c => c.Lines.Single().Level));
        Assert.Equal([5, 5, 5], cards.Select(c => c.Enchant!.Value));
        // A new upgrade level is a change that has to be saved.
        Assert.False(OwnedArcanaCard.Same(cards, [cards[0] with { Enchant = 4 }, .. cards[1..]]));
    }

    [Fact]
    public void OnlyCardsThatKeepEveryReachedTargetRemain()
    {
        OwnedArcanaCard strong = Card(ArcanaCard.Chalice, true, new ArcanaLine(Aura, 4)), weak = Card(ArcanaCard.Chalice, false, new ArcanaLine(Aura, 2)), other = Card(ArcanaCard.Chalice, false, new ArcanaLine(Bolt, 4)),
            scale = Card(ArcanaCard.Scale, false, new ArcanaLine(Aura, 2)), empty = Card(ArcanaCard.Scale, true, new ArcanaLine(Bolt, 1));
        var equipment = Gear([], strong, weak, other, scale, empty);
        HashSet<OwnedArcanaCard> Left(params (int, int)[] targets)
        {
            var inputs = Targets(targets);
            return LiveSkillPlanner.Remaining("Cleric", inputs, equipment, LiveSkillPlanner.Solve("Cleric", inputs, equipment)!);
        }
        Assert.Equal(5, Left().Count);
        // 14 without a card: 16 needs one of the three, 18 the strong one or none of the empty ones.
        Assert.Equal(5, Left((Aura, 16)).Count);
        Assert.True(Left((Aura, 18)).SetEquals([strong, weak, scale, empty]));
        Assert.True(Left((Aura, 20)).SetEquals([strong, scale]));
        // An open target holds no card.
        Assert.Equal(5, Left((Aura, 21)).Count);
        // The same answer as asking for every card alone.
        foreach (var targets in new (int, int)[][] { [(Aura, 17)], [(Bolt, 15), (Aura, 16)], [(Aura, 18), (Bolt, 14)] })
        {
            var inputs = Targets(targets);
            var plan = LiveSkillPlanner.Solve("Cleric", inputs, equipment)!;
            var reached = inputs.Where(t => plan.Levels[t.Key].Total >= t.Value.Target).ToDictionary();
            bool Fits(OwnedArcanaCard card)
            {
                var alone = LiveSkillPlanner.Solve("Cleric", reached, equipment with { Cards = [.. equipment.Cards.Where(c => c.Card != card.Card || ReferenceEquals(c, card))] })!;
                return reached.All(t => alone.Levels[t.Key].Total >= t.Value.Target);
            }
            Assert.True(Left(targets).SetEquals(equipment.Cards.Where(Fits)));
        }
    }
}
