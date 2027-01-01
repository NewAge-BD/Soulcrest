using OpenCvSharp;
using Soulcrest.App.Combat;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class SoulBindingOverlayTests
{
    private const string Grace = "17730000", Healing = "17740000", Thunder = "17040000", Willpower = "17790000";
    private static readonly Dictionary<string, string[]> NoPlan = [];

    // Chosen targets, the last one for the Philosopher slot.
    private static Dictionary<string, GearPresentation.PiecePlan> Fixed(Dictionary<string, string[]> plan) =>
        plan.ToDictionary(p => p.Key, p => new GearPresentation.PiecePlan(p.Value, new bool[p.Value.Length]));

    private static SoulBindingPanel Panel(string[] types, params string?[] rows) =>
        new(37.5f, rows.Select(row => new SoulBindingRow(row, false)).ToArray(), types);

    private static CharacterEquipmentItem Item(byte slot, int id, CharacterStatValue[] stats, params int[] skills) => new(id,
        new(15, 0, 0, 0, 0, 100, false, slot, [], 0, [], [], [.. stats], [], [.. skills.Select(s => new CharacterSkillBonus(s, 1))], [], [], [], 0));

    [Fact]
    public void AdviceNamesTheSameReplacementAndChanceAsTheGearTab()
    {
        string[] targets = ["Move Speed", "Block", Grace, Thunder, "-"];
        var worn = Item(8, 1, [new(426, 240), new(255, 26)], int.Parse(Grace), int.Parse(Healing));
        var advice = SoulBindingAdvice.Create(Panel(["shoes"], "Defense increase", "Block", Grace, Healing), "Cleric", [worn],
            Fixed(new() { ["shoes"] = targets }), _ => null)!;
        Assert.Equal("shoes", advice.Piece);
        Assert.Equal([SoulBindingState.Replace, SoulBindingState.Kept, SoulBindingState.Kept, SoulBindingState.Replace], advice.Steps.Select(s => s.State));
        Assert.Equal((2, 4), (advice.Reached, advice.Planned));
        int passives = DaevanionCatalog.Default.Skills.Count(s => s.ClassId == "Cleric" && s.Kind != DaevanionSkillKind.Active);
        var lines = GearPresentation.Compare("shoes", targets, worn, passives, targets.Length - 1);
        Assert.Equal(lines[0].Chance, advice.Steps[0].Chance);
        Assert.Equal(lines[3].Chance, advice.Steps[3].Chance);
        Assert.True(advice.Steps[0].Chance > 0 && advice.Steps[3].Chance > 0);
    }

    // Reported 2026-12-29: the plan of the previous helm had four slots, the worn one has five.
    [Fact]
    public void AnExtendedPlanCoversTheAdditionalSlotOfANewItem()
    {
        var helm = Item(3, 210320011, [new(235, 1901), new(128, 34), new(318, 46)], int.Parse(Grace), 17800000);
        var panel = Panel(["helm"], "Incoming Heal", "Critical Hit", "Accuracy", Grace, "17800000");
        var old = new GearBinding("Nuakum Helm", ["Double Chance", "Attack increase", Grace, "17800000"]);
        SoulBindingAdvice Advice(GearBinding plan) => SoulBindingAdvice.Create(panel, "Cleric", [helm],
            new Dictionary<string, GearPresentation.PiecePlan> { ["helm"] = GearPresentation.Targets(plan, null) }, _ => null)!;
        Assert.Equal(SoulBindingState.Free, Advice(old).Steps[2].State);
        var next = Advice(GearPresentation.Extend(old, SkillGear.Identify(210320011), helm.Detail, "Perfect Resist"));
        Assert.Equal((SoulBindingState.Replace, "Perfect Resist"), (next.Steps[2].State, next.Steps[2].Target));
        Assert.Equal((2, 5), (next.Reached, next.Planned));
    }

    // Reported 2026-12-23: Attack was planned for the Philosopher slot, but the normal binding counted as reached.
    [Fact]
    public void ANormalBindingNeverFulfilsThePhilosopherTarget()
    {
        string[] targets = ["Perfect Chance", Grace, "Combat Speed", Healing, "Attack"];
        Dictionary<string, string[]> plan = new() { ["gloves"] = targets };
        var gloves = Panel(["gloves"], "Critical Hit", "Attack", "Status Effect Resist", "Combat Speed");
        var advice = SoulBindingAdvice.Create(gloves, "Cleric", [], Fixed(plan), _ => null)!;
        Assert.Equal((1, 5, 4), (advice.Reached, advice.Planned, advice.Rows));
        Assert.Equal([SoulBindingState.Replace, SoulBindingState.Replace, SoulBindingState.Replace, SoulBindingState.Kept, SoulBindingState.Replace],
            advice.Steps.Select(s => s.State));
        Assert.Equal(("Attack", true), (advice.Steps[4].Target, advice.Steps[4].Philosopher));
        Assert.True(advice.Steps[4].Chance > 0);
        Assert.DoesNotContain(advice.Steps.Take(4), s => s.Philosopher || s.Target == "Attack");

        // The violet row fulfils it, whatever the normal rows hold.
        var bound = gloves with { Rows = [.. gloves.Rows, new("Attack", true)] };
        var reached = SoulBindingAdvice.Create(bound, "Cleric", [], Fixed(plan), _ => null)!;
        Assert.Equal((SoulBindingState.Kept, true), (reached.Steps[4].State, reached.Steps[4].Philosopher));
        // And a violet binding does not fulfil a normal target.
        var other = bound with { Rows = [.. gloves.Rows, new("Perfect Chance", true)] };
        Assert.Equal(1, SoulBindingAdvice.Create(other, "Cleric", [], Fixed(plan), _ => null)!.Reached);
    }

    [Fact]
    public void TheChanceIsUnknownWhileTheSameBindingStaysInTheOtherKindOfSlot()
    {
        var gloves = Panel(["gloves"], "Critical Hit", "Attack");
        SoulBindingStep Philosopher(params string[] targets) => SoulBindingAdvice.Create(gloves, "Cleric", [],
            Fixed(new() { ["gloves"] = targets }), _ => null)!.Steps.Single(s => s.Philosopher);
        Assert.Null(Philosopher("-", "-", "Attack").Chance);
        Assert.Null(Philosopher("Combat Speed", "-", "Attack").Chance);
        Assert.True(Philosopher("-", "Combat Speed", "Attack").Chance > 0);
        Assert.True(Philosopher("-", "-", "Combat Speed").Chance > 0);
    }

    [Fact]
    public void APlanWithMoreSlotsThanTheWornItemPromisesNoExtraRoll()
    {
        var model = SkillGear.Items.First(item => item.Type == "cloak" && item.Slots == 4);
        var names = SkillGear.Options("cloak").Take(6).ToArray();
        // The worn data only decides which item it is, so it carries bindings of any kind with the shown names.
        var rows = new[] { "Might", "Attack", "Critical Hit", "Defense" };
        var worn = Item(17, model.Ids[0], [new(1, 10), new(317, 5), new(128, 5), new(318, 5)]);
        worn = worn with { Detail = worn.Detail with { EquipSlot = Slot("cloak") } };
        rows = [.. GearPresentation.Rolls(worn.Detail).Select(r => r.Target)];
        var targets = names.Except(rows).Take(5).Append("Attack").ToArray();
        Assert.Equal(6, targets.Length);
        var advice = SoulBindingAdvice.Create(Panel(["cloak"], rows), "Cleric", [worn], Fixed(new() { ["cloak"] = targets }), _ => null)!;
        Assert.Equal(5, advice.Planned);
        Assert.Equal("Attack", advice.Steps.Single(s => s.Philosopher).Target);
        Assert.Equal(4, advice.Steps.Count(s => !s.Philosopher));
    }

    private static byte Slot(string piece) => (byte)Enumerable.Range(1, 40).First(slot => GearPresentation.Piece((byte)slot) == piece);

    [Fact]
    public void EquipmentDataFromBeforeARollNeverCompletesAnUnreadName()
    {
        var before = Item(8, 1, [new(426, 240), new(255, 26), new(317, 5), new(1, 5)]);
        string?[] names = [.. GearPresentation.Rolls(before.Detail).Select(r => r.Target)];
        var plan = Fixed(new() { ["shoes"] = ["-", "Block", "-", "-", "-"] });
        var freshness = new SoulBindingFreshness();
        SoulBindingAdvice? Advice(CharacterEquipmentItem worn, params string?[] rows) =>
            SoulBindingAdvice.Create(Panel(["shoes"], rows), "Cleric", [worn], plan, _ => null, freshness);
        Assert.Equal(1, Advice(before, names)!.Reached);
        // Block was rolled away, but its successor cannot be read and the old data still names Block.
        Assert.Null(Advice(before, names[0], null, names[2], names[3]));
        Assert.Null(Advice(before, names[0], null, names[2], names[3]));
        var after = Item(8, 1, [new(426, 240), new(318, 5), new(317, 5), new(1, 5)]);
        var known = Advice(after, names[0], null, names[2], names[3])!;
        Assert.Equal((0, SoulBindingState.Replace), (known.Reached, known.Steps[1].State));
        // A name that never could be read is still completed.
        freshness = new();
        Assert.Equal(1, Advice(before, names[0], null, names[2], names[3])!.Reached);
    }

    [Fact]
    public async Task WithoutASolutionChosenTargetsStayAndOnlyAutomaticSlotsAreOpen()
    {
        var draft = new ArcanaDraft { LiveSolve = (_, _, _) => throw new SkillLimitException("limit") };
        draft.FollowCharacter("a", 1, "Cleric");
        await draft.Bind("shoes", new("", ["Block", "-"]));
        await draft.Bind("cloak", new("", ["Attack", ""]));
        await draft.Bind("helm", new("", [""]));
        draft.FollowCharacter("b", 2, "Ranger");
        var plan = (await draft.SoulbindTargetsFor("a", "Cleric"))!;
        Assert.Equal((false, true, true), (plan["shoes"].Open, plan["cloak"].Open, plan["helm"].Open));
        SoulBindingAdvice? Advice(string type) => SoulBindingAdvice.Create(Panel([type], "Attack"), "Cleric", [], plan, _ => null);
        Assert.Equal((1, false), (Advice("shoes")!.Planned, Advice("shoes")!.Open));
        Assert.Equal((1, 1, true), (Advice("cloak")!.Reached, Advice("cloak")!.Planned, Advice("cloak")!.Open));
        // Not "nothing planned": the only slot is still open.
        Assert.Null(Advice("helm"));
    }

    [Fact]
    public async Task AnUnreadableRowInBetweenKeepsItsPlace()
    {
        const float p = 37.5f;
        using var frame = Screen(2560, 1440, p, "+15 Nuakum Boots",
            [("Defense increase", "2.4%", false), ("Qzxwvk", "1", false), (Grace, "Lv. +1", false), ("Qzxwvk", "1", false)]);
        foreach (int row in new[] { 1, 3 })
            Cv2.Rectangle(frame, new Rect((int)(2.8f * p), (int)((16.96f + 1.9f * row + .5f) * p), (int)(10.5f * p), (int)(.3f * p)), new Scalar(10, 8, 6), -1);
        var panel = await new SoulBindingReader().ReadAsync(frame, "Cleric");
        Assert.Equal(new string?[] { "Defense increase", null, Grace }, panel!.Rows.Select(r => r.Target));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void AnyNumberOfNormalSlotsIsComparedWithoutThePhilosopherSlot(int slots)
    {
        var names = SkillGear.Options("weapon").Take(slots + 1).ToArray();
        var rows = names.Select((name, i) => new SoulBindingRow(name, i == slots)).ToArray();
        var advice = SoulBindingAdvice.Create(new(37.5f, rows, ["weapon"]), "Cleric", [],
            Fixed(new() { ["weapon"] = names }), _ => null)!;
        Assert.Equal((slots + 1, slots + 1), (advice.Reached, advice.Rows));
        Assert.Equal(slots, advice.Steps.ToList().FindIndex(s => s.Philosopher));
    }

    [Fact]
    public void AutomaticSlotsLetAWornSkillStayInEitherKindOfSlot()
    {
        static GearPresentation.Roll Roll(string skill, bool extra) => new("", "", int.Parse(skill), extra);
        var both = new GearPresentation.PiecePlan([Thunder, Grace], [true, true]);
        Assert.Equal([Grace, Thunder], both.For([Roll(Grace, false)]));
        Assert.Equal([Grace, Thunder], both.For([Roll(Thunder, true)]));
        Assert.Equal([Thunder, Grace], both.For([Roll(Thunder, false), Roll(Grace, true)]));
        Assert.Equal([Thunder, Grace], both.For([Roll(Thunder, false), Roll(Grace, false)]));
        // Chosen targets keep their slot.
        Assert.Equal([Thunder, Grace], (both with { Automatic = [false, true] }).For([Roll(Grace, false)]));
        Assert.Equal([Thunder, Grace], (both with { Automatic = [true, false] }).For([Roll(Grace, false)]));
    }

    [Fact]
    public void TheWornItemDecidesBetweenTwoRingsAndCompletesAnUnreadName()
    {
        CharacterEquipmentItem[] worn = [Item(13, 1, [new(1, 10), new(317, 5), new(318, 5)]), Item(14, 2, [new(1, 10), new(317, 5), new(128, 5)])];
        Dictionary<string, string[]> plan = new() { ["ring1"] = ["Accuracy", "-", "-", "-"], ["ring2"] = ["Block", "-", "-", "-"] };
        var second = SoulBindingAdvice.Create(Panel(["ring"], "Might", "Attack", "Critical Hit"), "Cleric", worn, Fixed(plan), _ => null)!;
        Assert.Equal("ring2", second.Piece);
        Assert.Equal(["Block"], second.Steps.Where(s => s.State == SoulBindingState.Replace).Select(s => s.Target));
        var unread = SoulBindingAdvice.Create(Panel([], "Might", null, "Critical Hit"), "Cleric", worn, Fixed(plan), _ => null)!;
        Assert.Equal("ring2", unread.Piece);
        // Freshly rolled: the equipment data still holds the previous third binding.
        var rolled = SoulBindingAdvice.Create(Panel(["ring"], "Might", "Defense", "Critical Hit"), "Cleric", worn, Fixed(plan), _ => null)!;
        Assert.Equal("ring2", rolled.Piece);
        Assert.Null(SoulBindingAdvice.Create(Panel([], null, null, "HP"), "Cleric", worn, Fixed(plan), _ => null));
    }

    [Fact]
    public void AnItemThatIsNotWornUsesItsNameAndUnknownItemsStayEmpty()
    {
        Dictionary<string, string[]> plan = new() { ["cloak"] = ["Attack increase", "Double Chance", Willpower, "-", "-"] };
        var advice = SoulBindingAdvice.Create(Panel(["cloak"], "Attack increase", "Attack"), "Cleric", [], Fixed(plan), _ => null)!;
        Assert.Equal([SoulBindingState.Kept, SoulBindingState.Replace, SoulBindingState.Replace], advice.Steps.Select(s => s.State));
        // The third planned binding has no row yet.
        Assert.Equal(Willpower, advice.Steps[2].Target);
        Assert.Null(SoulBindingAdvice.Create(Panel([], "Attack"), "Cleric", [], Fixed(plan), _ => null));
        Assert.Null(SoulBindingAdvice.Create(Panel(["helm", "cloak"], "Attack"), "Cleric", [], Fixed(plan), _ => null));
        // The bindings themselves can rule out the other types of a cut name.
        Assert.Equal("weapon", SoulBindingAdvice.Create(Panel(["cloak", "helm", "weapon"], "Weapon Damage Boost", "Might"), "Cleric", [], Fixed(plan), _ => null)!.Piece);
        Assert.Equal(0, SoulBindingAdvice.Create(Panel(["shoes"], "Block"), "Cleric", [], Fixed(NoPlan), _ => null)!.Planned);
    }

    // User request 2026-12-31: bindings move to the target item, except the one in the Philosopher slot.
    [Fact]
    public void ATargetItemKeepsItsAdditionalSlotsAndThePhilosopherSlotForLater()
    {
        var gloves = Item(7, 210530092, [new(128, 24), new(317, 21), new(426, 1)], int.Parse(Healing));
        gloves = gloves with { Detail = gloves.Detail with { SoulAdditionalSubStats = [new(318, 5)] } };
        var rows = GearPresentation.Rolls(gloves.Detail).Select(r => new SoulBindingRow(r.Target, r.Extra)).ToArray();
        var model = SkillGear.Identify(210520011)!;
        Assert.Equal((4, 5), (SkillGear.Identify(gloves.ItemId)!.Slots, model.Slots));
        string[] wanted = [.. SkillGear.Options("gloves").Except(rows.Select(r => r.Target)!).Take(4)!];
        var gear = GearExchange.Choose(new("", [wanted[0], rows[1].Target!, wanted[1], wanted[2], wanted[3]], rows[4].Target), model, 22);
        SoulBindingAdvice Advice(GearBinding plan) => SoulBindingAdvice.Create(new(37.5f, rows, ["gloves"]), "Cleric", [gloves],
            new Dictionary<string, GearPresentation.PiecePlan> { ["gloves"] = GearPresentation.Targets(plan, null) }, _ => null,
            target: (piece, worn) => GearExchange.Target("Cleric", piece, plan, worn))!;
        var advice = Advice(gear);
        Assert.Equal(("Ancient Spirit Gloves", "+20 ◆2"), (advice.Target!.Item.Name, advice.Target.Level));
        Assert.Equal([SoulBindingState.Replace, SoulBindingState.Kept, SoulBindingState.Replace, SoulBindingState.Replace, SoulBindingState.Free, SoulBindingState.Later, SoulBindingState.Later], advice.Steps.Select(s => s.State));
        Assert.Equal((5, false), (advice.Steps[5].Slot, advice.Steps[5].Philosopher)); Assert.Null(advice.Steps[5].Chance);
        // The violet binding stays behind, so it does not count although the shown item has the planned one.
        Assert.Equal((rows[4].Target, true), (advice.Steps[6].Target, advice.Steps[6].Philosopher));
        Assert.Equal((1, 6), (advice.Reached, advice.Planned));
        // Without a target, and with the same item at a higher level, everything belongs to the shown item.
        Assert.Null(Advice(gear with { Level = null }).Target);
        var same = Advice(GearExchange.Choose(gear, SkillGear.Identify(gloves.ItemId)!, 20));
        Assert.Null(same.Target); Assert.DoesNotContain(same.Steps, s => s.State == SoulBindingState.Later); Assert.Equal(SoulBindingState.Kept, same.Steps[4].State);
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3440, 1440)]
    public void TheTargetItemStandsAboveTheColumnAndLeavesTheShownItemFree(int width, int height)
    {
        // The five interface sizes of the game.
        foreach (var scale in new[] { .9375f, 1, 1.0625f, 1.125f, 1.25f })
        {
            float pitch = height / 38.4f * scale;
            var advice = new SoulBindingAdvice("gloves", [new(SoulBindingState.Kept, "Might"), new(SoulBindingState.Later, "Accuracy", Slot: 5)], 1);
            using var plain = SoulBindingRenderer.Render(new(width, height), pitch, advice, out var small);
            using var image = SoulBindingRenderer.Render(new(width, height), pitch, advice with { Target = new(SkillGear.Identify(210520011)!, "+20") }, out var area);
            Assert.True(new Rectangle(0, 0, width, height).Contains(area)); Assert.True(area.Top < small.Top); Assert.Equal(small.Bottom, area.Bottom);
            // Orange ground of a heroic item in the frame, nothing over the item of the game on the left.
            var ground = image.GetPixel((int)(17.6f * pitch) - area.X, (int)(9.2f * pitch) - area.Y);
            Assert.True(ground.A > 200 && ground.R > ground.G + 40 && ground.G > ground.B, ground.ToString());
            for (float x = 2; x < 11.5f; x += .5f) Assert.Equal(0, image.GetPixel((int)(x * pitch) - area.X, (int)(8.5f * pitch) - area.Y).A);
        }
    }

    [Fact]
    public void AccessoriesUseTheirOwnTargets()
    {
        var bracelet = Item(15, 5, [new(7, 10), new(8, 10)]);
        var advice = SoulBindingAdvice.Create(Panel([], "Justice [Nezekan]", "Freedom [Vaizel]"), "Cleric", [bracelet], Fixed(NoPlan),
            item => item.Detail.EquipSlot == 15 ? ["Justice [Nezekan]", "Life [Yustiel]"] : null)!;
        Assert.Equal([SoulBindingState.Kept, SoulBindingState.Replace], advice.Steps.Select(s => s.State));
        Assert.Equal(100m / 7, advice.Steps[1].Chance);
    }

    [Fact]
    public void EveryNameResolvesAndMisreadOnesNeedAClearLead()
    {
        foreach (var name in SkillGear.Attributes.Where(name => name is not ("Other" or "Regeneration")))
            Assert.Equal(name, SoulBindingReader.Resolve("Cleric", name, false));
        Assert.Equal("Multi-hit Chance", SoulBindingReader.Resolve("Cleric", "Multi–Hit Chance", false));
        Assert.Equal("Defense increase", SoulBindingReader.Resolve("Cleric", "Defense lncrease", false));
        Assert.Null(SoulBindingReader.Resolve("Cleric", "XP", false));
        Assert.Null(SoulBindingReader.Resolve("Cleric", "Soul Binding", false));
        Assert.Equal(Thunder, SoulBindingReader.Resolve("Cleric", "Judgment Thunder", true));
        Assert.Null(SoulBindingReader.Resolve("Ranger", "Judgment Thunder", true));
    }

    [Fact]
    public void TheItemNameGivesTheTypeEvenWhenItIsCutOff()
    {
        Assert.Equal(["shoes"], SoulBindingReader.ItemTypes("Cleric", "+15 Nuakum Boots"));
        Assert.Equal(["cloak"], SoulBindingReader.ItemTypes("Cleric", "+15 Nuakum Cloak"));
        Assert.True(SoulBindingReader.ItemTypes("Cleric", "+15 Splendent Ebony Dragon Lo...").Length > 1);
        Assert.Empty(SoulBindingReader.ItemTypes("Cleric", "Transfer"));
        Assert.Empty(SoulBindingReader.ItemTypes("Cleric", ""));
    }

    [Theory]
    [InlineData(1600, 900, 38.4f)]
    [InlineData(2000, 1125, 38.4f)]
    [InlineData(2560, 1440, 38.4f)]
    [InlineData(2560, 1440, 34f)]
    [InlineData(3440, 1440, 38.4f)]
    public async Task ReadsAttributesSkillsAndTheAdditionalBinding(int width, int height, float scale)
    {
        float p = height / scale;
        using var frame = Screen(width, height, p, "+15 Nuakum Boots",
            [("Defense increase", "2.4%/2.78%", false), ("Block", "26/30", false), (Grace, "Lv. +1", false), ("Accuracy", "98/98", true)]);
        var reader = new SoulBindingReader();
        var panel = await reader.ReadAsync(frame, "Cleric");
        Assert.NotNull(panel);
        Assert.InRange(panel.Pitch, .985f * p, 1.015f * p);
        Assert.Equal(new[] { new SoulBindingRow("Defense increase", false), new("Block", false), new(Grace, false), new("Accuracy", true) }, panel.Rows);
        Assert.Equal(["shoes"], panel.Types);
        Assert.True(SoulBindingPanel.Same(panel, await reader.ReadAsync(frame, "Cleric")));
        // The other tabs of the same menu look alike in the corner.
        Cv2.Rectangle(frame, new Rect(width / 4, 0, width / 2, (int)(4 * p)), new Scalar(10, 8, 6), -1);
        Glow(frame, p, 12);
        Assert.Null(await reader.ReadAsync(frame, "Cleric"));
        Assert.Equal("tab", reader.Stage);
    }

    [Theory]
    [InlineData(.9375)]
    [InlineData(1)]
    [InlineData(1.0625)]
    [InlineData(1.125)]
    [InlineData(1.25)]
    public async Task AKnownUiSizeReadsTheBindingsWithoutMeasuringThem(double uiScale)
    {
        float p = ArcanaPanelReader.PitchFor(1440, uiScale)!.Value;
        (string, string, bool)[] rows = [("Defense increase", "2.4%/2.78%", false), ("Block", "26/30", false), (Grace, "Lv. +1", false), ("Accuracy", "98/98", true)];
        using var frame = Screen(2560, 1440, p, "+15 Nuakum Boots", rows);
        var panel = await new SoulBindingReader().ReadAsync(frame, "Cleric", p);
        Assert.Equal(p, panel!.Pitch);
        Assert.Equal(new[] { new SoulBindingRow("Defense increase", false), new("Block", false), new(Grace, false), new("Accuracy", true) }, panel.Rows);
        Assert.Equal(["shoes"], panel.Types);
        foreach (var other in new[] { .9375, 1, 1.0625, 1.125, 1.25 }.Where(size => size != uiScale))
            Assert.Null(await new SoulBindingReader().ReadAsync(frame, "Cleric", ArcanaPanelReader.PitchFor(1440, other)));
        // Without its bar there is no item to judge, known size or not.
        Cv2.Rectangle(frame, new Rect((int)(2.8f * p), (int)(15.1f * p), (int)(10 * p), (int)(.7f * p)), new Scalar(10, 8, 6), -1);
        var reader = new SoulBindingReader();
        Assert.Null(await reader.ReadAsync(frame, "Cleric", p));
        Assert.Equal("layout", reader.Stage);
    }

    [Fact]
    public async Task TheLargestUiSizeIsReadFromAUserPicture()
    {
        using var frame = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "ui-size", "soul-binding-larger.png"));
        Assert.True(MapWindowEmblem.Shows(frame, 1.25));
        var measured = await new SoulBindingReader().ReadAsync(frame, "Cleric");
        var known = await new SoulBindingReader().ReadAsync(frame, "Cleric", ArcanaPanelReader.PitchFor(frame.Height, 1.25));
        Assert.Equal(50, known!.Pitch);
        Assert.Equal(["Critical Hit", "Attack", "17730000", "17800000", "17780000"], known.Rows.Select(r => r.Target));
        Assert.Equal(["helm"], known.Types);
        Assert.True(SoulBindingPanel.Same(measured, known));
    }

    [Fact]
    public void TheAnimationOfARollCoversOneRowOnly()
    {
        var before = Panel(["shoes"], "Defense increase", "Block", Grace, Healing);
        Assert.True(SoulBindingPanel.Rolling(before, before));
        Assert.True(SoulBindingPanel.Rolling(before, Panel(["shoes"], "Defense increase", null, Grace, Healing)));
        Assert.True(SoulBindingPanel.Rolling(before, Panel([], "Defense increase", "Perfect Resist", Grace, Healing)));
        Assert.True(SoulBindingPanel.Rolling(before, Panel(["shoes"], "Defense increase", "Block", Grace)));
        // Another item is no roll, not even one of the same type.
        Assert.False(SoulBindingPanel.Rolling(before, Panel(["shoes"], "Defense increase", "Might", "Attack", Healing)));
        Assert.False(SoulBindingPanel.Rolling(before, Panel(["cloak"], "Defense increase", "Block", Grace, Healing)));
        Assert.False(SoulBindingPanel.Rolling(before, Panel(["shoes"], "Defense increase", "Block")));
        Assert.False(SoulBindingPanel.Rolling(before, before with { Pitch = before.Pitch * 1.1f }));
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(2560, 1440)]
    public async Task TheGlowOfASelectedRowIsNotTheRateBarAndADescriptionIsNoticed(int width, int height)
    {
        float p = height / 38.4f;
        using var frame = Screen(width, height, p, "+15 Nuakum Boots", [("Defense increase", "2.4%/2.78%", false), ("Block", "26/30", false)]);
        for (int row = 0; row < 2; row++)
        {
            // The animation makes the upper edge of the selected row about as thick as the bar of the binding rate.
            float edge = (SoulBindingReader.FirstRow + row * SoulBindingReader.RowStep - .82f) * p;
            using var selected = frame.Clone();
            Cv2.Rectangle(selected, new Rect((int)(edge / SoulBindingReader.RateBar * SoulBindingReader.Left) + 1, (int)(edge - .16f * p), (int)(9.5f * p), (int)(.32f * p)),
                new Scalar(230, 170, 90), -1);
            var panel = await new SoulBindingReader().ReadAsync(selected, "Cleric");
            Assert.NotNull(panel);
            Assert.InRange(panel.Pitch, .985f * p, 1.015f * p);
            Assert.Equal(["Defense increase", "Block"], panel.Rows.Select(r => r.Target));
            Assert.False(panel.Details);
        }
        Cv2.Rectangle(frame, new Rect((int)(15.09f * p), (int)(15.46f * p), (int)(8.4f * p), (int)(5 * p)), new Scalar(44, 37, 30), -1);
        Assert.True((await new SoulBindingReader().ReadAsync(frame, "Cleric"))!.Details);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2.36f, false)]
    [InlineData(6, true)]
    [InlineData(12, false)]
    public void OnlyTheSoulBindingTabStartsTheReader(float tab, bool expected)
    {
        foreach (var (width, height) in new[] { (1280, 720), (1920, 1080), (2560, 1440), (3440, 1440) })
        {
            using var frame = new Mat(height, width, MatType.CV_8UC3, new Scalar(10, 8, 6));
            Glow(frame, height / 38.4f, tab);
            var header = SoulBindingReader.Header(new(width, height));
            using var strip = new Mat(frame, new Rect(header.X, header.Y, header.Width, header.Height));
            Assert.Equal(expected, SoulBindingReader.HasTab(strip));
            if (expected) Assert.Equal(ArcanaTab.None, Arcana(frame));
        }

        static ArcanaTab Arcana(Mat frame)
        {
            var header = ArcanaPanelReader.Header(new(frame.Width, frame.Height));
            using var strip = new Mat(frame, new Rect(header.X, header.Y, header.Width, header.Height));
            return ArcanaPanelReader.ActiveTab(strip);
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public void TheColumnLeavesTheTextOfTheGameReadable(string language)
    {
        var before = UiText.Language;
        try
        {
            UiText.Language = language;
            var advice = new SoulBindingAdvice("ring2", [new(SoulBindingState.Kept, "Might"), new(SoulBindingState.Free),
                new(SoulBindingState.Replace, "Critical Damage Tolerance", 2.4291m), new(SoulBindingState.Replace, Thunder, null), new(SoulBindingState.Replace, "Attack", 3m, true)], 4);
            using var image = SoulBindingRenderer.Render(new(2560, 1440), 40, advice, out var area);
            Assert.True(new Rectangle(0, 0, 2560, 1440).Contains(area));
            // Beside its own column the overlay only tints the rows that have to change.
            int game = (int)(14.4f * 40) - area.X;
            for (int row = 0; row < 5; row++)
            {
                int y = (int)((SoulBindingReader.FirstRow + row * SoulBindingReader.RowStep) * 40) - area.Y, strongest = 0;
                for (int x = 0; x < game; x += 3) strongest = Math.Max(strongest, image.GetPixel(x, y).A);
                // The fifth planned binding has no row in the game.
                Assert.Equal(row is 2 or 3, strongest > 0);
                Assert.InRange(strongest, 0, 70);
            }
            Assert.Equal(language == "de" ? "2,43%" : "2.43%", SoulBindingRenderer.Percent(2.4291m));
            Assert.Equal("—", SoulBindingRenderer.Percent(null));
        }
        finally { UiText.Language = before; }
    }

    [Fact]
    public async Task TargetsMatchTheGearTabForTheShownAndForAnotherProfile()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var draft = new ArcanaDraft(path);
            draft.FollowCharacter("a", 1, "Cleric");
            Assert.Empty((await draft.SoulbindTargetsFor("a", "Cleric"))!);
            await draft.Bind("shoes", new("", ["Move Speed", Grace, "-"]));
            await draft.Bind("cloak", new("", ["Attack", ""]));
            await draft.Edit(int.Parse(Healing), new(Gear: 1));
            var own = (await draft.SoulbindTargetsFor("a", "Cleric"))!;
            Assert.Equal(["Move Speed", Grace, "-", "-"], own["shoes"].Lines);
            Assert.Equal(["Attack", Healing, "-"], own["cloak"].Lines);
            // The page previews another character while this one is played.
            draft.FollowCharacter("b", 2, "Ranger");
            var live = (await draft.SoulbindTargetsFor("a", "Cleric"))!;
            Assert.Equal(own["shoes"].Lines, live["shoes"].Lines);
            Assert.Equal(own["cloak"].Lines, live["cloak"].Lines);
            Assert.True(draft.SoulbindOverlayEnabled);
            draft.ToggleSoulbindOverlay();
            Assert.False(new ArcanaDraft(path).SoulbindOverlayEnabled);
        }
        finally { File.Delete(path); }
    }

    private static void Glow(Mat frame, float p, float tab) => Cv2.Rectangle(frame,
        new Rect((int)(frame.Width / 2f + (tab - 2.5f) * p), (int)(3.27f * p) - 2, (int)(5 * p), 5), new Scalar(230, 170, 150), -1);

    private static Mat Screen(int width, int height, float p, string title, (string Target, string Value, bool Extra)[] rows)
    {
        using var bitmap = new Bitmap(width, height);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.FromArgb(6, 8, 10));
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var font = new Font("Segoe UI Semibold", .47f * p, GraphicsUnit.Pixel);
            using var large = new Font("Georgia", .85f * p, GraphicsUnit.Pixel);
            using var middle = new StringFormat { LineAlignment = StringAlignment.Center };
            using var far = new StringFormat { LineAlignment = StringAlignment.Center, Alignment = StringAlignment.Far };
            using var center = new StringFormat { LineAlignment = StringAlignment.Center, Alignment = StringAlignment.Center };
            g.DrawString(title, large, Brushes.Gold, 7.7f * p, 4.71f * p, center);
            g.FillRectangle(Brushes.LightSeaGreen, 2.935f * p, 15.25f * p, 6.9f * p, .36f * p);
            for (int i = 0; i < rows.Length; i++)
            {
                float y = (16.96f + 1.9f * i) * p, x = 2.935f * p;
                bool skill = int.TryParse(rows[i].Target, out int id);
                if (rows[i].Extra) g.FillRectangle(Brushes.Indigo, 2 * p, y - .75f * p, 11 * p, 1.65f * p);
                if (skill) g.FillRectangle(Brushes.Turquoise, x + .06f * p, y - .23f * p, .45f * p, .46f * p);
                g.DrawString(skill ? DaevanionCatalog.Default.GetSkill(id)!.Name.En : rows[i].Target, font,
                    skill ? Brushes.Turquoise : Brushes.White, x + (skill ? .55f : -.1f) * p, y, middle);
                g.DrawString(rows[i].Value, font, Brushes.White, 13.15f * p, y, far);
                g.FillRectangle(Brushes.Khaki, x, y + .55f * p, 10 * p, .14f * p);
            }
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        var frame = Cv2.ImDecode(stream.ToArray(), ImreadModes.Color);
        Glow(frame, p, 6);
        return frame;
    }
}
