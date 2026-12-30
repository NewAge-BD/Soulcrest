using System.Collections.Immutable;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;
using Xunit;
using Xunit.Abstractions;

namespace Soulcrest.Core.Tests;

public sealed class EquippedArcanaTests(ITestOutputHelper output)
{
    // Cleric cards and exact goals of the user's case from 2026-12-22.
    private static readonly Dictionary<ArcanaCard, ArcanaLine[]> Worn = new()
    {
        [ArcanaCard.Chalice] = [new(17740000, 2), new(17150000, 4), new(17350000, 1), new(17090000, 2)],
        [ArcanaCard.Parchment] = [new(17350000, 3), new(17060000, 1), new(17120000, 3), new(17010000, 2)],
        [ArcanaCard.Compass] = [new(17040000, 4), new(17090000, 1), new(17100000, 3), new(17240000, 1)],
        [ArcanaCard.Bell] = [new(17710000, 2), new(17750000, 2), new(17730000, 4), new(17770000, 1)],
        [ArcanaCard.Mirror] = [new(17800000, 3), new(17720000, 1), new(17780000, 3), new(17740000, 2)],
        [ArcanaCard.Scale] = [new(17010000, 1), new(17350000, 3), new(17120000, 1), new(17060000, 4)],
    };
    private static readonly Dictionary<int, int> Goals = new()
    {
        [17790000] = 0, [17760000] = 0, [17010000] = 4, [17060000] = 4, [17150000] = 5, [17120000] = 1, [17040000] = 1,
        [17090000] = 2, [17100000] = 2, [17350000] = 1, [17800000] = 12, [17730000] = 10, [17780000] = 5, [17740000] = 1,
        [17710000] = 1, [17750000] = 3,
    };

    private static SkillBuild Exact(Dictionary<int, int> goals) =>
        new(goals.ToDictionary(g => g.Key, g => new SkillInput(Arcana: g.Value)), []);

    private static void AssertLegal(Dictionary<ArcanaCard, ArcanaLine[]> cards, Dictionary<int, int> goals)
    {
        var pool = ArcanaPools.ForClass("Cleric");
        Assert.Equal(6, cards.Count);
        foreach (var (card, lines) in cards)
        {
            Assert.Equal(4, lines.DistinctBy(l => l.SkillId).Count());
            Assert.Equal(9, lines.Sum(l => l.Level));
            Assert.All(lines, l => Assert.True(l.Level is >= 1 and <= 4 &&
                (card is ArcanaCard.Chalice or ArcanaCard.Scale || pool[l.SkillId] == card)));
        }
        foreach (var (id, level) in goals)
            Assert.Equal(level, cards.Values.SelectMany(l => l).Where(l => l.SkillId == id).Sum(l => l.Level));
    }

