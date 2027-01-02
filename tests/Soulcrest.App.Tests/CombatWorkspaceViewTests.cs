using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Combat;
using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;
using Soulcrest.Core.Pantheon;
using Soulcrest.Core.Pets;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class CombatWorkspaceViewTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] Sections = ["stat-overview", "skill-planner", "gear", "arcana", "daevanion", "wings", "pets",
        "genus-insight", "pantheon", "achievements", "titles"];
    private static readonly (string Id, ushort NativeId, int Value)[] GodValues =
    [
        ("Justice", 7, 11), ("Freedom", 8, 22), ("Illusion", 9, 33), ("Life", 10, 44), ("Time", 11, 55),
        ("Destruction", 13, 66), ("Death", 14, 77), ("Wisdom", 15, 88), ("Destiny", 16, 99), ("Space", 17, 110)
    ];
    public static IEnumerable<object[]> GodStatCases => GodValues.Select(god => new object[] { god.Id, god.NativeId });

    [Theory]
    [InlineData("de", "Grundattribute", "Gottheitsattribute")]
    [InlineData("en", "Primary Attributes", "God Stats")]
    public async Task DefaultOverviewRendersTheActiveRosterInTheRequestedOrderWithExplicitGaps(
        string language, string primaryLabel, string godLabel)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render(snapshot: DemoSnapshot());

        Assert.Contains("data-workspace-section=\"stat-overview\"", html);
        Assert.Contains("data-stat-overview", html);
        Assert.Contains("data-display-stats-count=\"197\"", html);
        Assert.Contains(primaryLabel, html); Assert.Contains(godLabel, html);
        Assert.Contains("Main Stats", html); Assert.Contains("Sub Stats", html);
        var groups = Regex.Matches(html, "data-stat-group=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(new[] { "primary-attributes", "god-attributes", "main-stats", "combat", "hit-detection",
            "status-effects", "pvp", "pve", "genus", "elements", "special", "resources" }, groups);
        Assert.Equal(new[] { "Might", "Dexterity", "Precision", "Willpower", "Intelligence", "Constitution" },
            RowIds(Group(html, "primary-attributes")));
        Assert.Equal(new[] { "Attack", "Accuracy", "Critical", "HPMax", "CombatSpeed",
            "Defense", "Evasion", "CriticalResist", "MPMax", "MoveSpeed" }, RowIds(Group(html, "main-stats")));
        Assert.Equal(26, RowIds(Group(html, "primary-attributes")).Length + RowIds(Group(html, "god-attributes")).Length
            + RowIds(Group(html, "main-stats")).Length);
        Assert.Equal(171, groups.Skip(3).Sum(group => RowIds(Group(html, group)).Length));
        Assert.Equal(197, RowIds(html).Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("data-display-value=\"1350\"", Row(html, "HPMax"));
        Assert.Contains("data-display-value=\"0\"", Row(html, "DecreaseDamage"));
        Assert.Contains("data-display-stat-value>0 %</strong>", Row(html, "DecreaseDamage"));
        foreach (var (id, value) in new[] { ("AmplifyBackAttack", "1.6"), ("AdditionalHitResistRate", "1.4") })
        {
            var row = Row(html, id);
            Assert.Contains("data-display-value=\"" + value + "\"", row);
            Assert.Contains("data-display-qualification=\"ControlledChange\"", row);
            Assert.Contains("data-display-status=\"Complete\"", row);
        }
        Assert.Contains("data-display-value=\"\"", Row(html, "Intelligence"));
        Assert.Contains("data-display-stat-value>—</strong>", Row(html, "FrontAttackDamage"));
        Assert.DoesNotContain("workspace-profile", html); Assert.DoesNotContain("FixtureHiddenIdentity", html);
        Assert.DoesNotContain("<input", html);
    }

    [Theory]
    [InlineData("de", "Grundwert", "Macht", "Zerstörung", "+6,6 %", "Nicht zugeordnet")]
    [InlineData("en", "Base value", "Might", "Destruction", "+6.6 %", "Not assigned")]
    public async Task OpeningAttackShowsHowItsNumbersAddUp(string language, string baseLabel, string might, string destruction,
        string percent, string other)
    {
        await using var fixture = new Fixture(language);
        var html = System.Net.WebUtility.HtmlDecode(await fixture.Render(snapshot: DemoSnapshot(), open: ["Attack", "BackAttackDamage"]));

        // 150 + (100 + 140) / 2 + 30 = 300; 60 Might and 66 Destruction are 6 % and 6.6 % of 25 %.
        var row = Row(html, "Attack");
        Assert.Contains("data-stat-breakdown=\"Attack\"", row);
        Assert.Contains("data-breakdown-base=\"300\"", row);
        Assert.Contains("data-breakdown-total=\"375\"", row);
        foreach (var text in new[] { baseLabel, might, destruction, percent, other }) Assert.Contains(text, row);
        Assert.Contains("data-breakdown-increase=\"other\"", row);
        Assert.DoesNotContain("data-stat-breakdown", Row(html, "BackAttackDamage"));
    }

    [Theory]
    [InlineData("de", "Ausrüstung", "Strahlender Streitkolben des Horndrachenkönigs</button></th><td>+1,4 %</td>", "+11 %")]
    [InlineData("en", "Equipment", "Splendent Horned Dragon Lord Mace</button></th><td>+1.4 %</td>", "+11 %")]
    public async Task OpeningAttackNamesTheGearBehindTheRemainder(string language, string gear, string piece, string rest)
    {
        await using var fixture = new Fixture(language);
        var mace = SeasonTwoMace();
        mace = mace with { Detail = mace.Detail with { SubStats = [new(425, 140)], SoulAdditionalSubStats = [] } };
        var html = System.Net.WebUtility.HtmlDecode(await fixture.Render(snapshot: DemoSnapshot() with
        {
            Equipment = new(new([mace]), NetworkCombatSourceStatus.Partial, true, At, 1, "fixture")
        }, open: ["Attack"]));
        Assert.DoesNotContain(piece, html);
        html = await fixture.Expand("Attack");

        var row = Row(html, "Attack");
        Assert.Contains("data-breakdown-increase=\"Gear\"", row);
        foreach (var text in new[] { gear, piece, rest }) Assert.Contains(text, row);
        Assert.Contains("data-breakdown-total=\"375\"", row);
    }

    [Theory]
    [InlineData("de", "Zählt nicht zum Combat Score, nur die Skillstufe zählt")]
    [InlineData("en", "Does not count for the combat score, only the skill level does")]
    public async Task PassiveSkillSharesAreMarkedAsNotCounting(string language, string note)
    {
        var rule = CombatEffectCatalog.Default.PassiveEffects.First(rule => rule.StatId == "DefenseRatio" && rule.HasUnconditionalPassiveChain && rule.ValueAt(1) > 0);
        await using var fixture = new Fixture(language);
        var html = System.Net.WebUtility.HtmlDecode(await fixture.Render(snapshot: DemoSnapshot() with
        {
            Skills = ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(rule.SkillId, new(rule.SkillId, 1, 1, null)), SkillStatus = NetworkCombatSourceStatus.Complete
        }, open: ["Defense", "Attack"]));
        Assert.Contains("data-breakdown-increase=\"PassiveSkill\"", Row(html, "Defense"));
        Assert.Contains(note, Row(html, "Defense"));
        Assert.DoesNotContain(note, Row(html, "Attack"));
    }

    [Theory]
    [InlineData("de", "Arcana-Set-Effekte", "Zählt nicht zum Combat Score")]
    [InlineData("en", "Arcana set effects", "Does not count for the combat score")]
    public async Task ArcanaSetEffectsAreListedAsNotCounting(string language, string label, string note)
    {
        await using var fixture = new Fixture(language);
        fixture.WornSets = Enum.GetValues<ArcanaCard>().Where(card => ArcanaSet.For(card).Any(set => set.Id == "vigor")).Take(4).ToDictionary(card => card, _ => "vigor");
        Assert.Equal(4, fixture.WornSets.Count);
        var snapshot = ExampleCharacter();
        var values = snapshot.NativeStats.Value!;
        var native = values.Keys.Single(id => CombatScoreFormula.Default.NameOf(id) == "PvEAddDamage");
        snapshot = snapshot with { NativeStats = snapshot.NativeStats with { Value = values.SetItem(native, values[native] + 210) } };
        await fixture.Render(snapshot: snapshot, faction: Factions.Asmodian);
        foreach (var state in new object[] { ScoredPets(), ScoredPantheon(), ScoredGenus() }) await fixture.Show(state);
        await fixture.Open("PvEAddDamage", "Attack");
        var html = System.Net.WebUtility.HtmlDecode(await fixture.Markup());
        if (Environment.GetEnvironmentVariable("SOULCREST_TARGET_GEAR_HTML") is { Length: > 0 } path) File.WriteAllText(path + ".set-effects-" + language + ".html", html);
        var row = Row(html, "PvEAddDamage");
        Assert.Contains("=\"ArcanaSet\"", row); Assert.Contains(label, row); Assert.Contains(note, row); Assert.Contains("210", row);
        Assert.DoesNotContain("=\"ArcanaSet\"", Row(html, "Attack")); Assert.DoesNotContain(note, Row(html, "Attack"));
    }

    private static double Share(string row, string attribute) =>
        double.Parse(Regex.Match(row, attribute + ".*?data-breakdown-score=\"(-?\\d+)\"", RegexOptions.Singleline).Groups[1].Value, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("de", "Errechneter Combat Score, Unsicherheit ±")]
    [InlineData("en", "Calculated combat score, uncertainty ±")]
    public async Task EveryValueAndEachOfItsPartsShowsItsCombatScore(string language, string hint)
    {
        var passive = DemoDefensePassive;
        await using var fixture = new Fixture(language);
        var snapshot = DemoSnapshot() with
        {
            Skills = ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(passive, new(passive, 1, 1, null)), SkillStatus = NetworkCombatSourceStatus.Complete
        };
        var html = System.Net.WebUtility.HtmlDecode(await fixture.Render(snapshot: snapshot, open: ["Attack", "Defense"]));

        // Base 300 = 150 + 100 / 2 + 140 / 2 + 30. In the score the flat 30 count 0.96 and the unknown weapon a third of its minimum more, so 345.47:
        // every flat part has its share of that.
        var attack = Row(html, "Attack");
        Assert.Contains(hint, attack);
        double max = Share(attack, "data-breakdown-flat=\"WeaponDamage\""), min = Share(attack, "data-breakdown-flat=\"WeaponMinDamage\""),
            extra = Share(attack, "data-breakdown-flat=\"FixingDamage\""), total = Share(attack, "data-breakdown-total=\"375\"");
        Assert.InRange(max / total, 50 / 345.47 - .002, 50 / 345.47 + .002);
        Assert.InRange(min / total, 116.67 / 345.47 - .002, 116.67 / 345.47 + .002);
        Assert.InRange(extra / total, 28.8 / 345.47 - .002, 28.8 / 345.47 + .002);
        Assert.True(Share(attack, "data-breakdown-base=\"300\"") < total);
        Assert.True(Share(attack, "data-breakdown-increase=\"Might\"") > 0);
        Assert.Matches("data-stat-score=\"" + total + "\"", attack);
        Assert.Equal(0, Share(Row(html, "Defense"), "data-breakdown-increase=\"PassiveSkill\""));
        // Status effect values are rated zero and say so.
        Assert.Matches("data-stat-score=\"0\" title=\"(Geht nach heutigem Stand nicht|Does not count)", Row(html, "Willpower"));
    }

    [Theory]
    [InlineData("wings")]
    [InlineData("titles")]
    public async Task CardScoresFollowTheirLabelInsteadOfFloatingOverThePicture(string section)
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.Render(section, CollectionSnapshot(), Factions.Asmodian);
        foreach (var part in new[] { "ct-card-equipped", "ct-card-owned" })
            Assert.Matches("class=\"" + part + "\"[^>]*>(<!--.*?-->)*<span class=\"ct-effect-label\"[^>]*>[^<]*</span>(<!--.*?-->|\\s)*<span class=\"cw-score-tag beside", html);
        var cards = Regex.Matches(html, "<article class=\"ct-title-card.*?</article>", RegexOptions.Singleline);
        Assert.NotEmpty(cards);
    }

    [Theory]
    [InlineData("de", "Unterschied zu den ausgerüsteten Flügeln")]
    [InlineData("en", "Difference to the equipped wings")]
    public async Task WingCardsShowTheChangeFromTheEquippedWings(string language, string hint)
    {
        await using var fixture = new Fixture(language);
        var snapshot = CollectionSnapshot();
        var catalog = CombatWingDisplayCatalog.Default;
        var dark = catalog.Entries.Values.Where(wing => wing.Race == "Dark").ToArray();
        var wornId = snapshot.EquippedWing.Value!.WingId!.Value;
        async Task<string> Show(int? id) => WebUtility.HtmlDecode(await fixture.Render("wings", snapshot with
        { EquippedWing = new(new(id, 0, null), id is null ? NetworkCombatSourceStatus.Partial : NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") }, Factions.Asmodian));
        static string? Tag(string html, int id) => Regex.Match(html, "data-wing-id=\"" + id + "\".*?class=\"ct-card-equipped\"(.*?)class=\"ct-effects\"", RegexOptions.Singleline).Groups[1].Value
            is var part && Regex.Match(part, "data-score-tag=\"([^\"]*)\"") is { Success: true } tag ? tag.Groups[1].Value : null;
        static double Number(string? tag) => double.Parse(tag!, CultureInfo.InvariantCulture);

        var bare = await Show(0);
        var html = await Show(wornId);
        Assert.Contains(hint, html);
        Assert.Equal("0", Tag(html, wornId));
        // The panel keeps what the worn wings give on their own.
        Assert.True(Total(html, "equipped") > 0);

        // Exactly the score with the worn bonuses taken out and the other ones put in, minus the score now.
        var scores = CharacterStatScores.Create(snapshot, CharacterStatSources.Create(snapshot, [], null, null, GenusInsightSnapshot.Empty))!;
        bool Direct(CombatWingDisplayEntry wing) => wing.EquippedEffects is { Count: > 0 } effects
            && effects.All(effect => effect.Value is not null && effect.StatId != "MPUseDecrease" && CharacterStatScores.CurveOf(effect.StatId) is null);
        var worn = catalog.Find(wornId)!;
        Assert.True(Direct(worn));
        var changes = new List<double>();
        foreach (var wing in dark.Where(wing => wing.Id != wornId && Direct(wing)))
        {
            var with = new Dictionary<string, decimal>(scores.Counted);
            foreach (var (stat, raw) in worn.EquippedEffects!.Select(CharacterStatScores.Raw)) if (CombatScoreFormula.Default.Uses(stat)) with[stat] = with.GetValueOrDefault(stat) - raw;
            foreach (var (stat, raw) in wing.EquippedEffects!.Select(CharacterStatScores.Raw)) if (CombatScoreFormula.Default.Uses(stat)) with[stat] = with.GetValueOrDefault(stat) + raw;
            var expected = CombatScoreFormula.Default.Difference(scores.Counted, with).Value;
            Assert.Equal(Math.Round(expected), Number(Tag(html, wing.Id)));
            changes.Add(expected);
        }
        Assert.Contains(changes, change => change > 0);

        // An empty slot has nothing to lose, so the card shows the whole bonus.
        Assert.True(Number(Tag(bare, wornId)) > 0);
        // Wings without any effect lose everything the worn ones give.
        var empty = dark.First(wing => wing.EquippedEffects is { Count: 0 });
        Assert.True(Number(Tag(html, empty.Id)) < 0);
        Assert.Null(Tag(bare, empty.Id));
    }

    [Fact]
    public async Task WingCardsStayUnknownWhileTheEquippedWingsAreUnknown()
    {
        await using var fixture = new Fixture("en");
        var html = WebUtility.HtmlDecode(await fixture.Render("wings", CollectionSnapshot() with { EquippedWing = NetworkCombatDomain<CharacterWingEquipment>.Unknown }, Factions.Asmodian));
        var tags = Regex.Matches(html, "class=\"ct-card-equipped\"(.*?)class=\"ct-effects\"", RegexOptions.Singleline)
            .Select(card => Regex.Match(card.Value, "data-score-tag=\"([^\"]*)\"")).Where(tag => tag.Success).ToArray();
        Assert.NotEmpty(tags);
        Assert.All(tags, tag => Assert.Equal("", tag.Groups[1].Value));
        Assert.Contains("The equipped wings are not known yet", html);
    }

    /// <summary>A collection with every third title and wing of one faction.</summary>
    internal static CharacterCombatSnapshot CollectionSnapshot()
    {
        var titles = CombatTitleDisplayCatalog.Default;
        var estimate = CombatTitleRosterEstimate.Default;
        var roster = titles.Titles.Keys.Order().Select(id => estimate.Estimate([id], true)).First(result => result.IsEstimated).RosterIds.Order().ToArray();
        var worn = CombatTitlesPresentation.EffectSlots.ToImmutableDictionary(slot => slot.Key, slot => roster.First(id => titles.Find(id) is { EquippedEffects.Count: > 0 } title
            && title.EquipCategory == slot.Category && title.Grade == "Unique" && title.EquippedEffects.Any(effect => CombatScoreFormula.Default.Uses(effect.StatId))));
        var owned = roster.Where((_, index) => index % 3 == 0).Concat(worn.Values).ToImmutableHashSet();
        var wings = CombatWingDisplayCatalog.Default.Entries.Values.Where(wing => wing.Race == "Dark").OrderBy(wing => wing.Id).ToArray();
        var ownedWings = wings.Where((_, index) => index % 3 == 0).ToArray();
        NetworkCombatDomain<T> Known<T>(T value) where T : class => new(value, NetworkCombatSourceStatus.Complete, true, At, 1, "fixture");
        return DemoSnapshot() with
        {
            Titles = Known(new CharacterTitleState(owned, worn)), TitleOwnership = Known(owned),
            WingOwnership = Known(new CharacterWingOwnership(ownedWings.ToImmutableDictionary(wing => wing.Id, _ => (byte)0))),
            EquippedWing = Known(new CharacterWingEquipment(ownedWings.First(wing => wing.EquippedEffects!.Any(effect => CombatScoreFormula.Default.Uses(effect.StatId))).Id, 0, null))
        };
    }

    private static double Total(string html, string key) =>
        double.Parse(Regex.Match(html, "data-score-summary-item=\"" + key + "\" data-score-summary-value=\"(-?\\d+)\"").Groups[1].Value, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("de", "titles", "Besitzboni fehlender Titel", "fehlen würde")]
    [InlineData("en", "titles", "Bonuses of missing titles", "would be missing")]
    [InlineData("de", "achievements", "aus Erfolgen: ", "Besitzboni vorhandener Titel")]
    [InlineData("en", "achievements", "from achievements: ", "Bonuses of owned titles")]
    [InlineData("de", "wings", "Besitzboni fehlender Flügel", "Flügel im Katalog")]
    [InlineData("en", "wings", "Bonuses of missing wings", "wings in the catalog")]
    public async Task CollectionTabsShowTheCombatScoreOfWornOwnedAndMissingBonuses(string language, string section, string label, string note)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render(section, CollectionSnapshot(), Factions.Asmodian);
        Assert.Contains(label, html); Assert.Contains(note, html);
        foreach (var key in new[] { "equipped", "owned", "missing" }) Assert.True(Total(html, key) > 0, key);
        Assert.Matches("data-score-tag=\"\\d+\"[^>]*>(≈ )?\\+", html);

        var unknown = await fixture.Render(section, CollectionSnapshot() with { NativeStats = NetworkCombatDomain<ImmutableDictionary<ushort, int>>.Unknown }, Factions.Asmodian);
        Assert.Contains("data-score-summary", unknown);
        Assert.DoesNotContain("data-score-summary-item", unknown); Assert.DoesNotContain("data-score-tag", unknown);
    }

    [Fact]
    public async Task UnknownOwnershipNeverBecomesACombatScore()
    {
        await using var fixture = new Fixture("de");
        foreach (var section in new[] { "titles", "wings", "achievements" })
        {
            var html = await fixture.Render(section, DemoSnapshot());
            foreach (var key in new[] { "equipped", "owned", "missing" }) Assert.Contains("data-score-summary-item=\"" + key + "\" data-score-summary-value=\"\"", html);
        }
    }

    [Fact]
    public void CollectionScoresUseTransmittedUnitsAndCompareWornBonusesWithAnEmptySlot()
    {
        var snapshot = DemoSnapshot();
        var scores = CharacterStatScores.Create(snapshot, CharacterStatSources.Create(snapshot, [], null, null, GenusInsightSnapshot.Empty))!;
        static CombatTitleDisplayEffect Effect(string id, decimal value, string? unit) => new(id, id, id, value, unit);
        CombatScoreShare Direct(string id, decimal raw)
        {
            var with = new Dictionary<string, decimal>(scores.Counted); with[id] = with.GetValueOrDefault(id) + raw;
            return CombatScoreFormula.Default.Difference(scores.Counted, with);
        }
        Assert.Equal(Direct("PvEAmplifyDamage", 150), scores.Adding([Effect("PvEAmplifyDamage", 1.5m, "Percent")]));
        Assert.Equal(Direct("SPMax", 12000), scores.Adding([Effect("SPMax", 120, "Points")]));
        Assert.Equal(Direct("FixingDamage", 7), scores.Adding([Effect("FixingDamage", 7, "Points")]));
        // The worn bonus itself, measured from an empty slot, is what taking it off costs.
        CombatTitleDisplayEffect[] worn = [Effect("FixingDamage", 10, "Points")];
        Assert.Equal(scores.Removing(worn)!.Value.Value, scores.Adding(worn, worn)!.Value.Value, 6);
        Assert.Equal(new CombatScoreShare(0, 0), scores.Adding([Effect("PvPAddDamage", 10, "Points")]));
        // Lower mana costs arrive as a negative increase.
        Assert.Equal(Direct("MPUseIncrease", -150), scores.Adding([Effect("MPUseDecrease", 1.5m, "Percent")]));
        // Unrated values, unknown amounts and unknown units have no proven contribution.
        foreach (var none in new[] { Effect("SPRegen", 10, "Points"), Effect("FixingDamage", 10, null), new CombatTitleDisplayEffect("FixingDamage", "a", "a", null, "Points") })
        { Assert.Null(scores.Adding([none])); Assert.Null(scores.Removing([none])); }
    }

    /// <summary>Worn gear and cards, all skills at level 10 and one path on a board.</summary>
    private static CharacterCombatSnapshot SourceSnapshot()
    {
        NetworkCombatDomain<T> Known<T>(T value) where T : class => new(value, NetworkCombatSourceStatus.Complete, true, At, 1, "fixture");
        var mace = ExampleMace() with { Detail = ExampleMace().Detail with { SubSkills = [new(DaevanionCatalog.Default.Skills.First(skill => skill.ClassId == "Cleric" && skill.Kind == DaevanionSkillKind.Active).Id, 1)] } };
        var chalice = new CharacterEquipmentItem(810160001, ExampleMace().Detail with { EquipSlot = 41, Magicstones = [], SubStats = [], AdditionalSubStats = [], SoulAdditionalSubStats = [], ArcanaMainStats = [new(11, 25)] });
        return DemoSnapshot() with
        {
            Equipment = Known(new CharacterEquipmentState([mace, ExampleEarrings(), chalice])),
            Skills = DaevanionCatalog.Default.Skills.Where(skill => skill.ClassId == "Cleric").ToImmutableDictionary(skill => skill.Id, skill => new OwnSkillLevel(skill.Id, 10, 8, new(1, 0, 1, 0, 0))),
            SkillStatus = NetworkCombatSourceStatus.Complete,
            ActivatedBoards = Known(new CharacterDaevanionState(ImmutableDictionary<int, ImmutableHashSet<int>>.Empty.Add(71,
                ImmutableHashSet.Create(710113, 710112, 710111, 710110, 710095, 710080, 710065, 710050, 710035))))
        };
    }
    private static CharacterStatScores SourceScores(CharacterCombatSnapshot? snapshot = null)
    {
        var own = snapshot ?? SourceSnapshot();
        return CharacterStatScores.Create(own, CharacterStatSources.Create(own, GearHistory.Equipped(own), null, null, GenusInsightSnapshot.Empty))!;
    }
    private static CombatPetsSnapshot ScoredPets() => new()
    {
        Status = CombatKnowledgeStatus.Complete, ObservedAt = At,
        OwnedEffects = [new(new("HPMax", "Points"), "LP", "HP", 1150, 1150, CombatKnowledgeStatus.Complete), new(new("Critical", "Points"), "Kritischer Treffer", "Critical Hit", 78, 78, CombatKnowledgeStatus.Complete),
            new(new("STR", "Points"), "Macht", "Might", 21, 21, CombatKnowledgeStatus.Complete), new(new("GroundVehicleSpeed", "Points"), "Boden-Tempo (Reittier)", "Mount Ground Move Speed", 90, 90, CombatKnowledgeStatus.Complete)],
        MissingEffects = [new(new("HPMax", "Points"), "LP", "HP", 350, 350, CombatKnowledgeStatus.Complete), new(new("STR", "Points"), "Macht", "Might", 9, 9, CombatKnowledgeStatus.Complete)],
        Categories = [new("cogni", 50, 100, 150, 66.7m, CombatKnowledgeStatus.Complete), new("fera", 50, 75, 150, 50, CombatKnowledgeStatus.Complete),
            new("natura", 50, 60, 150, 40, CombatKnowledgeStatus.Complete), new("varian", 50, 45, 150, 30, CombatKnowledgeStatus.Complete)]
    };
    private static GenusInsightSnapshot ScoredGenus()
    {
        var catalog = Soulcrest.Core.GenusInsight.GenusInsightCatalog.Default;
        var slots = Enumerable.Range(1, 9).Select(index =>
        {
            var slot = (byte)index;
            var stat = Soulcrest.Core.GenusInsight.GenusInsightStatOrder.Rows(catalog, "cogni", slot, _ => false, row => row.LabelDe, StringComparer.Ordinal)
                .Where(row => catalog.Range("cogni", slot, row.StatId, 4) is not null).OrderByDescending(row => CombatScoreFormula.Default.Uses(row.StatId)).Skip(index % 3).First();
            var range = catalog.Range("cogni", slot, stat.StatId, 4)!;
            return new GenusInsightSlotView { Slot = slot, StatId = stat.StatId, LabelDe = stat.LabelDe, LabelEn = stat.LabelEn, Unit = stat.Unit, Rank = 4,
                Value = range.Maximum, Minimum = range.Minimum, Maximum = range.Maximum, RollFraction = 1, IsActivated = true };
        }).ToArray();
        return new()
        {
            IsCurrent = true, ObservedAt = At, Preset = 1, Boards = [new("cogni", 10, slots)], AppliedEffectsStatus = CombatKnowledgeStatus.Complete,
            AppliedEffects = slots.GroupBy(slot => slot.StatId!).Select(group => new GenusInsightAppliedEffect(group.Key, group.First().LabelDe, group.First().LabelEn, group.First().Unit!, group.Sum(slot => slot.Value))).ToArray()
        };
    }
    /// <summary>All five genera, so that every card has rolls of its own.</summary>
    private static GenusInsightSnapshot ScoredGenera()
    {
        var catalog = Soulcrest.Core.GenusInsight.GenusInsightCatalog.Default;
        var boards = GenusInsightPresentation.Genera.Select((genus, offset) => new GenusInsightBoardView(genus, 10, [.. Enumerable.Range(1, 9).Select(index =>
        {
            var slot = (byte)index; var rank = (byte)(1 + (index * (offset + 2) + offset) % 5);
            var stat = Soulcrest.Core.GenusInsight.GenusInsightStatOrder.Rows(catalog, genus, slot, _ => false, row => row.LabelDe, StringComparer.Ordinal)
                .Where(row => catalog.Range(genus, slot, row.StatId, rank) is not null).OrderByDescending(row => CombatScoreFormula.Default.Uses(row.StatId)).First();
            var range = catalog.Range(genus, slot, stat.StatId, rank)!;
            return new GenusInsightSlotView { Slot = slot, StatId = stat.StatId, LabelDe = stat.LabelDe, LabelEn = stat.LabelEn, Unit = stat.Unit, Rank = rank,
                Value = range.Maximum, Minimum = range.Minimum, Maximum = range.Maximum, RollFraction = 1, IsActivated = true };
        })])).ToArray();
        return ScoredGenus() with { Boards = boards, AppliedEffects = [.. boards.SelectMany(board => board.Slots).GroupBy(slot => slot.StatId!)
            .Select(group => new GenusInsightAppliedEffect(group.Key, group.First().LabelDe, group.First().LabelEn, group.First().Unit!, group.Sum(slot => slot.Value)))] };
    }

    [Fact]
    public async Task EveryGenusCardShowsTheCombatScoreOfItsActiveSlots()
    {
        await using var fixture = new Fixture("en");
        static string Card(string html, string genus) => Regex.Match(html, "<button[^>]*data-genus-category=\"" + genus + "\".*?</button>", RegexOptions.Singleline).Value;
        static string Tag(string html, string genus) => Regex.Match(Card(html, genus), "data-score-tag=\"([^\"]*)\"").Groups[1].Value;
        await fixture.Render("genus-insight", SourceSnapshot(), Factions.Asmodian);
        var full = ScoredGenera();
        var html = await fixture.Show(full);
        Assert.All(GenusInsightPresentation.Genera, genus => Assert.True(int.Parse(Tag(html, genus), CultureInfo.InvariantCulture) > 0, genus));
        var cogni = int.Parse(Tag(html, "cogni"), CultureInfo.InvariantCulture);

        GenusInsightSnapshot With(Func<GenusInsightSlotView, GenusInsightSlotView> change) => full with { Boards = [.. full.Boards.Select(board => board.Genus != "cogni" ? board
            : board with { Slots = [.. board.Slots.Select(change)] })] };
        // An inactive roll does not count, without any active one the genus gives nothing.
        var strongest = full.Boards[0].Slots.Where(slot => CombatScoreFormula.Default.Uses(slot.StatId!)).MaxBy(slot => SourceScores().Removing([(slot.StatId!, slot.Value!.Value * (slot.Unit == "Percent" ? 100 : 1))])?.Value)!.Slot;
        html = await fixture.Show(With(slot => slot.Slot == strongest ? slot with { IsActivated = false } : slot));
        Assert.InRange(int.Parse(Tag(html, "cogni"), CultureInfo.InvariantCulture), 0, cogni - 1);
        Assert.Equal("0", Tag(await fixture.Show(With(slot => slot with { IsActivated = false })), "cogni"));
        // One unconfirmed active roll leaves only its own genus open, instead of a total that is too low.
        html = await fixture.Show(With(slot => slot.Slot == 1 ? slot with { RollFraction = null } : slot));
        Assert.Equal("", Tag(html, "cogni")); Assert.Contains("Not all active slots", Card(html, "cogni"));
        Assert.NotEqual("", Tag(html, "fera")); Assert.DoesNotContain("Not all active slots", Card(html, "fera"));

        await fixture.Render("genus-insight", SourceSnapshot() with { NativeStats = NetworkCombatDomain<ImmutableDictionary<ushort, int>>.Unknown }, Factions.Asmodian);
        Assert.DoesNotContain("data-score-tag", Card(await fixture.Show(full), "cogni"));
    }
    /// <summary>Five presets as the game sends them: three complete ones, one analyzed only for Cogni and an empty one.</summary>
    private static GenusInsightSnapshot ScoredPresets(byte? active = 1, Func<byte, byte, CharacterGenusEffect, CharacterGenusEffect>? change = null)
    {
        var catalog = Soulcrest.Core.GenusInsight.GenusInsightCatalog.Default;
        var native = Soulcrest.App.Services.GenusInsightNativeBindings.Stats.GroupBy(pair => pair.Value).ToDictionary(group => group.Key, group => group.First().Key);
        CharacterGenusEffect Effect(string genus, int offset, byte preset, int index)
        {
            var slot = (byte)(index + Soulcrest.App.Services.GenusInsightNativeBindings.SlotOffset!.Value);
            if (preset == 5 || preset == 4 && offset > 0) return new((byte)index, 0, 0, 0, false, true);
            var rank = (byte)(1 + (slot * (offset + 2) + offset + 2 * preset) % 5);
            var stat = Soulcrest.Core.GenusInsight.GenusInsightStatOrder.Rows(catalog, genus, slot, _ => false, row => row.LabelDe, StringComparer.Ordinal)
                .Where(row => native.ContainsKey(row.StatId) && catalog.Range(genus, slot, row.StatId, rank) is not null).OrderByDescending(row => CombatScoreFormula.Default.Uses(row.StatId)).Skip(preset - 1).First();
            var range = catalog.Range(genus, slot, stat.StatId, rank)!;
            var share = (slot * 3 + preset + offset) % 5 / 4m;
            return new((byte)index, rank, native[stat.StatId], (long)((range.Minimum + decimal.Truncate((range.Maximum - range.Minimum) * share)) * stat.RawDivisor), false, true);
        }
        var boards = GenusInsightPresentation.Genera.Select((genus, offset) => (Type: (byte)(offset + 2), Board: new CharacterGenusBoard((byte)(offset + 2), 10, 0,
            Enumerable.Range(1, 5).ToImmutableDictionary(preset => (byte)preset, preset => Enumerable.Range(0, 9).Select(index => Effect(genus, offset, (byte)preset, index))
                .Select(effect => change?.Invoke((byte)preset, (byte)(offset + 2), effect) ?? effect).ToImmutableArray())))).ToImmutableDictionary(pair => pair.Type, pair => pair.Board);
        return GenusInsightProjection.Create(new CharacterCombatSnapshot
        {
            ProfileId = "example", Generation = 1, Sequence = 1, IsFresh = true,
            Pets = new(new PetProgressSnapshot(ImmutableDictionary<int, int>.Empty, ImmutableDictionary<int, int>.Empty) { SelectedGenusPanel = active, GenusBoards = boards },
                NetworkCombatSourceStatus.Complete, true, At, 1, "own-pet-genus-list")
        });
    }
    private static string PresetCard(string html, int preset) => Regex.Match(html, "<button[^>]*data-genus-preset=\"" + preset + "\".*?</button>", RegexOptions.Singleline).Value;
    private static int? PresetNumber(string html, int preset, string kind) =>
        int.TryParse(Regex.Match(PresetCard(html, preset), "data-genus-preset-" + kind + "=\"([^\"]*)\"").Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;
    private static string ShownPreset(string html) => Regex.Match(html, "data-genus-shown-preset=\"(\\d)\"").Groups[1].Value;
    private static string[] SlotValues(string html) => Regex.Matches(html, "<button[^>]*data-genus-slot=.*?</button>", RegexOptions.Singleline).Select(slot => Regex.Replace(slot.Value, "<[^>]+>", " ")).ToArray();

    [Fact]
    public async Task AClickOnAPresetShowsItsRollsAndComparesItWithTheActiveOne()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render("genus-insight", SourceSnapshot(), Factions.Asmodian);
        var html = await fixture.Show(ScoredPresets());
        Assert.Equal(["1", "2", "3", "4", "5"], Regex.Matches(html, "data-genus-preset=\"(\\d)\"").Select(card => card.Groups[1].Value));
        Assert.Equal("1", ShownPreset(html)); Assert.Contains("data-genus-preset-active=\"true\"", PresetCard(html, 1)); Assert.Contains("All Applied Effects", html);
        // The difference is the one between both totals, apart from the rounding of three shown numbers.
        Assert.Null(PresetNumber(html, 1, "change"));
        foreach (var preset in new[] { 2, 3, 4 })
            Assert.InRange(PresetNumber(html, preset, "score")!.Value - PresetNumber(html, 1, "score")!.Value - PresetNumber(html, preset, "change")!.Value, -2, 2);
        Assert.Contains("Not analyzed", PresetCard(html, 5)); Assert.Equal(0, PresetNumber(html, 5, "score"));

        var first = SlotValues(html);
        html = await fixture.Page.Click("[data-genus-preset='2']");
        Assert.Equal("2", ShownPreset(html)); Assert.NotEqual(first, SlotValues(html));
        Assert.Contains("aria-pressed=\"true\"", PresetCard(html, 2)); Assert.Contains("data-genus-preset-active=\"true\"", PresetCard(html, 1));
        Assert.Contains("You are viewing preset 2. Preset 1 is active in the game.", html); Assert.Contains("Effects of this preset", html);
        // Seen as the active one, the same preset gives the same rolls and the same scores.
        await using (var other = new Fixture("en"))
        {
            await other.Render("genus-insight", SourceSnapshot(), Factions.Asmodian);
            Assert.Equal(SlotValues(await other.Show(ScoredPresets(2))).Select(slot => Regex.Replace(slot, "\\S+ CP", "")), SlotValues(html).Select(slot => Regex.Replace(slot, "\\S+ CP", "")));
        }
        // New values of the same character keep the choice; the active preset follows the game again.
        Assert.Equal("2", ShownPreset(await fixture.Show(ScoredPresets())));
        html = await fixture.Page.Click("[data-genus-preset='1']");
        Assert.Equal("1", ShownPreset(html)); Assert.Equal(first, SlotValues(html));
        Assert.Equal("3", ShownPreset(await fixture.Show(ScoredPresets(3))));
    }

    [Fact]
    public async Task PresetsStayVisibleWithoutAKnownActiveOneAndNeverShowATotalThatIsTooLow()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render("genus-insight", SourceSnapshot(), Factions.Asmodian);
        var html = await fixture.Show(ScoredPresets(null));
        Assert.All(Enumerable.Range(1, 5), preset => Assert.Null(PresetNumber(html, preset, "score")));
        html = await fixture.Page.Click("[data-genus-preset='2']");
        Assert.Contains("The active preset is still unknown", html); Assert.Contains("data-genus-rank=\"", html); Assert.DoesNotContain("data-score-tag", html);

        // A roll out of its range blanks only its own preset.
        html = await fixture.Show(ScoredPresets(1, (preset, genus, effect) => preset == 3 && genus == 2 && effect.Slot == 0 ? effect with { Value = long.MaxValue } : effect));
        Assert.Null(PresetNumber(html, 3, "score")); Assert.NotNull(PresetNumber(html, 2, "score"));
        html = await fixture.Page.Click("[data-genus-preset='3']");
        Assert.Contains("some rolls of this preset are not confirmed yet", html);

        await fixture.Render("genus-insight", SourceSnapshot() with { NativeStats = NetworkCombatDomain<ImmutableDictionary<ushort, int>>.Unknown }, Factions.Asmodian);
        await fixture.Show(ScoredPresets());
        html = await fixture.Page.Click("[data-genus-preset='2']");
        Assert.Equal("2", ShownPreset(html)); Assert.DoesNotContain(" CP<", html);
    }
    private static PantheonSnapshot ScoredPantheon()
    {
        var items = Soulcrest.Core.Pantheon.PantheonCatalog.Default.Items.Where(item => item.IncludesFaction(Factions.Asmodian)).ToArray();
        var worn = Soulcrest.Core.Pantheon.PantheonCatalog.Default.Slots.GroupBy(slot => slot.Category).SelectMany(group => group.Zip(items.Where(item => item.Category == group.Key && item.IconPath.Length > 0))).ToArray();
        return new()
        {
            SourceKind = PantheonSourceKind.Live, ObservedAt = At, IsOwnershipKnown = true, OwnedIds = items.Where((_, index) => index % 2 == 0).Select(item => item.Id).Concat(worn.Select(pair => pair.Second.Id)).ToImmutableHashSet(),
            Slots = worn.Select(pair => new PantheonSlotView(pair.First.Id, pair.First.Category, true, pair.Second.Id)).ToArray(), AreEffectsKnown = true,
            EquippedEffects = worn.SelectMany(pair => pair.Second.Effects).GroupBy(effect => effect.StatId).Select(group => new Soulcrest.Core.Pantheon.PantheonGodEffect(group.Key, group.Sum(effect => effect.Amount))).ToArray()
        };
    }

    [Theory]
    [InlineData("de", "pets", "owned", "Vorhandene Petboni")]
    [InlineData("en", "pets", "missing", "Missing Owned Effects")]
    [InlineData("de", "genus-insight", "applied", "Preset 1")]
    [InlineData("en", "genus-insight", "applied", "Preset 1")]
    [InlineData("de", "pantheon", "equipped", "God Stats deiner Ausrüstung")]
    [InlineData("en", "pantheon", "equipped", "God Stats of your equipment")]
    public async Task PetsGenusAndPantheonShowTheCombatScoreOfTheirBonuses(string language, string section, string key, string label)
    {
        await using var fixture = new Fixture(language);
        object value = section switch { "pets" => ScoredPets(), "genus-insight" => ScoredGenus(), _ => ScoredPantheon() };
        await fixture.Render(section, SourceSnapshot(), Factions.Asmodian);
        var html = await fixture.Show(value);
        Assert.Contains(label, html); Assert.True(Total(html, key) > 0);
        Assert.Matches("data-score-tag=\"[1-9]\\d*\"", await Pieces(SourceSnapshot()));
        Assert.DoesNotContain("data-score-tag", await Pieces(SourceSnapshot() with { NativeStats = NetworkCombatDomain<ImmutableDictionary<ushort, int>>.Unknown }));

        async Task<string> Pieces(CharacterCombatSnapshot snapshot)
        {
            await fixture.Render(section, snapshot, Factions.Asmodian);
            return await fixture.Show(value);
        }
    }

    [Fact]
    public async Task ThePantheonCalculatorShowsTheCombatScoreOfItsCombinationAndTheDifference()
    {
        await using var fixture = new Fixture("en");
        async Task<string> Calculator(CharacterCombatSnapshot values) { await fixture.Render("pantheon", values, Factions.Asmodian); return await fixture.Page.Click("[data-pantheon-view='calculator']"); }
        await Calculator(SourceSnapshot());
        var html = await fixture.Show(ScoredPantheon());
        Assert.True(Total(html, "best") > 0);
        // Both ways lead to the same score, apart from the rounding of three shown numbers.
        Assert.InRange(Total(html, "equipped") + Total(html, "change") - Total(html, "best"), -2, 2);
        Assert.All(Regex.Matches(html, "<article[^>]*data-pantheon-plan-item=.*?</article>", RegexOptions.Singleline), item => Assert.Contains("data-score-tag=", item.Value));

        html = await fixture.Show(ScoredPantheon() with { AreEffectsKnown = false, EquippedEffects = [] });
        Assert.Contains("data-score-summary-item=\"best\" data-score-summary-value=\"\"", html);
        Assert.Contains("data-score-summary-item=\"change\" data-score-summary-value=\"\"", html);

        await Calculator(SourceSnapshot() with { NativeStats = NetworkCombatDomain<ImmutableDictionary<ushort, int>>.Unknown });
        html = await fixture.Show(ScoredPantheon());
        Assert.DoesNotContain("data-score-summary-item", html); Assert.DoesNotContain("data-score-tag", html);
    }

    [Fact]
    public async Task EveryPantheonPieceAndEachOfItsGodStatsHasACombatScore()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render("pantheon", SourceSnapshot(), Factions.Asmodian);
        var pantheon = ScoredPantheon();
        await fixture.Show(pantheon);
        var html = await fixture.Page.Click("[data-pantheon-filter='all']");
        var cards = Regex.Matches(html, "<article[^>]*data-pantheon-decor=\"(\\d+)\"[^>]*>.*?</article>", RegexOptions.Singleline);
        Assert.Equal(114, cards.Count);
        var order = new List<double>();
        foreach (Match card in cards)
        {
            var item = PantheonCatalog.Default.Find(int.Parse(card.Groups[1].Value, CultureInfo.InvariantCulture))!;
            var scores = Regex.Matches(card.Value, "data-score-tag=\"(-?\\d+)\"[^>]*>([^<]+)<");
            Assert.Equal(1 + item.Effects.Count, scores.Count);
            // Only what is not placed yet would be added.
            var gain = !card.Value.Contains("data-equipped", StringComparison.Ordinal) && scores[0].Groups[1].Value != "0";
            Assert.True(gain == scores[0].Groups[2].Value.Contains('+'), item.Name("en") + ": " + scores[0].Value);
            order.Add(double.Parse(scores[0].Groups[1].Value, CultureInfo.InvariantCulture));
        }
        Assert.Equal(order.OrderDescending(), order);
        Assert.Equal(17, Regex.Count(html, "pn-pill"));
        foreach (var effect in pantheon.EquippedEffects) Assert.Matches("data-pantheon-god=\"" + effect.StatId + "\" data-points=\"" + effect.Amount + "\".*?data-score-tag=\"\\d+\"", html.ReplaceLineEndings(" "));
        Assert.True(Total(html, "equipped") > 0);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task AGodStatNamesTheValuesItRaisesWithTheNumbersOfTheStatOverview(string language)
    {
        await using var fixture = new Fixture(language);
        await fixture.Render("pantheon", SourceSnapshot(), Factions.Asmodian);
        var pantheon = ScoredPantheon();
        Assert.DoesNotContain("data-pantheon-effect=", await fixture.Show(pantheon));
        var rows = CharacterAttributeEffects.Rows(SourceSnapshot(), false);
        foreach (var (stat, points) in pantheon.EquippedEffects.Select(effect => (effect.StatId, effect.Amount)))
        {
            var opened = await fixture.Page.Click($"[data-pantheon-stat='{stat}']");
            Assert.Single(Regex.Matches(opened, "data-pantheon-stat-effects="));
            var total = rows[stat].Value!.Value;
            var shown = Regex.Matches(opened, "data-pantheon-effect=\"([^\"]+)\" data-amount=\"([^\"]*)\"").ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);
            Assert.Equal(CombatEffectCatalog.Default.GetPrimaryLevel(stat, points)!.Effects.Where(effect => effect.RawValue != 0).Select(effect => effect.StatId).Order(), shown.Keys.Order());
            // The Pantheon has the same part in the effect as in the points.
            foreach (var whole in CharacterAttributeEffects.Between(rows, stat, stat, 0, (int)total))
                Assert.Equal((whole.Amount * points / total)?.ToString("0.####", CultureInfo.InvariantCulture) ?? "", shown[whole.StatId]);
        }
        // Justice raises the defense by a percentage of its base value.
        var defense = CharacterAttributeEffects.Between(rows, "Justice", "Justice", 0, 10).Single(effect => effect.StatId == "DefenseRatio");
        Assert.Equal(defense.Base!.Value * defense.Percent / 100, defense.Amount!.Value, 6); Assert.Equal(1, defense.Percent);

        var justice = pantheon.EquippedEffects.Any(effect => effect.StatId == "Justice") ? "Justice" : pantheon.EquippedEffects[0].StatId;
        await fixture.Page.Click($"[data-pantheon-stat='{justice}']");
        var html = await fixture.Page.Click($".pn-link[data-pantheon-overview='{justice}']");
        Assert.Equal("stat-overview", fixture.ChangedSections[^1]);
        Assert.Contains("data-attribute-breakdown=\"" + justice + "\"", html);
        await fixture.Choose("pantheon");
        var raised = Regex.Match(await fixture.Page.Click("[data-pantheon-stat='Time']"), "<th scope=\"row\"><button[^>]*data-pantheon-overview=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEqual("", raised);
        Assert.Matches("<details[^>]* open[^>]*data-display-stat=\"" + raised + "\"", await fixture.Page.ClickFirst($"th [data-pantheon-overview='{raised}']"));
    }

    [Fact]
    public async Task WithoutValuesOfTheCharacterAGodStatOnlyNamesItsPercentages()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render("pantheon", SourceSnapshot() with { NativeStats = NetworkCombatDomain<ImmutableDictionary<ushort, int>>.Unknown }, Factions.Asmodian);
        await fixture.Show(ScoredPantheon());
        var html = await fixture.Page.Click("[data-pantheon-stat='Destruction']");
        Assert.Contains("data-pantheon-effects-unknown", html);
        // The percentage raises an attack nobody knows yet; the resistance is a percentage itself.
        Assert.Contains("data-pantheon-effect=\"DamageRatio\" data-amount=\"\"", html);
        Assert.Matches("data-pantheon-effect=\"PerfectResist\" data-amount=\"[0-9.]+\"", html);
        // A second click closes it again.
        Assert.DoesNotContain("data-pantheon-stat-effects", await fixture.Page.Click("[data-pantheon-stat='Destruction']"));
    }

    [Fact]
    public async Task ThePantheonIsOnlyDrawnAgainForNewValuesAndItsStatsOnlyWhileTheyAreOpen()
    {
        await using var fixture = new Fixture("en");
        var (pantheon, scores, character) = (ScoredPantheon(), SourceScores(), SourceSnapshot());
        (string, object?)[] Shown(PantheonSnapshot placed, CharacterStatScores rated, CharacterCombatSnapshot overview) => Fixture.Part<CombatPantheonView>(null, ("Snapshot", placed), ("Scores", rated), ("Faction", Factions.Asmodian), ("Overview", overview));
        var view = await fixture.RenderPart<CombatPantheonView>(null, ("Snapshot", pantheon), ("Scores", scores), ("Faction", Factions.Asmodian), ("Overview", character));
        async Task<int> Draws(PantheonSnapshot placed, CharacterStatScores rated, CharacterCombatSnapshot overview)
        {
            var before = await view.Renders<CombatPantheonView>();
            await view.Set(Shown(placed, rated, overview));
            return await view.Renders<CombatPantheonView>() - before;
        }
        // In combat the page around it is drawn many times a second with the same values.
        for (var i = 0; i < 5; i++) Assert.Equal(0, await Draws(ScoredPantheon(), scores, character));
        character = character with { CurrentCombatScore = 1 };
        Assert.Equal(0, await Draws(pantheon, scores, character));
        Assert.Equal(1, await Draws(pantheon, SourceScores(), character));
        scores = SourceScores(); await Draws(pantheon, scores, character);
        await view.Click("[data-pantheon-stat='Time']");
        Assert.Equal(0, await Draws(pantheon, scores, character));
        Assert.Equal(1, await Draws(pantheon, scores, character with { CurrentCombatScore = 2 }));
        await view.Click("[data-pantheon-stat='Time']");

        await view.Click("[data-pantheon-view='calculator']");
        await view.Set(Shown(pantheon, scores, character));
        var drawn = await view.Renders<PantheonCalculator>();
        for (var i = 0; i < 5; i++) await view.Set(Shown(ScoredPantheon(), scores, character with { CurrentCombatScore = i }));
        Assert.Equal(drawn, await view.Renders<PantheonCalculator>());
    }

    [Fact]
    public async Task ThePlannedCircleKeepsPlacedPiecesAndMarksTheNewOnes()
    {
        var pantheon = ScoredPantheon();
        var worn = PantheonPlace.Worn(pantheon);
        Assert.Equal(17, worn.Count(place => place.Item is not null));
        Assert.Equal(worn, PantheonPlace.Planned([.. worn.Select(place => place.Item!)], pantheon));
        var replaced = worn[4].Item!;
        var other = PantheonCatalog.Default.Items.First(item => item.IncludesFaction(Factions.Asmodian) && item.Category == replaced.Category && worn.All(place => place.Item!.Id != item.Id));
        // The order of the plan does not matter.
        var planned = PantheonPlace.Planned([other, .. worn.Select(place => place.Item!).Where(item => item != replaced).Reverse()], pantheon);
        Assert.Equal(other, planned[4].Item); Assert.Equal([5], planned.Where(place => place.Changed).Select(place => place.Slot.Id));
        // Without a known placement nothing is new, and a shorter plan leaves places empty.
        planned = PantheonPlace.Planned([other], PantheonSnapshot.Empty);
        Assert.Equal([other], planned.Select(place => place.Item).OfType<PantheonDecor>()); Assert.DoesNotContain(planned, place => place.Changed);

        await using var fixture = new Fixture("en");
        await fixture.Render("pantheon", SourceSnapshot(), Factions.Asmodian);
        await fixture.Show(pantheon);
        await fixture.Page.Click("[data-pantheon-view='calculator']");
        var html = await fixture.Page.Click("[data-pantheon-max='Time']");
        Assert.Equal(Regex.Count(html, "data-pantheon-plan-item=\"\\d+\" data-state=\"(owned|missing)\""), Regex.Count(html, "data-slot-changed=\"true\""));
        // The planned points against the ones placed now.
        html = await fixture.Page.Click("[data-pantheon-stat='Time']");
        Assert.Contains("data-pantheon-effect-change", html);
    }

    [Fact]
    public void TheSamePantheonCombinationChangesNothingAndAWeakerOneLowersTheScore()
    {
        var scores = SourceScores(); var worn = ScoredPantheon().EquippedEffects;
        var same = worn.ToDictionary(effect => effect.StatId, effect => effect.Amount);
        Assert.Equal(new CombatScoreShare(0, 0), PantheonCalculator.Compare(scores, same, worn).Change);
        Assert.True(PantheonCalculator.Compare(scores, same.ToDictionary(pair => pair.Key, _ => 0), worn).Change!.Value.Value < 0);
    }

    [Fact]
    public async Task APieceIsOnlyDrawnAgainForNewValuesAndItsLevelsOnlyWhileTheyAreOpen()
    {
        await using var fixture = new Fixture("en");
        var (mace, scores) = (GearHistory.Equipped(SourceSnapshot())[0], SourceScores());
        var view = await fixture.RenderPart<GearValues>(scores, ("Item", mace));
        var drawn = await view.Renders<GearValues>();
        // In combat the page around it is drawn many times a second with the same values.
        for (var i = 0; i < 20; i++) await view.Set(Fixture.Part<GearValues>(scores, ("Item", mace with { })));
        Assert.Equal(drawn, await view.Renders<GearValues>());
        Assert.DoesNotContain("data-gear-step=\"", await view.Html());
        var html = await view.Click("[data-gear-steps='enchant'] summary");
        Assert.Equal(15, Regex.Count(html, "data-gear-step=\""));
        Assert.Contains("data-score-tag", html);
        Assert.DoesNotContain("data-gear-step=\"", await view.Click("[data-gear-steps='enchant'] summary"));
        drawn = await view.Renders<GearValues>();
        await view.Set(Fixture.Part<GearValues>(SourceScores(), ("Item", mace)));
        Assert.Equal(drawn + 1, await view.Renders<GearValues>());
        await view.Set(Fixture.Part<GearValues>(null, ("Item", mace)));
        Assert.DoesNotContain("data-score-tag", await view.Html());
    }

    [Theory]
    [InlineData("gear")]
    [InlineData("titles")]
    public async Task TheOtherTabsRestBetweenTwoUpdatesToo(string section)
    {
        await using var fixture = new Fixture("en", withPetProgress: true);
        fixture.Publish(1200, 1);
        await fixture.Render(section);
        fixture.Publish(1201, 2, level: 2);
        await fixture.Page.Until("Level 2<");
        var before = await fixture.Page.Renders<CombatScoreWorkspaceView>();
        var watch = System.Diagnostics.Stopwatch.StartNew(); var sequence = 2;
        while (await StillWatching(fixture, watch, before)) { fixture.Publish(1200 + sequence, ++sequence, level: sequence); await Task.Delay(5); }
        await AssertRested(fixture, watch, before);
        await fixture.Page.Until($"Level {sequence}<");
    }

    [Fact]
    public async Task GearArcanaAndBoardsShowTheCombatScoreOnlyForTheOwnClass()
    {
        await using var fixture = new Fixture("de");
        fixture.Arcana.Select("Cleric", null);
        var gear = await fixture.Render("gear", SourceSnapshot());
        Assert.Contains("data-gear-part=\"base\"", gear); Assert.Contains("data-gear-part=\"stones\"", gear); Assert.Contains("data-gear-steps=\"enchant\"", gear); Assert.DoesNotContain("data-gear-step=\"", gear); Assert.Contains("2 Teile, ohne Arcana", gear);
        Assert.Equal(Math.Round(SourceScores().Gear(GearHistory.Equipped(SourceSnapshot()))!.Value.Value), Total(gear, "gear"));
        var arcana = await fixture.Choose("arcana");
        foreach (var key in new[] { "all", "god", "skills" }) Assert.True(Total(arcana, key) > 0, key);
        Assert.Contains("data-set-effects-unrated", arcana);
        var boards = await fixture.Choose("daevanion");
        Assert.True(Total(boards, "active") > 0); Assert.Contains("data-node-score", boards);

        fixture.Arcana.Select("Fighter", null);
        foreach (var section in new[] { "gear", "arcana", "daevanion" })
        {
            var other = await fixture.Choose(section);
            Assert.Contains("data-score-other-class", other); Assert.DoesNotContain("data-score-tag", other);
        }
    }

    [Fact]
    public async Task SkillPlannerAddsUpTheSkillsWithoutAnyStatValues()
    {
        await using var fixture = new Fixture("de");
        var html = await fixture.Render("skill-planner", DemoSnapshot() with { NativeStats = NetworkCombatDomain<ImmutableDictionary<ushort, int>>.Unknown });
        foreach (var key in new[] { "active", "passive", "stigma" }) Assert.Contains("data-score-summary-item=\"" + key + "\" data-score-summary-value=\"", html);
        Assert.Contains("Skills im Plan", html);
    }

    [Fact]
    public void AWholePieceCountsBaseStonesRollsAndSkillLevelsAndStaysUnknownWithoutOneOfThem()
    {
        var snapshot = SourceSnapshot();
        var scores = SourceScores();
        var mace = GearHistory.Equipped(snapshot)[0];
        var rolls = GearPresentation.Rolls(mace.Detail).ToArray();
        Assert.All(rolls, roll => Assert.NotNull(scores.Roll(roll)));
        var parts = scores.Base(mace)!.Value.Value + rolls.Sum(roll => scores.Roll(roll)!.Value.Value) + mace.Detail.Magicstones.Sum(stone => scores.Stone(stone)?.Value ?? 0);
        // The shares overlap, so the whole is close to its parts but not equal.
        Assert.InRange(scores.Gear(mace)!.Value.Value / parts, 0.8, 1.2);
        Assert.Equal(CombatScoreWeights.SkillStepOrEstimate(DaevanionSkillKind.Active, 10)!.Value.Score, scores.Roll(rolls.Single(roll => roll.Skill > 0))!.Value.Value);

        Assert.Null(scores.Gear(mace with { ItemId = 110729999 }));
        Assert.Null(SourceScores(snapshot with { SkillStatus = NetworkCombatSourceStatus.Unknown }).Gear(mace));
    }

    [Fact]
    public void GodAttributesFollowTheirCurveAndNodesAreRatedAlikeWhetherActiveOrNot()
    {
        var scores = SourceScores();
        // One point of Destruction raises attack by 0.1 percent.
        var direct = new Dictionary<string, decimal>(scores.Counted);
        foreach (var effect in CombatEffectCatalog.Default.GetPrimaryLevel("Destruction", GodValues.First(god => god.Id == "Destruction").Value + 1)!.Effects) direct[effect.StatId] = direct.GetValueOrDefault(effect.StatId) + effect.RawValue;
        foreach (var effect in CombatEffectCatalog.Default.GetPrimaryLevel("Destruction", GodValues.First(god => god.Id == "Destruction").Value)!.Effects) direct[effect.StatId] -= effect.RawValue;
        Assert.Equal(CombatScoreFormula.Default.Difference(scores.Counted, direct).Value, scores.Adding([("Destruction", 1m)])!.Value.Value, 6);

        var nodes = DaevanionCatalog.Default.Boards.Where(board => board.ClassId == "Cleric").SelectMany(board => board.Nodes).ToArray();
        DaevanionNode Single(string stat, string amount) => nodes.First(node => node.Effects is [{ } only] && only.StatId == stat && only.Amount == amount);
        // A node shows percent, the formula counts hundredths of a percent.
        Assert.Equal(scores.Adding([("CombatSpeed", 150m)])!.Value.Value, scores.Nodes([Single("CombatSpeed", "1.5")])!.Value.Value, 0.01);
        Assert.Equal(scores.Adding([("HPMax", 100m)])!.Value.Value, scores.Nodes([Single("HPMax", "100")])!.Value.Value, 0.5);

        var active = nodes.First(node => node.Id == 710065);
        var twin = nodes.First(node => node.Id != active.Id && node.Effects.Select(e => (e.StatId, e.SkillId, e.Amount, e.LevelIncrement)).SequenceEqual(active.Effects.Select(e => (e.StatId, e.SkillId, e.Amount, e.LevelIncrement))));
        Assert.InRange(scores.Nodes([active])!.Value.Value / scores.Nodes([twin])!.Value.Value, 0.97, 1.03);
        // PvP values are rated zero.
        Assert.Equal(new CombatScoreShare(0, 0), scores.Nodes([Single("PvPAddDamage", "3")]));
    }

    [Fact]
    public void APieceSplitsIntoBaseLevelsAndStarsThatAddUp()
    {
        var scores = SourceScores();
        var mace = GearHistory.Equipped(SourceSnapshot())[0];
        var parts = GearLevels.Of(mace, scores);
        Assert.Equal([GearLevels.Kind.Base, GearLevels.Kind.Enchant, GearLevels.Kind.Star], parts.Select(part => part.Kind));
        Assert.Equal(scores.Base(mace)!.Value.Value, parts.Sum(part => part.Share!.Value.Value), 3);
        Assert.Equal(["368–473", "100", "50", "50"], parts[0].Values.Select(value => value.Text));
        Assert.Equal(["+174"], parts[1].Values.Select(value => value.Text));
        Assert.Equal(["+73", "+5%"], parts[2].Values.Select(value => value.Text));
        Assert.Equal((15, 15, 5, 5), (parts[1].Reached, parts[1].Steps.Count, parts[2].Reached, parts[2].Steps.Count));
        foreach (var part in parts.Skip(1))
        {
            Assert.Equal(part.Share!.Value.Value, part.Steps.Sum(step => step.Share!.Value.Value), 3);
            Assert.All(part.Steps, step => Assert.True(step.Reached && step.Share!.Value.Value > 0));
        }

        // A piece at +12 lists what the missing levels would add; its earlier parts stay the same kind of sum.
        var lower = mace with { Detail = mace.Detail with { EnchantLevel = 12 } };
        var open = GearLevels.Of(lower, scores);
        Assert.Equal((12, 0), (open[1].Reached, open[2].Reached));
        Assert.Equal([13, 14, 15], open[1].Steps.Where(step => !step.Reached).Select(step => step.Level));
        Assert.All(open[2].Steps, step => Assert.True(!step.Reached && step.Share!.Value.Value > 0));
        Assert.Empty(open[2].Values);

        Assert.All(GearLevels.Of(mace, null).SelectMany(part => part.Values), value => Assert.Null(value.Share));
        // The values of a step belong to the item, not to a character: they are put together once and then only read.
        Assert.Same(parts[1].Steps[3].Text, GearLevels.Of(mace, null)[1].Steps[3].Text);
        Assert.Same(GearStats.Default.Fixed(mace), GearStats.Default.Fixed(mace.ItemId, mace.Detail.EnchantLevel));
        Assert.Empty(GearLevels.Of(mace with { ItemId = 110729999 }, scores));
        Assert.Equal(scores.Removing(mace.Detail.Magicstones.Select(stone => (CharacterStatScores.NameOf(stone.StatType)!, (decimal)GearStats.Default.Stone(stone, CharacterStatScores.NameOf(stone.StatType)!)!.Value)))!.Value.Value,
            scores.Stones(mace)!.Value.Value, 6);
        Assert.Null(scores.Stones(mace with { Detail = mace.Detail with { Magicstones = [new(1, 128, 2)] } }));
    }

    [Theory]
    [InlineData(210320011, 17, "+17 ", 0)]
    [InlineData(210320011, 22, "+20 ", 2)]
    [InlineData(110730105, 17, "+15 ", 2)]
    public async Task HeadingCountsStarsOnlyAfterTheLastLevelOfTheItem(int itemId, byte level, string prefix, int stars)
    {
        await using var fixture = new Fixture("en");
        var source = ExampleMace();
        var html = await fixture.Render("gear", DemoSnapshot() with
        {
            Equipment = new(new([source with { ItemId = itemId, Detail = source.Detail with { EnchantLevel = level, EquipSlot = (byte)(itemId < 200000000 ? 1 : 3) } }]), NetworkCombatSourceStatus.Partial, true, At, 1, "fixture")
        });
        Assert.Contains(prefix, WebUtility.HtmlDecode(Regex.Match(html, "<div class=\"sg-head[^>]*data-item-level=\"[0-9]+\"[^>]*>\\s*<strong[^>]*>([^<]*)<").Groups[1].Value));
        Assert.Equal(stars, Regex.Matches(html, "<i class=\"filled\"").Count);
    }

    [Fact]
    public async Task MainStatsAndGodAttributesNameTheirSourcesAndTheirEffects()
    {
        var snapshot = SourceSnapshot();
        var sources = CharacterStatSources.Create(snapshot, GearHistory.Equipped(snapshot), null, null, GenusInsightSnapshot.Empty) with { Pets = ScoredPets(), Pantheon = ScoredPantheon() };
        Assert.Equal([(CharacterStatSourceKind.Gear, 32m), (CharacterStatSourceKind.Pets, 21m)], sources.Points("STR", 1).Select(source => (source.Kind, source.Percent)));
        Assert.Contains(sources.Points("Time", 11), source => source is { Kind: CharacterStatSourceKind.Arcana, Percent: 25 });
        // The cards on screen win over the remembered ones.
        Assert.Equal(25, (sources with { SavedArcana = [("Time", 40)] }).Points("Time", 11).Where(source => source.Kind == CharacterStatSourceKind.Arcana).Sum(source => source.Percent));
        Assert.Equal(40, (sources with { Snapshot = CharacterCombatSnapshot.Empty, SavedArcana = [("Time", 40)] }).Points("Time", 11).Where(source => source.Kind == CharacterStatSourceKind.Arcana).Sum(source => source.Percent));

        await using var fixture = new Fixture("en");
        await fixture.Render(snapshot: snapshot, open: ["Might", "Justice", "Attack", "Time"]);
        await fixture.Show(ScoredPets());
        await fixture.Expand("Might");
        var html = await fixture.Markup();
        var might = Row(html, "Might");
        foreach (var part in new[] { "Gear", "Pets" }) Assert.Contains("data-attribute-source=\"" + part + "\"", might);
        Assert.Contains("data-attribute-effect=\"DamageRatio\"", might); Assert.Matches("Splendent Ebony Dragon Lord Mace</button></th><td></td><td>\\+32</td><td class=\"score\"", WebUtility.HtmlDecode(might));
        Assert.Contains("data-attribute-source=\"base\"", Row(html, "Justice")); Assert.DoesNotContain("data-attribute-source=\"base\"", might);
        // The same gain the Attack row lists for Might.
        string Cell(string row, string marker) => Regex.Match(row, marker + ".*?</tr>", RegexOptions.Singleline).Value;
        var gain = Regex.Match(Cell(might, "data-attribute-effect=\"DamageRatio\""), "<td>([^<]+)</td><td class=\"score\"").Groups[1].Value;
        Assert.NotEqual("", gain); Assert.Contains("<td>" + gain + "</td>", Cell(Row(html, "Attack"), "data-breakdown-increase=\"Might\""));
        foreach (var effect in new[] { "CombatSpeed", "HardHitResist" }) Assert.Contains("data-attribute-effect=\"" + effect + "\"", Row(html, "Time"));
        Assert.DoesNotContain("data-attribute-breakdown", Row(html, "Attack"));
    }

    [Fact]
    public void AnUnknownDecorationHidesOnlyItsOwnPoints()
    {
        var pantheon = ScoredPantheon();
        var time = PantheonCatalog.Default.Items.First(item => item.EffectAmount("Time") > 0);
        var partly = pantheon with { AreEffectsKnown = false, EquippedEffects = [], Slots = [new(1, time.Category, true, time.Id), new(5, PantheonDecorCategory.Artwork, false, null)] };
        var sources = CharacterStatSources.Empty with { Pantheon = partly };
        Assert.Equal([(CharacterStatSourceKind.Pantheon, (int?)time.Id, (decimal)time.EffectAmount("Time"))], sources.Points("Time", 11).Select(source => (source.Kind, source.Id, source.Percent)));
    }

    [Fact]
    public async Task ShownOriginsAddUpToTheirFlatPartIncludingHalvedWeaponDamage()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render(snapshot: SourceSnapshot(), open: ["Attack"]);
        var attack = Row(WebUtility.HtmlDecode(await fixture.Markup()), "Attack");
        static decimal Shown(string row) => decimal.Parse(Regex.Replace(Regex.Matches(row, "<td[^>]*>(.*?)</td>", RegexOptions.Singleline)[1].Groups[1].Value.Replace('−', '-'), "[^0-9.-]", ""), CultureInfo.InvariantCulture);
        var checkedParts = new List<string>();
        string? part = null; decimal expected = 0, sum = 0; var origins = 0;
        void Close() { if (part is not null && origins > 0) { Assert.InRange(sum - expected, -0.1m, 0.1m); checkedParts.Add(part); } }
        foreach (Match match in Regex.Matches(attack, "<tr[^>]*data-breakdown-(flat|origin|base)=\"([^\"]*)\"[^>]*>.*?</tr>", RegexOptions.Singleline))
        {
            if (match.Groups[1].Value == "origin") { sum += Shown(match.Value); origins++; continue; }
            Close(); part = match.Groups[1].Value == "flat" ? match.Groups[2].Value : null; expected = part is null ? 0 : Shown(match.Value); sum = 0; origins = 0;
        }
        Close();
        Assert.Contains("WeaponDamage", checkedParts);
    }

    [Fact]
    public async Task EverySourceHasItsOwnLineAndTheLinesAddUpToTheirGroup()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render(snapshot: SourceSnapshot(), open: AllValues);
        await fixture.Show(ScoredPets());
        var html = await fixture.Expand("Attack", "Defense", "HPMax", "Might", "Time", "CombatSpeed", "RestHPRegen");
        static decimal Number(string text) => decimal.TryParse(Regex.Replace(text.Replace('−', '-'), "[^0-9.-]", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0;
        var groups = 0;
        foreach (Match match in Regex.Matches(html, "<tr[^>]*data-(?:breakdown-origin|breakdown-increase|attribute-source)=[^>]*>(?:(?!</tr>).)*</tr>\\s*((?:<tr class=\"source\".*?</tr>\\s*)+)", RegexOptions.Singleline))
        {
            static string[] Cells(string row) => Regex.Matches(row, "<td[^>]*>(.*?)</td>", RegexOptions.Singleline).Select(cell => cell.Groups[1].Value).ToArray();
            var group = Cells(match.Value[..match.Value.IndexOf("</tr>", StringComparison.Ordinal)]);
            var lines = Regex.Matches(match.Groups[1].Value, "<tr.*?</tr>", RegexOptions.Singleline).Select(line => Cells(line.Value)).ToArray();
            Assert.All(lines, line => Assert.Equal(3, line.Length));
            for (int column = 0; column < 3; column++)
                Assert.InRange(lines.Sum(line => Number(line[column])) - Number(group[column]), -.6m * lines.Length, .6m * lines.Length);
            groups++;
        }
        Assert.True(groups > 5, groups.ToString());
    }

    [Fact]
    public async Task ASourceOfAnUnratedStatGetsNoCombatScoreFromTheOtherSourcesOfItsGroup()
    {
        // Resting regeneration is the general one (rated) plus an own part that the combat score ignores.
        static int Title(string stat, string without) => CombatEffectCatalog.Default.SourceEffects.Where(source => source is { SourceKind: CombatSourceKind.TitleOwned, Channel: "Owned" }
            && source.Effects.Any(effect => effect.StatId == stat) && source.Effects.All(effect => effect.StatId != without)).Select(source => int.Parse(source.SourceId, CultureInfo.InvariantCulture)).First();
        int rated = Title("HPRegen", "RestHPRegen"), unrated = Title("RestHPRegen", "HPRegen");
        await using var fixture = new Fixture("en");
        var values = GodValues.ToDictionary(god => god.NativeId, god => god.Value);
        (values[194], values[195]) = (300, 200);
        var html = WebUtility.HtmlDecode(await fixture.Render(snapshot: DemoSnapshot(values) with
        { TitleOwnership = new(ImmutableHashSet.Create(rated, unrated), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") }, open: ["RestHPRegen"]));
        html = await fixture.Expand("RestHPRegen");
        var row = Row(html, "RestHPRegen");
        double Line(int id) => Share(row, "data-breakdown-source=\"" + id + "\"");
        var group = Share(row, "data-breakdown-increase=\"OwnedTitle\"");
        Assert.True(group > 0, row);
        Assert.Equal(0, Line(unrated));
        Assert.Equal(group, Line(rated));
    }

    [Fact]
    public async Task OnlyOpenedValuesAreBrokenDown()
    {
        await using var fixture = new Fixture("en");
        var snapshot = SourceSnapshot();
        var sources = CharacterStatSources.Create(snapshot, GearHistory.Equipped(snapshot), null, null, GenusInsightSnapshot.Empty);
        (string, object?)[] Overview(CharacterCombatSnapshot shown) => Fixture.Part<CombatStatOverviewView>(null, ("Snapshot", shown), ("Sources", sources));
        var view = await fixture.RenderPart<CombatStatOverviewView>(null, ("Snapshot", snapshot), ("Sources", sources));
        Assert.DoesNotContain("cw-stat-proof", await view.Html());
        var html = await view.Click("[data-display-stat='Attack'] summary");
        Assert.Single(Regex.Matches(html, "cw-stat-proof"));
        Assert.Contains("data-stat-breakdown=\"Attack\"", Row(html, "Attack"));
        // The same values again draw nothing, new values only the opened one.
        var drawn = await view.Renders<CombatStatOverviewView>();
        for (var i = 0; i < 5; i++) await view.Set(Overview(snapshot));
        Assert.Equal(drawn, await view.Renders<CombatStatOverviewView>());
        html = await view.Set(Overview(snapshot with { CurrentCombatScore = 2 }));
        Assert.Equal(drawn + 1, await view.Renders<CombatStatOverviewView>());
        Assert.Single(Regex.Matches(html, "cw-stat-proof"));
    }

    [Fact]
    public async Task AClickOpensAndClosesTheBreakdownOfAValue()
    {
        await using var fixture = new Fixture("en");
        static string[] Opened(string html) => Regex.Matches(html, "<details\\b[^>]*>").Where(row => Regex.IsMatch(row.Value, " open[ >=]"))
            .Select(row => Regex.Match(row.Value, "data-display-stat=\"([^\"]+)\"").Groups[1].Value).ToArray();
        Assert.Empty(Opened(await fixture.Render(snapshot: SourceSnapshot())));
        var html = await fixture.Open("Attack", "HPMax");
        Assert.Equal(["Attack", "HPMax"], Opened(html));
        Assert.Contains("cw-stat-proof", Row(html, "Attack"));
        html = await fixture.Open("Attack");
        Assert.Equal(["HPMax"], Opened(html));
        Assert.DoesNotContain("cw-stat-proof", Row(html, "Attack"));
        // Another tab in between keeps what is open.
        await fixture.Choose("gear");
        Assert.Equal(["HPMax"], Opened(await fixture.Choose("stat-overview")));
    }

    [Fact]
    public async Task GroupsOfABreakdownStartClosedAndOpenOnTheirOwn()
    {
        await using var fixture = new Fixture("en");
        static string[] Folds(string html, bool open) => Regex.Matches(html, "data-fold=\"([^\"]+)\" aria-expanded=\"" + (open ? "true" : "false") + "\"").Select(fold => fold.Groups[1].Value).ToArray();
        var html = await fixture.Render(snapshot: SourceSnapshot(), open: ["Attack"]);
        // Closed groups keep their own numbers but list no sources.
        Assert.DoesNotContain("data-breakdown-source", html); Assert.Empty(Folds(html, true));
        Assert.Matches("data-breakdown-origin=\"Gear\".*?<td>\\+[0-9]", Row(html, "Attack"));
        var gear = Folds(html, false).Where(key => key.EndsWith("/Gear", StringComparison.Ordinal)).ToArray();
        Assert.True(gear.Length > 1, string.Join(' ', gear));

        html = await fixture.Page.Click($"[data-fold='{gear[0]}']");
        Assert.Equal([gear[0]], Folds(html, true)); Assert.Contains("data-breakdown-source", html);
        // The whole line opens and closes as well; the name only opens its tab.
        var line = "[data-breakdown-origin='Gear']";
        Assert.Empty(Folds(await fixture.Page.ClickFirst(line), true));
        Assert.Equal([gear[0]], Folds(await fixture.Page.ClickFirst(line), true));
        // Another tab in between and closing the value keep what is open.
        await fixture.Page.ClickFirst(line + " [data-source-link='gear']");
        Assert.Equal("gear", fixture.ChangedSections[^1]);
        Assert.Equal([gear[0]], Folds(await fixture.Choose("stat-overview"), true));
        await fixture.Open("Attack");
        Assert.Equal([gear[0]], Folds(await fixture.Open("Attack"), true));
        Assert.Empty(Folds(await fixture.Page.Click($"[data-fold='{gear[0]}']"), true));
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task CalculationsAreShownInWordsInsteadOfInternalNumbers(string language)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render(snapshot: DemoSnapshot(omitsZeroKeys: true), open: AllValues);
        Assert.DoesNotContain("raw[", html); Assert.DoesNotContain("10000", html); Assert.DoesNotContain("roundEven", html);
        var shown = RowIds(html).Distinct().Select(id => (Id: id, Text: Regex.Match(Row(html, id), "data-stat-calculation[^>]*>([^<]*)<").Groups[1].Value)).Where(row => row.Text != "").ToDictionary(row => row.Id, row => row.Text);
        foreach (var id in new[] { "Attack", "Defense", "Cooldown", "CombatHPRegen", "RestMPRegen" }) Assert.Contains(id, shown.Keys);
        Assert.Contains("+ 25 % = 375", shown["Attack"]); Assert.Contains("÷ 2", shown["Attack"]);
        // Every part has a real name, not the internal one.
        Assert.All(shown, row => Assert.DoesNotMatch("[a-z][A-Z]", row.Value));
    }

    [Fact]
    public void ACalculationNamesTheRoundingAndIsLeftOutWithoutOne()
    {
        var previous = UiText.Language;
        try
        {
            UiText.Language = "en";
            CharacterDisplayStatRow Row(decimal value, decimal exact, params CharacterDisplayStatDependency[] inputs) => new() { Id = "Defense", Value = value, UnroundedValue = exact, Inputs = inputs };
            var defense = new CharacterDisplayStatDependency(52, 1001, 1);
            var ratio = new CharacterDisplayStatDependency(426, 1250, 1, CharacterDisplayInputRole.IncreaseBasisPoints);
            var name = CombatEffectCatalog.Default.StatLabel("Defense", "en");
            Assert.Equal(name + " + 12.5 % = 1,126.125, rounded down to 1,126", CharacterStatCalculation.Text(Row(1126, 1126.125m, defense, ratio)));
            Assert.Equal(name + " + 12.5 % = 1,126.125, rounded up to 1,127", CharacterStatCalculation.Text(Row(1127, 1126.125m, defense, ratio)));
            Assert.Null(CharacterStatCalculation.Text(Row(1001, 1001, defense)));
            Assert.Null(CharacterStatCalculation.Text(Row(1001, 1001, defense, new CharacterDisplayStatDependency(65000, 1, 1))));
            Assert.Null(CharacterStatCalculation.Text(Row(1001, 1001, defense, new CharacterDisplayStatDependency(307, null, 1))));
        }
        finally { UiText.Language = previous; }
    }

    [Fact]
    public void EverySourceExceptLevelAndFixedValuesHasAnExistingTab()
    {
        foreach (var kind in Enum.GetValues<CharacterStatSourceKind>())
        {
            var section = CombatWorkspaceCatalog.SectionOf(kind);
            if (kind is CharacterStatSourceKind.Level or CharacterStatSourceKind.Base) Assert.Null(section);
            else Assert.Contains(CombatWorkspaceCatalog.Sections, item => item.Id == section);
        }
        Assert.Null(CombatWorkspaceCatalog.SectionOf(null));
    }

    [Fact]
    public async Task ShownSourcesLinkToTheirTabAndOpenTheClickedTitleOrBoard()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render(snapshot: TitledSnapshot(), faction: Factions.Asmodian, open: AllValues);
        await fixture.Show(ScoredPets());
        await fixture.Show(ScoredPantheon());
        var html = await fixture.Expand("Attack", "HPMax", "Might");
        Assert.Matches("data-breakdown-origin=\"Pets\"[^>]*><th[^>]*>(<button[^>]*data-fold[^>]*></button>)?<button[^>]*data-source-link=\"pets\"", Row(html, "HPMax"));
        // Sources without an own tab, such as the level, are plain text.
        Assert.Contains("data-breakdown-origin=\"Level\"", html);
        Assert.DoesNotMatch("data-(breakdown-origin|breakdown-increase|attribute-source)=\"(other|Level|Base|base)\"[^>]*><th[^>]*>\\s*<button", html);

        await fixture.Page.ClickFirst("[data-source-link='pets']");
        Assert.Equal("pets", fixture.ChangedSections[^1]);
        await fixture.Choose("stat-overview");
        var title = FirstLink(html, "titles");
        html = await fixture.Page.ClickFirst($"[data-source-link='titles'][data-source-id='{title}']");
        Assert.Equal("titles", fixture.ChangedSections[^1]);
        Assert.Equal([title], SelectedTitles(html));
        html = await fixture.Choose("stat-overview");
        var board = FirstLink(html, "daevanion");
        html = await fixture.Page.ClickFirst($"[data-source-link='daevanion'][data-source-id='{board}']");
        Assert.Equal("daevanion", fixture.ChangedSections[^1]);
        Assert.Contains($"data-board-viewer=\"{board}\"", html);
        // The tab bar still opens the planner, not the board of an earlier click.
        await fixture.Choose("stat-overview");
        html = await fixture.Choose("daevanion");
        Assert.Contains("data-daevanion-boards", html); Assert.DoesNotContain("data-board-viewer", html);
        // A source opens the God Stat it was named for, the tab bar none.
        await fixture.Choose("stat-overview");
        html = await fixture.Page.Click("[data-attribute-breakdown='Time'] [data-source-link='pantheon']");
        Assert.Equal("pantheon", fixture.ChangedSections[^1]);
        Assert.Contains("data-pantheon-decor=", html); Assert.Contains("data-pantheon-stat-effects=\"Time\"", html);
        await fixture.Choose("stat-overview");
        Assert.DoesNotContain("data-pantheon-stat-effects", await fixture.Choose("pantheon"));
    }

    private static CharacterCombatSnapshot TitledSnapshot() => SourceSnapshot() with { Titles = CollectionSnapshot().Titles, TitleOwnership = CollectionSnapshot().TitleOwnership };
    private static string FirstLink(string html, string section) =>
        Regex.Match(html, "data-source-link=\"" + section + "\" data-source-id=\"(\\d+)\"") is { Success: true } link ? link.Groups[1].Value : throw new InvalidOperationException("No source links to " + section);
    private static string[] SelectedTitles(string html) => Regex.Matches(html, "<article class=\"ct-title-card[^\"]* selected\"[^>]*data-title-id=\"(\\d+)\"").Select(card => card.Groups[1].Value).ToArray();

    [Fact]
    public async Task EveryPlainValueNamesItsSourcesOrSaysThatNoneIsKnown()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render(snapshot: SourceSnapshot(), open: AllValues);
        await fixture.Show(ScoredPets());
        var html = WebUtility.HtmlDecode(await fixture.Markup());
        Assert.Contains("data-breakdown-origin=\"Pets\"", Row(html, "HPMax"));
        Assert.All(RowIds(html).Select(id => Row(html, id)).Where(row => Regex.IsMatch(row, "data-display-value=\"-?[0-9.]*[1-9][0-9.]*\"")),
            row => Assert.Matches("data-stat-breakdown|data-attribute-breakdown|data-breakdown-unknown", row));
    }

    [Fact]
    public async Task ASingleBoardShowsTheCombatScoreInItsLegendOnlyWithScores()
    {
        await using var fixture = new Fixture("de");
        fixture.Arcana.Select("Cleric", null);
        await fixture.Render("daevanion", SourceSnapshot());
        var plain = await fixture.OpenBoard(SourceSnapshot(), "nezekan");
        Assert.DoesNotContain("data-score-tag", plain); Assert.DoesNotContain("data-legend-rate", plain);
        var html = await fixture.OpenBoard(SourceSnapshot(), "nezekan", SourceScores());
        Assert.Contains("data-score-tag", html);
        Assert.Matches("[0-9] CP", html);
        Assert.Equal(Regex.Matches(html, "data-legend=\"").Count, Regex.Matches(html, "data-legend-rate").Count);
    }

    [Fact]
    public async Task EveryNodeCardNamesItsCostAndTheScorePerPoint()
    {
        await using var fixture = new Fixture("de");
        fixture.Arcana.Select("Cleric", null);
        await fixture.Render("daevanion", SourceSnapshot());
        var html = await fixture.Markup();
        string Card(string id) => Regex.Match(html, "<article[^>]*" + id + ".*?</article>", RegexOptions.Singleline).Value;
        string Rate(string card, string cost) => Regex.Match(card, "data-node-rate=\"" + cost + "\".*?<strong>([^<]*)</strong>", RegexOptions.Singleline).Groups[1].Value;
        double Score(string card) => double.Parse(Regex.Match(card, "data-score-tag=\"(-?[0-9]+)\"").Groups[1].Value);
        // A normal node costs one point, an orange one four, an active skill three and a passive one two.
        var critical = Card("data-board-stat=\"Critical\"");
        Assert.EndsWith(Score(critical) + " CP", Rate(critical, "1"));
        foreach (var (card, cost) in new[] { (Card("data-board-stat=\"CombatSpeed\""), 4), (Card("data-board-skill=\"17060000\""), 3), (Card("data-board-skill=\"17730000\""), 2) })
        {
            var rate = double.Parse(Rate(card, cost.ToString()).Replace("≈ ", "").Replace(" CP", ""), System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
            Assert.InRange(rate * cost, Score(card) - 0.75, Score(card) + 0.75);
        }
    }

    [Theory]
    [InlineData(450, 0, 4, "112,5 CP")]
    [InlineData(100, 0, 2, "50 CP")]
    [InlineData(17.4, 0, 1, "17 CP")]
    [InlineData(-9, 0, 2, "−4,5 CP")]
    [InlineData(16, 8, 3, "≈ 5,3 CP")]
    [InlineData(-2, 8, 3, "≈ 0 CP")]
    [InlineData(100, 0, 0, "—")]
    public void TheScorePerPointDividesTheExactShare(double value, double deviation, int cost, string text)
    {
        var before = UiText.Language;
        try
        {
            UiText.Language = "de";
            Assert.Equal(text, CombatScoreShareText.PerPoint(new(value, deviation), cost));
            Assert.Equal("—", CombatScoreShareText.PerPoint(null, 2));
        }
        finally { UiText.Language = before; }
    }

    [Fact]
    public void UnassignedPercentagesSuchAsBuffsDoNotCountOnceEverySourceIsKnown()
    {
        const ushort amplify = 425;
        var stat = CombatScoreFormula.Default.NameOf(amplify)!;
        var start = DemoSnapshot().NativeStats.Value![amplify];
        var plain = WithStats();
        var buffed = WithStats((amplify, start + 1000));
        Assert.Equal(KnownScores(plain).Counted[stat], KnownScores(buffed).Counted[stat]);
        // As soon as one possible source was not read, the same part may belong to it and the transmitted value stays.
        var genus = Soulcrest.Core.GenusInsight.GenusInsightCatalog.Default.FindStat(stat) is not null;
        Assert.Equal(genus ? start + 1000 : KnownScores(plain).Counted[stat], KnownScores(buffed, sources => sources with { Genus = GenusInsightSnapshot.Empty }).Counted[stat]);
        foreach (var open in new[]
        {
            buffed with { Titles = NetworkCombatDomain<CharacterTitleState>.Unknown }, buffed with { EquippedWing = NetworkCombatDomain<CharacterWingEquipment>.Unknown },
            buffed with { TitleOwnership = NetworkCombatDomain<ImmutableHashSet<int>>.Unknown }, buffed with { WingOwnership = NetworkCombatDomain<CharacterWingOwnership>.Unknown }
        })
        {
            var scores = KnownScores(open);
            Assert.Equal(start + 1000, scores.Counted[stat]);
        }
    }

    [Fact]
    public void AMissingGenusPetOrPantheonSourceKeepsExactlyTheStatsItCanGive()
    {
        var genus = Soulcrest.Core.GenusInsight.GenusInsightCatalog.Default.Stats.Keys.First(id => CombatScoreFormula.Default.Uses(id));
        var known = KnownSources(WithStats());
        Assert.True(known.AreSourcesKnown(genus));
        Assert.False((known with { Genus = GenusInsightSnapshot.Empty }).AreSourcesKnown(genus));
        Assert.True((known with { Genus = GenusInsightSnapshot.Empty }).AreSourcesKnown("HpPotionRate"));
        Assert.True(known.AreSourcesKnown("HPMax"));
        Assert.False((known with { Pets = CombatPetsSnapshot.Empty }).AreSourcesKnown("HPMax"));
        Assert.True(known.AreSourcesKnown("Time"));
        Assert.False((known with { Pantheon = PantheonSnapshot.Empty }).AreSourcesKnown("Time"));
    }

    [Fact]
    public void ABoardTheGameDidNotListIsOnlyKnownWhenItsPointsAreAccountedFor()
    {
        NetworkCombatDomain<T> Partial<T>(T value) where T : class => new(value, NetworkCombatSourceStatus.Partial, true, At, 1, "fixture");
        var all = WithStats();
        var boards = DaevanionPoints.BoardsOf("Cleric", 1);
        var stat = DaevanionCatalog.Default.Boards.Single(board => board.Id == boards[0]).Nodes.SelectMany(node => node.Effects).First(effect => effect.Kind == DaevanionEffectKind.StatBonus).StatId!;
        var listed = all.ActivatedBoards.Value!.Boards.Remove(boards[0]);
        var partial = all with { ActivatedBoards = Partial(new CharacterDaevanionState(listed)) };
        Assert.True(KnownSources(all).AreSourcesKnown(stat));
        Assert.False(KnownSources(partial).AreSourcesKnown(stat));
        CharacterDaevanionPointState Points(ushort used) => new(ImmutableDictionary<byte, ushort>.Empty.Add(1, used), ImmutableDictionary<byte, ushort>.Empty);
        Assert.False(KnownSources(partial with { NativePoints = Partial(Points(5)) }).AreSourcesKnown(stat));
        Assert.True(KnownSources(partial with { NativePoints = Partial(Points(0)) }).AreSourcesKnown(stat));
    }

    private static CharacterStatSources KnownSources(CharacterCombatSnapshot own) =>
        CharacterStatSources.Create(own, GearHistory.Equipped(own), null, null, new GenusInsightSnapshot { AppliedEffectsStatus = CombatKnowledgeStatus.Complete })
            with { Pets = ScoredPets(), Pantheon = new PantheonSnapshot { AreEffectsKnown = true } };
    private static CharacterStatScores KnownScores(CharacterCombatSnapshot own, Func<CharacterStatSources, CharacterStatSources>? change = null) =>
        CharacterStatScores.Create(own, change is null ? KnownSources(own) : change(KnownSources(own)))!;

    /// <summary>The demo character with changed transmitted values and every worn source read, but empty.</summary>
    private static CharacterCombatSnapshot WithStats(params (ushort Id, int Raw)[] changes)
    {
        NetworkCombatDomain<T> Known<T>(T value) where T : class => new(value, NetworkCombatSourceStatus.Complete, true, At, 1, "fixture");
        var snapshot = DemoSnapshot();
        var raw = changes.Aggregate(snapshot.NativeStats.Value!, (values, change) => values.SetItem(change.Id, change.Raw));
        return snapshot with
        {
            NativeStats = snapshot.NativeStats with { Value = raw },
            DisplayStats = CharacterDisplayStatProjection.Evaluate(new()
            {
                ClientBuild = 26262663, ClassId = "Cleric", Generation = 7,
                NativeStats = new(raw, CombatKnowledgeStatus.Complete, true, 7, At, "own-full-stat-list")
            }),
            Titles = Known(new CharacterTitleState([], ImmutableDictionary<byte, int>.Empty)),
            EquippedWing = Known(new CharacterWingEquipment(0, 0, null)),
            TitleOwnership = Known(ImmutableHashSet<int>.Empty), WingOwnership = Known(new CharacterWingOwnership(ImmutableDictionary<int, byte>.Empty)),
            ActivatedBoards = Known(new CharacterDaevanionState(Enumerable.Range(1, 4).SelectMany(type => DaevanionPoints.BoardsOf("Cleric", (byte)type))
                .ToImmutableDictionary(board => board, _ => ImmutableHashSet<int>.Empty)))
        };
    }

    private static ushort NativeId(string stat) => (ushort)Enumerable.Range(1, 1000).First(id => CombatScoreFormula.Default.NameOf((ushort)id) == stat);

    [Fact]
    public void APercentageWithoutAnySourceDoesNotCountOnceAllWornSourcesAreKnown()
    {
        var potion = NativeId("HpPotionRate");
        var known = WithStats((potion, 1000));
        Assert.Equal(0, SourceScores(known).Counted["HpPotionRate"]);
        // Titles that were not read may be the source, so nothing is claimed about the value.
        Assert.Equal(1000, SourceScores(known with { Titles = NetworkCombatDomain<CharacterTitleState>.Unknown }).Counted["HpPotionRate"]);
        Assert.Equal(1000, SourceScores(known with { IsFresh = false }).Counted["HpPotionRate"]);
    }

    [Fact]
    public void AStaminaPassiveIsTakenOffInTheTransmittedUnit()
    {
        const int skill = 14730000;
        var snapshot = WithStats((NativeId("SPMax"), 13000)) with
        {
            Skills = ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(skill, new(skill, 2, 2, null)), SkillStatus = NetworkCombatSourceStatus.Complete
        };
        var points = CombatEffectCatalog.Default.PassiveEffects.First(rule => rule.SkillId == skill && rule.StatId == "SPMax").ValueAt(2)!.Value;
        Assert.Equal(30, points);
        Assert.Equal(13000 - 3000, SourceScores(snapshot).Counted["SPMax"]);
    }

    [Fact]
    public async Task NothingMissingIsZeroInsteadOfUnknown()
    {
        var scores = SourceScores();
        Assert.Equal(new CombatScoreShare(0, 0), scores.Adding(Array.Empty<CombatTitleDisplayEffect>()));
        Assert.Equal(new CombatScoreShare(0, 0), scores.Removing([("HPMax", 0m)]));
        Assert.Null(scores.Adding([("SPRegen", 10m)]));
        Assert.Null(scores.Stone(new(1, 128, 2)));

        await using var fixture = new Fixture("de");
        await fixture.Render("pets", SourceSnapshot(), Factions.Asmodian);
        var pets = ScoredPets();
        var html = await fixture.Show(pets with { MissingEffects = [.. pets.MissingEffects.Select(effect => effect with { Value = 0, KnownSubtotal = 0 })] });
        Assert.Matches("data-score-summary-item=\"missing\" data-score-summary-value=\"0\".*?title=\"Ändert den Combat Score zurzeit nicht\"[^>]*>0 CP", html.ReplaceLineEndings(" "));
        html = await fixture.Show(CombatPetsSnapshot.Empty);
        Assert.Contains("data-score-summary-item=\"missing\" data-score-summary-value=\"\"", html);
    }

    [Fact]
    public async Task ScoresFollowChangedPetsPantheonAndArcana()
    {
        await using var fixture = new Fixture("en");
        // The saved cards only count while the worn ones are unknown.
        var html = await fixture.Render(snapshot: DemoSnapshot() with { Equipment = NetworkCombatDomain<CharacterEquipmentState>.Unknown }, faction: Factions.Asmodian, open: AllValues);
        foreach (var kind in new[] { "Pets", "Pantheon", "Arcana" }) Assert.DoesNotContain($"=\"{kind}\"", html);
        html = await fixture.Show(ScoredPets());
        Assert.Contains("data-breakdown-origin=\"Pets\"", Row(html, "HPMax")); Assert.DoesNotContain("data-attribute-source=\"Pantheon\"", html);
        html = await fixture.Show(ScoredPantheon());
        Assert.Contains("data-attribute-source=\"Pantheon\"", html); Assert.DoesNotContain("data-attribute-source=\"Arcana\"", html);
        var card = Enum.GetValues<ArcanaCard>()[0];
        fixture.WornSets = new() { [card] = ArcanaSet.For(card)[0].Id };
        Assert.Contains("data-attribute-source=\"Arcana\"", await fixture.SetFaction(Factions.Elyos));

        // The scores of the other tabs follow new values of the character as well.
        var before = Total(await fixture.Choose("pets"), "owned");
        var stats = DemoSnapshot().NativeStats;
        fixture.Source.CombatSnapshot = fixture.Source.CombatSnapshot with { Sequence = 100, Stats = stats with { Value = stats.Value!.SetItem(317, 900) } };
        fixture.Source.Raise();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (Total(await fixture.Html(), "owned") <= before) await Task.Delay(20, timeout.Token);
    }

    [Fact]
    public async Task TheStatOverviewCalculatesOnlyAgainForNewValues()
    {
        await using var fixture = new Fixture("en");
        var snapshot = SourceSnapshot(); var sources = CharacterStatSources.Create(snapshot, GearHistory.Equipped(snapshot), null, null, GenusInsightSnapshot.Empty);
        var view = await fixture.RenderPart<CombatStatOverviewView>(null, ("Snapshot", snapshot), ("Sources", sources));
        async Task<int> Draws(CharacterCombatSnapshot shown, CharacterStatSources from)
        {
            var before = await view.Renders<CombatStatOverviewView>();
            await view.Set(Fixture.Part<CombatStatOverviewView>(null, ("Snapshot", shown), ("Sources", from)));
            return await view.Renders<CombatStatOverviewView>() - before;
        }
        for (var i = 0; i < 5; i++) Assert.Equal(0, await Draws(snapshot, sources));
        sources = sources with { Pets = ScoredPets() };
        Assert.Equal(1, await Draws(snapshot, sources));
        snapshot = snapshot with { CurrentCombatScore = 1 };
        Assert.Equal(1, await Draws(snapshot, sources));
        UiText.Language = "de";
        Assert.Equal(1, await Draws(snapshot, sources));
        Assert.Equal(0, await Draws(snapshot, sources));
    }

    [Fact]
    public async Task RenderingThePageAgainKeepsTheStatSources()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render(snapshot: SourceSnapshot(), faction: Factions.Elyos);
        var (page, overview) = (await fixture.Page.Renders<CombatScoreWorkspaceView>(), await fixture.Page.Renders<CombatStatOverviewView>());
        await fixture.SetFaction(Factions.Asmodian);
        Assert.Equal(page + 1, await fixture.Page.Renders<CombatScoreWorkspaceView>());
        Assert.Equal(overview, await fixture.Page.Renders<CombatStatOverviewView>());
        await fixture.Show(ScoredPets());
        Assert.Equal(overview + 1, await fixture.Page.Renders<CombatStatOverviewView>());
    }

    [Fact]
    public async Task CharacterChangesDoNotPileUpWhileThePageIsBusy()
    {
        await using var fixture = new Fixture("en");
        fixture.Publish(1200, 1);
        await fixture.Render();
        var before = await fixture.Page.Renders<CombatScoreWorkspaceView>();
        using var busy = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var blocked = Task.Run(() => fixture.Page.Run(() => { busy.Set(); release.Wait(TimeSpan.FromSeconds(30)); }));
        Assert.True(busy.Wait(TimeSpan.FromSeconds(30)));
        for (var i = 1; i <= 50; i++) fixture.Publish(1300 + i, 1 + i, level: 100 + i);
        release.Set();
        await blocked;
        await fixture.Page.Until("Level 150<");
        // One waiting refresh, plus one for a projection that finishes later.
        Assert.InRange(await fixture.Page.Renders<CombatScoreWorkspaceView>() - before, 1, 3);
    }

    [Fact]
    public async Task EverySourceSharesOneWaitingUpdateAndTheOverviewRests()
    {
        await using var fixture = new Fixture("en", withAllSources: true);
        fixture.Publish(1200, 1);
        await fixture.Render();
        fixture.Publish(1201, 2, level: 2);
        await fixture.Page.Until("Level 2<");
        var before = await fixture.Page.Renders<CombatScoreWorkspaceView>();
        var pet = fixture.PetProgress!.VerifiedPets.First(row => row.Genus == "cogni");
        var watch = System.Diagnostics.Stopwatch.StartNew(); var round = 2;
        while (await StillWatching(fixture, watch, before))
        {
            // Character, Genus Insight and Pantheon follow the network source; favorites and pets are changed by the user.
            round++;
            fixture.Publish(1200 + round, round, level: round);
            fixture.GenusFavorites!.Toggle(new("cogni", 1, "FixingDamage"));
            fixture.PetProgress.SetLevel(pet.Id, round % 2 + 1, 0);
            await Task.Delay(5);
        }
        Assert.True(round > 12, $"Only {round} rounds.");
        // Without the shared rest this loop renders hundreds of times.
        await AssertRested(fixture, watch, before);
        await fixture.Page.Until($"Level {round}<");
    }

    /// <summary>At least 1.2 seconds. A busy build machine may need longer until the first waiting update is drawn.</summary>
    private static async Task<bool> StillWatching(Fixture fixture, System.Diagnostics.Stopwatch watch, int before) =>
        watch.ElapsedMilliseconds < 1200
        || watch.ElapsedMilliseconds < 30_000 && await fixture.Page.Renders<CombatScoreWorkspaceView>() == before;

    /// <summary>Two drawings per half second at most, so 6 in the usual 1.2 seconds.</summary>
    private static async Task AssertRested(Fixture fixture, System.Diagnostics.Stopwatch watch, int before)
    {
        var drawn = await fixture.Page.Renders<CombatScoreWorkspaceView>() - before;
        Assert.InRange(drawn, 1, 2 * ((int)(watch.ElapsedMilliseconds / 500) + 1));
    }

    [Fact]
    public async Task OnlyARealChangeMakesTheOverviewCalculateAgain()
    {
        await using var fixture = new Fixture("en", withPetProgress: true);
        fixture.Publish(1200, 1);
        await fixture.Render();
        var (page, overview) = (await fixture.Page.Renders<CombatScoreWorkspaceView>(), await fixture.Page.Renders<CombatStatOverviewView>());
        // Combat: new messages, new snapshot objects, same values.
        for (var sequence = 2; sequence < 5; sequence++)
        {
            fixture.Publish(1200, sequence);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (await fixture.Page.Renders<CombatScoreWorkspaceView>() == page) await Task.Delay(20, timeout.Token);
            page = await fixture.Page.Renders<CombatScoreWorkspaceView>();
        }
        Assert.Equal(overview, await fixture.Page.Renders<CombatStatOverviewView>());
        fixture.Publish(1300, 5);
        await fixture.Page.Until("data-display-value=\"1430\"");
        Assert.Equal(overview + 1, await fixture.Page.Renders<CombatStatOverviewView>());
        // World entry (login, teleport, dungeon): the complete list replaces every value, also stats that are gone.
        var at = At.AddMinutes(5);
        fixture.Source.CombatSnapshot = fixture.Source.CombatSnapshot with { Sequence = 6, Stats = new(ImmutableDictionary<ushort, int>.Empty.Add(196, 2000),
            NetworkCombatSourceStatus.Complete, true, at, 6, "own-full-stat-list") };
        fixture.Source.Raise();
        var html = await fixture.Page.Until("<span>" + UiText.F("Stand: {0}", at.ToLocalTime().ToString("g", CombatScoreShareText.Culture)) + "</span>");
        Assert.DoesNotContain("data-display-value=\"1430\"", html);
        Assert.Contains("data-display-value=\"\"", Row(html, "HPMax"));
    }

    [Fact]
    public void EveryShownFactCountsAsAChange()
    {
        NetworkCombatDomain<T> Known<T>(T value) where T : class => new(value, NetworkCombatSourceStatus.Complete, true, At, 1, "fixture");
        var before = SourceSnapshot() with { Titles = Known(new CharacterTitleState([1, 2], ImmutableDictionary<byte, int>.Empty.Add(1, 1))),
            TitleOwnership = Known(ImmutableHashSet.Create(1, 2)), WingOwnership = Known(new CharacterWingOwnership(ImmutableDictionary<int, byte>.Empty.Add(1, 0))), EquippedWing = Known(new CharacterWingEquipment(1, 0, null)) };
        var gear = before.Equipment.Value!.Items;
        // Equal content in new objects, later times and running effects are no change.
        Assert.True(CharacterStatChange.Same(before, before with
        {
            Sequence = before.Sequence + 9, ObservedAt = At.AddMinutes(3), Abnormals = NetworkCombatDomain<CharacterAbnormalState>.Unknown,
            NativeStats = before.NativeStats with { Value = before.NativeStats.Value!.ToDictionary().ToImmutableDictionary(), Sequence = 99, ObservedAt = At.AddMinutes(3) },
            Equipment = Known(new CharacterEquipmentState([.. gear])), TitleOwnership = Known(ImmutableHashSet.Create(2, 1)),
            Titles = Known(new CharacterTitleState([2, 1], ImmutableDictionary<byte, int>.Empty.Add(1, 1))), Skills = before.Skills.ToDictionary().ToImmutableDictionary()
        }));
        var (stat, value) = before.NativeStats.Value!.First();
        var skill = before.Skills.Values.First();
        CharacterCombatSnapshot[] changed =
        [
            before with { CharacterLevel = (before.CharacterLevel ?? 1) + 1 }, before with { ClassId = "Templar" }, before with { ProfileId = "other" },
            before with { IsFresh = !before.IsFresh }, before with { CurrentCombatScore = 1 },
            before with { NativeStats = before.NativeStats with { Value = before.NativeStats.Value!.SetItem(stat, value + 1) } },
            before with { NativeStats = before.NativeStats with { Status = NetworkCombatSourceStatus.Stale } },
            before with { HpMaximum = Known(new NetworkCharacterResourceMaximum(1)) }, before with { MpMaximum = Known(new NetworkCharacterResourceMaximum(1)) },
            before with { Equipment = Known(new CharacterEquipmentState(gear.RemoveAt(0))) },
            before with { Equipment = Known(new CharacterEquipmentState(gear.SetItem(0, gear[0] with { Detail = gear[0].Detail with { EnchantLevel = 99 } }))) },
            before with { Skills = before.Skills.SetItem(skill.SkillId, skill with { TotalLevel = skill.TotalLevel + 1 }) }, before with { SkillStatus = NetworkCombatSourceStatus.Stale },
            before with { Titles = Known(before.Titles.Value! with { EquippedByCategory = ImmutableDictionary<byte, int>.Empty.Add(1, 2) }) },
            before with { TitleOwnership = Known(ImmutableHashSet.Create(1, 2, 3)) },
            before with { WingOwnership = Known(new CharacterWingOwnership(ImmutableDictionary<int, byte>.Empty.Add(1, 0).Add(2, 0))) },
            before with { EquippedWing = Known(new CharacterWingEquipment(2, 0, null)) },
            before with { ActivatedBoards = Known(new CharacterDaevanionState(before.ActivatedBoards.Value!.Boards.SetItem(71, [710113]))) }
        ];
        Assert.All(changed, snapshot => Assert.False(CharacterStatChange.Same(before, snapshot)));
    }

    [Fact]
    public void TheLookupsFindTheSameTitlesWingsAndNodesAsTheCatalogs()
    {
        NetworkCombatDomain<T> Known<T>(T value) where T : class => new(value, NetworkCombatSourceStatus.Complete, true, At, 1, "fixture");
        var (catalog, wings) = (CombatEffectCatalog.Default, CombatWingDisplayCatalog.Default);
        var titles = CombatTitleDisplayCatalog.Default.Titles.Keys.ToArray();
        var boards = DaevanionCatalog.Default.Boards.Where(board => board.ClassId == "Cleric").ToArray();
        var snapshot = SourceSnapshot() with { ActivatedBoards = Known(new CharacterDaevanionState(boards.ToImmutableDictionary(board => board.Id, board => board.Nodes.Select(node => node.Id).ToImmutableHashSet()))) };
        var sources = CharacterStatSources.Create(snapshot, [], null, null, GenusInsightSnapshot.Empty) with { OwnedTitles = titles, OwnedWings = wings.Entries.Keys.ToArray() };
        decimal TitleSum(int id, string stat) => catalog.GetSource(CombatSourceKind.TitleOwned, id.ToString(CultureInfo.InvariantCulture), "Owned")?.Effects.Where(effect => effect.StatId == stat).Sum(effect => effect.Value) ?? 0;
        var found = new HashSet<CharacterStatSourceKind>();
        foreach (var stat in catalog.SourceEffects.SelectMany(source => source.Effects).Select(effect => effect.StatId).Where(stat => stat != "MPUseIncrease").Distinct())
        {
            var actual = sources.For(stat, 0).ToLookup(source => source.Kind);
            Assert.Equal(titles.Select(id => (id, TitleSum(id, stat))).Where(row => row.Item2 != 0).Order(), actual[CharacterStatSourceKind.OwnedTitle].Select(source => (source.Id!.Value, source.Percent)).Order());
            Assert.Equal(wings.Entries.Select(wing => (wing.Key, (wing.Value.OwnedEffects ?? []).Where(effect => effect.StatId == stat).Sum(effect => effect.Value ?? 0))).Where(row => row.Item2 != 0).Order(),
                actual[CharacterStatSourceKind.OwnedWing].Select(source => (source.Id!.Value, source.Percent)).Order());
            Assert.Equal(boards.Select(board => (board.Id, board.Nodes.SelectMany(node => node.Effects).Where(effect => effect.Kind == DaevanionEffectKind.StatBonus && CharacterStatSources.NodeStat(effect.StatId) == stat)
                .Sum(effect => decimal.Parse(effect.Amount, CultureInfo.InvariantCulture)))).Where(row => row.Item2 != 0).Order(), actual[CharacterStatSourceKind.Daevanion].Select(source => (source.Id!.Value, source.Percent)).Order());
            found.UnionWith(actual.Select(group => group.Key));
        }
        Assert.Superset(new HashSet<CharacterStatSourceKind> { CharacterStatSourceKind.OwnedTitle, CharacterStatSourceKind.OwnedWing, CharacterStatSourceKind.Daevanion }, found);
    }

    [Fact]
    public async Task ATitleGroupDoesNotReopenAnEarlierTitle()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render(snapshot: TitledSnapshot(), faction: Factions.Asmodian, open: AllValues);
        var html = await fixture.Expand("Attack", "HPMax");
        Assert.Single(SelectedTitles(await fixture.Page.ClickFirst($"[data-source-link='titles'][data-source-id='{FirstLink(html, "titles")}']")));
        await fixture.Choose("stat-overview");
        html = await fixture.Page.ClickFirst("[data-breakdown-increase='OwnedTitle'] [data-source-link='titles']");
        Assert.Equal("titles", fixture.ChangedSections[^1]);
        Assert.Contains("ct-title-card", html); Assert.Empty(SelectedTitles(html));
    }

    [Fact]
    public void SeventhBoardAndPassiveSkillsCountOnlyWhenTheyAreKnown()
    {
        var board = MarchutanBoard.For(DaevanionCatalog.Default.GetBoard("Cleric", "nezekan")!);
        var node = board.Nodes.First(n => n.Effects.Any(effect => effect.StatId == "Endurance"));
        var amount = decimal.Parse(node.Effects.First(effect => effect.StatId == "Endurance").Amount, CultureInfo.InvariantCulture);
        var passive = CombatEffectCatalog.Default.PassiveEffects.First(rule => rule.SkillId == 17780000 && rule.StatId == "AmplifyCriticalDamage");
        var known = DemoSnapshot() with
        {
            ActivatedBoards = new(new(ImmutableDictionary<int, ImmutableHashSet<int>>.Empty.Add(board.Id, [node.Id])),
                NetworkCombatSourceStatus.Partial, true, At, 1, "fixture"),
            Skills = ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(17780000, new(17780000, 21, 21, null)), SkillStatus = NetworkCombatSourceStatus.Complete
        };
        CharacterStatSource[] For(CharacterCombatSnapshot snapshot, string stat, ushort native) =>
            [.. CharacterStatSources.Create(snapshot, [], null, null, GenusInsightSnapshot.Empty).For(stat, native)];

        Assert.Equal([new(CharacterStatSourceKind.Daevanion, board.Id, amount)], For(known, "IronWall", 0));
        Assert.Equal([new(CharacterStatSourceKind.PassiveSkill, 17780000, passive.ValueAt(21)!.Value)], For(known, "AmplifyCriticalDamage", 44));
        Assert.Equal([new(CharacterStatSourceKind.PassiveSkill, 17780000, 100)], For(known, "Accuracy", 11));
        Assert.Empty(For(known with { SkillStatus = NetworkCombatSourceStatus.Unknown }, "AmplifyCriticalDamage", 44));
        Assert.Empty(For(known with { ActivatedBoards = known.ActivatedBoards with { IsFresh = false } }, "IronWall", 0));
    }

    /// <summary>Conditional in the client data, but own recordings of two levels differ by exactly this passive.</summary>
    [Fact]
    public void TheElementalistPassiveThatIsAlwaysActiveIsNotCounted()
    {
        var known = DemoSnapshot() with
        {
            Skills = ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(16710000, new(16710000, 17, 17, null)), SkillStatus = NetworkCombatSourceStatus.Complete
        };
        var sources = CharacterStatSources.Create(known, [], null, null, GenusInsightSnapshot.Empty);
        foreach (var (stat, amount) in new[] { ("PvEAmplifyDamage", 22m), ("PvPAmplifyDamage", 11m), ("Perfect", 6.8m) })
            Assert.Equal((16710000, amount), Assert.Single(sources.Passives(stat)));
    }

    /// <summary>Own cards taken off with and without losing a set effect cost the same score (2027-01-01), so the effect is a source that does not count.</summary>
    [Fact]
    public void ArcanaSetEffectsAreASourceThatDoesNotCount()
    {
        CharacterStatSources With(params string[] sets) => WithSets(1, sets);
        string[] worn = ["punishment", "punishment", "punishment", "punishment", "protection", "protection"];
        var sources = With(worn);
        foreach (var (stat, amount) in new[] { ("PvEAddDamage", 100m), ("BossNpcAmplifyDamage", 5m), ("PvEDecreaseDamage", 5m), ("Restoration", 5m), ("AbnormalResistance", 0m) })
            Assert.Equal(amount, sources.SetEffect(stat));
        Assert.Equal(60, With("vigor", "vigor", "vigor").SetEffect("PvEAddDamage"));
        Assert.Equal(210, With("vigor", "vigor", "vigor", "vigor", "vigor").SetEffect("PvEAddDamage"));
        Assert.Equal(0, With("vigor", "magic").SetEffect("PvEAddDamage"));
        Assert.Contains(new CharacterStatSource(CharacterStatSourceKind.ArcanaSet, null, 100), sources.For("PvEAddDamage", 56));
        Assert.False(CharacterStatScores.Counts(new(null, null, 100, 100) { Kind = CharacterStatSourceKind.ArcanaSet }));
        // The counted values lose exactly the effect, in the transmitted unit.
        var (plain, rated) = (CharacterStatScores.Create(sources.Snapshot, sources with { ArcanaSets = [] })!, CharacterStatScores.Create(sources.Snapshot, sources)!);
        foreach (var (stat, raw) in new[] { ("PvEAddDamage", 100m), ("BossNpcAmplifyDamage", 500m), ("PvEDecreaseDamage", 500m), ("Restoration", 500m) })
            Assert.Equal(plain.Counted[stat] - raw, rated.Counted[stat]);
    }

    private static readonly (string Stat, ushort Id, string[] Sets, decimal Amount)[] SetEffectStats =
    [
        ("PvEAddDamage", 56, ["vigor", "vigor", "vigor", "vigor"], 210), ("PvEAddDamage", 56, ["punishment", "punishment", "punishment", "punishment", "vigor", "vigor"], 160),
        ("BossNpcAmplifyDamage", 520, ["punishment", "punishment", "punishment", "punishment"], 5), ("PvEDamageDefense", 57, ["magic", "magic", "magic", "magic"], 1000),
        ("PvEDecreaseDamage", 380, ["punishment", "punishment"], 5), ("Restoration", 444, ["protection", "protection"], 5),
        ("AbnormalResistance", 159, ["protection", "protection", "protection", "protection"], 10), ("PvPDecreaseDamage", 76, ["indomitability", "indomitability"], 5),
        ("CriticalResist", 133, ["indomitability", "indomitability", "indomitability", "indomitability"], 1000)
    ];
    /// <summary>The source example; every stat a set effect can raise holds what its other sources give and this share of the effect of the worn sets.</summary>
    private static CharacterStatSources WithSets(decimal share, params string[] sets)
    {
        var (snapshot, all) = (SourceSnapshot(), SourceScores().Sources);
        var values = snapshot.NativeStats.Value!;
        foreach (var (stat, id, _, _) in SetEffectStats.DistinctBy(row => row.Stat))
        {
            // Without transmitted values nothing can be compared, so the plain effect is left.
            var effect = (CharacterStatSources.Empty with { ArcanaSets = sets }).SetEffect(stat);
            var curves = CombatEffectCatalog.Default.CurvesRaising(stat).Sum(curve => CombatEffectCatalog.Default.GetPrimaryLevel(curve.PrimaryStatId,
                values.Single(value => CharacterStatScores.NameOf(value.Key) == curve.PrimaryStatId).Value)!.Effects.Where(row => row.StatId == stat).Sum(row => row.RawValue));
            values = values.SetItem(id, (int)(curves + (all.For(stat, id).Sum(source => source.Percent) + share * effect) * (CharacterStatBreakdown.InHundredths(stat, CombatEffectCatalog.Default) ? 100 : 1)));
        }
        return all with { Snapshot = snapshot with { NativeStats = snapshot.NativeStats with { Value = values } }, ArcanaSets = sets };
    }

    /// <summary>Vigor and Punishment only work above 70 percent HP, and saved values can be older than the worn cards: what the value does not hold is not taken off.</summary>
    [Fact]
    public void ASetEffectIsOnlyTakenOffWhileTheValueHoldsIt()
    {
        foreach (var (stat, id, sets, amount) in SetEffectStats)
        {
            Assert.Equal(amount, WithSets(1, sets).SetEffect(stat));
            // A source that is a little off does not hide the effect.
            Assert.Equal(amount, WithSets(.8m, sets).SetEffect(stat));
            var missing = WithSets(0, sets);
            Assert.Equal(0, missing.SetEffect(stat));
            Assert.DoesNotContain(missing.For(stat, id), source => source.Kind == CharacterStatSourceKind.ArcanaSet);
            Assert.Equal(CharacterStatScores.Create(missing.Snapshot, missing with { ArcanaSets = [] })!.Counted[stat], CharacterStatScores.Create(missing.Snapshot, missing)!.Counted[stat]);
        }
    }

    /// <summary>The planner can show another class; the sets and scores of the own character stay as they are.</summary>
    [Fact]
    public async Task PreviewingAnotherClassKeepsTheOwnScores()
    {
        await using var fixture = new Fixture("en");
        fixture.WornSets = Enum.GetValues<ArcanaCard>().Where(card => ArcanaSet.For(card).Any(set => set.Id == "vigor")).Take(4).ToDictionary(card => card, _ => "vigor");
        var snapshot = ExampleCharacter();
        snapshot = snapshot with { NativeStats = snapshot.NativeStats with { Value = snapshot.NativeStats.Value!.SetItem(56, snapshot.NativeStats.Value.GetValueOrDefault((ushort)56) + 210) } };
        await fixture.Render(snapshot: snapshot, faction: Factions.Asmodian);
        foreach (var state in new object[] { ScoredPets(), ScoredPantheon(), ScoredGenus() }) await fixture.Show(state);
        await fixture.Open("PvEAddDamage", "Attack");
        var own = await fixture.Markup();
        Assert.Contains("=\"ArcanaSet\"", Row(own, "PvEAddDamage"));

        fixture.Arcana.Select("Ranger", "Cleric");
        await fixture.SetFaction(Factions.Asmodian);
        Assert.Equal("Ranger", fixture.Arcana.ClassId);
        var preview = await fixture.Markup();
        foreach (var value in new[] { "PvEAddDamage", "Attack" }) Assert.Equal(Row(own, value), Row(preview, value));
    }

    /// <summary>The values of the own main character that count, on 2027-01-01, with the worn weapon at five stars and 8.9 percent collection for maces.</summary>
    private static (CharacterStatScores Scores, CharacterEquipmentItem Weapon) MeasuredWeapon()
    {
        var ids = Enumerable.Range(1, 2000).Where(id => CombatScoreFormula.Default.NameOf((ushort)id) is not null).ToDictionary(id => CombatScoreFormula.Default.NameOf((ushort)id)!, id => (ushort)id);
        var values = new Dictionary<string, int>
        {
            ["Accuracy"] = 792, ["AccuracyRatio"] = 770, ["AdditionalHitRate"] = 2496, ["AmplifyAllDamage"] = 3969, ["AmplifyCriticalDamage"] = 1694, ["AmplifyWeaponDamage"] = 3576,
            ["ArmorDefense"] = 12693, ["Block"] = 260, ["BlockRatio"] = 750, ["BossNpcAmplifyDamage"] = 400, ["CombatSpeed"] = 5207, ["CoolTimeDecrease"] = 1050, ["CoolTimeIncrease"] = -820,
            ["Critical"] = 1025, ["CriticalRatio"] = 1370, ["CriticalResist"] = 349, ["CriticalResistRatio"] = 370, ["DamageRatio"] = 2680, ["Defense"] = 2710, ["DefenseRatio"] = 669,
            ["Evasion"] = 189, ["EvasionRatio"] = 750, ["FPMax"] = 970000, ["FixingDamage"] = 562, ["HPMax"] = 20915, ["HardHit"] = 1787, ["MPMax"] = 3769, ["MPUseIncrease"] = -1610,
            ["MaxHPRatio"] = 3024, ["MaxMPRatio"] = 580, ["Perfect"] = 826, ["PvEAddDamage"] = 142, ["PvEAmplifyDamage"] = 2229, ["SPMax"] = 147800, ["WeaponAccuracy"] = 309,
            ["WeaponDamage"] = 709, ["WeaponFixingDamage"] = 2555, ["WeaponMinDamage"] = 574
        }.ToImmutableDictionary(row => ids[row.Key], row => row.Value).SetItem(496, 890);
        var weapon = ExampleMace() with { ItemId = 110720003, Detail = ExampleMace().Detail with { Magicstones = [], SubStats = [], SoulAdditionalSubStats = [] } };
        var snapshot = DemoSnapshot() with { NativeStats = new(values, NetworkCombatSourceStatus.Complete, true, At, 1, "own-full-stat-list"), Equipment = new(new([weapon]), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") };
        var sources = CharacterStatSources.Create(snapshot, GearHistory.Equipped(snapshot), null, null, GenusInsightSnapshot.Empty);
        return (CharacterStatScores.Create(snapshot, new Dictionary<string, CharacterDisplayStatRow>(), sources)!, sources.Gear[0]);
    }

    /// <summary>
    /// Two own weapon swaps: the changed attack values were transmitted, the combat score was read in the game. The other changes come from the
    /// soulbinds and stones of both weapons. The collection of the appearance raises the other weapon as well.
    /// </summary>
    [Theory]
    [InlineData(110760017, 0, -40519, -629, -528, -202, "AdditionalHitRate -964 AmplifyAllDamage -500 AmplifyWeaponDamage -964 CombatSpeed -1298 Critical -17 CriticalResist -7 DamageRatio -320 HpHealRate -2980 MPMax 57 WeaponAccuracy -98 WeaponFixingDamage -129")]
    [InlineData(110740025, 1, -33079, -486, -416, -140.3, "AdditionalHitRate -964 AmplifyAllDamage -35 AmplifyWeaponDamage -964 CombatSpeed -1298 Critical -17 CriticalResist -7 DamageRatio -170 HpHealRate -2369 WeaponAccuracy -98 WeaponFixingDamage -129")]
    public void AWeaponSwapCountsTheCollectionOfBothWeapons(int itemId, byte level, int measured, int maximum, int minimum, double bonus, string others)
    {
        var (scores, worn) = MeasuredWeapon();
        var target = worn with { ItemId = itemId, Detail = worn.Detail with { EnchantLevel = level } };
        var next = scores.Wearing([(worn, target)]).Counted;
        Assert.Equal((maximum, minimum), ((int)(next["WeaponDamage"] - scores.Counted["WeaponDamage"]), (int)(next["WeaponMinDamage"] - scores.Counted["WeaponMinDamage"])));
        Assert.Equal(bonus, (double)(next[CombatScoreFormula.WeaponBonus] - scores.Counted[CombatScoreFormula.WeaponBonus]), 0.5);
        // The picker and the target view show what these values are worth.
        Assert.Equal(CombatScoreFormula.Default.Difference(scores.Counted, next).Value, GearExchange.Change(scores, worn, itemId, level)!.Value.Value, 6);
        Assert.Equal(GearExchange.Change(scores, worn, itemId, level)!.Value.Value, GearExchange.Change(scores, [(worn, target)])!.Value.Value, 6);
        var all = new Dictionary<string, decimal>(next);
        var words = others.Split(' ');
        for (var i = 0; i < words.Length; i += 2) all[words[i]] = scores.Counted.GetValueOrDefault(words[i]) + int.Parse(words[i + 1], CultureInfo.InvariantCulture);
        Assert.Equal(measured, CombatScoreFormula.Default.Difference(scores.Counted, all).Value, Math.Abs(measured) * .005);
    }

    /// <summary>Only the unenchanted attack brings the bonus: of 368 points of the weapon and 32 of the collection, not of the 174 enchanted ones.</summary>
    [Fact]
    public void TheBonusOfAWeaponIsSplitByItsUnenchantedAttack()
    {
        var (scores, weapon) = MeasuredWeapon();
        var row = DemoSnapshot().DisplayStats.Rows.First(row => row.Id == "Attack");
        double Part(CharacterStatSourceKind? kind, decimal raw) => scores.Of(row, new(null, null, raw, raw) { Kind = kind, Raw = [("WeaponMinDamage", raw)] })!.Value.Value;
        double Points(decimal minimum, decimal bonus) => scores.Removing([("WeaponMinDamage", minimum), (CombatScoreFormula.WeaponBonus, bonus)])!.Value.Value;
        var bonus = scores.Counted[CombatScoreFormula.WeaponBonus];
        Assert.Equal(210.25m * 1.089m, bonus);
        Assert.Equal(Points(32, 210.25m * .089m), Part(CharacterStatSourceKind.Collection, 32), 6);
        Assert.Equal(Points(542, 210.25m), Part(CharacterStatSourceKind.Gear, 542), 6);
        // Both lines add up to the line of the minimum attack, and the parts of the piece to its base values.
        Assert.Equal(Points(574, bonus), Part(CharacterStatSourceKind.Collection, 32) + Part(CharacterStatSourceKind.Gear, 542), 3);
        Assert.Equal(scores.Base(weapon)!.Value.Value, GearLevels.Of(weapon, scores).Sum(part => part.Share!.Value.Value), 3);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task EverySectionUsesNativeKeyboardAccessibleButtonsAndItsProductionCallback(string language)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render(snapshot: DemoSnapshot());
        Assert.Equal(Sections, Regex.Matches(html, "data-combat-subtab=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value));
        foreach (var section in Sections)
        {
            var button = Regex.Match(html, "<button\\b[^>]*data-combat-subtab=\"" + Regex.Escape(section) + "\"[^>]*>").Value;
            Assert.Contains("type=\"button\"", button);
            Assert.DoesNotContain("tabindex=\"-1\"", button);

            html = await fixture.Choose(section);

            Assert.Equal(section, fixture.ChangedSections[^1]);
            Assert.Contains("data-workspace-section=\"" + section + "\"", html);
            if (section == "stat-overview") Assert.Contains("data-stat-overview", html);
            else if (section == "daevanion")
            {
                Assert.Contains("data-daevanion-boards", html);
            }
            else if (section == "gear")
            {
                Assert.Equal(14, Regex.Matches(html, "data-gear-piece=").Count);
                Assert.DoesNotContain("data-combat-source-category=\"gear\"", html);
            }
            else if (section == "skill-planner")
            {
                Assert.Equal(22, Regex.Matches(html, "data-planner-skill=").Count);
                Assert.Equal(36, Regex.Matches(html, "data-milestone=").Count);
            }
            else if (section == "arcana")
            {
                Assert.Equal(22, Regex.Matches(html, "data-arcana-skill=").Count);
                Assert.Equal(6, Regex.Matches(html, "data-arcana-card=").Count);
                Assert.Contains(DiagnosticFeatureCatalog.Resolve(["combat-arcana"]), item => item.Id == "combat-arcana");
            }
            else if (section == "pantheon")
            {
                Assert.Contains("data-pantheon", html);
                Assert.Contains("data-pantheon-source=\"unknown\"", html);
                Assert.DoesNotContain("data-combat-source-category=\"pantheon\"", html);
            }
            else Assert.Contains("data-combat-source-category=\"" + section + "\"", html);
        }
        Assert.Equal(Sections, fixture.ChangedSections);
    }

    [Fact]
    public async Task AchievementFactionPassesThroughWorkspaceAndRefreshesTheSameComponent()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.Render("achievements", faction: Factions.Elyos);
        AssertFactionView(html, Factions.Elyos, "elyos");

        html = await fixture.SetFaction(Factions.Asmodian);
        AssertFactionView(html, Factions.Asmodian, "asmodian");

        foreach (var faction in new string?[] { null, "unknown" })
        {
            html = await fixture.SetFaction(faction);
            AssertFactionView(html, faction, "unknown");
        }
        Assert.Empty(fixture.ChangedSections);

        static void AssertFactionView(string markup, string? faction, string expected)
        {
            Assert.Contains("data-achievement-faction=\"" + expected + "\"", markup);
            var visibleIds = Regex.Matches(markup, "data-achievement-card=\"([0-9]+)\"")
                .Select(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            Assert.NotEmpty(visibleIds);
            Assert.All(visibleIds, id => Assert.True(CombatAchievementFactionCatalog.Default.IncludesFamily(id, faction),
                $"Achievement {id} does not match faction {expected}."));
        }
    }

    [Fact]
    public async Task PantheonFactionPassesThroughTheWorkspaceWithoutRequiringARegisteredStateService()
    {
        await using var fixture = new Fixture("en");
        foreach (var faction in new[] { Factions.Asmodian, Factions.Elyos })
        {
            await fixture.Render("pantheon", snapshot: DemoSnapshot(), faction: faction);
            var html = await fixture.Page.Click("[data-pantheon-view='calculator']");
            Assert.Contains("data-pantheon-source=\"unknown\"", html);
            var chosen = Regex.Matches(html, "data-pantheon-plan-item=\"([0-9]+)\"").Select(match => int.Parse(match.Groups[1].Value)).ToArray();
            Assert.Equal(17, chosen.Length);
            Assert.All(chosen, id => Assert.True(Soulcrest.Core.Pantheon.PantheonCatalog.Default.Find(id)!.IncludesFaction(faction)));
            Assert.DoesNotContain("data-ownership=\"missing\"", html);
        }
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("")]
    public async Task UnsupportedSectionParametersFallBackToOverview(string section)
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.Render(section, DemoSnapshot());
        Assert.Contains("data-workspace-section=\"stat-overview\"", html);
        Assert.Contains("data-stat-overview", html);
        Assert.Empty(fixture.ChangedSections);
    }

    [Theory]
    [InlineData("de", "Das Spiel sendet Werte von 0 nicht.")]
    [InlineData("en", "The game does not send stats at 0.")]
    public async Task ACompleteOwnListFillsEveryBoundRowAndExplainsLeftOutZeros(string language, string explanation)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render(snapshot: DemoSnapshot(omitsZeroKeys: true), open: ["FrontAttackDamage", "Might"]);
        Assert.Contains("data-display-value=\"0\"", Row(html, "FrontAttackDamage"));
        Assert.Contains(explanation, Row(html, "FrontAttackDamage"));
        Assert.DoesNotContain(explanation, Row(html, "Might"));
        var unknown = RowIds(html).Where(id => Row(html, id).Contains("data-display-value=\"\"", StringComparison.Ordinal));
        Assert.Equal(new[] { "BattleAPRegen", "BindAccuracy", "BindResist", "HealCostAPRate", "PvPBlockPierce", "RestAPRegen" },
            unknown.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task UnavailableLightAndDarkStayOutsideTheActiveRosterEvenWhenSameNamedValuesExist()
    {
        var snapshot = DemoSnapshot();
        snapshot = snapshot with
        {
            NativeStats = snapshot.NativeStats with { Value = snapshot.NativeStats.Value!.Add(12, 0).Add(18, 0) },
            DisplayStats = snapshot.DisplayStats with
            {
                Rows = [.. snapshot.DisplayStats.Rows,
                    new() { Id = "Light", Value = 0, Qualification = CharacterDisplayStatQualification.ObservedMatch, Status = CombatKnowledgeStatus.Complete },
                    new() { Id = "Dark", Value = 42, Qualification = CharacterDisplayStatQualification.ObservedMatch, Status = CombatKnowledgeStatus.Complete }]
            }
        };
        await using var fixture = new Fixture("en");
        var html = await (await fixture.RenderPart<CombatStatOverviewView>(null, ("Snapshot", snapshot))).Html();
        foreach (var id in new[] { "Light", "Dark" })
        {
            Assert.DoesNotContain("data-display-stat=\"" + id + "\"", html);
        }
        Assert.Contains("data-display-stats-count=\"197\"", html);
        Assert.Contains("data-display-stat-value>—</strong>", Row(html, "FrontAttackDamage"));
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task TenQualifiedGodsRenderTheirExplicitOwnValuesWithUnchangedOrderLabelsAndIcons(string language)
    {
        var snapshot = DemoSnapshot();
        await using var fixture = new Fixture(language);
        var html = await fixture.Render(snapshot: snapshot);
        var group = Group(html, "god-attributes");
        Assert.Equal(new[] { "Justice", "Freedom", "Illusion", "Life", "Time", "Destruction", "Death", "Wisdom", "Destiny", "Space" },
            RowIds(group));
        var observation = Assert.IsType<CombatStatObservationDto>(CombatStatObservationPresentation.Create(snapshot));
        foreach (var god in GodValues)
        {
            var row = Row(group, god.Id);
            Assert.Contains($"data-display-value=\"{god.Value}\"", row);
            Assert.Contains($"data-display-stat-value>{god.Value}</strong>", row);
            Assert.Contains("data-display-qualification=\"ObservedMatch\"", row);
            Assert.Contains("data-display-status=\"Complete\"", row);
            Assert.Contains(CombatWorkspaceCatalog.IconPath(god.Id)!, row);
            var definition = CombatStatOverviewCatalog.MainGroups.SelectMany(item => item.Rows).Single(item => item.Id == god.Id);
            Assert.Contains(language == "de" ? definition.LabelDe : definition.LabelEn, row);
            var projected = Assert.Single(observation.ProjectedRows, item => item.Id == god.Id);
            Assert.Equal(god.Value, projected.Value);
            var dependency = Assert.Single(projected.RawDependencies);
            Assert.Equal(god.NativeId, dependency.NativeId); Assert.Equal(god.Value, dependency.RawValue);
        }
        foreach (var id in new[] { "Light", "Dark" }) Assert.DoesNotContain("data-display-stat=\"" + id + "\"", group);
    }

    [Theory]
    [MemberData(nameof(GodStatCases))]
    public async Task EachGodRequiresItsOwnExplicitInputAndOnlyAnExplicitZeroRendersZero(string id, ushort nativeId)
    {
        var raw = GodValues.Where(god => god.Id != id).ToDictionary(god => god.NativeId, god => god.Value);
        var missing = DemoSnapshot(raw);
        await using var fixture = new Fixture("en");
        var html = await fixture.Render(snapshot: missing);
        var row = Row(html, id);
        Assert.Contains("data-display-value=\"\"", row);
        Assert.Contains("data-display-stat-value>—</strong>", row);
        Assert.Contains("data-display-status=\"Unknown\"", row);
        foreach (var other in GodValues.Where(god => god.Id != id))
            Assert.Contains($"data-display-value=\"{other.Value}\"", Row(html, other.Id));
        var missingDto = Assert.IsType<CombatStatObservationDto>(CombatStatObservationPresentation.Create(missing));
        var missingRow = Assert.Single(missingDto.ProjectedRows, item => item.Id == id);
        Assert.Null(missingRow.Value); Assert.Equal(new[] { nativeId }, missingRow.MissingInputIds);
        Assert.Null(Assert.Single(missingRow.RawDependencies).RawValue);

        raw[nativeId] = 0;
        var zero = DemoSnapshot(raw);
        html = await fixture.Render(snapshot: zero);
        row = Row(html, id);
        Assert.Contains("data-display-value=\"0\"", row);
        Assert.Contains("data-display-stat-value>0</strong>", row);
        Assert.Contains("data-display-status=\"Complete\"", row);
        var zeroDto = Assert.IsType<CombatStatObservationDto>(CombatStatObservationPresentation.Create(zero));
        var zeroRow = Assert.Single(zeroDto.ProjectedRows, item => item.Id == id);
        Assert.Equal(0, zeroRow.Value); Assert.Equal(0, Assert.Single(zeroRow.RawDependencies).RawValue);
    }

    [Theory]
    [InlineData("own")]
    [InlineData("native")]
    public async Task StaleOwnOrNativeEvidenceCannotRenderCurrentGodValues(string staleSource)
    {
        var snapshot = DemoSnapshot();
        if (staleSource == "own") snapshot = snapshot with { IsFresh = false };
        else snapshot = snapshot with
        {
            NativeStats = snapshot.NativeStats with { Status = NetworkCombatSourceStatus.Stale, IsFresh = false },
            DisplayStats = CharacterDisplayStatProjection.Evaluate(new()
            {
                ClientBuild = CharacterDisplayStatProjection.QualifiedClientBuild, ClassId = "Cleric", Generation = 7,
                NativeStats = new(snapshot.NativeStats.Value!, CombatKnowledgeStatus.Stale, false, 7, At, "own-full-stat-list")
            })
        };
        await using var fixture = new Fixture("en");
        var html = staleSource == "native" ? await fixture.Render(snapshot: snapshot) : await (await fixture.RenderPart<CombatStatOverviewView>(null, ("Snapshot", snapshot))).Html();
        foreach (var god in GodValues)
        {
            var row = Row(html, god.Id);
            Assert.Contains("data-display-value=\"\"", row);
            Assert.Contains("data-display-stat-value>—</strong>", row);
            Assert.Contains("data-display-status=\"Stale\"", row);
        }
        var observation = CombatStatObservationPresentation.Create(snapshot);
        if (staleSource == "own") Assert.Null(observation);
        else Assert.All(observation!.ProjectedRows.Where(row => GodValues.Any(god => god.Id == row.Id)), row =>
        {
            Assert.Null(row.Value); Assert.All(row.RawDependencies, dependency => Assert.Null(dependency.RawValue));
        });
    }

    [Fact]
    public async Task OwnSourceChangesRefreshValuesAndStaleOrStoppedSourcesRemoveCurrentNumbers()
    {
        await using var fixture = new Fixture("en");
        fixture.Publish(1200, 1);
        var html = await fixture.Render();
        Assert.Contains("data-display-value=\"1320\"", Row(html, "HPMax"));

        fixture.Publish(1300, 2);
        html = await fixture.Page.Until("data-display-value=\"1430\"");
        Assert.Contains("data-display-value=\"1430\"", Row(html, "HPMax"));

        fixture.Publish(1300, 3, fresh: false);
        html = await fixture.Page.Until("data-display-status=\"Stale\"");
        Assert.Contains("data-display-status=\"Stale\"", Row(html, "HPMax"));
        Assert.Contains("data-display-value=\"\"", Row(html, "HPMax"));

        fixture.Source.Running = false; fixture.Source.Raise();
        html = await fixture.Page.Until("data-native-combat-score>—");
        Assert.Contains("data-native-combat-score>—", html);
        Assert.Contains("data-display-value=\"\"", Row(html, "HPMax"));
        Assert.Contains("data-workspace-section=\"stat-overview\"", html);
    }

    [Fact]
    public async Task GlobalPetProgressRefreshesWithoutOwnCharacterAndForwardsTheRealPetNavigationCallbacks()
    {
        await using var fixture = new Fixture("en", withPetProgress: true);
        var progress = fixture.PetProgress!;
        var pet = Assert.Single(progress.VerifiedPets, row => row.Genus == "cogni");
        Assert.Equal("cogni", pet.Genus);
        progress.SetLevel(pet.Id, 1, 0);

        var html = await fixture.Render("pets", CharacterCombatSnapshot.Empty);
        Assert.Contains("data-combat-pets", html);
        Assert.Contains("data-pet-completed-stages=\"1\"", PetCategory(html));
        Assert.Contains("data-pet-maximum-stages=\"3\"", PetCategory(html));
        Assert.Contains("data-pet-effect-value=\"10\"", OwnedHp(html));
        Assert.Contains("data-pet-effect-value=\"20\"", MissingHp(html));
        Assert.Null(fixture.Source.CombatSnapshot.Character);

        progress.SetLevel(pet.Id, 2, 0);
        html = await fixture.Page.Until("data-pet-completed-stages=\"2\"");
        Assert.Contains("data-pet-completed-stages=\"2\"", PetCategory(html));
        Assert.Contains("data-pet-effect-value=\"20\"", OwnedHp(html));
        Assert.Contains("data-pet-effect-value=\"10\"", MissingHp(html));

        html = await fixture.SetFaction(Factions.Elyos);
        Assert.Contains("data-pet-completed-stages=\"2\"", PetCategory(html));
        Assert.Contains("data-pet-effect-value=\"20\"", OwnedHp(html));
        html = await fixture.SetFaction(Factions.Asmodian);
        Assert.Contains("data-pet-effect-value=\"20\"", OwnedHp(html));

        fixture.Ui.ShowCombatScoreSection("pets");
        await fixture.Page.Click("[data-open-main-pets]");
        Assert.Equal("pets", fixture.Ui.Tab);
        Assert.Null(fixture.Ui.TakePendingPetCategory());
        fixture.Ui.ShowCombatScoreSection("pets");
        await fixture.Page.Click("[data-pet-missing-stat='HPMax|Points']");
        Assert.Equal("pets", fixture.Ui.Tab);
        Assert.Equal("cogni", fixture.Ui.TakePendingPetCategory());
        Assert.Null(fixture.Ui.TakePendingPetCategory());
        Assert.Null(fixture.Source.CombatSnapshot.Character);

        static string PetCategory(string markup) => Regex.Match(markup,
            "<article[^>]*data-pet-category=\"cogni\"[^>]*>.*?</article>", RegexOptions.Singleline).Value;
        static string OwnedHp(string markup) => Effect(markup, "Owned");
        static string MissingHp(string markup) => Effect(markup, "Missing");
        static string Effect(string markup, string channel) => Regex.Match(markup,
            "<(?:div|button)[^>]*data-pet-effect-channel=\"" + channel
            + "\"[^>]*data-pet-effect-stat=\"HPMax\\|Points\"[^>]*>", RegexOptions.Singleline).Value;
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task OverviewOmitsTheModelDetailsSectionWhileKeepingIndividualStatEvidence(string language)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render(snapshot: DemoSnapshot(), open: ["HPMax"]);

        Assert.Contains("data-stat-overview", html);
        Assert.Contains("cw-stat-proof", Row(html, "HPMax"));
        Assert.Contains("data-display-value=\"1350\"", Row(html, "HPMax"));
        Assert.Contains("data-display-qualification=\"NativeDirect\"", Row(html, "HPMax"));
    }

    [Fact]
    public async Task MinimumIncludesSharedPathsWithoutRunningTheWeightedCalculator()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("Cleric", null);
        await draft.Submit(SkillBuild.Empty.Set(17150000, new(Board: 1)).Set(17060000, new(Board: 1)));
        var snapshot = DemoSnapshot() with
        {
            CharacterLevel = 12,
            PointPools = [new(DaevanionBudgetPool.Normal, Free: 2, Spent: 8, Status: NetworkCombatSourceStatus.Complete)]
        };
        await fixture.Render("skill-planner", snapshot);
        await fixture.WaitForMinimum();
        var html = await fixture.Html();
        Assert.Contains("11 points", html);
        // Totals are only derived at the highest level, so the smaller budget is handed over directly.
        var minimum = await fixture.RenderPart<BoardMinimumView>(null, ("Draft", draft), ("Character", snapshot), ("Section", "skill-planner"));
        Assert.Contains("1 missing", await minimum.Until("11 points"));
        Assert.Equal(22, Regex.Matches(html, "data-set-max").Count);
        html = await fixture.Choose("daevanion");
        Assert.Equal(7, Regex.Matches(html, "data-board-tab=").Count);
        Assert.Contains("Marchutan", html);
        Assert.True(html.IndexOf("data-board-planner-tab", StringComparison.Ordinal) < html.IndexOf("data-board-tab=", StringComparison.Ordinal));
        Assert.Equal(["normal", "ariel", "azphel", "marchutan"], Regex.Matches(html, "data-board-group=\"([^\"]+)\"").Select(m => m.Groups[1].Value));
        // Every stat card and every skill card can be set to its maximum.
        Assert.InRange(Regex.Matches(html, "data-board-skill=").Count, 1, 22);
        Assert.Equal(Regex.Matches(html, "data-board-stat=").Count + Regex.Matches(html, "data-board-skill=").Count, Regex.Matches(html, "data-set-max").Count);
        Assert.Contains("data-board-stat=\"Critical", html);
        html = await fixture.OpenBoard(snapshot, "nezekan");
        Assert.Contains("data-board-viewer=", html);
        Assert.Contains("data-board-overlay", html);
        Assert.Equal(22, Regex.Matches(html, "data-priority=").Count);
        Assert.Equal(2, Regex.Matches(html, "data-priority=\"high\"").Count);
        Assert.DoesNotContain("data-priority=", await fixture.OpenBoard(snapshot, "ariel"));
        foreach (var first in DaevanionCatalog.Default.Boards.Where(b => b.FamilyId == "nezekan"))
        {
            var marchutan = MarchutanBoard.For(first);
            Assert.Equal(153, marchutan.Nodes.Count);
            Assert.Single(marchutan.Nodes, n => n.Kind == DaevanionNodeKind.Start);
            Assert.All(marchutan.Nodes, n => Assert.NotNull(DaevanionCatalog.Default.GetAsset(n.FrameAssetId)));
        }
        Assert.Contains("data-daevanion-boards", html);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task BoardStatCardsShowTheMaximumAndTheNodesOfTheirWholeGroup(string language)
    {
        await using var fixture = new Fixture(language);
        fixture.Arcana.Select("Cleric", null);
        await fixture.Render(snapshot: DemoSnapshot());
        await fixture.Choose("daevanion");
        foreach (var id in DaevanionBoardPlanner.GroupIds) await DaevanionBoardPlannerTests.Settled(fixture.BoardPlanner, id);
        var settled = await Shown(max => max != "…");
        // Stopped before the first result: the total does not wait for the maximum.
        fixture.BoardPlanner.SetPoints("ariel", 1);
        fixture.BoardPlanner.Pause();
        var pending = await Shown(max => max == "…");

        Assert.Equal(("16", 16), settled[("ariel", "BossNpcAddDamage")]);
        Assert.True(fixture.BoardPlanner.State("normal").Group.Boards.Count > 1);
        foreach (var id in DaevanionBoardPlanner.GroupIds)
        {
            var expected = fixture.BoardPlanner.State(id).Group.Boards.SelectMany(b => b.Nodes)
                .Select(DaevanionStatPlanner.KindOf).OfType<string>().GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
            Assert.NotEmpty(expected);
            foreach (var totals in new[] { settled, pending })
                Assert.Equal(expected, totals.Where(t => t.Key.Group == id).ToDictionary(t => t.Key.Stat, t => t.Value.Total));
        }

        // The view repaints shortly after the planner has changed.
        async Task<Dictionary<(string Group, string Stat), (string Max, int Total)>> Shown(Func<string, bool> ariel)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (true)
            {
                var totals = Totals(await fixture.Html());
                if (totals.Where(t => t.Key.Group == "ariel").All(t => ariel(t.Value.Max))) return totals;
                await Task.Delay(30, timeout.Token);
            }
        }
        static Dictionary<(string Group, string Stat), (string Max, int Total)> Totals(string html) =>
            Regex.Split(html, "(?=data-board-group=\")").Skip(1).SelectMany(group => Regex
                .Matches(group, "data-board-stat=\"([^\"]+)\".*?<b data-stat-max[^>]*>([^<]+)</b> / (\\d+)</span>", RegexOptions.Singleline)
                .Select(m => (Key: (Regex.Match(group, "\"([^\"]+)\"").Groups[1].Value, WebUtility.HtmlDecode(m.Groups[1].Value)),
                    Value: (WebUtility.HtmlDecode(m.Groups[2].Value), int.Parse(m.Groups[3].Value)))))
                .ToDictionary(x => x.Key, x => x.Value);
    }

    [Theory]
    [InlineData("de", "Für den Skill Planner fehlen:", "Punkte mehr, als du hast", "Automatisch berechnen")]
    [InlineData("en", "Missing for the Skill Planner:", "points more than you have", "Calculate automatically")]
    public async Task ARouteByHandLocksTheTargetsAndNamesWhatIsMissing(string language, string missing, string over, string calculate)
    {
        await using var fixture = new Fixture(language);
        fixture.Arcana.Select("Cleric", null);
        await fixture.Arcana.Submit(SkillBuild.Empty.Set(17150000, new(Board: 2)));
        var snapshot = DemoSnapshot();
        await fixture.Render(snapshot: snapshot);
        await fixture.Choose("daevanion");
        var planner = fixture.BoardPlanner;
        await DaevanionBoardPlannerTests.Settled(planner);
        Assert.DoesNotContain("data-board-manual", await fixture.Html());
        var aura = planner.State("normal").Group.Boards.SelectMany(b => b.Nodes)
            .First(n => planner.State("normal").Plan!.NodeIds.Contains(n.Id) && n.Effects.Any(e => e.SkillId == 17150000));
        planner.SetTarget("normal", "Critical", 3);
        planner.EditNode("normal", aura.Id, false);
        planner.SetPoints("normal", 1);
        int critical = planner.State("normal").Plan!.Count("Critical");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        string group;
        while (!(group = Regex.Match(await fixture.Html(), "data-board-group=\"normal\".*?data-board-group=\"ariel\"", RegexOptions.Singleline).Value).Contains("data-board-over"))
            await Task.Delay(30, timeout.Token);
        Assert.Contains(missing, group); Assert.Contains(over, group); Assert.Contains(calculate, group);
        // All fields are locked and show the route by hand; the kept target is not presented as wanted.
        var fields = Regex.Matches(group, "<div class=\"sp-target\">.*?</div>", RegexOptions.Singleline).Select(m => m.Value).ToArray();
        Assert.NotEmpty(fields);
        Assert.All(fields, f => Assert.Equal(5, Regex.Matches(f, "<(button|input)[^>]* disabled").Count));
        Assert.Contains($"value=\"{critical}\"", fields.Single(f => f.Contains("id=\"node-normal-Critical\"")));
        Assert.DoesNotContain("bp-goal", group);

        var board = planner.State("normal").Group.Boards.First(b => b.Nodes.Contains(aura));
        var html = await fixture.OpenBoard(snapshot, board.FamilyId);
        Assert.Contains("data-board-manual=\"normal\"", html); Assert.Contains(missing, html); Assert.Contains(over, html);
        Assert.Contains("data-board-undo", html); Assert.Contains("bp-how", html);
        // The legend names every kind of node once, with the selected and all nodes of this board.
        var route = planner.State("normal").Plan!.NodeIds;
        var legend = Regex.Matches(html, "data-legend=\"([^\"]+)\".*?<b>([^<]+)<small> / (\\d+)</small>", RegexOptions.Singleline)
            .ToDictionary(m => WebUtility.HtmlDecode(m.Groups[1].Value), m => (m.Groups[2].Value, m.Groups[3].Value));
        var kinds = board.Nodes.Where(n => n.Kind != DaevanionNodeKind.Start).GroupBy(n => DaevanionStatPlanner.KeyOf(n)!).ToArray();
        Assert.Equal(kinds.Length, legend.Count);
        Assert.All(kinds, k => Assert.Equal((k.Count(n => route.Contains(n.Id)).ToString(), k.Count().ToString()), legend[k.Key]));
        Assert.DoesNotContain("data-board-manual", await fixture.OpenBoard(snapshot, "ariel"));
    }

    private static string[] Offered(string html) => [.. Regex.Matches(html, "data-picker-item=\"([^\"]+)\"").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))];

    [Fact]
    public async Task ThePickerNeverOffersItemsTheClientDoesNotContain()
    {
        await using var fixture = new Fixture("en");
        fixture.Arcana.Select("Cleric", null);
        var absent = SkillGear.For("Cleric", "cloak").First(i => i.Absent);
        await fixture.Arcana.Submit(SkillBuild.Empty.Bind("cloak", new(absent.Name, [.. Enumerable.Repeat("-", absent.Slots)])));
        await fixture.Render(snapshot: DemoSnapshot());
        Assert.DoesNotContain("data-gear-picker", await fixture.Choose("gear"));
        foreach (var piece in SkillGear.Active.Concat(SkillGear.Passive))
        {
            var html = await fixture.Page.Click($"[data-gear-exchange='{piece}']");
            Assert.Equal(SkillGear.For("Cleric", piece).Where(i => !i.Absent).Select(i => i.Name).Order(), Offered(html).Order());
            Assert.DoesNotContain("data-gear-picker", await fixture.Page.Click($"[data-gear-exchange='{piece}']"));
        }
        // A saved plan keeps such an item.
        Assert.Equal(absent.Name, fixture.Arcana.Build.Gear["cloak"].Item);
    }

    [Theory]
    [InlineData("en", "{0} characters with the highest Combat Power", "M/d/yyyy")]
    [InlineData("de", "{0} Charaktere dieser Klasse mit der höchsten Combat Power", "dd.MM.yyyy")]
    public async Task WithoutKnownScoresThePickerListsTheMostWornItemsFirst(string language, string players, string date)
    {
        await using var fixture = new Fixture(language);
        await fixture.Render(snapshot: DemoSnapshot());
        fixture.Arcana.Select("Templar", null);
        var html = await fixture.Choose("gear");
        var top = TopGearCatalog.Default.For("Templar")!;
        Assert.Contains(string.Format(players, top.Players), html);
        Assert.Contains(top.Read.ToString(date, System.Globalization.CultureInfo.InvariantCulture), html);
        foreach (var piece in SkillGear.Active.Concat(SkillGear.Passive))
        {
            html = await fixture.Page.Click($"[data-gear-exchange='{piece}']");
            var worn = TopGearCatalog.Default.Worn("Templar", piece);
            Assert.Single(Regex.Matches(html, "data-gear-picker="));
            Assert.Equal(worn.Select(i => i.Item.Name), Offered(html).Take(worn.Count));
            Assert.Equal(worn.Count, Regex.Matches(html, "Top 100: ").Count);
            Assert.DoesNotContain("data-picker-change", html);
        }
    }

    private static CharacterEquipmentItem WornGuard() => new(115030024, ExampleMace().Detail with
    { EnchantLevel = 17, EquipSlot = 2, ItemLevel = 94, Magicstones = [], SubStats = [new(1, 12), new(128, 60)], SoulAdditionalSubStats = [] });
    private static CharacterCombatSnapshot GuardSnapshot() => SourceSnapshot() with
    { Equipment = new(new([.. SourceSnapshot().Equipment.Value!.Items, WornGuard()]), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") };
    private static string Card(string html, string piece) => WebUtility.HtmlDecode(Regex.Match(html, "data-gear-piece=\"" + piece + "\".*?</article>", RegexOptions.Singleline).Value);
    private static async Task Settle(Fixture fixture) { while (fixture.Arcana.Checking) await Task.Delay(10); }

    [Fact]
    public async Task AChosenTargetReplacesTheWornPieceInTheWholeCard()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.Render("gear", GuardSnapshot());
        var total = Total(html, "gear");
        Assert.Contains("+15 Ebony Dragon Lord Guard", Card(html, "guard")); Assert.DoesNotContain("data-gear-goal", html);

        html = await fixture.Page.Click("[data-gear-exchange='guard']");
        var scores = SourceScores(GuardSnapshot());
        // The best exchange first, each compared with the worn guard at its own level.
        var changes = Regex.Matches(html, "data-picker-change=\"(-?\\d+)\"").Select(m => int.Parse(m.Groups[1].Value)).ToArray();
        Assert.Equal(changes.OrderDescending(), changes);
        Assert.Contains("gp-item heroic", html); Assert.Contains("gp-item unique", html);
        if (Environment.GetEnvironmentVariable("SOULCREST_TARGET_GEAR_HTML") is { Length: > 0 } picker) File.WriteAllText(picker + ".picker.html", html);
        // Every item can be chosen at once, also a weaker one.
        Assert.Contains(changes, change => change < 0);
        Assert.Equal(SkillGear.For("Cleric", "guard").Where(i => !i.Absent).Select(i => i.Name).Order(), Offered(html).Order());

        await fixture.Page.Click("[data-picker-level='full']");
        await fixture.Page.Click("[data-picker-item='Ancient Spirit Guard']");
        await Settle(fixture);
        html = await fixture.Page.Until("data-gear-goal");
        var card = Card(html, "guard");
        Assert.DoesNotContain("data-gear-picker", html);
        if (Environment.GetEnvironmentVariable("SOULCREST_TARGET_GEAR_HTML") is { Length: > 0 } path) File.WriteAllText(path + ".target.html", html);
        Assert.Contains("+20 Ancient Spirit Guard", card); Assert.Contains("sg-head heroic", card);
        // The worn guard is gone, its soulbinds moved to the new one.
        Assert.DoesNotContain("Ebony", card); Assert.Equal(2, Regex.Matches(card, "sg-line\\s+retained").Count); Assert.Contains("Critical Hit", card);
        Assert.Equal(5, Regex.Matches(card, "class=\"sg-line").Count);
        var change = GearExchange.Change(scores, WornGuard(), 115020011, 20)!.Value;
        Assert.Contains($"data-gear-change=\"{Math.Round(change.Value)}\"", card);
        Assert.NotEqual(total, Total(html, "gear")); Assert.Contains("Target pieces: 1 · +", html);
        Assert.Equal(("Ancient Spirit Guard", 20), (fixture.Arcana.Build.Gear["guard"].Item, fixture.Arcana.Build.Gear["guard"].Level));

        // The bottom line compares the target at its highest rolls with the worn piece as it was rolled; the numbers add up as shown.
        int Number(string text, string name) => int.Parse(Regex.Match(text, name + "=\"(-?\\d+)\"").Groups[1].Value);
        var live = Number(card, "data-gear-total-live");
        Assert.Equal(Number(card, "data-gear-total"), live + Number(card, "data-gear-total-change"));
        Assert.Equal(Math.Round(scores.Rolled(WornGuard())!.Value.Value), live);
        Assert.Contains("with maximum soulbinds", card);

        // The switch adds up the cards of both modes and points at the better one without words.
        int Cards(string page) => Regex.Matches(page, "data-gear-total=\"(-?\\d+)\"").Sum(m => int.Parse(m.Groups[1].Value));
        var (target, own) = Switch(html);
        Assert.InRange(target!.Value - Cards(html), -3, 3);
        Assert.Equal("target", Regex.Match(html, "data-mode-better=\"(\\w+)\"").Groups[1].Value); Assert.True(target > own);

        // Live Gear keeps showing what is worn, with the same total and without a comparison.
        html = await fixture.Page.Click("[data-mode-live]");
        if (Environment.GetEnvironmentVariable("SOULCREST_TARGET_GEAR_HTML") is { Length: > 0 } worn) File.WriteAllText(worn + ".live.html", html);
        Assert.Contains("+15 Ebony Dragon Lord Guard", Card(html, "guard"));
        Assert.Equal((target, own), Switch(html)); Assert.InRange(own!.Value - Cards(html), -3, 3);
        Assert.Equal(live, Number(Card(html, "guard"), "data-gear-total")); Assert.DoesNotContain("with maximum soulbinds", Card(html, "guard"));
        Assert.Contains("with your actual rolls", html); Assert.DoesNotContain("data-gear-total-change", html);
        await fixture.Page.Click("[data-mode-target]");
        await fixture.Page.Click("[data-gear-undo='guard']");
        await Settle(fixture);
        while ((html = await fixture.Html()).Contains("data-gear-goal")) await Task.Delay(10);
        Assert.Contains("+15 Ebony Dragon Lord Guard", Card(html, "guard")); Assert.Equal(total, Total(html, "gear"));
        Assert.Null(fixture.Arcana.Build.Gear["guard"].Level);
    }

    private static (int? Target, int? Live) Switch(string html)
    {
        var numbers = Regex.Matches(html, "data-mode-score(?:=\"(-?\\d*)\")?").Select(m => int.TryParse(m.Groups[1].Value, out int value) ? value : (int?)null).ToArray();
        Assert.Equal(2, numbers.Length);
        return (numbers[0], numbers[1]);
    }

    [Theory]
    [InlineData(1200, 1000, "target", "+200 CP")]
    [InlineData(1000, 1200, "live", "+200 CP")]
    [InlineData(1000, 1000, "even", "0 CP")]
    [InlineData(1000, null, "none", "—")]
    public async Task TheSwitchPointsAtTheBetterSetWithoutWords(int? target, int? live, string better, string lead)
    {
        await using var fixture = new Fixture("en");
        CombatScoreShare? Share(int? value) => value is { } known ? new(known, 0) : null;
        foreach (var compact in new[] { false, true })
        {
            var html = await (await fixture.RenderPart<GearModeSwitch>(null, (nameof(GearModeSwitch.Draft), fixture.Arcana), (nameof(GearModeSwitch.Compact), compact),
                (nameof(GearModeSwitch.TargetScore), Share(target)), (nameof(GearModeSwitch.LiveScore), Share(live)))).Html();
            Assert.Equal((target, live), Switch(html));
            var middle = Regex.Match(html, "<div class=\"sp-delta.*?</div>", RegexOptions.Singleline).Value;
            Assert.Contains($"data-mode-better=\"{better}\"", middle);
            Assert.Equal(better != "none", middle.Contains("<svg"));
            Assert.Equal(lead, WebUtility.HtmlDecode(Regex.Replace(middle, "<[^>]+>", "")).Trim());
        }
    }

    [Fact]
    public async Task EveryTabWithTheSwitchRatesBothModes()
    {
        const int Aura = 17150000;
        await using var fixture = new Fixture("en");
        fixture.Equipment = new(new Dictionary<int, int> { [Aura] = 1 }, [.. Enum.GetValues<ArcanaCard>().Select(card =>
            new OwnedArcanaCard(card, ArcanaSet.For(card)[0].Id, [new(Aura, 1)], false))], 0, 0, true, DateTimeOffset.UnixEpoch);
        var skills = DaevanionCatalog.Default.Skills.Where(s => s.ClassId == "Cleric").ToImmutableDictionary(s => s.Id, s => new OwnSkillLevel(s.Id, 10, 10, new(0, 0, 0, 0, 0)));
        var snapshot = SourceSnapshot() with { Skills = skills, SkillStatus = NetworkCombatSourceStatus.Complete };
        await fixture.Render("skill-planner", snapshot);
        await fixture.Arcana.Edit(Aura, new(20));
        fixture.BoardPlanner.SetTarget("normal", "Critical", 3);
        async Task<(int? Target, int? Live)> Both()
        {
            for (int i = 0; i < 400; i++)
            {
                if (Switch(await fixture.Html()) is { Target: not null, Live: not null } both) return both;
                await Task.Delay(25);
            }
            Assert.Fail(Regex.Match(await fixture.Html(), "<div class=\"sp-mode.*?data-mode-live.*?</button>", RegexOptions.Singleline).Value);
            return default;
        }
        foreach (var section in new[] { "skill-planner", "arcana", "daevanion" })
        {
            await fixture.Choose(section);
            if (section == "daevanion") fixture.BoardPlanner.SetTarget("normal", "Critical", 3);
            var target = await Both();
            await fixture.Page.Click("[data-mode-live]");
            // Both modes say the same, whichever is open.
            Assert.Equal(target, await Both());
            if (Environment.GetEnvironmentVariable("SOULCREST_TARGET_GEAR_HTML") is { Length: > 0 } path) File.WriteAllText(path + ".switch-" + section + ".html", await fixture.Markup());
            await fixture.Page.Click("[data-mode-target]");
            Assert.Equal(target, await Both());
        }
        await fixture.Page.Click("[data-board-tab][data-family='nezekan']");
        Assert.NotNull((await Both()).Live);
        if (Environment.GetEnvironmentVariable("SOULCREST_TARGET_GEAR_HTML") is { Length: > 0 } board) File.WriteAllText(board + ".switch-board.html", await fixture.Markup());
        await fixture.Choose("gear");
        Assert.False(fixture.Arcana.Comparing);
    }

    [Fact]
    public void ATotalIsOnlyRatedForNewInputs()
    {
        var kept = new KeptScore();
        int ratings = 0;
        var scores = new object();
        var guard = WornGuard();
        GearPresentation.Line[] Lines(string target) => [new(target, null, false, null)];
        void Rate(object? input, string target) => kept.Of(() => { ratings++; return new(1, 0); }, input, 5, "set", new GearModeScores.Piece[] { new(guard, guard, Lines(target)) });
        for (int i = 0; i < 5; i++) Rate(scores, "Might");
        Assert.Equal(1, ratings);
        Rate(scores, "Attack"); Assert.Equal(2, ratings);
        Rate(new(), "Attack"); Assert.Equal(3, ratings);
    }

    [Fact]
    public async Task EveryPieceOffersItsEnchantLevelsAndKeepsItsSoulbinds()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.Render("gear", GuardSnapshot());
        string[] Levels(string page) => [.. Regex.Matches(Regex.Match(Card(page, "guard"), "data-gear-level.*?</select>", RegexOptions.Singleline).Value, "<option value=\"(\\d+)\"").Select(m => m.Groups[1].Value)];
        // A worn piece cannot lose levels. No list has numbers before it is reached.
        Assert.Equal(["20", "19", "18", "17"], Levels(html));
        Assert.DoesNotContain("+15 ◆5 · ", Card(html, "guard"));
        Assert.Contains("+15 ◆5 · +", Card(await fixture.Page.Focus("[aria-label='Guard · Enhancement']"), "guard"));

        await fixture.Page.Change("[aria-label='Guard · Enhancement']", "20");
        await Settle(fixture);
        var card = Card(await fixture.Page.Until("data-gear-goal"), "guard");
        Assert.Equal(5, Regex.Matches(card, "<i class=\"filled\"").Count);
        Assert.Contains("Critical Hit", card); Assert.Equal(2, Regex.Matches(card, "sg-line\\s+retained").Count);
        Assert.Equal(20, fixture.Arcana.Build.Gear["guard"].Level);
    }

    [Fact]
    public void ATargetIsReachedOnceTheSameItemIsWornAtItsLevel()
    {
        var worn = WornGuard(); var item = SkillGear.Identify(worn.ItemId)!;
        CharacterEquipmentItem? Target(GearBinding gear, CharacterEquipmentItem? own) => GearExchange.Target("Cleric", "guard", gear, own);
        var plan = GearExchange.Choose(new("", ["Might", "-", "-", "-", "-"]), item, 19);
        Assert.Equal(19, Target(plan, worn)!.Detail.EnchantLevel);
        Assert.Null(Target(plan, worn with { Detail = worn.Detail with { EnchantLevel = 19 } }));
        // Plans from before this function name an item without wanting it instead of the worn one.
        Assert.Null(Target(new("Ancient Spirit Guard", ["-", "-", "-", "-", "-"]), worn));
        Assert.Null(Target(new("Unknown", [], null, 5), worn));
        Assert.Equal(25, Target(new("Ancient Spirit Guard", [], null, 99), worn)!.Detail.EnchantLevel);
        // Other edits of the piece keep the wanted level.
        Assert.Equal(19, GearTargets.SetPhilosopher(plan, "Might").Level); Assert.Equal(19, GearTargets.Clear(plan).Level);
        Assert.Equal(19, TopGearCatalog.Default.Preset("Cleric", "guard", plan, false)!.Level);
        Assert.Equal(plan.Level, System.Text.Json.JsonSerializer.Deserialize<GearBinding>(System.Text.Json.JsonSerializer.Serialize(plan))!.Level);
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<GearBinding>("{\"Item\":\"\",\"Lines\":[]}")!.Level);
        // The scores with a target count the new piece and no longer the worn one.
        var scores = SourceScores(GuardSnapshot()); var target = Target(new("Ancient Spirit Guard", [], null, 20), worn)!;
        var there = scores.Wearing([(worn, target)]); var back = there.Wearing([(target, worn)]);
        Assert.Equal(scores.Counted.OrderBy(s => s.Key), back.Counted.Where(s => scores.Counted.ContainsKey(s.Key)).OrderBy(s => s.Key));
        Assert.NotEqual(scores.Counted.OrderBy(s => s.Key), there.Counted.OrderBy(s => s.Key));
    }

    [Fact]
    public void TryingATargetAndGoingBackKeepsEveryPlannedSoulbind()
    {
        var worn = SkillGear.For("Cleric", "guard").First(i => !i.Absent && i.Slots == 5);
        string[] lines = [.. SkillGear.Options("guard").Take(5)];
        var plan = new GearBinding(worn.Name, lines);
        // A model without a known number of slots takes none of them, one with four slots all but the last.
        foreach (var other in new[] { SkillGear.For("Cleric", "guard").First(i => i.Name == "Spiritforged Guard"), SkillGear.For("Cleric", "guard").First(i => !i.Absent && i.Slots == 4) })
        {
            var chosen = GearExchange.Choose(plan, other, 5);
            Assert.Equal(lines.Take(other.Slots), chosen.Lines); Assert.Equal(lines.Skip(other.Slots), chosen.Dropped!);
            // Another level of the same item changes nothing, and the plan survives a restart.
            Assert.Equal(chosen.Dropped!, GearExchange.Choose(chosen, other, 6).Dropped!);
            var saved = System.Text.Json.JsonSerializer.Deserialize<GearBinding>(System.Text.Json.JsonSerializer.Serialize(chosen))!;
            var back = GearExchange.Undo(saved, worn);
            Assert.Equal(lines, back.Lines); Assert.Null(back.Dropped); Assert.Null(back.Level); Assert.Equal(worn.Name, back.Item);
            Assert.Null(GearTargets.Clear(chosen).Dropped);
        }
        // What was planned again on the target is not planned twice afterwards.
        var four = GearExchange.Choose(plan, SkillGear.For("Cleric", "guard").First(i => !i.Absent && i.Slots == 4), 5);
        var again = GearExchange.Undo(four with { Lines = [lines[4], .. four.Lines.Skip(1)] }, worn);
        Assert.Equal([lines[4], lines[1], lines[2], lines[3], "-"], again.Lines);
    }

    [Fact]
    public async Task TakingOverTheWornSoulbindsKeepsTheTargetItem()
    {
        await using var fixture = new Fixture("en");
        fixture.Arcana.Select("Cleric", null);
        await fixture.Arcana.Bind("guard", new("Ancient Spirit Guard", ["-", "-", "-", "-", "-"], null, 20));
        var html = await fixture.Render("gear", GuardSnapshot());
        Assert.Contains("data-gear-goal", Card(html, "guard"));
        var worn = WornGuard();
        var model = SkillGear.Identify(worn.ItemId)!;
        var target = SkillGear.For("Cleric", "guard").First(i => i.Name == "Ancient Spirit Guard");
        var adopted = GearExchange.Adopt(fixture.Arcana.Build.Gear["guard"], model, target, worn.Detail);
        Assert.Equal(("Ancient Spirit Guard", 20), (adopted.Item, adopted.Level));
        Assert.Equal(GearPresentation.Observed(model, worn.Detail).Lines.Where(l => l != "-"), adopted.Lines.Where(l => l != "-"));
        await fixture.Arcana.Bind("guard", adopted);
        Assert.Null(fixture.Arcana.Problem);
        // Without a target the worn item is planned as before.
        Assert.Equal((model.Name, (int?)null), (GearExchange.Adopt(new("", []), model, null, worn.Detail).Item, GearExchange.Adopt(new("", []), model, null, worn.Detail).Level));
    }

    [Fact]
    public async Task AnOldPlanOfAnEmptySlotIsNoTarget()
    {
        var draft = new ArcanaDraft();
        draft.Select("Cleric", null);
        await draft.Bind("guard", new("Ancient Spirit Guard", ["-", "-", "-", "-", "-"]));
        Assert.Empty(GearExchange.Targets(draft, []));
        await draft.Bind("guard", new("Ancient Spirit Guard", ["-", "-", "-", "-", "-"], null, 20));
        Assert.Single(GearExchange.Targets(draft, []));
    }

    [Fact]
    public void SoulbindsMoveToTheTargetExceptThePhilosopherSlotAndManaStones()
    {
        var guard = WornGuard();
        var worn = guard with { Detail = guard.Detail with { SubStats = [new(1, 12), new(128, 60), new(5, 10), new(3, 9)], SubSkills = [new(17150000, 2), new(17010000, 1)],
            SoulAdditionalSubStats = [new(193, 90)], SoulAdditionalSubSkills = [new(17090000, 1)], Magicstones = ExampleMace().Detail.Magicstones } };
        CharacterEquipmentItem Target(string name) => GearExchange.Target("Cleric", "guard", new(name, [], null, 10), worn)!;
        var larger = Target(SkillGear.For("Cleric", "guard").First(i => !i.Absent && i.Slots >= 6).Name).Detail;
        Assert.Equal(worn.Detail.SubStats, larger.SubStats); Assert.Equal(worn.Detail.SubSkills, larger.SubSkills);
        Assert.Empty(larger.SoulAdditionalSubStats); Assert.Empty(larger.SoulAdditionalSubSkills); Assert.Empty(larger.Magicstones);
        // Fewer slots take over as many as fit, and an unchanged target stays equal so that nothing is calculated again.
        var small = SkillGear.For("Cleric", "guard").First(i => !i.Absent && i.Slots is > 0 and < 6);
        var detail = Target(small.Name).Detail;
        Assert.Equal(small.Slots, detail.SubStats.Length + detail.SubSkills.Length);
        Assert.Equal(Target(small.Name), Target(small.Name));
    }

    [Theory]
    [InlineData(210330053, 20)] // Nuakum Helm +15 with five stars, which a heroic helm at +20 does not have
    [InlineData(210320011, 21)] // Ancient Spirit Helm, compared with itself
    public async Task HeroicItemsStayVisibleEvenWhenTheyAreWeakerAtTheSameLevel(int worn, byte level)
    {
        await using var fixture = new Fixture("en");
        var helm = new CharacterEquipmentItem(worn, WornGuard().Detail with { EquipSlot = 3, EnchantLevel = level });
        var snapshot = SourceSnapshot() with { Equipment = new(new([.. SourceSnapshot().Equipment.Value!.Items, helm]), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") };
        await fixture.Render("gear", snapshot);
        var html = await fixture.Page.Click("[data-gear-exchange='helm']");
        var heroic = SkillGear.For("Cleric", "helm").Where(i => !i.Absent && i.Grade == "Heroic").Select(i => i.Name).ToArray();
        Assert.Contains("Ancient Spirit Helm", heroic); Assert.Subset(Offered(html).ToHashSet(), heroic.ToHashSet());
        Assert.Contains(Regex.Matches(html, "data-picker-change=\"(-?\\d+)\"").Select(m => int.Parse(m.Groups[1].Value)), change => change <= 0);
        Assert.Contains("Tranquility Helm", Offered(html));
    }

    private static CharacterEquipmentItem WornExtra(int id, byte slot, byte level) => new(id, WornGuard().Detail with
    { EquipSlot = slot, EnchantLevel = level, SubStats = slot is 15 or 16 ? [new(128, 40)] : [], SubSkills = [], AdditionalSubStats = [], AdditionalSubSkills = [], SoulAdditionalSubSkills = [] });
    private static CharacterCombatSnapshot ExtraSnapshot() => SourceSnapshot() with
    {
        Equipment = new(new([.. SourceSnapshot().Equipment.Value!.Items, WornGuard(), WornExtra(310440018, 15, 10), WornExtra(310430047, 16, 10), WornExtra(215240001, 17, 5),
            WornExtra(311040001, 22, 5), WornExtra(310900001, 23, 5), WornExtra(310900001, 24, 4)]), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture")
    };

    [Fact]
    public async Task BraceletsBeltAmuletAndRunesCanBeExchangedToo()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.Render("gear", ExtraSnapshot());
        var total = Total(html, "gear");
        foreach (var (slot, names) in new (int, string[])[] { (15, ["Bracelet"]), (16, ["Bracelet"]), (17, ["Noble Belt", "Fighting Spirit Belt"]), (22, ["Revelation Amulet", "Fierce Battle Amulet"]), (23, ["Clash Rune", "Devotion Rune"]), (24, ["Clash Rune", "Devotion Rune"]) })
        {
            html = await fixture.Page.Click($"[data-gear-exchange='slot-{slot}']");
            Assert.Single(Regex.Matches(html, "data-gear-picker="));
            var offered = Offered(html);
            Assert.NotEmpty(offered); Assert.All(offered, name => Assert.Contains(names, name.EndsWith));
            Assert.Equal(SkillGear.ForSlot((byte)slot).Count(i => !i.Absent), offered.Length);
        }
        if (Environment.GetEnvironmentVariable("SOULCREST_TARGET_GEAR_HTML") is { Length: > 0 } picker)
            File.WriteAllText(picker + ".extra.html", await fixture.Page.Click("[data-gear-exchange='slot-22']"));

        // The better bracelet takes over the soulbind; the one on the other arm stays.
        await fixture.Page.Click("[data-gear-exchange='slot-15']");
        await fixture.Page.Click("[data-picker-level='full']");
        await fixture.Page.Click("[data-picker-id='310420003']");
        html = await fixture.Page.Until("data-gear-goal");
        var card = Card(html, "slot-15");
        Assert.Contains("+15 Ludra's Bracelet", card); Assert.DoesNotContain("Liberator", card); Assert.Matches("sg-line\\s+retained", card); Assert.Contains("Critical Hit", card);
        Assert.Contains("Ascension Bracelet", Card(html, "slot-16"));
        Assert.Contains("Target pieces: 1 · +", html); Assert.NotEqual(total, Total(html, "gear"));

        // Names repeat across grades, so the item number is saved.
        await fixture.Page.Click("[data-gear-exchange='slot-17']");
        html = await fixture.Page.Click("[data-picker-id='215230001']");
        Assert.Contains("data-item-level=\"65\"", Card(html, "slot-17")); Assert.Contains("Target pieces: 2 · +", html);
        Assert.Equal(2, fixture.Arcana.AccessoryGoals);
        if (Environment.GetEnvironmentVariable("SOULCREST_TARGET_GEAR_HTML") is { Length: > 0 } path) File.WriteAllText(path + ".extra-target.html", html);

        // The enhancement of a worn piece is a target as well.
        html = await fixture.Page.Change("[data-gear-level='4']", "10");
        Assert.Contains("+10 Clash Rune", Card(html, "slot-24")); Assert.Contains("Target pieces: 3 · +", html);
        foreach (var slot in new[] { 15, 17, 24 }) html = await fixture.Page.Click($"[data-gear-undo='slot-{slot}']");
        Assert.DoesNotContain("data-gear-goal", html); Assert.Equal(total, Total(html, "gear")); Assert.Equal(0, fixture.Arcana.AccessoryGoals);
    }

    [Fact]
    public async Task ABraceletThatReplacesOneWithoutSoulbindsCanBePlanned()
    {
        await using var fixture = new Fixture("en");
        // Liberator Bracelet: a quest item that has no soulbind slots.
        var liberator = WornExtra(310440018, 15, 10) with { Detail = WornExtra(310440018, 15, 10).Detail with { SubStats = [] } };
        var html = await fixture.Render("gear", SourceSnapshot() with { Equipment = new(new([.. SourceSnapshot().Equipment.Value!.Items, liberator]), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") });
        Assert.DoesNotContain("sg-line", Card(html, "slot-15"));
        await fixture.Page.Click("[data-gear-exchange='slot-15']");
        await fixture.Page.Click("[data-picker-id='310420003']");
        html = await fixture.Page.Until("data-gear-goal");
        Assert.Equal(4, Regex.Matches(Card(html, "slot-15"), "class=\"sg-line").Count);
        await fixture.Page.Change("[data-gear-piece='slot-15'] select[aria-label='Slot 1']", "Death [Triniel]");
        html = await fixture.Page.Change("[data-gear-piece='slot-15'] select[aria-label='Slot 4']", "Justice [Nezekan]");
        var card = Card(html, "slot-15");
        Assert.Matches("data-gear-total=\"\\d+\"", card);
        Assert.Equal(2, Regex.Matches(card, "sg-line pending").Count); Assert.Equal(2, Regex.Matches(card, "data-soulbind-target").Count);
    }

    [Fact]
    public void TheHighestTotalCountsEverySoulbindOnceAtItsBestRoll()
    {
        var scores = SourceScores(GuardSnapshot());
        var guard = WornGuard();
        double Total(CharacterEquipmentItem item, params GearPresentation.Line[] plan) => scores.Highest(guard, item, plan)!.Value.Value;
        CharacterEquipmentItem With(params CharacterStatValue[] stats) => guard with { Detail = guard.Detail with { SubStats = [.. stats] } };
        int High(string stat) => SoulbindForecast.RangeOf(guard.ItemId, stat)!.Value.High;
        // A low roll counts like the best one.
        var best = With(new(1, High("Might")), new(128, High("Critical Hit")));
        Assert.Equal(Total(best), Total(With(new(1, 1), new(128, 1))), 6);
        // The 60 of the worn one lie above the table and are not lowered.
        Assert.True(High("Critical Hit") < 60);
        Assert.Equal(scores.Adding(GearStats.Default.Fixed(guard)!.Select(s => (s.Key, (decimal)s.Value)).Append(("STR", High("Might"))).Append(("Critical", 60)),
            GearStats.Default.Fixed(guard)!.Select(s => (s.Key, (decimal)s.Value)).Append(("STR", 12)).Append(("Critical", 60)))!.Value.Value, Total(guard), 6);
        // A planned soulbind replaces the one in its slot, an empty slot gives nothing, and one that only moves counts once.
        var rolls = GearPresentation.Rolls(guard.Detail).ToArray();
        Assert.Equal(Total(With(new(128, 60), new(317, High("Attack")))), Total(guard, new GearPresentation.Line("Attack", rolls[0], false, null), new GearPresentation.Line("-", null, false, null)), 6);
        Assert.Equal(Total(guard), Total(guard, new GearPresentation.Line("Might", null, false, null, true)), 6);
        // Live Gear counts what was rolled, also in the sum of all pieces.
        var weak = With(new(1, 12), new(128, 1));
        Assert.Equal(scores.Rolled(best)!.Value.Value, scores.Highest(best, best)!.Value.Value, 6);
        Assert.Equal(scores.Adding(GearStats.Default.Fixed(guard)!.Select(s => (s.Key, (decimal)s.Value)).Append(("STR", 12)).Append(("Critical", 1)),
            GearStats.Default.Fixed(guard)!.Select(s => (s.Key, (decimal)s.Value)).Append(("STR", 12)).Append(("Critical", 1)))!.Value.Value, scores.Rolled(weak)!.Value.Value, 6);
        Assert.True(scores.Rolled(weak)!.Value.Value < scores.Highest(weak, weak)!.Value.Value);
        Assert.Equal(scores.Rolled(weak)!.Value.Value, GearModeScores.Gear(scores, GearModeScores.Worn([weak]))!.Value.Value, 6);
        // Nothing is made up for an unknown range.
        Assert.Null(scores.Highest(guard, guard, [new GearPresentation.Line("Other", null, false, null)]));
    }

    [Fact]
    public void TheGearTotalRatesASkillOnSeveralPiecesOnce()
    {
        int skill = DaevanionCatalog.Default.Skills.First(s => s.ClassId == "Cleric" && s.Kind == DaevanionSkillKind.Active).Id;
        CharacterStatScores At(int level) => SourceScores(GuardSnapshot() with { Skills = ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(skill, new(skill, level, level, new(0, 0, 0, 0, 0))) });
        double Steps(int from, int to) => CombatSkillShares.Between(skill, from, to)!.Value.Value;
        var plain = WornGuard();
        var carrying = plain with { Detail = plain.Detail with { SubSkills = [new(skill, 1)] } };
        GearModeScores.Piece Piece(CharacterEquipmentItem item, params GearPresentation.Line[] lines) => new(item, item, lines);
        double Gear(CharacterStatScores scores, params GearModeScores.Piece[] pieces) => GearModeScores.Gear(scores, pieces)!.Value.Value;

        // Worn: three pieces hold the levels 14 to 16, not three times the step to 16.
        var high = At(16);
        var stats = Gear(high, Piece(plain), Piece(plain), Piece(plain));
        Assert.Equal(stats + Steps(13, 16), Gear(high, Piece(carrying), Piece(carrying), Piece(carrying)), 6);
        // Planned on three pieces: the levels 12 to 14, not three times the step to 12.
        var low = At(11);
        var planned = Piece(plain, new GearPresentation.Line(skill.ToString(CultureInfo.InvariantCulture), null, false, null));
        Assert.Equal(Gear(low, Piece(plain), Piece(plain), Piece(plain)) + Steps(11, 14), Gear(low, planned, planned, planned), 6);
        // One piece alone is rated like its card.
        Assert.Equal(high.Highest(carrying, carrying)!.Value.Value, Gear(high, Piece(carrying)), 6);
    }

    [Fact]
    public async Task TheTargetTotalWaitsForThePlanOfAutomaticSlots()
    {
        var draft = new ArcanaDraft();
        draft.FollowCharacter("me", 1, "Cleric");
        CharacterEquipmentItem[] items = [WornGuard()];
        GearModeScores.Piece[]? Target() => GearModeScores.Target(draft, items, _ => "");
        // Without automatic slots nothing waits.
        Assert.Single(Target()!);
        var binding = GearPresentation.Binding(draft, "guard", items[0]);
        var edit = draft.Bind("guard", binding with { Lines = [.. binding.Lines.Select(_ => "")] });
        Assert.True(draft.Checking);
        Assert.Null(Target());
        await edit;
        while (draft.Checking) await Task.Delay(10);
        Assert.NotNull(draft.Solution);
        Assert.Single(Target()!);
    }

    [Fact]
    public void AccessoryPlansFitTheSlotsOfTheItemAndKeepChosenTargets()
    {
        var bracelet = WornExtra(310420003, 15, 10);
        Assert.Equal(["", "", "", ""], GearPresentation.AccessoryLines(null, bracelet));
        Assert.Equal(["A", "", "", ""], GearPresentation.AccessoryLines(["A"], bracelet));
        Assert.Equal(["A", "B"], GearPresentation.AccessoryLines(["A", "", "", "B", ""], bracelet)[..2]);
        // The Philosopher slot comes on top of the four.
        Assert.Equal(5, GearPresentation.AccessoryLines(null, bracelet with { Detail = bracelet.Detail with { SoulAdditionalSubStats = [new(7, 9)] } }).Length);
        // A quest bracelet has no slots, so nothing moves to it.
        var target = GearExchange.Target((310440018, 5), bracelet)!;
        Assert.Empty(target.Detail.SubStats); Assert.Empty(GearPresentation.AccessoryLines(["A"], target));
    }

    [Fact]
    public async Task EqualReportsDoNotRateTheTargetPiecesAgain()
    {
        await using var fixture = new Fixture("en");
        fixture.Arcana.Select("Cleric", null);
        await fixture.Arcana.Bind("guard", new("Ancient Spirit Guard", ["-", "-", "-", "-", "-"], null, 20));
        await fixture.Render("gear", ExtraSnapshot());
        await fixture.Page.Click("[data-gear-exchange='slot-15']");
        await fixture.Page.Click("[data-picker-id='310420003']");
        await fixture.Page.Click("[data-gear-exchange='guard']");
        var before = await fixture.Page.Renders<GearValues>();
        var totals = await fixture.Page.Renders<GearTotal>();
        for (var i = 0; i < 20; i++) fixture.Source.Raise();
        await Task.Delay(700);
        Assert.Equal(before, await fixture.Page.Renders<GearValues>());
        Assert.True(totals > 0); Assert.Equal(totals, await fixture.Page.Renders<GearTotal>());
    }

    [Fact]
    public async Task TopGearPresetAsksBeforeReplacingAndMatchesTheCatalog()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        foreach (var job in DaevanionCatalog.Default.Classes.Select(c => c.Id))
        {
            draft.Select(job, null);
            await draft.ApplyTopGear([]);
            Assert.Null(draft.Problem);
            Assert.True(draft.TopGearApplied);
            Assert.Equal(14, draft.Build.Gear.Count);
            foreach (var (piece, gear) in draft.Build.Gear)
            {
                var expected = TopGearCatalog.Default.Preset(job, piece, GearBinding.Empty, false)!;
                Assert.Equal(expected.Item, gear.Item); Assert.Equal(expected.All, gear.All);
            }
        }
        await fixture.Render("gear", DemoSnapshot());
        draft.Select("Cleric", null);
        while (draft.Checking) await Task.Delay(20);
        var chosen = SkillGear.For("Cleric", "cloak").Last(i => !i.Absent);
        await draft.Submit(SkillBuild.Empty.Set(17150000, new(5)).Bind("cloak", new(chosen.Name, [.. Enumerable.Repeat("-", chosen.Slots)])));
        Assert.False(draft.TopGearApplied);
        async Task Apply()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (draft.Checking || await fixture.Page.IsDisabled("[data-top-gear-apply]")) await Task.Delay(20, timeout.Token);
            await fixture.Page.Click("[data-top-gear-apply]");
        }
        await Apply();
        Assert.Contains("Replace current gear?", await fixture.Html());
        Assert.Single(draft.Build.Gear);
        // A change in between asks again.
        await draft.Edit(17150000, new(6));
        await Apply();
        Assert.Single(draft.Build.Gear);
        await Apply();
        Assert.Equal(14, draft.Build.Gear.Count);
        Assert.Equal(chosen.Name, draft.Build.Gear["cloak"].Item);
        Assert.Equal(6, draft.Build.For(17150000).Target);
        Assert.True(draft.TopGearApplied);
        await fixture.Page.Until("data-top-gear-applied");
        await draft.Bind("cloak", GearTargets.Clear(draft.Build.Gear["cloak"]));
        using var changed = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while ((await fixture.Html()).Contains("data-top-gear-applied")) await Task.Delay(20, changed.Token);
    }

    [Fact]
    public async Task TopGearPresetKeepsTheWornItemAndItsPhilosopherSlot()
    {
        var draft = new ArcanaDraft();
        draft.Select("Cleric", null);
        var mace = SeasonTwoMace();
        await draft.ApplyTopGear([mace]);
        var weapon = draft.Build.Gear["weapon"];
        Assert.Equal(SkillGear.Identify(mace.ItemId)!.Name, weapon.Item);
        Assert.Equal(SkillGear.Identify(mace.ItemId)!.Slots, weapon.Lines.Length);
        Assert.NotNull(weapon.Philosopher);
        Assert.Equal(TopGearCatalog.Default.Worn("Cleric", "helm")[0].Item.Name, draft.Build.Gear["helm"].Item);
        // A worn item the catalog does not know is not invented.
        await draft.Submit(SkillBuild.Empty);
        await draft.ApplyTopGear([mace with { ItemId = 110729999 }]);
        Assert.Equal(TopGearCatalog.Default.Worn("Cleric", "weapon")[0].Item.Name, draft.Build.Gear["weapon"].Item);
    }

    private static CharacterEquipmentItem ExampleMace() => new(110730105,
        new(20, 0, 0, 0, 0, 153, false, 1,
            [new(531360003, 128, 2), new(531360003, 104, 3), new(531360003, 193, 3), new(531360003, 193, 3)],
            8, [], [], [new(32, 964), new(1, 32), new(146, 964), new(317, 51), new(282, 1298)],
            [], [], [], [new(318, 98)], [], 0));

    private static CharacterEquipmentItem ExampleEarrings() => new(310230137,
        new(15, 0, 0, 0, 0, 153, false, 12, [], 8, [], [],
            [new(200, 24), new(194, 38), new(298, 21000), new(5, 9), new(312, 20)], [], [], [], [new(3, 11)], [], 0));

    [Fact]
    public async Task GearHistorySeparatesProfilesAndKeepsObservedBindsApartFromTargets()
    {
        await using var fixture = new Fixture("en");
        var snapshot = DemoSnapshot() with
        {
            ProfileId = "fixture",
            Equipment = new(new([ExampleMace() with { InstanceKey = 123456789 }]), NetworkCombatSourceStatus.Partial, true, At, 1, "fixture")
        };
        var item = Assert.Single(GearHistory.Equipped(snapshot));
        Assert.Equal(0, item.InstanceKey);
        Assert.Equal(4, item.Detail.Magicstones.Length);
        Assert.Equal(6, GearPresentation.Rolls(item.Detail).Count());
        var html = await fixture.Render("gear", snapshot);
        Assert.Contains("Splendent Ebony Dragon Lord Mace", html);
        Assert.Contains("(+51)", html);
        Assert.Contains("Weapon Damage Boost", html);
        Assert.Contains("Accuracy", html);
        var rows = GearPresentation.Compare("weapon", ["Might", "Weapon Damage Boost", "Critical Hit", "Attack", "Combat Speed", "Accuracy"], item, 12);
        Assert.Equal(5, rows.Count(r => r.Matched));
        Assert.Equal("Multi-hit Chance", Assert.Single(rows, r => r.Missing).Current!.Name);
        Assert.Equal(6, Regex.Matches(html, "sg-marker\">◆").Count);
        Assert.Empty(fixture.Arcana.Build.Gear);
    }

    private static CharacterEquipmentItem SeasonTwoMace() => ExampleMace() with
    {
        ItemId = 110720007, Detail = ExampleMace().Detail with { ItemLevel = 126, EnchantLevel = 0 }
    };

    [Fact]
    public async Task SeasonTwoCraftedWeaponShowsNameIconAndLevel()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.Render("gear", DemoSnapshot() with
        {
            Equipment = new(new([SeasonTwoMace()]), NetworkCombatSourceStatus.Partial, true, At, 1, "fixture")
        });
        Assert.Contains("Splendent Horned Dragon Lord Mace", html);
        Assert.Contains("data-item-level=\"126\"", html);
        Assert.DoesNotContain("110720007", html);
        Assert.Equal(0, GearPresentation.UnidentifiedItems([SeasonTwoMace(), ExampleEarrings()]));
        Assert.Equal(1, GearPresentation.UnidentifiedItems([SeasonTwoMace() with { ItemId = 110729999 }, ExampleEarrings()]));
    }

    [Theory]
    [InlineData(100530001)]
    [InlineData(100539999)]
    public async Task LoginReplacesManualClassAndGearOffersPlannerSlots(int weaponId)
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("Cleric", null);
        await draft.Bind("weapon", new("", ["Might", "17060000"]));
        var weapon = ExampleMace() with { ItemId = weaponId, Detail = ExampleMace().Detail with
        {
            SubStats = [new(317, 51), new(1, 29), new(318, 12), new(128, 22)], SoulAdditionalSubStats = []
        }};
        var html = await fixture.Render("gear", DemoSnapshot() with
        {
            ProfileId = "second", Generation = 2, ClassId = "Sorcerer",
            Equipment = new(new([weapon]), NetworkCombatSourceStatus.Partial, true, At, 2, "fixture")
        });
        Assert.Equal("Sorcerer", draft.ClassId);
        Assert.Empty(draft.Selection);
        Assert.Empty(draft.Build.Gear);
        if (weaponId == 100530001) Assert.Contains("Leaping Daeva Spellbook", html);
        Assert.Equal(14, Regex.Matches(html, "class=\"sg-philosopher\"").Count);
        Assert.Equal(4, Regex.Matches(html, "class=\"sg-planner\">[^<]*Automatic Skill Slot</option>").Count);
        Assert.Equal(14, Regex.Matches(html, "type=\"checkbox\"( checked)? aria-label=").Count);
        Assert.DoesNotContain("checked aria-label=", html);
        // An open slot keeps its label, but "No target" is no choice in the list.
        Assert.Equal(4, Regex.Matches(html, "<option value=\"-\"").Count);
        Assert.Equal(4, Regex.Matches(html, "<option value=\"-\" hidden").Count);
        Assert.DoesNotContain("data-automatic=\"yes\"", html);
        Assert.DoesNotContain("Judgment Thunder", html);
        draft.Select("Cleric", "Sorcerer");
        draft.FollowCharacter("second", 2, "Sorcerer");
        Assert.Equal("Cleric", draft.ClassId);
        draft.FollowCharacter("second", 3, "Sorcerer");
        Assert.Equal("Sorcerer", draft.ClassId);
        draft.FollowCharacter("first", 4, "Cleric");
        Assert.Equal("17060000", draft.Editing.Gear["weapon"].Lines[1]);
    }

    [Fact]
    public void MissingTargetsTakePriorityOverOptionalRollsEvenWhenFreeSlotsComeFirst()
    {
        var item = ExampleMace();
        var rows = GearPresentation.Compare("weapon",
            ["", "Damage Boost", "Might", "-", "Critical Hit", "Attack", "Accuracy"], item, 12);
        Assert.Equal(3, rows.Count(r => r.Marker == "✓"));
        Assert.Equal(2, rows.Count(r => r.Marker == "↻" && r.Current != null && r.Chance > 0));
        Assert.Single(rows, r => r.Marker == "◆" && r.Retained);
        Assert.Single(rows, r => r.Marker == "" && r.Current == null);
        Assert.Equal(6, rows.Select(r => r.Current).OfType<GearPresentation.Roll>().Distinct().Count());
    }

    private static CharacterEquipmentItem PhilosopherMace(ushort extra, int skill = 0) => ExampleMace() with
    {
        Detail = ExampleMace().Detail with
        {
            SubStats = [new(317, 51), new(1, 29)], SubSkills = [new(17150000, 1)],
            SoulAdditionalSubStats = skill > 0 ? [] : [new(extra, 12)],
            SoulAdditionalSubSkills = skill > 0 ? [new(skill, 1)] : []
        }
    };

    [Fact]
    public void PhilosopherTargetCountsOnlyInItsOwnSlot()
    {
        var item = PhilosopherMace(318);
        GearPresentation.Line[] Rows(params string[] targets) =>
            GearPresentation.Compare("weapon", targets, item, 12, targets.Length - 1);
        var rows = Rows("Attack", "Might", "17150000", "Accuracy");
        Assert.All(rows, row => Assert.True(row.Matched));
        // Attack is worn, but in a normal slot.
        rows = Rows("-", "Might", "17150000", "Attack");
        Assert.True(rows[3] is { Missing: true, Misplaced: true, Current.Name: "Accuracy", Chance: > 0 });
        Assert.Equal("Attack", rows[0].Current!.Name);
        // The Philosopher roll never fulfils a normal target either.
        rows = Rows("Accuracy", "Might", "17150000", "-");
        Assert.True(rows[0] is { Missing: true, Misplaced: true, Current.Name: "Attack" });
        Assert.True(rows[3] is { Retained: true, Current.Name: "Accuracy" });
    }

    [Fact]
    public async Task ShownSoulbindCanBeConfirmedAsTarget()
    {
        var item = PhilosopherMace(318);
        var rows = GearPresentation.Compare("weapon", ["-", "", "17060000", "-"], item, 12, 3);
        // Worn soulbinds become targets; a planned automatic skill is confirmed as shown.
        Assert.Equal("Might", GearPresentation.Confirmable("", rows[1], []));
        Assert.Equal("17060000", GearPresentation.Confirmable("", rows[2], []));
        Assert.Equal("Accuracy", GearPresentation.Confirmable("-", rows[3], []));
        Assert.Null(GearPresentation.Confirmable("-", rows[3], ["Accuracy"]));
        var done = GearPresentation.Compare("weapon", ["Attack", "-"], item, 12, 1);
        Assert.Null(GearPresentation.Confirmable("Attack", done[0], []));
        Assert.Null(GearPresentation.Confirmable("-", GearPresentation.Compare("weapon", ["-", "-"], null, 12, 1)[0], []));

        await using var fixture = new Fixture("en");
        fixture.Arcana.Select("", "Cleric");
        await (await fixture.RenderGear(active: true, [item])).Change("select[aria-label='Weapon · Philosopher']", "confirm:Accuracy");
        Assert.Equal(["-", "-", "-", "-", "-", "Accuracy"], fixture.Arcana.Build.Gear["weapon"].All);
    }

    [Fact]
    public void ManastonesUseTheirInGameColourAndValue()
    {
        (ushort Stat, byte Grade, string Colour, string Value)[] guard =
            [(128, 2, "legend", "+10"), (199, 3, "unique", "+80"), (255, 1, "rare", "+10"), (193, 3, "unique", "+160")];
        foreach (var (stat, grade, colour, value) in guard)
        {
            var stone = new CharacterMagicstone(531360004, stat, grade);
            Assert.Equal((colour, value), (GearPresentation.StoneRarity(stone), GearPresentation.StoneValue(stone)));
        }
        Assert.Equal("", GearPresentation.StoneRarity(new(531360004, 128, 9)));
        foreach (var (stat, value) in new[] { ("AmplifyBackAttack", "+1%"), ("AmplifyFrontAttack", "+1%"), ("PvPAmplifyDamage", "+2%") })
            Assert.Equal(value, GearPresentation.StoneValue(new(511351003, NativeId(stat), 3)));
    }

    [Fact]
    public void AutomaticSkillsAreShownWhereTheyAreWorn()
    {
        var item = PhilosopherMace(0, 17060000);
        var gear = new GearBinding("", ["", "Might"], "");
        Assert.Equal(["17150000", "Might", "17060000"], GearPresentation.Targets(gear, [17060000, 0, 17150000], item));
        Assert.Equal(["17150000", "Might", ""], GearPresentation.Targets(gear, [0, 0, 17150000], item));
        // A skill fixed by the user stays in the slot it was chosen for.
        gear = new("", ["17060000", "Might"], "17150000");
        Assert.Equal(gear.All, GearPresentation.Targets(gear, [17060000, 0, 17150000], item));
    }

    [Fact]
    public async Task PhilosopherSlotFollowsTheWornItemUntilItIsSwitchedOff()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("", "Cleric");
        var item = PhilosopherMace(318);
        var binding = GearPresentation.Binding(draft, "weapon", item);
        Assert.Null(binding.Philosopher);
        Assert.True(GearTargets.PhilosopherActive(binding, GearPresentation.HasPhilosopher(item)));
        var snapshot = DemoSnapshot() with
        {
            Equipment = new(new([item]), NetworkCombatSourceStatus.Partial, true, At, 1, "fixture")
        };
        var html = await fixture.Render("gear", snapshot);
        Assert.Single(Regex.Matches(html, "type=\"checkbox\" checked aria-label="));
        await draft.Bind("weapon", GearTargets.SetPhilosopher(binding, "-"));
        html = await fixture.Render("gear", snapshot);
        Assert.DoesNotMatch("type=\"checkbox\" checked aria-label=", html);
        Assert.DoesNotContain("Weapon · Philosopher\"", html);
        Assert.Contains("Accuracy", html);
    }

    [Fact]
    public async Task PhilosopherCheckboxAndTargetChangeThePlan()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("", "Cleric");
        await draft.Bind("ring1", new("", ["Critical Hit", "Might"]));
        var view = await fixture.RenderGear(active: true);
        await view.Change("input[aria-label='Ring I: Philosopher · Slot active']", true);
        Assert.Equal("", draft.Build.Gear["ring1"].Philosopher);
        await view.Change("select[aria-label='Ring I · Philosopher']", "Might");
        Assert.Equal(["Critical Hit", "", "Might"], draft.Build.Gear["ring1"].All);
        await view.Change("input[aria-label='Ring I: Philosopher · Slot active']", false);
        Assert.Equal("-", draft.Build.Gear["ring1"].Philosopher);
    }

    [Fact]
    public async Task WornItemWithMoreSlotsThanThePlanCanBePlannedCompletely()
    {
        // Ancient Spirit Helm: five slots. The saved plan still belongs to the four slots of the previous helm.
        var helm = SpiritHelm();
        await using var fixture = new Fixture("en");
        fixture.Arcana.Select("", "Cleric");
        var plan = new GearBinding("Nuakum Helm", ["Double Chance", "Attack increase", "17730000", "17800000"], "Attack");
        async Task Choose(string value)
        {
            await fixture.Arcana.Bind("helm", plan);
            await (await fixture.RenderGear(active: false, [helm])).Change("select[aria-label='Helm · Accuracy']", value);
        }
        await Choose("Perfect Resist");
        var saved = fixture.Arcana.Build.Gear["helm"];
        Assert.Equal("Ancient Spirit Helm", saved.Item);
        Assert.Equal([.. plan.Lines, "Perfect Resist", "Attack"], saved.All);
        await Choose("confirm:Accuracy");
        Assert.Equal([.. plan.Lines, "Accuracy", "Attack"], fixture.Arcana.Build.Gear["helm"].All);
    }

    private static CharacterEquipmentItem SpiritHelm() => ExampleMace() with { ItemId = 210320011, Detail = ExampleMace().Detail with
    {
        EquipSlot = 3, SubStats = [new(235, 1901), new(128, 34), new(318, 46)], SubSkills = [new(17730000, 1), new(17800000, 1)],
        SoulAdditionalSubStats = [], SoulAdditionalSubSkills = []
    } };

    [Fact]
    public void ASoulbindForecastComparesBothEndsOfTheRollWithTheWornOne()
    {
        var (scores, helm) = (SourceScores(), SpiritHelm());
        var accuracy = GearPresentation.Rolls(helm.Detail).Single(roll => roll.Name == "Accuracy");
        var loss = scores.Roll(accuracy)!.Value.Value;
        var resist = SoulbindForecast.Of(scores, helm, accuracy, "Perfect Resist")!;
        // Client table: 4.27 to 4.98 percent on this helm. Measured on 2026-12-29: 86 for 4.34 percent, 306 for Accuracy 46 with 9.3 percent more.
        Assert.Equal("4.3–5%", resist.Amount.Replace(',', '.'));
        Assert.InRange(resist.Low.Value, 80, 90);
        Assert.InRange(resist.High.Value, 95, 105);
        Assert.Equal((-1, "loss"), (resist.Sign, resist.Css));
        Assert.Equal(CombatScoreShareText.Range(resist.Low.Value - loss, resist.High.Value - loss, true, false), resist.Difference);
        Assert.Equal((0d, 0d), (SoulbindForecast.Of(scores, helm, accuracy, "Status Effect Resist")!.Low.Value, SoulbindForecast.Of(scores, helm, accuracy, "Willpower")!.High.Value));
        Assert.Equal(1, SoulbindForecast.Of(scores, helm, accuracy, "Incoming Heal")!.Sign);
        // Percent of attack works on the attack without the replaced flat attack.
        var attack = accuracy with { Name = "Attack", Stat = 317, Raw = 30 };
        var alone = SoulbindForecast.Of(scores, helm, null, "Attack increase")!;
        Assert.True(SoulbindForecast.Of(scores, helm, attack, "Attack increase")!.High.Value < alone.High.Value);
        Assert.Null(SoulbindForecast.Of(scores, helm, accuracy, "Move Speed"));
        Assert.Null(SoulbindForecast.Of(scores, helm with { ItemId = 1 }, accuracy, "Perfect Resist"));
        Assert.Equal("100 CP", SoulbindForecast.Of(scores, helm, accuracy, "17790000")!.Score);
    }

    [Fact]
    public void EveryStatOfAKnownPieceHasARollRange()
    {
        foreach (var item in SkillGear.Items.Where(item => !item.Absent))
            foreach (var id in item.Ids)
                if (GearStats.Default.Rolls(id) is { } ranges)
                    // Two old series can roll only a part of the list; the others have a range for every choice.
                    Assert.True(item.Level == 45 || !item.Attributes.Except(ranges.Keys.Select(GearPresentation.Stat)).Any(), item.Name);
        Assert.Equal([1901, 2193], GearStats.Default.Rolls(210320011)![235]);
    }

    [Fact]
    public void ForecastsAreCalculatedOncePerStateAndOnlyForWhatIsShown()
    {
        var (scores, helm, forecasts) = (SourceScores(), SpiritHelm(), new SoulbindForecasts());
        var accuracy = GearPresentation.Rolls(helm.Detail).Single(roll => roll.Name == "Accuracy");
        string[] stats = ["HP", "Attack", "Perfect Resist"];
        void Draw(CharacterStatScores now)
        {
            Assert.True(forecasts.Ordered(now, helm));
            Assert.Equal(["Attack", "Perfect Resist", "HP"], forecasts.Order(now, helm, stats));
            Assert.NotNull(forecasts.Row(now, helm, accuracy, "Attack"));
            foreach (var stat in stats) forecasts.Choice("helm/1", helm, accuracy, stat);
        }
        for (int i = 0; i < 50; i++) Draw(scores);
        Assert.Equal(3 + 1, forecasts.Calculations);
        // The same item from another message counts as the same.
        Assert.NotNull(forecasts.Row(scores, helm with { }, accuracy with { }, "Attack"));
        Assert.Equal(4, forecasts.Calculations);
        forecasts.Use("helm/1", scores);
        for (int i = 0; i < 50; i++) Draw(scores);
        Assert.Equal(4 + 3, forecasts.Calculations);
        // New values of the character: the shown row only. The open list keeps its numbers.
        var next = SourceScores();
        for (int i = 0; i < 50; i++) Draw(next);
        Assert.Equal(7 + 1, forecasts.Calculations);
        // An open list covers the rows below it. The pointer over those must neither take its numbers nor calculate them again.
        forecasts.Point("helm/2", next);
        Assert.NotNull(forecasts.Choice("helm/1", helm, accuracy, "Attack"));
        Assert.NotNull(forecasts.Choice("helm/2", helm, accuracy, "Attack"));
        forecasts.Point("helm/3", next);
        Assert.Null(forecasts.Choice("helm/2", helm, accuracy, "Attack"));
        Assert.NotNull(forecasts.Choice("helm/1", helm, accuracy, "Attack"));
        Assert.Equal(8 + 1, forecasts.Calculations);
        // The soulbind of the slot has its own value and combat score, without a further calculation.
        Assert.Equal($"{accuracy.Value} · {CombatScoreShareText.Text(scores.Roll(accuracy))}", forecasts.Held("helm/1", accuracy, "Accuracy"));
        Assert.Null(forecasts.Held("helm/1", accuracy, "Attack"));
        Assert.Null(forecasts.Held("helm/2", accuracy, "Accuracy"));
        Assert.Equal(9, forecasts.Calculations);
    }

    [Fact]
    public async Task OnlyTheSoulbindListUnderThePointerGetsNumbersAndNoneIsSortedAgain()
    {
        await using var fixture = new Fixture("en");
        fixture.Arcana.Select("", "Cleric");
        await fixture.Arcana.Bind("helm", new("Ancient Spirit Helm", ["Perfect Resist", "-", "-", "17730000", "17800000"]));
        var view = await fixture.RenderGear(active: false, [SpiritHelm()], SourceScores());
        static string List(string html, string name) => Regex.Match(html, "<select[^>]*aria-label=\"" + name + "\"[^>]*>.*?</select>(<span class=\"sg-name\".*?</span>)?", RegexOptions.Singleline).Value;
        static (string Value, string Text)[] Options(string html, string name) => Regex.Matches(List(html, name), "<option[^>]*?value=\"([^\"]*)\"[^>]*>([^<]*)</option>")
            .Select(option => (option.Groups[1].Value, option.Groups[2].Value)).ToArray();
        static (string Value, string Name) Closed(string html, string name) => (Regex.Match(List(html, name), "<option[^>]*?value=\"([^\"]*)\"[^>]* selected").Groups[1].Value,
            Regex.Match(List(html, name), "class=\"sg-name\"[^>]*>([^<]*)<").Groups[1].Value);

        var html = await view.Html();
        var (first, second) = (Options(html, "Helm · 1"), Options(html, "Helm · 2"));
        Assert.NotEmpty(first); Assert.NotEmpty(second);
        Assert.DoesNotContain(first.Concat(second), option => option.Text.Contains(" CP"));
        html = await view.PointAt("select[aria-label='Helm · 1']");
        var opened = Options(html, "Helm · 1");
        Assert.Equal(first.Select(option => option.Value), opened.Select(option => option.Value));
        // The closed list keeps the short name; the target and the soulbind of the slot have their numbers in the open one.
        // The entry itself stays chosen, so the list opens at it and choosing it again changes nothing.
        Assert.Equal(("Perfect Resist", "Perfect Resist"), Closed(html, "Helm · 1"));
        Assert.Matches(@"^Perfect Resist · .*%.* · .* CP · Current target$", opened.Single(option => option.Value == "Perfect Resist").Text);
        Assert.Single(opened, option => option.Text.EndsWith(" CP · Current", StringComparison.Ordinal));
        Assert.Matches(@"^Attack · 22–32 · .* CP$", opened.Single(option => option.Value == "Attack").Text);
        Assert.Equal(second, Options(html, "Helm · 2"));
        // The pointer moves within the open list and thereby over the row it covers.
        await view.Focus("select[aria-label='Helm · 1']");
        Assert.Equal(opened, Options(await view.PointAt("select[aria-label='Helm · 2']"), "Helm · 1"));
    }

    [Fact]
    public void EveryPieceShowsNumbersForEverySoulbindItCanRollAndForTheWornOne()
    {
        var scores = SourceScores();
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        int checkedPieces = 0;
        foreach (var id in SkillGear.Items.Where(item => !item.Absent && item.Level != 45).Select(item => item.Ids[0]).Concat(SkillGear.Items.SelectMany(item => item.Ids).Where(id => GearStats.Default.Rolls(id) is not null && SkillGear.Identify(id)?.Type is "accessory" or "bracelet")).Distinct())
        {
            if (GearStats.Default.Rolls(id) is not { } ranges) { missing.Add($"{SkillGear.Identify(id)!.Type}: {SkillGear.Identify(id)!.Name} has no ranges"); continue; }
            checkedPieces++;
            var item = SpiritHelm() with { ItemId = id };
            var forecasts = new SoulbindForecasts();
            forecasts.Use("list", scores);
            foreach (var stat in SkillGear.Identify(id)!.Attributes)
            {
                if (forecasts.Choice("list", item, null, stat) is null) missing.Add($"{SkillGear.Identify(id)!.Type}: {stat}");
                if (SoulbindForecast.RangeOf(id, stat) is { } range
                    && forecasts.Held("list", new GearPresentation.Roll(stat, "1") { Stat = range.Id, Raw = range.Low }, stat)?.EndsWith(" CP", StringComparison.Ordinal) != true)
                    missing.Add($"{SkillGear.Identify(id)!.Type}: worn {stat}");
            }
        }
        Assert.True(checkedPieces > 100, checkedPieces.ToString());
        // Nothing that Intelligence raises has a proven contribution, so it stays without a number.
        Assert.DoesNotContain(missing, entry => !entry.EndsWith("Intelligence", StringComparison.Ordinal));
        // Worn, it must not take the numbers of the other entries away; they show their score instead of a difference.
        var ring = SkillGear.Items.First(item => item.Type == "ring" && !item.Absent && item.Level != 45);
        var intelligence = SoulbindForecast.RangeOf(ring.Ids[0], "Intelligence")!.Value;
        var known = SoulbindForecast.Of(scores, SpiritHelm() with { ItemId = ring.Ids[0] }, new("Intelligence", "1") { Stat = intelligence.Id, Raw = intelligence.Low }, "Might")!;
        Assert.Equal((false, 0, known.Score), (known.Comparable, known.Sign, known.Difference));
    }

    [Fact]
    public async Task GearShowsStatsBeforeFixedAndAutomaticSkillsWithoutChangingSlotIndices()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("", "Cleric");
        string[] lines = ["17150000", "Attack", "", "Might"];
        await draft.Bind("weapon", new("", lines, "Accuracy"));
        var html = await fixture.Render("gear", DemoSnapshot());
        var labels = Regex.Matches(html, "aria-label=\"Weapon · ([^\"]+)\"")
            .Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(new[] { "2", "4", "1", "3", "Philosopher" }, labels);
        Assert.Equal(lines, draft.Build.Gear["weapon"].Lines);
    }

    [Fact]
    public async Task GearCountsPlannerSkillsOnTheirAssignedPieceWithoutPinningThem()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("", "Cleric");
        var mace = ExampleMace();
        mace = mace with { Detail = mace.Detail with { SubStats = [], SubSkills = [new(17150000, 1)] } };
        var snapshot = DemoSnapshot() with
        {
            Equipment = new(new([mace]), NetworkCombatSourceStatus.Partial, true, At, 1, "fixture")
        };
        await draft.Submit(new(new() { [17150000] = new(Gear: 1), [17060000] = new(Gear: 1) },
            new() { ["weapon"] = new("", [""], "") }));
        var html = await fixture.Render("gear", snapshot);
        Assert.Contains("Skills 1/2", html);
        Assert.Equal(2, Regex.Matches(html, "data-automatic=\"yes\"").Count);
        Assert.Contains("Automatic Skill Slot", html);
        Assert.Contains("roll done\" data-planned-skill=\"17150000", html);
        Assert.Contains("roll pending\" data-planned-skill=\"17060000", html);
        Assert.Equal(2, Regex.Matches(html, "data-planned-skill=").Count);
        Assert.All(draft.Build.Gear["weapon"].All, line => Assert.Empty(line));
        Assert.DoesNotContain("data-source-equipment-entry", html);
        Assert.DoesNotContain("Observed equipment", html);
    }

    private static SkillBuild ExamplePlan() => new(new()
    {
        [17150000] = new(20, Board: 4), [17060000] = new(16), [17120000] = new(16), [17040000] = new(20), [17010000] = new(12)
    }, new()
    {
        ["weapon"] = new("Archon High Commander Mace", ["Attack", "Accuracy", "", "", ""]),
        ["guard"] = new("Archon High Commander Guard", ["Might", "Attack", "", "", ""]),
        ["ring1"] = new("Splendent Ebony Dragon Lord Ring",
            ["Might", "Attack", "17120000", "17150000", "17060000"], "17040000"),
        ["ring2"] = new("Ancient Spirit Ring", ["Attack", "Critical Hit", "", "", ""])
    });

    [Fact]
    public async Task SkillPlannerSeparatesUsedAndAvailableActiveAndPassiveBindings()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("", "Cleric");
        await draft.Submit(new(new() { [17060000] = new(Gear: 1) }, new()
        {
            ["weapon"] = new("", ["Attack", "", "-"], ""),
            ["top"] = new("", ["Might", "17740000", ""], ""),
        }));
        Assert.NotNull(draft.Solution);
        Assert.Equal((1, 2), draft.SoulbindBudget(SkillGear.Active));
        Assert.Equal((1, 3), draft.SoulbindBudget(SkillGear.Passive));
        var html = await fixture.Render("skill-planner", DemoSnapshot());
        Assert.Contains("Active Skill-Soulbinds</small><strong>1 <small>/ 2", html);
        Assert.Contains("Passive Skill-Soulbinds</small><strong>1 <small>/ 3", html);
        Assert.Contains("Active 1/2 · Passive 1/3", await fixture.Choose("gear"));
    }

    [Fact]
    public async Task SkillPlannerAsksForAutomaticSlotsUntilOneExists()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("", "Cleric");
        Assert.Contains("data-planner-setup", await fixture.Render("skill-planner", DemoSnapshot()));
        // Fixed skills and a switched-off Philosopher slot leave nothing to assign.
        await draft.Bind("weapon", new("", ["17150000", "Attack", "-"], "-"));
        var html = await fixture.Render("skill-planner", DemoSnapshot());
        Assert.Contains("cannot change them", html);
        await draft.Bind("ring1", new("", ["Might"], ""));
        Assert.DoesNotContain("data-planner-setup", await fixture.Render("skill-planner", DemoSnapshot()));
        await draft.Bind("ring1", new("", ["Might"], "-"));
        await fixture.Render("skill-planner", DemoSnapshot());
        Assert.Contains("data-workspace-section=\"gear\"", await fixture.Page.Click("[data-open-gear]"));
        Assert.Equal(["gear"], fixture.ChangedSections);
    }

    [Fact]
    public async Task SkillPlannerSharesTargetsAndGearWithTheWorkspace()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("", "Cleric");
        await draft.Submit(ExamplePlan());
        var html = await fixture.Render("skill-planner", DemoSnapshot());
        Assert.Contains("data-skill-planner", html);
        Assert.Contains("data-board-minimum", html);
        Assert.Equal(22, Regex.Matches(html, "data-planner-skill=").Count);
        Assert.Equal(12, Regex.Matches(html, "data-milestone=\"20\"").Count);
        Assert.Contains("Skill points", html);
        html = await fixture.Choose("arcana");
        Assert.DoesNotContain("data-gear-piece=", html);
        Assert.DoesNotContain("data-board-minimum", html);
        html = await fixture.Choose("gear");
        Assert.Equal(14, Regex.Matches(html, "data-gear-piece=").Count);
        Assert.Contains("data-item-level=\"102\"", html);
        Assert.Contains("skill-gear/", html);
        Assert.Contains("sg-line extra roll", html);
        Assert.Contains("Divine Aura", html);
        Assert.Contains("Skill Planner", await fixture.Choose("gear"));
        Assert.Contains("sp-summary", await fixture.Choose("stat-overview"));
    }

    /// <summary>The Pantheon tab with an invented collection in both themes: placed pieces, opened God Stat and calculator.</summary>
    [DiagnosticTheory]
    [Trait("Category", "Diagnostic")]
    [InlineData("de")]
    [InlineData("en")]
    public async Task ExportPantheonWithSampleData(string language)
    {
        var repository = TestPrerequisites.RepositoryRoot;
        var folder = Path.GetFullPath(TestPrerequisites.RequiredValue("SOULCREST_PANTHEON_UI_EXPORT"));
        Assert.StartsWith(Path.GetFullPath(Path.Combine(repository, "output", "social-media")) + Path.DirectorySeparatorChar, folder, StringComparison.OrdinalIgnoreCase);
        var owned = PantheonCatalog.Default.Items.Where(item => item.IncludesFaction(Factions.Asmodian) && item.IconPath.Length > 0).Where((_, index) => index % 5 is not (1 or 3)).ToArray();
        var placed = PantheonPlanner.Solve(owned.Where(item => item.Grade < 5 || item.Id % 2 == 0).ToArray(), new Dictionary<string, int> { ["Wisdom"] = 40, ["Time"] = 30 }).Items;
        var decorations = owned.ToImmutableDictionary(item => item.Id, _ => (byte)0);
        foreach (var place in PantheonPlace.Planned(placed, PantheonSnapshot.Empty).Where(place => place.Item is not null)) decorations = decorations.SetItem(place.Item!.Id, (byte)place.Slot.Id);
        var sample = PantheonStateService.Project("sample", decorations, At, PantheonSourceKind.Saved);
        await using var fixture = new Fixture(language);
        var wwwroot = Path.Combine(repository, "src", "Soulcrest.App", "wwwroot");
        Directory.CreateDirectory(folder);
        await fixture.Render("pantheon", SourceSnapshot(), Factions.Asmodian);
        await fixture.Show(sample);
        await Save("worn");
        await fixture.Page.Click("[data-pantheon-stat='Destruction']");
        await Save("stat");
        await fixture.Page.Click("[data-pantheon-view='calculator']");
        await fixture.Page.Click("[data-pantheon-max='Illusion']");
        await fixture.Page.Click("[data-pantheon-stat='Illusion']");
        await Save("plan");

        async Task Save(string name)
        {
            var html = await fixture.Markup();
            Assert.DoesNotContain("FixtureHiddenIdentity", html);
            var styles = string.Concat(Regex.Matches(File.ReadAllText(Path.Combine(wwwroot, "index.html")), "<link[^>]+rel=\"stylesheet\"[^>]*>").Select(match => match.Value));
            foreach (var theme in AppThemeDefinition.All)
                File.WriteAllText(Path.Combine(folder, $"{name}-{theme.Id}-{language}.html"), $"<!doctype html><html lang=\"{language}\" data-app-theme=\"{theme.Id}\"><head><meta charset=\"utf-8\"><base href=\"{new Uri(wwwroot + Path.DirectorySeparatorChar).AbsoluteUri}\">"
                    + styles + "<style>:root{" + theme.CssVariables + "}html,body{margin:0;height:auto;overflow:auto;background:var(--bg)}.cw-workspace{height:auto;overflow:visible}</style></head><body>" + html + "</body></html>");
        }
    }

    [DiagnosticTheory]
    [Trait("Category", "Diagnostic")]
    [InlineData("de")]
    [InlineData("en")]
    public async Task ExportAnonymousProductionWorkspace(string language)
    {
        var folder = Path.GetFullPath(TestPrerequisites.RequiredValue("SOULCREST_COMBAT_WORKSPACE_UI_EXPORT"));
        var repository = TestPrerequisites.RepositoryRoot;
        Assert.StartsWith(Path.GetFullPath(Path.Combine(repository, "output", "social-media")) + Path.DirectorySeparatorChar,
            folder, StringComparison.OrdinalIgnoreCase);
        await using var fixture = new Fixture(language);
        var budget = CombatEffectCatalog.Default.NativeExpPointQualification;
        var shown = DemoSnapshot(new Dictionary<ushort, int>
        {
            [7] = 51, [8] = 63, [9] = 50, [10] = 52, [11] = 76,
            [13] = 76, [14] = 38, [15] = 31, [16] = 25, [17] = 38, [3] = 17, [158] = 1240, [159] = 960,
            [592] = 40, [589] = 30, [569] = 25, [164] = 12, [177] = 2500, [184] = 150, [399] = 18, [241] = 500, [148] = 250
        }, omitsZeroKeys: true) with { ActivatedBoards = new(new(ImmutableDictionary<int, ImmutableHashSet<int>>.Empty.Add(71,
                ImmutableHashSet.Create(710113, 710112, 710111, 710110, 710095, 710080, 710065, 710050, 710035))),
                NetworkCombatSourceStatus.Partial, true, At, 1, "fixture"),
            Equipment = new(new([SeasonTwoMace() with { Detail = SeasonTwoMace().Detail with { AdditionalSubStats = [new(425, 1140), new(426, 290)] } }, ExampleEarrings()]), NetworkCombatSourceStatus.Partial, true, At, 1, "fixture"), Skills = ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(DemoDefensePassive, new(DemoDefensePassive, 1, 1, null)), SkillStatus = NetworkCombatSourceStatus.Complete, CombatLevel = budget.RequiredCombatLevel, ConquerorLevel = budget.RequiredConquerorLevel,
            NativePoints = new(new(ImmutableDictionary<byte, ushort>.Empty.Add(1, 300).Add(4, 45),
                ImmutableDictionary<byte, ushort>.Empty.Add(1, (ushort)(376 - CombatEffectCatalog.Default.NormalBasePointsAt(45)!.Value)).Add(4, 45)), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") };
        await fixture.Render(snapshot: shown, faction: Factions.Asmodian);
        var wwwroot = Path.Combine(repository, "src", "Soulcrest.App", "wwwroot");
        var css = string.Join("\n", new[] { "css/app.css", "combat-score-calculator.css", "daevanion-board.css", "pantheon.css", "css/arcana.css", "css/skill-planner.css", "css/board-planner.css", "genus-insight.css" }
            .Select(file => File.ReadAllText(Path.Combine(wwwroot, file))));
        var baseUri = new Uri(wwwroot + Path.DirectorySeparatorChar).AbsoluteUri;
        Directory.CreateDirectory(folder);
        // A new user without automatic slots sees the setup hint.
        await fixture.Choose("skill-planner");
        await Task.Delay(4000);
        var setup = await fixture.Markup();
        Assert.Contains("data-planner-setup", setup); Assert.DoesNotContain("workspace-profile", setup);
        File.WriteAllText(Path.Combine(folder, "workspace-planner-setup-" + language + ".html"), Page(setup));
        await using (var collection = new Fixture(language))
            foreach (var section in new[] { "titles", "wings", "achievements" })
            {
                await collection.Render(section, CollectionSnapshot(), Factions.Asmodian);
                File.WriteAllText(Path.Combine(folder, "workspace-" + section + "-" + language + ".html"), Page(await collection.Markup()));
            }
        await using (var scored = new Fixture(language))
        {
            scored.Arcana.Select("Cleric", null);
            foreach (var (section, state) in new (string, object)[] { ("pets", ScoredPets()), ("genus-insight", ScoredPresets()), ("pantheon", ScoredPantheon()) })
            {
                await scored.Render(section, SourceSnapshot(), Factions.Asmodian);
                await scored.Show(state);
                if (section == "genus-insight") await scored.Page.Click("[data-genus-preset='2']");
                File.WriteAllText(Path.Combine(folder, "score-" + section + "-" + language + ".html"), Page(await scored.Markup()));
            }
            await scored.Render(snapshot: SourceSnapshot(), open: AllValues);
            await scored.Show(ScoredPets());
            await scored.Show(ScoredPantheon());
            File.WriteAllText(Path.Combine(folder, "score-stat-overview-" + language + ".html"), Page(await scored.Markup()));
            foreach (var section in new[] { "gear", "arcana", "daevanion", "skill-planner" })
            {
                await scored.Render(section, SourceSnapshot(), Factions.Asmodian);
                if (section == "daevanion")
                {
                    foreach (var (stat, count) in new[] { ("Critical", 24), ("HPMax", 18), ("CombatSpeed", 2) }) scored.BoardPlanner.SetTarget("normal", stat, count);
                    scored.BoardPlanner.SetPoints("normal", 200);
                    await DaevanionBoardPlannerTests.Settled(scored.BoardPlanner, "normal");
                    await Task.Delay(300);
                }
                File.WriteAllText(Path.Combine(folder, "score-" + section + "-" + language + ".html"), Page(await scored.Markup()));
            }
            await scored.OpenBoard(SourceSnapshot(), "nezekan", SourceScores());
            await Task.Delay(1500);
            File.WriteAllText(Path.Combine(folder, "score-board-" + language + ".html"), Page(await scored.LastBoard()));
        }
        foreach (var section in new[] { "stat-overview", "gear", "daevanion", "pantheon", "skill-planner", "arcana" })
        {
            if (section is "skill-planner" or "gear" or "daevanion")
            {
                fixture.Arcana.Select("Cleric", null);
                fixture.Arcana.ShowMaxima();
                fixture.Arcana.ShowArcanaMaxima();
                var demo = ExamplePlan();
                if (section == "gear")
                {
                    demo = new(new() { [17060000] = new(Gear: 1) }, new()
                    {
                        ["weapon"] = new("Splendent Horned Dragon Lord Mace",
                            ["Weapon Damage Boost", "", "Multi-hit Chance", "", "Combat Speed"], "Damage Boost"),
                        ["ring1"] = new("Splendent Ebony Dragon Lord Ring", ["Might", "Attack", "", "", "-"], "Critical Hit"),
                        ["ring2"] = new("Splendent Ebony Dragon Lord Ring", ["Might", "Attack", "", "", "-"], "-")
                    });
                }
                await fixture.Arcana.Submit(demo);
            }
            await fixture.Choose(section);
            if (section == "skill-planner") await fixture.WaitForMinimum();
            var html = await fixture.Markup();
            if (section == "daevanion")
            {
                foreach (var (stat, count) in new[] { ("Critical", 24), ("HPMax", 18), ("AmplifyAllDamage", 2) }) fixture.BoardPlanner.SetTarget("normal", stat, count);
                foreach (var (stat, count) in new[] { ("BossNpcAddDamage", 8), ("BossNpcAmplifyDamage", 2), (DaevanionCatalog.Default.GetBoard("Cleric", "ariel")!.Nodes.Select(DaevanionStatPlanner.KindOf).First(k => k?.Contains((char)43) == true)!, 2) }) fixture.BoardPlanner.SetTarget("ariel", stat, count);
                foreach (var (stat, count) in new[] { ("PvPAddDamage", 6) }) fixture.BoardPlanner.SetTarget("azphel", stat, count);
                fixture.BoardPlanner.SetTarget("marchutan", "Attack", 4);
                foreach (var (id, points) in new[] { ("ariel", 60), ("azphel", 45) }) fixture.BoardPlanner.SetPoints(id, points);
                foreach (var id in DaevanionBoardPlanner.GroupIds) await DaevanionBoardPlannerTests.Settled(fixture.BoardPlanner, id);
                await Task.Delay(300);
                html = await fixture.Markup();
                Assert.Contains("data-board-viewer", await fixture.OpenBoard(shown, "nezekan"));
                await Task.Delay(1500);
                File.WriteAllText(Path.Combine(folder, "board-" + language + ".html"), Page(await fixture.LastBoard()));
                // One removed and one added branch by hand.
                var nezekan = fixture.BoardPlanner.State("normal").Group.Boards[0];
                var planned = fixture.BoardPlanner.State("normal").Plan!.NodeIds;
                fixture.BoardPlanner.EditNode("normal", nezekan.Nodes.Last(n => planned.Contains(n.Id) && n.Kind != DaevanionNodeKind.Start).Id, false);
                fixture.BoardPlanner.EditNode("normal", nezekan.Nodes.First(n => !planned.Contains(n.Id)).Id, true);
                await fixture.OpenBoard(shown, "nezekan");
                await Task.Delay(1500);
                File.WriteAllText(Path.Combine(folder, "board-hand-" + language + ".html"), Page(await fixture.LastBoard()));
                File.WriteAllText(Path.Combine(folder, "workspace-hand-" + language + ".html"), Page(await fixture.Markup()));
            }
            Assert.DoesNotContain("workspace-profile", html); Assert.DoesNotContain("FixtureHiddenIdentity", html);
            File.WriteAllText(Path.Combine(folder, "workspace-" + section + "-" + language + ".html"), Page(html));
            if (section == "gear")
            {
                await fixture.Arcana.Submit(SkillBuild.Empty);
                await fixture.Arcana.ApplyTopGear([]);
                await fixture.Choose(section);
                File.WriteAllText(Path.Combine(folder, "workspace-top-gear-" + language + ".html"), Page(await fixture.Markup()));
            }
        }
            string Page(string html) =>
                "<!doctype html><html lang=\"" + language + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
                + "<base href=\"" + WebUtility.HtmlEncode(baseUri) + "\"><style>" + css
                + "\nhtml,body{height:auto}.cw-workspace,.dc-calculator{height:auto;overflow:visible}</style></head><body>" + html + "</body></html>";
    }

    /// <summary>The Combat Score breakdown for the start page on GitHub, with a completely equipped example character.</summary>
    [DiagnosticTheory]
    [Trait("Category", "Diagnostic")]
    [InlineData("de")]
    [InlineData("en")]
    public async Task ExportExampleBreakdown(string language)
    {
        var folder = Path.GetFullPath(TestPrerequisites.RequiredValue("SOULCREST_BREAKDOWN_UI_EXPORT"));
        await using var fixture = new Fixture(language);
        await fixture.Render(snapshot: ExampleCharacter(), faction: Factions.Asmodian);
        foreach (var state in new object[] { ScoredPets(), ScoredPantheon(), ScoredGenus() }) await fixture.Show(state);
        await fixture.Open("Attack", "Defense");
        // One value with its sources, one with the groups only.
        await fixture.Expand("Attack");
        var html = await fixture.Markup();
        Assert.Contains("data-stat-breakdown=\"Attack\"", html); Assert.Contains("data-stat-breakdown=\"Defense\"", html);
        Assert.DoesNotContain("workspace-profile", html); Assert.DoesNotContain("FixtureHiddenIdentity", html);
        var wwwroot = Path.Combine(TestPrerequisites.RepositoryRoot, "src", "Soulcrest.App", "wwwroot");
        var css = string.Join("\n", new[] { "css/app.css", "combat-score-calculator.css" }.Select(file => File.ReadAllText(Path.Combine(wwwroot, file))));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "breakdown-" + language + ".html"), "<!doctype html><html lang=\"" + language + "\"><head><meta charset=\"utf-8\"><base href=\""
            + WebUtility.HtmlEncode(new Uri(wwwroot + Path.DirectorySeparatorChar).AbsoluteUri) + "\"><style>" + css + "\nhtml,body{height:auto}.cw-workspace{height:auto;overflow:visible}</style></head><body>" + html + "</body></html>");
    }

    /// <summary>Own recordings of 2027-01-01: enhanced value plus the rounded collection share is exactly the transmitted minimum attack. The items are examples with these values.</summary>
    [Theory]
    [InlineData(110430048, 10, 494, 540, 236)]
    [InlineData(110530017, 15, 495, 610, 461)]
    [InlineData(110630017, 10, 498, 610, 307)]
    [InlineData(110720003, 15, 496, 890, 574)]
    public void EveryRecordedWeaponTypeCountsItsOwnCollection(int weapon, byte level, ushort rate, int percent, int minimum)
    {
        CharacterEquipmentItem item = new(weapon, ExampleMace().Detail with
            { EquipSlot = 1, EnchantLevel = level, Magicstones = [], SubStats = [], AdditionalSubStats = [], SoulAdditionalSubStats = [], SubSkills = [] });
        // The rates of the other weapon types are transmitted as well and must not count.
        var values = new Dictionary<ushort, int> { [494] = 1, [495] = 1, [496] = 1, [498] = 1, [rate] = percent };
        var snapshot = DemoSnapshot(values) with { Equipment = new(new([item]), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") };
        var sources = CharacterStatSources.Create(snapshot, GearHistory.Equipped(snapshot), null, null, ScoredGenus()).For("WeaponMinDamage", 33).ToArray();
        Assert.Equal(minimum, sources.Sum(source => source.Percent));
        Assert.Single(sources, source => source.Kind == CharacterStatSourceKind.Collection);
    }

    /// <summary>All values are the sums of the example's own gear, titles, wings, boards and collections, so nothing is left unassigned.</summary>
    private static CharacterCombatSnapshot ExampleCharacter()
    {
        CharacterEquipmentItem Worn(byte slot, int id, byte level) => new(id, ExampleMace().Detail with
            { EquipSlot = slot, EnchantLevel = level, Magicstones = [], SubStats = [], AdditionalSubStats = [], SoulAdditionalSubStats = [], SubSkills = [] });
        CharacterEquipmentItem[] gear = [Worn(1, 110720007, 12), Worn(2, 115020011, 11), Worn(3, 210320011, 10), Worn(4, 210420011, 10), Worn(5, 210120007, 12), Worn(6, 210220011, 11),
            Worn(7, 210520011, 9), Worn(8, 210630041, 13), Worn(10, 310120007, 10), Worn(11, 310220013, 9), Worn(12, 310230041, 12), Worn(13, 310320013, 9), Worn(14, 310330041, 13), Worn(19, 210720011, 8)];
        var collection = CollectionSnapshot();
        var titles = collection.TitleOwnership.Value!.Order().Where((_, index) => index % 4 == 0).Concat(collection.Titles.Value!.EquippedByCategory.Values).ToImmutableHashSet();
        var boards = DaevanionCatalog.Default.Boards.Where(board => board.ClassId == "Cleric").Take(4)
            .ToImmutableDictionary(board => board.Id, board => board.Nodes.Select(node => node.Id).Take(board.Nodes.Count * 2 / 3).ToImmutableHashSet());
        var values = GodValues.ToDictionary(god => god.NativeId, god => god.Value);
        (values[1], values[2], values[4], values[5], values[6]) = (78, 52, 41, 66, 35);
        (values[7], values[8], values[9], values[10], values[11], values[13], values[14], values[15], values[16], values[17]) = (51, 63, 50, 52, 76, 76, 38, 31, 25, 38);
        foreach (var id in new ushort[] { 496, 500, 501, 502, 503, 504, 506, 507, 508, 509, 510, 511 }) values[id] = 1200;
        CharacterCombatSnapshot With() => DemoSnapshot(values) with
        {
            Equipment = new(new([.. gear]), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture"),
            Titles = new(collection.Titles.Value with { OwnedTitleIds = titles }, NetworkCombatSourceStatus.Complete, true, At, 1, "fixture"),
            TitleOwnership = new(titles, NetworkCombatSourceStatus.Complete, true, At, 1, "fixture"),
            WingOwnership = collection.WingOwnership, EquippedWing = collection.EquippedWing,
            ActivatedBoards = new(new(boards), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture"),
            Skills = ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(DemoDefensePassive, new(DemoDefensePassive, 10, 10, null)), SkillStatus = NetworkCombatSourceStatus.Complete
        };
        var snapshot = With();
        var sources = CharacterStatSources.Create(snapshot, GearHistory.Equipped(snapshot), null, null, ScoredGenus()) with { Pets = ScoredPets(), Pantheon = ScoredPantheon() };
        foreach (var id in Enumerable.Range(18, 430).Select(id => (ushort)id))
            if (CombatScoreFormula.Default.NameOf(id) is { } stat && !stat.EndsWith("Ratio", StringComparison.Ordinal) && sources.For(stat, id).Sum(source => source.Percent) is > 0 and var sum)
                values[id] = (int)(sum * (CharacterStatBreakdown.InHundredths(stat, CombatEffectCatalog.Default) ? 100 : 1));
        foreach (var (id, stat) in new (ushort, string)[] { (425, "DamageRatio"), (426, "DefenseRatio") })
            values[id] = (int)(sources.For(stat, id).Sum(source => source.Percent) * 100) + CombatEffectCatalog.Default.CurvesRaising(stat).Sum(curve =>
                (int)(CombatEffectCatalog.Default.GetPrimaryLevel(curve.PrimaryStatId, values[GodValues.FirstOrDefault(god => god.Id == curve.PrimaryStatId) is { Id: not null } god ? god.NativeId : (ushort)(curve.PrimaryStatId == "STR" ? 1 : 4)])?.Effects.Where(effect => effect.StatId == stat).Sum(effect => effect.RawValue) ?? 0));
        return With();
    }

    private static readonly int DemoDefensePassive = CombatEffectCatalog.Default.PassiveEffects
        .First(rule => rule.StatId == "DefenseRatio" && CombatEffectCatalog.Default.GetSkill(rule.SkillId)?.ClassId == "Cleric" && rule.HasUnconditionalPassiveChain).SkillId;

    private static string[] AllValues => [.. CombatStatOverviewCatalog.ActiveMainGroups.Concat(CombatStatOverviewCatalog.ActiveSubGroups).SelectMany(group => group.Rows).Select(row => row.Id)];
    private static string[] RowIds(string html) => Regex.Matches(html, "data-display-stat=\"([^\"]+)\"")
        .Select(match => match.Groups[1].Value).ToArray();
    private static string Row(string html, string id)
    {
        var match = Regex.Match(html, "<details\\b[^>]*data-display-stat=\"" + Regex.Escape(id) + "\"[^>]*>.*?</details>", RegexOptions.Singleline);
        Assert.True(match.Success, "Stat row missing: " + id); return match.Value;
    }
    private static string Group(string html, string key)
    {
        var match = Regex.Match(html, "<section\\b[^>]*data-stat-group=\"" + Regex.Escape(key) + "\"[^>]*>.*?</section>", RegexOptions.Singleline);
        Assert.True(match.Success, "Stat group missing: " + key); return match.Value;
    }

    private static CharacterCombatSnapshot DemoSnapshot(IReadOnlyDictionary<ushort, int>? godValues = null,
        bool omitsZeroKeys = false)
    {
        var raw = new Dictionary<ushort, int>
        {
            [1] = 60, [2] = 45, [4] = 35, [5] = 40, [6] = 10,
            [193] = 1200, [196] = 1250, [199] = 500, [197] = 2000,
            [317] = 150, [31] = 100, [33] = 140, [19] = 30, [425] = 2500,
            [52] = 200, [307] = 1000, [426] = 1000, [104] = 100, [318] = 40, [427] = 500,
            [116] = 50, [312] = 10, [428] = 500, [128] = 150, [429] = 500, [133] = 125, [430] = 600,
            [282] = 1834, [205] = 475, [284] = 125, [69] = 17, [38] = 8, [41] = 40,
            [98] = 12, [99] = 60, [28] = 725, [70] = 0, [564] = 0, [102] = 160, [147] = 140
        };
        foreach (var value in godValues ?? GodValues.ToDictionary(god => god.NativeId, god => god.Value)) raw[value.Key] = value.Value;
        // Only a complete list says that a left out value is 0.
        var list = omitsZeroKeys ? "own-full-stat-list" : "own-entry-stat-subset";
        var display = CharacterDisplayStatProjection.Evaluate(new()
        {
            ClientBuild = 26262663, ClassId = "Cleric", Generation = 7,
            NativeStats = new(raw, CombatKnowledgeStatus.Complete, true, 7, At, list) { OmitsZeroKeys = omitsZeroKeys },
            HpMaximum = new(1350, CombatKnowledgeStatus.Complete, true, 7, At, "own-entry-resource-maxima", CharacterDisplayVitalSourceKind.Own),
            MpMaximum = new(600, CombatKnowledgeStatus.Complete, true, 7, At, "own-entry-resource-maxima", CharacterDisplayVitalSourceKind.Own)
        });
        return new()
        {
            ProfileId = "workspace-profile", ClassId = "Cleric", CharacterLevel = 45, IsFresh = true,
            Generation = 7, CurrentCombatScore = 45678, ObservedAt = At, DisplayStats = display,
            NativeStats = new(raw.ToImmutableDictionary(), NetworkCombatSourceStatus.Complete, true, At, 1, list),
            HpMaximum = new(new(1350), NetworkCombatSourceStatus.Complete, true, At, 1, "own-entry-resource-maxima"),
            MpMaximum = new(new(600), NetworkCombatSourceStatus.Complete, true, At, 1, "own-entry-resource-maxima"),
            Equipment = new(new CharacterEquipmentState([]), NetworkCombatSourceStatus.Complete, true, At, 1, "synthetic-equipment")
        };
    }

    [Fact]
    public async Task ArcanaShowsCatalogArtworkForEveryClass()
    {
        var catalog = DaevanionCatalog.Default;
        foreach (var job in catalog.Classes)
        {
            await using var fixture = new Fixture("en");
            var html = await fixture.Render("arcana", DemoSnapshot() with { ClassId = job.Id });
            var images = Regex.Matches(html, @"data-arcana-skill=""(\d+)""[^>]*>\s*<img src=""([^""]+)""")
                .ToDictionary(match => int.Parse(match.Groups[1].Value), match => match.Groups[2].Value);
            Assert.Equal(22, images.Count);
            foreach (var skill in catalog.Skills.Where(skill => skill.ClassId == job.Id))
                Assert.Equal(catalog.GetAsset(skill.ImageAssetId)!.Path, images[skill.Id]);
        }
    }

    [Fact]
    public async Task ArcanaUsesDetectedBrawlerSkills()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.Render("arcana", DemoSnapshot() with { ClassId = "Fighter" });
        Assert.Contains("Brawler", html);
        Assert.Equal(5, Regex.Matches(html, ">Primal Vigor</option>").Count);
        Assert.Equal(5, Regex.Matches(html, ">Magic Armor</option>").Count);
        Assert.Equal(6, Regex.Matches(html, ">Indomitable Dedication</option>").Count);
        Assert.Contains("Time [Siel]", html);
        Assert.Contains("arcana-scale-punishment.png", html);
        Assert.Equal(2, Regex.Matches(html, "class=\"unlocked\"").Count);
        Assert.Equal(2, Regex.Matches(html, "class=\"locked\"").Count);
        Assert.Contains("Destruction [Zikel]", html);
        Assert.Contains("Destiny [Marchutan]", html);
        Assert.Contains("data-arcana-skill=\"19010000\"", html);
        Assert.Equal(22, Regex.Matches(html, "data-arcana-skill=").Count);
        Assert.Equal(6, Regex.Matches(html, "data-arcana-card=").Count);
    }

    [Fact]
    public async Task ArcanaShowsEnhancedGodStatsForMixedSets()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("", "Fighter");
        draft.SelectSet(ArcanaCard.Bell, "punishment");
        draft.SelectSet(ArcanaCard.Parchment, "magic");
        draft.SelectSet(ArcanaCard.Compass, "protection");
        draft.SelectSet(ArcanaCard.Mirror, "indomitability");
        var html = await fixture.Render("arcana", DemoSnapshot() with { ClassId = "Fighter" });
        Assert.Contains("Freedom [Vaizel] <b>30</b>", html);
        Assert.Contains("Wisdom [Lumiel] <b>30</b>", html);
        Assert.Contains("Destruction [Zikel] <b>30</b>", html);
        Assert.Contains("Time [Siel] <b>25</b>", html);
        Assert.Contains("Destiny [Marchutan] <b>25</b>", html);
        Assert.Contains("Destruction [Zikel] <b>15</b>", html);
        Assert.Contains("Destiny [Marchutan] <b>15</b>", html);
    }

    [Fact]
    public async Task SetEffectsCountOnlySelectedCardsAndRespectBothThresholds()
    {
        await using var fixture = new Fixture("en");
        var draft = fixture.Arcana;
        draft.Select("", "Cleric");
        draft.SelectSet(ArcanaCard.Parchment, "magic");
        draft.SelectSet(ArcanaCard.Bell, "punishment");
        draft.SelectSet(ArcanaCard.Scale, "protection");
        var html = await fixture.Render("arcana", DemoSnapshot());
        Assert.Equal(4, Regex.Matches(html, "data-arcana-set=").Count);
        Assert.Contains("3 cards", html);
        Assert.Contains("+60 PvE Attack", html);
        Assert.DoesNotContain("Indomitable Dedication <em>", html);
        Assert.Single(Regex.Matches(html, "class=\"unlocked\""));
        Assert.Equal(7, Regex.Matches(html, "class=\"locked\"").Count);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _previousLanguage = UiText.Language;
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "soulcrest-workspace-ui-" + Guid.NewGuid().ToString("N"));
        private readonly OwnSkillStateService _skills;
        private readonly ServiceProvider _services;
        private readonly ViewRenderer _renderer;
        private readonly CharacterCombatStateService _character;
        private RenderedView? _page, _board;
        private string _profile = "workspace-profile", _section = "stat-overview";
        private string? _faction;
        private long _sequence;
        public Source Source { get; } = new();
        /// <summary>Sets of the worn cards, as the saved profile lists them.</summary>
        public Dictionary<ArcanaCard, string>? WornSets { get; set; }
        /// <summary>Worn gear and own cards for Live Gear.</summary>
        public LiveEquipment? Equipment { get; set; }
        public ArcanaDraft Arcana { get; }
        public UiState Ui { get; } = new();
        public ProgressService? PetProgress { get; }
        public GenusInsightFavoriteService? GenusFavorites { get; }
        public DaevanionBoardPlanner BoardPlanner { get; } = new();
        public List<string> ChangedSections { get; } = [];
        /// <summary>The page opened last.</summary>
        public RenderedView Page => _page!;

        public Fixture(string language, bool withPetProgress = false, bool withAllSources = false)
        {
            LootTrackerCharacterSnapshot? Resolve(OwnCharacterContext _) => new(_profile, "Unused");
            Arcana = new() { WornSets = (_, job) => job == Source.CombatSnapshot.ClassId ? WornSets : null, LiveEquipmentOf = (_, _) => Equipment };
            _skills = new(Source, Resolve); _character = new(Source, _skills, Resolve, runProjection: work => work());
            var services = new ServiceCollection(); services.AddLogging(); services.AddSingleton(_character);
            services.AddSingleton<INetworkCharacterCombatSource>(Source);
            services.AddSingleton(Arcana);
            services.AddSingleton(BoardPlanner);
            if (withPetProgress || withAllSources)
            {
                var source = PetIdTable.All.Values.First(pet => pet.Genus == "Cogni" && pet.CatalogId is not null);
                var catalog = new PetCatalog([new() { Id = source.CatalogId!, En = source.En, Genus = "cogni",
                    NumericId = source.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }]);
                PetProgress = new ProgressService(Path.Combine(_directory, "progress.json"), catalog);
                services.AddSingleton(PetProgress);
            }
            if (withAllSources)
            {
                GenusFavorites = new(Path.Combine(_directory, "genus.json"));
                services.AddSingleton(GenusFavorites);
                services.AddSingleton(_ => new GenusMenuObservationService(() => null, () => null));
                services.AddSingleton(provider => new GenusInsightStateService(_character, GenusFavorites, provider.GetRequiredService<GenusMenuObservationService>()));
                services.AddSingleton(_ => new PantheonStateService(Source, Source, new ExplorationService(Path.Combine(_directory, "exploration.json"), [])));
            }
            _services = services.BuildServiceProvider();
            _renderer = new(_services, _services.GetRequiredService<ILoggerFactory>());
            UiText.Language = language;
        }

        /// <summary>Opens the page, after a login with these values if there are any, and then the named values of the Stat Overview.</summary>
        public async Task<string> Render(string section = "stat-overview", CharacterCombatSnapshot? snapshot = null, string? faction = null, string[]? open = null)
        {
            if (_page is not null) await _page.Remove();
            if (snapshot is not null) Login(snapshot);
            (_section, _faction) = (section, faction);
            _page = await _renderer.RenderAsync<CombatScoreWorkspaceView>(Parameters());
            return await Open(open ?? []);
        }

        // Like the main page, which hands a changed tab back to the workspace.
        private (string, object?)[] Parameters() =>
        [
            (nameof(CombatScoreWorkspaceView.Section), _section), (nameof(CombatScoreWorkspaceView.Faction), _faction),
            (nameof(CombatScoreWorkspaceView.SectionChanged), EventCallback.Factory.Create<string>(this, section => { _section = section; ChangedSections.Add(section); })),
            (nameof(CombatScoreWorkspaceView.OpenPets), EventCallback.Factory.Create(this, () => Ui.Navigate("pets"))),
            (nameof(CombatScoreWorkspaceView.OpenPetCategory), EventCallback.Factory.Create<string>(this, (Action<string>)Ui.ShowPetCategory))
        ];

        public async Task<string> Open(params string[] values)
        {
            foreach (var value in values) await Page.Click($"[data-display-stat='{value}'] summary");
            return await Page.Html();
        }

        /// <summary>Opens every closed group with single sources inside the named opened values.</summary>
        public async Task<string> Expand(params string[] values)
        {
            foreach (var value in values)
                foreach (Match group in Regex.Matches(Row(await Page.Html(), value), "data-fold=\"([^\"]+)\" aria-expanded=\"false\""))
                    await Page.Click($"[data-fold='{group.Groups[1].Value}']");
            return await Page.Html();
        }

        /// <summary>Sends the values of a character through the network source, as a login does.</summary>
        private void Login(CharacterCombatSnapshot values)
        {
            if (!values.IsFresh) (Source.CombatSnapshot, Source.SkillSnapshot) = (NetworkCharacterCombatSnapshot.Empty, NetworkSkillSnapshot.Empty);
            else
            {
                _profile = values.ProfileId!;
                var own = new OwnCharacterContext(new(101, 501, 300, "FixtureHiddenIdentity") { ClassId = values.ClassId }, values.Generation)
                    { CombatScore = values.CurrentCombatScore, ObservedAt = values.ObservedAt };
                Source.SkillSnapshot = new(own, values.Skills, values.SkillStatus == NetworkCombatSourceStatus.Complete, true, At, ++_sequence, "synthetic-skills");
                Source.CombatSnapshot = new()
                {
                    Character = own, ClassId = values.ClassId, CharacterLevel = values.CharacterLevel, CombatLevel = values.CombatLevel, ConquerorLevel = values.ConquerorLevel,
                    CurrentCombatScore = values.CurrentCombatScore, Generation = values.Generation, Sequence = _sequence, ObservedAt = values.ObservedAt,
                    Stats = values.NativeStats, HpMaximum = values.HpMaximum, MpMaximum = values.MpMaximum, DaevanionBoards = values.ActivatedBoards,
                    DaevanionPoints = values.NativePoints, Titles = values.Titles, TitleOwnership = values.TitleOwnership, WingOwnership = values.WingOwnership,
                    EquippedWing = values.EquippedWing, Achievements = values.Achievements, Equipment = values.Equipment, ArcanaPresets = values.ArcanaPresets,
                    Pets = values.Pets, Abnormals = values.Abnormals
                };
            }
            Source.Raise();
        }

        /// <summary>One component of the page with its public parameters, inside the combat scores the page cascades.</summary>
        public Task<RenderedView> RenderPart<T>(CharacterStatScores? scores, params (string Name, object? Value)[] parameters) where T : IComponent =>
            _renderer.RenderAsync<CascadingValue<CharacterStatScores>>(Part<T>(scores, parameters));
        public static (string, object?)[] Part<T>(CharacterStatScores? scores, params (string Name, object? Value)[] parameters) where T : IComponent =>
        [
            ("Value", scores), ("ChildContent", (RenderFragment)(builder =>
            {
                builder.OpenComponent<T>(0);
                foreach (var (name, value) in parameters) builder.AddComponentParameter(1, name, value);
                builder.CloseComponent();
            }))
        ];
        public Task<RenderedView> RenderGear(bool active, CharacterEquipmentItem[]? worn = null, CharacterStatScores? scores = null) =>
            RenderPart<SkillGearView>(scores, (nameof(SkillGearView.Draft), Arcana), (nameof(SkillGearView.Active), active), (nameof(SkillGearView.Equipped), worn ?? []));

        internal async Task<string> OpenBoard(CharacterCombatSnapshot snapshot, string? family, CharacterStatScores? scores = null)
        {
            _board = await RenderPart<CurrentBoards>(scores, (nameof(CurrentBoards.Character), snapshot), (nameof(CurrentBoards.Draft), Arcana), (nameof(CurrentBoards.InitialFamily), family));
            return await _board.Html();
        }
        public Task<string> LastBoard() => _board!.Markup();

        /// <summary>
        /// Puts pets, Genus Insight or Pantheon into the open page. Their services only accept data of the running game, so this sets the state
        /// the page keeps of them, found by its type.
        /// </summary>
        public async Task<string> Show(object state)
        {
            var page = await Page.Component<CombatScoreWorkspaceView>();
            var kept = typeof(CombatScoreWorkspaceView).GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Single(field => field.FieldType == state.GetType());
            await Page.Run(() => kept.SetValue(page, state));
            return await SetFaction(Factions.Asmodian);
        }
        public Task<string> SetFaction(string? faction) { _faction = faction; return Page.Set(Parameters()); }
        public Task<string> Html() => Page.Html();
        public Task<string> Markup() => Page.Markup();
        public Task WaitForMinimum() => Page.Until("class=\"sp-amount\"");
        public Task<string> Choose(string section) => Page.Click($"[data-combat-subtab='{section}']");

        /// <summary>The game reports the own character. Every tab names the level, so a new one shows that the report has arrived.</summary>
        public void Publish(int flatHp, long sequence, bool fresh = true, int level = 45)
        {
            var own = new OwnCharacterContext(new(101, 501, 300, "FixtureHiddenIdentity") { ClassId = "Cleric" }, 7)
                { CombatScore = 45678, ObservedAt = At };
            Source.SkillSnapshot = new(own, ImmutableDictionary<int, OwnSkillLevel>.Empty, true, true, At, sequence, "synthetic-skills");
            Source.CombatSnapshot = new()
            {
                Character = own, ClassId = "Cleric", CharacterLevel = level, Generation = 7, Sequence = sequence,
                CurrentCombatScore = 45678, ObservedAt = At,
                Stats = new(ImmutableDictionary<ushort, int>.Empty.Add(193, flatHp).Add(196, 1000),
                    NetworkCombatSourceStatus.Complete, fresh, At, sequence, "own-full-stat-list")
            };
            Source.Raise();
        }
        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync(); await _services.DisposeAsync(); _character.Dispose(); _skills.Dispose();
            UiText.Language = _previousLanguage;
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }
    }

    public sealed class Source : INetworkCharacterCombatSource, INetworkSkillSource, INetworkPantheonSource
    {
        public bool Running { get; set; } = true;
        public NetworkCharacterCombatSnapshot CombatSnapshot { get; set; } = NetworkCharacterCombatSnapshot.Empty;
        public NetworkSkillSnapshot SkillSnapshot { get; set; } = NetworkSkillSnapshot.Empty;
        public NetworkPantheonSnapshot PantheonSnapshot { get; set; } = NetworkPantheonSnapshot.Empty;
        public event Action? Changed;
        public event Action? OwnCharacterChanged { add { } remove { } }
        public List<IReadOnlyDictionary<byte, System.Collections.Immutable.ImmutableHashSet<int>>> Offers { get; } = [];
        public bool ResumeDaevanionBoards(OwnCharacterContext own, IReadOnlyDictionary<byte, System.Collections.Immutable.ImmutableHashSet<int>> remembered)
        { Offers.Add(remembered); return false; }
        public void Raise() => Changed?.Invoke();
    }
}