    [Fact]
    public void TheUsersClericKeepsAsManyWornSkillsAsPossibleWithTheSameGoals()
    {
        var before = SkillPlanner.Solve("Cleric", Exact(Goals))!.Cards;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var after = SkillPlanner.Solve("Cleric", Exact(Goals), worn: Worn)!.Cards;
        output.WriteLine($"{clock.ElapsedMilliseconds} ms {EquippedArcana.Compare(new ArcanaCalculator("Cleric").Calculate(Goals)!.Cards, Worn)} {EquippedArcana.Compare(before, Worn)} -> {EquippedArcana.Compare(after, Worn)}");
        foreach (var (card, lines) in after) output.WriteLine(card + " " + string.Join(" ", lines));
        AssertLegal(after, Goals);
        Assert.True(EquippedArcana.Compare(after, Worn).Kept >= EquippedArcana.Compare(before, Worn).Kept);
        // No free exchange of one skill between Chalice and Scale may keep more.
        foreach (var a in after[ArcanaCard.Chalice])
            foreach (var b in after[ArcanaCard.Scale])
            {
                if (a.Level != b.Level || after[ArcanaCard.Chalice].Any(l => l.SkillId == b.SkillId) ||
                    after[ArcanaCard.Scale].Any(l => l.SkillId == a.SkillId)) continue;
                var swapped = new Dictionary<ArcanaCard, ArcanaLine[]>(after)
                {
                    [ArcanaCard.Chalice] = after[ArcanaCard.Chalice].Select(l => l == a ? b : l).ToArray(),
                    [ArcanaCard.Scale] = after[ArcanaCard.Scale].Select(l => l == b ? a : l).ToArray(),
                };
                AssertLegal(swapped, Goals);
                Assert.True(EquippedArcana.Compare(swapped, Worn).Kept <= EquippedArcana.Compare(after, Worn).Kept);
            }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASwappedPairFollowsTheCardThatIsWorn(bool swapped)
    {
        // Divine Aura and Earth's Retribution fit both cards; only the worn set decides where they belong.
        ArcanaLine aura = new(17150000, 1), retribution = new(17010000, 1);
        ArcanaLine[] shared = [new(17730000, 3), new(17800000, 4), new(17780000, 1)];
        var worn = new Dictionary<ArcanaCard, ArcanaLine[]>(Worn)
        {
            [ArcanaCard.Chalice] = [swapped ? retribution : aura, .. shared],
            [ArcanaCard.Scale] = [swapped ? aura : retribution, .. shared],
        };
        var goals = worn.Values.SelectMany(l => l).GroupBy(l => l.SkillId).ToDictionary(g => g.Key, g => g.Sum(l => l.Level));
        var cards = SkillPlanner.Solve("Cleric", Exact(goals), worn: worn)!.Cards;
        AssertLegal(cards, goals);
        Assert.Equal(new ArcanaMatch(6, 24, 24, 0), EquippedArcana.Compare(cards, worn));
    }

    [Fact]
    public void AnUnplannedCharacterKeepsTheWholeWornSet()
    {
        var cards = SkillPlanner.Solve("Cleric", new([], []), worn: Worn)!.Cards;
        Assert.Equal(new ArcanaMatch(6, 24, 24, 0), EquippedArcana.Compare(cards, Worn));
    }

    [Fact]
    public void WornCardsNeverCostGearOrATarget()
    {
        var build = Targets;
        var plain = SkillPlanner.Solve("Cleric", build)!;
        var near = SkillPlanner.Solve("Cleric", build, worn: Worn)!;
        Assert.Equal(plain.Bindings(), near.Bindings());
        Assert.InRange(near.Points, 0, SkillPlanner.Budget);
        foreach (var (id, pin) in build.Skills) Assert.Equal(pin.Target, near.Levels[id].Total);
        int gain = EquippedArcana.Compare(near.Cards, Worn).Kept - EquippedArcana.Compare(plain.Cards, Worn).Kept;
        Assert.True(gain >= 0);
        Assert.All(build.Skills.Keys, id => Assert.Equal(plain.Levels[id], near.Levels[id]));
    }

    [Fact]
    public void FixedTotalsKeepTheAllocationUnlessAnotherWornSkillStays()
    {
        var plain = SkillPlanner.Solve("Cleric", Targets)!;
        // Wearing exactly the first plan with other levels on two cards gives no reason to move ranks or soulbinds.
        var worn = plain.Cards.ToDictionary(c => c.Key, c => c.Value.Select(l => l with { Level = 1 }).ToArray());
        var near = SkillPlanner.Solve("Cleric", Targets, worn: worn)!;
        Assert.Equal(24, EquippedArcana.Compare(near.Cards, worn).Kept);
        foreach (var id in Targets.Skills.Keys) Assert.Equal(plain.Levels[id], near.Levels[id]);
        Assert.Equal(plain.Gear["ring1"], near.Gear["ring1"]);
        // Wearing nothing changes nothing.
        Assert.Equal(plain.Cards.Values.SelectMany(l => l), SkillPlanner.Solve("Cleric", Targets, worn: new Dictionary<ArcanaCard, ArcanaLine[]>())!.Cards.Values.SelectMany(l => l));
    }

    [Fact]
    public void OtherWornCardsNeverMoveGearRanksOrBoards()
    {
        var plain = SkillPlanner.Solve("Cleric", Targets)!;
        var pool = ArcanaPools.ForClass("Cleric");
        foreach (var card in new[] { ArcanaCard.Chalice, ArcanaCard.Scale })
            foreach (int id in Targets.Skills.Keys.Append(17350000).Append(17740000))
            {
                if (plain.Cards[card].Any(l => l.SkillId == id)) continue;
                var worn = plain.Cards.ToDictionary(c => c.Key, c => c.Value.ToArray());
                worn[card][0] = new(id, worn[card][0].Level);
                var near = SkillPlanner.Solve("Cleric", Targets, worn: worn)!;
                Assert.Equal(plain.Bindings(), near.Bindings());
                output.WriteLine($"{card} {id}: {EquippedArcana.Compare(near.Cards, worn)}");
                foreach (int skill in Targets.Skills.Keys) Assert.Equal(plain.Levels[skill], near.Levels[skill]);
                foreach (var (piece, lines) in plain.Gear) Assert.Equal(lines, near.Gear[piece]);
            }
    }

    [Fact]
    public void HeldSoulbindsStayInTheirLineUntilTheSlotIsNeeded()
    {
        const int aura = 17150000, bolt = 17060000;
        var ring = new GearBinding("", ["Attack", "", ""]);
        var held = new Dictionary<string, int[]> { ["ring1"] = [0, 0, aura], ["ring2"] = [bolt] };
        var build = new SkillBuild([], new() { ["ring1"] = ring }).Hold(held);
        Assert.Equal([0, 0, aura], SkillPlanner.Solve("Cleric", build)!.Gear["ring1"]);
        Assert.Equal([0, 0, aura], SkillPlanner.Solve("Cleric", build, worn: Worn)!.Gear["ring1"]);
        // A fixed contribution of zero needs the slot back, and releasing the skill frees it.
        Assert.Equal([0, 0, 0], SkillPlanner.Solve("Cleric", build.Set(aura, new(Gear: 0)))!.Gear["ring1"]);
        Assert.Equal([0, 0, 0], SkillPlanner.Solve("Cleric", build.Release(aura))!.Gear["ring1"]);
        var other = build.Bind("ring1", ring with { Lines = ["Attack", "Might", ""] });
        Assert.Equal([0, 0, aura], SkillPlanner.Solve("Cleric", other)!.Gear["ring1"]);
        var closed = build.Bind("ring1", ring with { Lines = ["Attack", "", "-"] }).Bind("ring1", ring);
        Assert.Equal([0, 0, 0], SkillPlanner.Solve("Cleric", closed)!.Gear["ring1"]);
        // Foreign values in a saved file never break a plan.
        Assert.NotNull(SkillPlanner.Solve("Cleric", build with { Held = new() { ["ring1"] = [1, 2, 3], ["x"] = null! } }));
    }

    private static SkillBuild Targets => new(new()
    {
        [17800000] = new(Target: 24), [17730000] = new(Target: 22), [17150000] = new(Target: 18), [17010000] = new(Target: 18),
    }, new() { ["ring1"] = new("", ["", "", "", ""]) });

    private static CharacterEquipmentItem Item(int itemId, byte slot, (int Id, byte Level)[] skills, (int Id, byte Level)[] extra) =>
        new(itemId, new(5, 0, 0, 0, 0, 80, false, slot, [], 0, [], [], [], [],
            [.. skills.Select(s => new CharacterSkillBonus(s.Id, s.Level))],
            [.. extra.Select(s => new CharacterSkillBonus(s.Id, s.Level))], [], [], 0));

    [Fact]
    public void ReadsTheSetOfEveryWornCard()
    {
        // The equipped cards the user named on 2026-12-22.
        int[] ids = [810130001, 810230002, 810330001, 810430005, 810530005, 810630006];
        var sets = EquippedArcana.ReadSets(ids.Select((id, i) => Item(id, (byte)(41 + i), [], [])));
        Assert.Equal(["vigor", "magic", "vigor", "punishment", "punishment", "protection"],
            Enum.GetValues<ArcanaCard>().Select(card => sets[card]));
        Assert.Equal("indomitability", EquippedArcana.ReadSets([Item(810640007, 46, [], [])])[ArcanaCard.Scale]);
        // Wrong slot, unknown set, unknown grade, no Vigor on Scale, not worn, two cards in one slot.
        foreach (var (id, slot) in new[] { (810130001, 42), (810130003, 41), (810120001, 41), (810170001, 41), (810630001, 46), (810130001, 0) })
            Assert.Empty(EquippedArcana.ReadSets([Item(id, (byte)slot, [], [])]));
        Assert.Empty(EquippedArcana.ReadSets([Item(810130001, 41, [], []), Item(810130002, 41, [], [])]));
    }

    [Fact]
    public void WornCardsAddBaseAndEnhancementLevelsAndRejectAnythingUnproven()
    {
        (int, byte)[] skills = [(17010000, 1), (17350000, 1), (17120000, 1), (17060000, 1)];
        (int, byte)[] extra = [(17010000, 0), (17350000, 2), (17120000, 0), (17060000, 3)];
        var good = Item(810630006, 46, skills, extra);
        Assert.Equal(Worn[ArcanaCard.Scale], EquippedArcana.Read("Cleric", [good])[ArcanaCard.Scale]);
        Assert.Empty(EquippedArcana.Read("Ranger", [good]));
        Assert.Empty(EquippedArcana.Read(null, [good]));
        Assert.Empty(EquippedArcana.Read("Cleric", [good, good]));
        Assert.Empty(EquippedArcana.Read("Cleric", [Item(810630006, 45, skills, extra)]));
        Assert.Empty(EquippedArcana.Read("Cleric", [Item(810630006, 0, skills, extra)]));
        Assert.Empty(EquippedArcana.Read("Cleric", [Item(110730105, 46, skills, extra)]));
        Assert.Empty(EquippedArcana.Read("Cleric", [Item(810630006, 46, skills, [(17070000, 1)])]));
        Assert.Empty(EquippedArcana.Read("Cleric", [Item(810630006, 46, skills, [(17010000, 4)])]));
        // Passive skills never roll on the Parchment.
        Assert.Empty(EquippedArcana.Read("Cleric", [Item(810230002, 42, [(17800000, 1)], [])]));
    }
}
