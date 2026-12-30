using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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
        var html = System.Net.WebUtility.HtmlDecode(await fixture.Render(snapshot: DemoSnapshot()));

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
        }));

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
        }));
        Assert.Contains("data-breakdown-increase=\"PassiveSkill\"", Row(html, "Defense"));
        Assert.Contains(note, Row(html, "Defense"));
        Assert.DoesNotContain(note, Row(html, "Attack"));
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
        var html = System.Net.WebUtility.HtmlDecode(await fixture.Render(snapshot: snapshot));

        // Base 300 = 150 + 100 / 2 + 140 / 2 + 30: every flat part has the share of the attack that it makes up.
        var attack = Row(html, "Attack");
        Assert.Contains(hint, attack);
        double max = Share(attack, "data-breakdown-flat=\"WeaponDamage\""), min = Share(attack, "data-breakdown-flat=\"WeaponMinDamage\""),
            extra = Share(attack, "data-breakdown-flat=\"FixingDamage\""), total = Share(attack, "data-breakdown-total=\"375\"");
        Assert.InRange(max / total, 50 / 300d - .002, 50 / 300d + .002);
        Assert.InRange(min / total, 70 / 300d - .002, 70 / 300d + .002);
        Assert.InRange(extra / total, 30 / 300d - .002, 30 / 300d + .002);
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
        Assert.All(cards, card => Assert.DoesNotContain("cw-score-tag effects", card.Value));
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
                Value = range.Maximum, Minimum = range.Minimum, Maximum = range.Maximum, IsActivated = true };
        }).ToArray();
        return new()
        {
            IsCurrent = true, ObservedAt = At, Preset = 1, Boards = [new("cogni", 10, slots)], AppliedEffectsStatus = CombatKnowledgeStatus.Complete,
            AppliedEffects = slots.GroupBy(slot => slot.StatId!).Select(group => new GenusInsightAppliedEffect(group.Key, group.First().LabelDe, group.First().LabelEn, group.First().Unit!, group.Sum(slot => slot.Value))).ToArray()
        };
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
    [InlineData("de", "pets", "PetState", "owned", "Vorhandene Petboni")]
    [InlineData("en", "pets", "PetState", "missing", "Missing Owned Effects")]
    [InlineData("de", "genus-insight", "GenusState", "applied", "Preset 1")]
    [InlineData("en", "genus-insight", "GenusState", "applied", "Preset 1")]
    [InlineData("de", "pantheon", "PantheonState", "equipped", "Ausgerüstete Pantheon-Stücke")]
    [InlineData("en", "pantheon", "PantheonState", "equipped", "Equipped Pantheon pieces")]
    public async Task PetsGenusAndPantheonShowTheCombatScoreOfTheirBonuses(string language, string section, string state, string key, string label)
    {
        await using var fixture = new Fixture(language);
        object value = section switch { "pets" => ScoredPets(), "genus-insight" => ScoredGenus(), _ => ScoredPantheon() };
        await fixture.Render(section, SourceSnapshot(), Factions.Asmodian);
        var html = await fixture.Show(state, value);
        Assert.Contains(label, html); Assert.True(Total(html, key) > 0);
        Assert.Matches("data-score-tag=\"[1-9]\\d*\"", await Pieces(SourceSnapshot()));
        Assert.DoesNotContain("data-score-tag", await Pieces(SourceSnapshot() with { NativeStats = NetworkCombatDomain<ImmutableDictionary<ushort, int>>.Unknown }));

        // Pantheon starts with its calculator; a source of the Stat Overview opens the collection with the single pieces.
        async Task<string> Pieces(CharacterCombatSnapshot snapshot)
        {
            await fixture.Render(section == "pantheon" ? "stat-overview" : section, snapshot, Factions.Asmodian);
            var shown = await fixture.Show(state, value);
            if (section != "pantheon") return shown;
            await fixture.OpenSource(new(CharacterStatSourceKind.Pantheon, null, 1));
            shown = await fixture.Html();
            Assert.Contains("data-pantheon-decor=", shown); Assert.DoesNotContain("data-pantheon-calculator", shown);
            return shown;
        }
    }

    [Fact]
    public async Task ThePantheonCalculatorShowsTheCombatScoreOfItsCombinationAndTheDifference()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render("pantheon", SourceSnapshot(), Factions.Asmodian);
        var html = await fixture.Show("PantheonState", ScoredPantheon());
        Assert.True(Total(html, "best") > 0);
        // Both ways lead to the same score, apart from the rounding of three shown numbers.
        Assert.InRange(Total(html, "equipped") + Total(html, "change") - Total(html, "best"), -2, 2);
        Assert.All(Regex.Matches(html, "<article[^>]*data-pantheon-plan-item=.*?</article>", RegexOptions.Singleline), item => Assert.Contains("data-score-tag=", item.Value));

        html = await fixture.Show("PantheonState", ScoredPantheon() with { AreEffectsKnown = false, EquippedEffects = [] });
        Assert.Contains("data-score-summary-item=\"best\" data-score-summary-value=\"\"", html);
        Assert.Contains("data-score-summary-item=\"change\" data-score-summary-value=\"\"", html);

        await fixture.Render("pantheon", SourceSnapshot() with { NativeStats = NetworkCombatDomain<ImmutableDictionary<ushort, int>>.Unknown }, Factions.Asmodian);
        html = await fixture.Show("PantheonState", ScoredPantheon());
        Assert.DoesNotContain("data-score-summary-item", html); Assert.DoesNotContain("data-score-tag", html);
    }

    [Fact]
    public void TheSamePantheonCombinationChangesNothingAndAWeakerOneLowersTheScore()
    {
        var scores = SourceScores(); var worn = ScoredPantheon().EquippedEffects;
        var same = worn.ToDictionary(effect => effect.StatId, effect => effect.Amount);
        Assert.Equal(new CombatScoreShare(0, 0), PantheonCalculator.Compare(scores, same, worn).Change);
        Assert.True(PantheonCalculator.Compare(scores, same.ToDictionary(pair => pair.Key, _ => 0), worn).Change!.Value.Value < 0);
    }

    public sealed class CountedGearValues : GearValues
    {
        public int Renders { get; private set; }
        [Parameter] public Action<CountedGearValues>? Captured { get; set; }
        public void Toggle(GearLevels.Kind kind) { ToggleSteps(kind); StateHasChanged(); }
        public void Redraw() => StateHasChanged();
        public Task Next(CharacterStatScores scores, CharacterEquipmentItem item)
        {
            Scores = scores; // Cascaded by the page.
            return SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { ["Item"] = item, ["Captured"] = Captured }));
        }
        protected override void OnInitialized() => Captured?.Invoke(this);
        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder) { Renders++; base.BuildRenderTree(builder); }
    }

    [Fact]
    public async Task APieceIsOnlyDrawnAgainForNewValuesAndItsLevelsOnlyWhileTheyAreOpen()
    {
        var services = new ServiceCollection(); services.AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            CountedGearValues? view = null;
            var (mace, scores) = (GearHistory.Equipped(SourceSnapshot())[0], SourceScores());
            var root = await renderer.RenderComponentAsync<CountedGearValues>(ParameterView.FromDictionary(new Dictionary<string, object?>
                { ["Item"] = mace, ["Captured"] = (Action<CountedGearValues>)(shown => view = shown) }));
            await view!.Next(scores, mace);
            var drawn = view.Renders;
            // In combat the page around it is drawn many times a second with the same values.
            for (var i = 0; i < 20; i++) { view.Redraw(); await view.Next(scores, mace with { }); }
            Assert.Equal(drawn, view.Renders);
            Assert.DoesNotContain("data-gear-step=\"", root.ToHtmlString());
            view.Toggle(GearLevels.Kind.Enchant);
            Assert.Equal(15, Regex.Count(root.ToHtmlString(), "data-gear-step=\""));
            Assert.Contains("data-score-tag", root.ToHtmlString());
            view.Toggle(GearLevels.Kind.Enchant);
            Assert.DoesNotContain("data-gear-step=\"", root.ToHtmlString());
            drawn = view.Renders;
            await view.Next(SourceScores(), mace);
            Assert.Equal(drawn + 1, view.Renders);
        });
    }

    [Theory]
    [InlineData("gear")]
    [InlineData("titles")]
    public async Task TheOtherTabsRestBetweenTwoUpdatesToo(string section)
    {
        await using var fixture = new Fixture("en", withPetProgress: true);
        fixture.Publish(1200, 1);
        await fixture.Render(section);
        fixture.Publish(1201, 2);
        await fixture.ShownSequence(2);
        var before = fixture.View!.RenderRequests;
        var watch = System.Diagnostics.Stopwatch.StartNew(); var sequence = 2;
        while (watch.ElapsedMilliseconds < 1200) { fixture.Publish(1200 + sequence, ++sequence); await Task.Delay(5); }
        Assert.InRange(fixture.View.RenderRequests - before, 1, 6);
        await fixture.ShownSequence(sequence);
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
        await fixture.Render(snapshot: snapshot);
        await fixture.Show("PetState", ScoredPets());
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
        await fixture.Render(snapshot: SourceSnapshot());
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
        await fixture.Render(snapshot: SourceSnapshot());
        await fixture.Show("PetState", ScoredPets());
        var html = WebUtility.HtmlDecode(await fixture.Html());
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
        { TitleOwnership = new(ImmutableHashSet.Create(rated, unrated), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") }));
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
        var host = await fixture.RenderCountedOverview(snapshot, CharacterStatSources.Create(snapshot, GearHistory.Equipped(snapshot), null, null, GenusInsightSnapshot.Empty));
        Assert.Equal(0, host.Overview!.Breakdowns);
        await fixture.Block(() => { host.Overview.OpenRows.Add("Attack"); host.Again(snapshot with { CurrentCombatScore = 1 }); });
        Assert.Equal(1, host.Overview.Breakdowns);
        // The same values again draw nothing, new values only the opened one.
        for (var i = 0; i < 5; i++) await fixture.Block(() => host.Again());
        Assert.Equal(1, host.Overview.Breakdowns);
        await fixture.Block(() => host.Again(snapshot with { CurrentCombatScore = 2 }));
        Assert.Equal(2, host.Overview.Breakdowns);
    }

    [Fact]
    public async Task AClickOpensAndClosesTheBreakdownOfAValue()
    {
        await using var fixture = new Fixture("en");
        var view = (await fixture.RenderCountedOverview(SourceSnapshot(), CharacterStatSources.Empty)).Overview!;
#pragma warning disable BL0006
        Task Click() => fixture.Block(() =>
        {
            using var tree = new RenderTreeBuilder();
            view.Build(tree);
            var frames = tree.GetFrames().Array;
            var row = Array.FindIndex(frames, frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "data-display-stat" && Equals(frame.AttributeValue, "Attack"));
            var click = frames.Skip(row).First(frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "onclick").AttributeValue;
            _ = ((EventCallback)click).InvokeAsync();
        });
#pragma warning restore BL0006
        await Click();
        Assert.Equal(["Attack"], view.OpenRows);
        Assert.Equal(1, view.Breakdowns);
        await Click();
        Assert.Empty(view.OpenRows);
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
        await fixture.Render(snapshot: SourceSnapshot());
        await fixture.Show("PetState", ScoredPets());
        var html = WebUtility.HtmlDecode(await fixture.Markup());
        Assert.Matches("data-breakdown-origin=\"Pets\"[^>]*><th[^>]*><button[^>]*data-source-link=\"pets\"", Row(html, "HPMax"));
        Assert.DoesNotMatch("data-(breakdown-origin|breakdown-increase|attribute-source)=\"(other|Level|Base|base)\"[^>]*><th[^>]*>\\s*<button", html);

        await fixture.OpenSource(new(CharacterStatSourceKind.Pets, null, 0));
        Assert.Equal("pets", fixture.ChangedSections[^1]);
        var title = CombatTitleDisplayCatalog.Default.Titles.Keys.Min();
        await fixture.OpenSource(new(CharacterStatSourceKind.OwnedTitle, title, 1));
        Assert.Equal("titles", fixture.ChangedSections[^1]);
        Assert.Equal(title, fixture.Field("_selectedTitleId"));
        var board = DaevanionCatalog.Default.Boards.Last(item => item.ClassId == "Cleric");
        await fixture.OpenSource(new(CharacterStatSourceKind.Daevanion, board.Id, 1));
        Assert.Equal("daevanion", fixture.ChangedSections[^1]);
        Assert.Equal(board.FamilyId, fixture.Field("_boardFamily"));
        await fixture.OpenSource(new(CharacterStatSourceKind.Pantheon, null, 1));
        Assert.Equal("pantheon", fixture.ChangedSections[^1]);
        Assert.Equal(true, fixture.Field("_fromSource"));
        await fixture.Choose("pantheon");
        Assert.Equal(false, fixture.Field("_fromSource"));
        // The tab bar still opens the planner, not the board of an earlier click.
        await fixture.Choose("daevanion");
        Assert.Null(fixture.Field("_boardFamily"));
        var visits = fixture.ChangedSections.Count;
        await fixture.OpenSource(new(CharacterStatSourceKind.Level, null, 1));
        Assert.Equal(visits, fixture.ChangedSections.Count);
    }

    [Fact]
    public async Task EveryPlainValueNamesItsSourcesOrSaysThatNoneIsKnown()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render(snapshot: SourceSnapshot());
        await fixture.Show("PetState", ScoredPets());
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
        var html = await fixture.Show("PetState", pets with { MissingEffects = [.. pets.MissingEffects.Select(effect => effect with { Value = 0, KnownSubtotal = 0 })] });
        Assert.Matches("data-score-summary-item=\"missing\" data-score-summary-value=\"0\".*?title=\"Ändert den Combat Score zurzeit nicht\"[^>]*>0 CP", html.ReplaceLineEndings(" "));
        html = await fixture.Show("PetState", CombatPetsSnapshot.Empty);
        Assert.Contains("data-score-summary-item=\"missing\" data-score-summary-value=\"\"", html);
    }

    [Fact]
    public async Task ScoresFollowChangedPetsPantheonAndArcana()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render("pets", SourceSnapshot(), Factions.Asmodian);
        CharacterStatScores Scores() => (CharacterStatScores)typeof(CombatScoreWorkspaceView).GetProperty("Scores", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.View)!;
        var before = Scores();
        Assert.Same(before, Scores());
        var pets = ScoredPets();
        await fixture.Show("PetState", pets);
        Assert.Same(pets, Scores().Sources.Pets);
        var pantheon = ScoredPantheon();
        await fixture.Show("PantheonState", pantheon);
        Assert.Same(pantheon, Scores().Sources.Pantheon);
        before = Scores();
        Assert.Same(before, Scores());
        var card = Enum.GetValues<ArcanaCard>()[0];
        fixture.WornSets = new() { [card] = ArcanaSet.For(card)[0].Id };
        Assert.NotSame(before, Scores());
        Assert.NotEmpty(Scores().Sources.SavedArcana);
    }

    [Fact]
    public async Task TheStatOverviewCalculatesOnlyAgainForNewValues()
    {
        await using var fixture = new Fixture("en");
        var snapshot = SourceSnapshot(); var sources = CharacterStatSources.Create(snapshot, GearHistory.Equipped(snapshot), null, null, GenusInsightSnapshot.Empty);
        var host = await fixture.RenderCountedOverview(snapshot, sources);
        var rows = host.Overview!.Rows;
        await fixture.Block(() => host.Again());
        var builds = host.Overview.Builds;
        for (var i = 0; i < 5; i++) await fixture.Block(() => host.Again());
        Assert.Same(rows, host.Overview.Rows); Assert.Equal(builds, host.Overview.Builds);
        await fixture.Block(() => host.Again(sources: sources with { Pets = ScoredPets() }));
        Assert.Equal(builds + 1, host.Overview.Builds);
        await fixture.Block(() => host.Again(snapshot with { CurrentCombatScore = 1 }));
        Assert.Equal(builds + 2, host.Overview.Builds);
        await fixture.Block(() => { UiText.Language = "de"; host.Again(); });
        Assert.Equal(builds + 3, host.Overview.Builds);
    }

    [Fact]
    public async Task RenderingThePageAgainKeepsTheStatSources()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render(snapshot: SourceSnapshot());
        object Sources() => typeof(CombatScoreWorkspaceView).GetProperty("StatSources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.View)!;
        var before = Sources();
        await fixture.SetFaction(Factions.Asmodian);
        Assert.Same(before, Sources());
        await fixture.Show("PetState", ScoredPets());
        Assert.NotSame(before, Sources());
    }

    [Fact]
    public async Task CharacterChangesDoNotPileUpWhileThePageIsBusy()
    {
        await using var fixture = new Fixture("en");
        fixture.Publish(1200, 1);
        await fixture.Render();
        using var busy = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var blocked = Task.Run(() => fixture.Block(() => { busy.Set(); release.Wait(TimeSpan.FromSeconds(30)); }));
        Assert.True(busy.Wait(TimeSpan.FromSeconds(30)));
        var before = fixture.View!.RenderRequests;
        for (var i = 0; i < 50; i++) fixture.Publish(1300 + i, 2 + i);
        release.Set();
        await blocked;
        await fixture.ShownSequence(51);
        // One waiting refresh, plus one for a projection that finishes later.
        Assert.InRange(fixture.View.RenderRequests - before, 1, 3);
    }

    [Fact]
    public async Task EverySourceSharesOneWaitingUpdateAndTheOverviewRests()
    {
        await using var fixture = new Fixture("en", withPetProgress: true);
        fixture.Publish(1200, 1);
        await fixture.Render();
        fixture.Publish(1201, 2);
        await fixture.Block(() => { });
        var view = fixture.View!; var before = view.RenderRequests;
        void Raise(string method) => typeof(CombatScoreWorkspaceView).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(view, null);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 1200)
        {
            foreach (var method in new[] { "Refresh", "RefreshGenus", "RefreshGenusFavorites", "RefreshPantheon", "RefreshPets" }) Raise(method);
            await Task.Delay(5);
        }
        // Without the shared rest this loop renders hundreds of times.
        Assert.InRange(view.RenderRequests - before, 1, 6);
        fixture.Publish(1400, 3);
        await fixture.ShownSequence(3);
    }

    [Fact]
    public async Task OnlyARealChangeMakesTheOverviewCalculateAgain()
    {
        await using var fixture = new Fixture("en", withPetProgress: true);
        fixture.Publish(1200, 1);
        await fixture.Render();
        object Read(string property) => typeof(CombatScoreWorkspaceView).GetProperty(property, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.View)!;
        await fixture.ShownSequence(1);
        var (shown, sources) = (Read("OverviewSnapshot"), Read("StatSources"));
        // Combat: new messages, new snapshot objects, same values.
        for (var sequence = 2; sequence < 5; sequence++)
        {
            fixture.Publish(1200, sequence);
            await fixture.ShownSequence(sequence);
            Assert.Same(shown, Read("OverviewSnapshot"));
            Assert.Same(sources, Read("StatSources"));
        }
        fixture.Publish(1300, 5);
        await fixture.ShownSequence(5);
        Assert.NotSame(shown, Read("OverviewSnapshot"));
        Assert.NotSame(sources, Read("StatSources"));
        // World entry (login, teleport, dungeon): the complete list replaces every value, also stats that are gone.
        fixture.Source.CombatSnapshot = fixture.Source.CombatSnapshot with { Sequence = 6, Stats = new(ImmutableDictionary<ushort, int>.Empty.Add(196, 2000),
            NetworkCombatSourceStatus.Complete, true, At.AddMinutes(5), 6, "own-full-stat-list") };
        fixture.Source.Raise();
        await fixture.ShownSequence(6);
        var entered = (CharacterCombatSnapshot)Read("OverviewSnapshot");
        Assert.Equal([new KeyValuePair<ushort, int>(196, 2000)], entered.NativeStats.Value!);
        Assert.Equal(At.AddMinutes(5), entered.NativeStats.ObservedAt);
        Assert.Same(entered, ((CharacterStatSources)Read("StatSources")).Snapshot);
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
        await fixture.Render(snapshot: SourceSnapshot());
        await fixture.OpenSource(new(CharacterStatSourceKind.OwnedTitle, CombatTitleDisplayCatalog.Default.Titles.Keys.Min(), 1));
        await fixture.Choose("stat-overview");
        await fixture.OpenSource(new(CharacterStatSourceKind.WornTitle, null, 1));
        Assert.Equal("titles", fixture.ChangedSections[^1]);
        Assert.Null(fixture.Field("_selectedTitleId"));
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
        Assert.Empty(For(known with { SkillStatus = NetworkCombatSourceStatus.Unknown }, "AmplifyCriticalDamage", 44));
        Assert.Empty(For(known with { ActivatedBoards = known.ActivatedBoards with { IsFresh = false } }, "IronWall", 0));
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
                Assert.DoesNotContain("data-daevanion-calculator", html);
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
        Assert.False(File.Exists(fixture.PlanPath));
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
        Assert.False(File.Exists(fixture.PlanPath));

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
            var html = await fixture.Render("pantheon", snapshot: DemoSnapshot(), faction: faction);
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
        var html = await fixture.Render(snapshot: DemoSnapshot(omitsZeroKeys: true));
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
        var html = await fixture.Render(snapshot: snapshot);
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
        var html = await fixture.Render(snapshot: snapshot);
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

        await fixture.Dispatch(() => fixture.Publish(1300, 2));
        await fixture.ShownSequence(2);
        html = await fixture.Html();
        Assert.Contains("data-display-value=\"1430\"", Row(html, "HPMax"));

        await fixture.Dispatch(() => fixture.Publish(1300, 3, fresh: false));
        await fixture.ShownSequence(3);
        html = await fixture.Html();
        Assert.Contains("data-display-status=\"Stale\"", Row(html, "HPMax"));
        Assert.Contains("data-display-value=\"\"", Row(html, "HPMax"));

        await fixture.Dispatch(() => { fixture.Source.Running = false; fixture.Source.Raise(); });
        await fixture.ShownSequence(0);
        html = await fixture.Html();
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

        await fixture.Dispatch(() => progress.SetLevel(pet.Id, 2, 0));
        html = await fixture.Html();
        Assert.Contains("data-pet-completed-stages=\"2\"", PetCategory(html));
        Assert.Contains("data-pet-effect-value=\"20\"", OwnedHp(html));
        Assert.Contains("data-pet-effect-value=\"10\"", MissingHp(html));
        Assert.DoesNotContain("data-source-pet-level", html);

        html = await fixture.SetFaction(Factions.Elyos);
        Assert.Contains("data-pet-completed-stages=\"2\"", PetCategory(html));
        Assert.Contains("data-pet-effect-value=\"20\"", OwnedHp(html));
        html = await fixture.SetFaction(Factions.Asmodian);
        Assert.Contains("data-pet-effect-value=\"20\"", OwnedHp(html));

        fixture.Ui.ShowCombatScoreSection("pets");
        await fixture.InvokePetNavigation();
        Assert.Equal("pets", fixture.Ui.Tab);
        Assert.Null(fixture.Ui.TakePendingPetCategory());
        fixture.Ui.ShowCombatScoreSection("pets");
        await fixture.InvokePetNavigation("cogni");
        Assert.Equal("pets", fixture.Ui.Tab);
        Assert.Equal("cogni", fixture.Ui.TakePendingPetCategory());
        Assert.Null(fixture.Ui.TakePendingPetCategory());
        Assert.Null(fixture.Source.CombatSnapshot.Character);
        Assert.False(File.Exists(fixture.PlanPath));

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
        var html = await fixture.Render(snapshot: DemoSnapshot());

        Assert.Contains("data-stat-overview", html);
        Assert.DoesNotContain("data-combat-calculations-toggle", html);
        Assert.DoesNotContain("cw-advanced", html);
        Assert.DoesNotContain("cw-legacy-details", html);
        Assert.DoesNotContain("data-combat-score-calculator", html);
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
        Assert.Contains("1 missing", html);
        Assert.Equal(22, Regex.Matches(html, "data-set-max").Count);
        html = await fixture.Choose("daevanion");
        Assert.DoesNotContain("Automatic with weight tables", html);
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
        Assert.DoesNotContain("data-daevanion-calculator", html);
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

    [Fact]
    public async Task ItemsTheClientDoesNotContainAreOnlyOfferedWhereAPlanStillUsesThem()
    {
        await using var fixture = new Fixture("en");
        fixture.Arcana.Select("Cleric", null);
        var absent = SkillGear.For("Cleric", "cloak").First(i => i.Absent);
        await fixture.Arcana.Submit(SkillBuild.Empty.Bind("cloak", new(absent.Name, [.. Enumerable.Repeat("-", absent.Slots)])));
        await fixture.Render(snapshot: DemoSnapshot());
        var html = await fixture.Choose("gear");
        foreach (var piece in SkillGear.Active.Concat(SkillGear.Passive))
        {
            var card = Regex.Match(html, "data-gear-piece=\"" + piece + "\".*?<select.*?</select>", RegexOptions.Singleline).Value;
            var offered = Regex.Matches(card, "<option[^>]* value=\"([^\"]+)\"").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).Order().ToArray();
            Assert.Equal(SkillGear.For("Cleric", piece).Where(i => !i.Absent || piece == "cloak" && i == absent).Select(i => i.Name).Order(), offered);
            Assert.Equal(piece == "cloak", card.Contains("not in the current game client"));
        }
        Assert.Equal(absent.Name, fixture.Arcana.Build.Gear["cloak"].Item);
    }

    [Theory]
    [InlineData("en", "Top 100 · by use", "{0} characters with the highest Combat Power", "M/d/yyyy")]
    [InlineData("de", "Top 100 · nach Häufigkeit", "{0} Charaktere dieser Klasse mit der höchsten Combat Power", "dd.MM.yyyy")]
    public async Task GearOffersTheMostWornItemsFirstAndExplainsTheirOrigin(string language, string group, string players, string date)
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
            var card = Regex.Match(html, "data-gear-piece=\"" + piece + "\".*?<select.*?</select>", RegexOptions.Singleline).Value;
            var worn = TopGearCatalog.Default.Worn("Templar", piece);
            Assert.StartsWith(group, Regex.Match(card, "<optgroup label=\"([^\"]+)\"").Groups[1].Value);
            var options = Regex.Matches(card, "<option value=\"([^\"]+)\"[^>]*>(.*?)</option>").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToArray();
            Assert.Equal(worn.Select(i => i.Item.Name), options.Take(worn.Count).Select(o => o.Item1));
            Assert.All(options.Take(worn.Count), o => Assert.Matches("^(< 1|[0-9]+)% · ", o.Item2));
            Assert.All(options.Skip(worn.Count), o => Assert.DoesNotContain("% · ", o.Item2));
            Assert.Equal(options.Length, options.Select(o => o.Item1).Distinct().Count());
        }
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
        draft.Select("Cleric", null);
        while (draft.Checking) await Task.Delay(20);
        var chosen = SkillGear.For("Cleric", "cloak").Last(i => !i.Absent);
        await draft.Submit(SkillBuild.Empty.Set(17150000, new(5)).Bind("cloak", new(chosen.Name, [.. Enumerable.Repeat("-", chosen.Slots)])));
        Assert.False(draft.TopGearApplied);
        await fixture.UseGear<CapturedTopGear>(async view =>
        {
            Task Click() => Fire(view.Build, "data-top-gear-apply", null, "onclick", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            await Click();
            Assert.Single(draft.Build.Gear);
            // A change in between asks again.
            await draft.Edit(17150000, new(6));
            await Click();
            Assert.Single(draft.Build.Gear);
            await Click();
        });
        Assert.Equal(14, draft.Build.Gear.Count);
        Assert.Equal(chosen.Name, draft.Build.Gear["cloak"].Item);
        Assert.Equal(6, draft.Build.For(17150000).Target);
        Assert.True(draft.TopGearApplied);
        await fixture.Render(snapshot: DemoSnapshot());
        Assert.Contains("data-top-gear-applied", await fixture.Choose("gear"));
        await draft.Bind("cloak", GearTargets.Clear(draft.Build.Gear["cloak"]));
        Assert.DoesNotContain("data-top-gear-applied", await fixture.Choose("gear"));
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

    public sealed class CapturedTopGear : TopGearPreset
    {
        [Parameter] public Action<object> Captured { get; set; } = null!;
        protected override void OnInitialized() => Captured(this);
        internal void Build(RenderTreeBuilder tree) => BuildRenderTree(tree);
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
        Assert.DoesNotContain("sg-auto", html);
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
        await fixture.UseGear<CapturedGear>(async view =>
        {
            view.Worn = [item];
            await Fire(view.Build, "aria-label", "Weapon · Philosopher", "onchange", new ChangeEventArgs { Value = "confirm:Accuracy" });
        });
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
        await fixture.UseGear<CapturedGear>(async view =>
        {
            await Fire(view.Build, "aria-label", "Ring I: Philosopher · Slot active", "onchange", new ChangeEventArgs { Value = true });
            Assert.Equal("", draft.Build.Gear["ring1"].Philosopher);
            await Fire(view.Build, "aria-label", "Ring I · Philosopher", "onchange", new ChangeEventArgs { Value = "Might" });
            Assert.Equal(["Critical Hit", "", "Might"], draft.Build.Gear["ring1"].All);
            await Fire(view.Build, "aria-label", "Ring I: Philosopher · Slot active", "onchange", new ChangeEventArgs { Value = false });
            Assert.Equal("-", draft.Build.Gear["ring1"].Philosopher);
        });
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
            await fixture.UseGear<CapturedGear>(async view =>
            {
                view.ShowActive = false;
                view.Worn = [helm];
                await Fire(view.Build, "aria-label", "Helm · Accuracy", "onchange", new ChangeEventArgs { Value = value });
            });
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
        await fixture.UseGear<CapturedGear>(async view =>
        {
            view.ShowActive = false;
            view.Worn = [SpiritHelm()];
            view.Rated = SourceScores();
#pragma warning disable BL0006
            (string Value, string Text)[] Options(string list)
            {
                using var tree = new RenderTreeBuilder();
                view.Build(tree);
                var frames = tree.GetFrames().Array;
                int at = Array.FindIndex(frames, frame => frame.FrameType == RenderTreeFrameType.Attribute && Equals(frame.AttributeValue, list));
                while (frames[at].FrameType != RenderTreeFrameType.Element) at--;
                return Enumerable.Range(at, frames[at].ElementSubtreeLength).Where(i => frames[i].FrameType == RenderTreeFrameType.Element && frames[i].ElementName == "option")
                    .Select(i => (frames.Skip(i).Take(frames[i].ElementSubtreeLength).First(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "value").AttributeValue as string ?? "",
                        string.Concat(frames.Skip(i).Take(frames[i].ElementSubtreeLength).Where(f => f.FrameType == RenderTreeFrameType.Text).Select(f => f.TextContent)))).ToArray();
            }
            (string? Value, string Name) Closed(string list)
            {
                using var tree = new RenderTreeBuilder();
                view.Build(tree);
                var frames = tree.GetFrames();
                int at = Array.FindIndex(frames.Array, frame => frame.FrameType == RenderTreeFrameType.Attribute && Equals(frame.AttributeValue, list));
                while (frames.Array[at].FrameType != RenderTreeFrameType.Element) at--;
                var value = frames.Array.Skip(at).First(frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "value").AttributeValue as string;
                int name = Array.FindIndex(frames.Array, at + frames.Array[at].ElementSubtreeLength, frame => frame.FrameType == RenderTreeFrameType.Attribute && Equals(frame.AttributeValue, "sg-name"));
                return (value, frames.Array.Skip(name).First(frame => frame.FrameType == RenderTreeFrameType.Text).TextContent);
            }
#pragma warning restore BL0006
            var (first, second) = (Options("Helm · 1"), Options("Helm · 2"));
            Assert.DoesNotContain(first.Concat(second), option => option.Text.Contains(" CP"));
            await Fire(view.Build, "aria-label", "Helm · 1", "onpointerover", new Microsoft.AspNetCore.Components.Web.PointerEventArgs());
            var opened = Options("Helm · 1");
            Assert.Equal(first.Select(option => option.Value), opened.Select(option => option.Value));
            // The closed list keeps the short name; the target and the soulbind of the slot have their numbers in the open one.
            // The entry itself stays chosen, so the list opens at it and choosing it again changes nothing.
            Assert.Equal(("Perfect Resist", "Perfect Resist"), Closed("Helm · 1"));
            Assert.Matches(@"^Perfect Resist · .*%.* · .* CP · Current target$", opened.Single(option => option.Value == "Perfect Resist").Text);
            Assert.Single(opened, option => option.Text.EndsWith(" CP · Current", StringComparison.Ordinal));
            Assert.Matches(@"^Attack · 22–32 · .* CP$", opened.Single(option => option.Value == "Attack").Text);
            Assert.Equal(second, Options("Helm · 2"));
            // The pointer moves within the open list and thereby over the row it covers.
            await Fire(view.Build, "aria-label", "Helm · 1", "onfocus", new Microsoft.AspNetCore.Components.Web.FocusEventArgs());
            await Fire(view.Build, "aria-label", "Helm · 2", "onpointerover", new Microsoft.AspNetCore.Components.Web.PointerEventArgs());
            Assert.Equal(opened, Options("Helm · 1"));
        });
    }

    [Fact]
    public void EveryPieceShowsNumbersForEverySoulbindItCanRollAndForTheWornOne()
    {
        var scores = SourceScores();
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        int checkedPieces = 0;
        foreach (var id in SkillGear.Items.Where(item => !item.Absent && item.Level != 45).Select(item => item.Ids[0]).Concat(GearStats.Default.RolledItems.Where(id => SkillGear.Identify(id)?.Type is "accessory" or "bracelet")).Distinct())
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

    public sealed class CapturedGear : SkillGearView
    {
        [Parameter] public Action<object> Captured { get; set; } = null!;
        protected override void OnInitialized() => Captured(this);
        internal CharacterEquipmentItem[] Worn { set => Equipped = value; }
        internal bool ShowActive { set => Active = value; }
        internal CharacterStatScores Rated { set => Scores = value; }
        internal void Build(RenderTreeBuilder tree) => BuildRenderTree(tree);
    }

#pragma warning disable BL0006 // Runs the production handler of one rendered element.
    private static async Task Fire<T>(Action<RenderTreeBuilder> build, string attribute, string? value, string name, T args)
    {
        using var tree = new RenderTreeBuilder();
        build(tree);
        var frames = tree.GetFrames();
        var index = Enumerable.Range(0, frames.Count).Single(i => frames.Array[i].FrameType == RenderTreeFrameType.Attribute
            && frames.Array[i].AttributeName == attribute && (value is null || Equals(frames.Array[i].AttributeValue, value)));
        while (frames.Array[index].FrameType != RenderTreeFrameType.Element) index--;
        var callback = Enumerable.Range(index + 1, frames.Array[index].ElementSubtreeLength - 1).Select(i => frames.Array[i])
            .First(frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == name).AttributeValue;
        if (callback is EventCallback untyped) await untyped.InvokeAsync(args);
        else if (callback is Func<Task> own) await own(); // The component's own method is stored without its receiver.
        else await Assert.IsType<EventCallback<T>>(callback).InvokeAsync(args);
    }
#pragma warning restore BL0006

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
        int opened = 0;
        await fixture.UseGear<CapturedPlanner>(view =>
        {
            view.Opened = () => opened++;
            return Fire(view.Build, "data-open-gear", null, "onclick", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        });
        Assert.Equal(1, opened);
    }

    public sealed class CapturedPlanner : SkillPlannerView
    {
        [Parameter] public Action<object> Captured { get; set; } = null!;
        internal Action Opened { set => OpenGear = EventCallback.Factory.Create(this, value); }
        protected override void OnInitialized() => Captured(this);
        internal void Build(RenderTreeBuilder tree) => BuildRenderTree(tree);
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
        Assert.DoesNotContain("data-daevanion-calculator", html);
        Assert.Equal(22, Regex.Matches(html, "data-planner-skill=").Count);
        Assert.Equal(12, Regex.Matches(html, "data-milestone=\"20\"").Count);
        Assert.Contains("Skill points", html);
        html = await fixture.Choose("arcana");
        Assert.DoesNotContain("data-gear-piece=", html);
        Assert.DoesNotContain("sp-board-pin", html);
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
        await fixture.Render(snapshot: DemoSnapshot(new Dictionary<ushort, int>
        {
            [7] = 51, [8] = 63, [9] = 50, [10] = 52, [11] = 76,
            [13] = 76, [14] = 38, [15] = 31, [16] = 25, [17] = 38, [3] = 17, [158] = 1240, [159] = 960,
            [592] = 40, [589] = 30, [569] = 25, [164] = 12, [177] = 2500, [184] = 150, [399] = 18, [241] = 500, [148] = 250
        }, omitsZeroKeys: true) with { ActivatedBoards = new(new(ImmutableDictionary<int, ImmutableHashSet<int>>.Empty.Add(71,
                ImmutableHashSet.Create(710113, 710112, 710111, 710110, 710095, 710080, 710065, 710050, 710035))),
                NetworkCombatSourceStatus.Partial, true, At, 1, "fixture"),
            Equipment = new(new([SeasonTwoMace() with { Detail = SeasonTwoMace().Detail with { AdditionalSubStats = [new(425, 1140), new(426, 290)] } }, ExampleEarrings()]), NetworkCombatSourceStatus.Partial, true, At, 1, "fixture"), Skills = ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(DemoDefensePassive, new(DemoDefensePassive, 1, 1, null)), SkillStatus = NetworkCombatSourceStatus.Complete, MarchutanPoints = 45, PointPools = [new(DaevanionBudgetPool.Normal, Total: 376, Status: NetworkCombatSourceStatus.Complete)] },
            faction: Factions.Asmodian);
        var wwwroot = Path.Combine(repository, "src", "Soulcrest.App", "wwwroot");
        var css = string.Join("\n", new[] { "css/app.css", "combat-score-calculator.css", "daevanion-calculator.css", "daevanion-board.css", "pantheon.css", "css/arcana.css", "css/skill-planner.css", "css/board-planner.css", "genus-insight.css" }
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
            foreach (var (section, field, state) in new (string, string, object)[] { ("pets", "PetState", ScoredPets()), ("genus-insight", "GenusState", ScoredGenus()), ("pantheon", "PantheonState", ScoredPantheon()) })
            {
                await scored.Render(section, SourceSnapshot(), Factions.Asmodian);
                await scored.Show(field, state);
                File.WriteAllText(Path.Combine(folder, "score-" + section + "-" + language + ".html"), Page(await scored.Markup()));
            }
            await scored.Render(snapshot: SourceSnapshot());
            await scored.Show("PetState", ScoredPets());
            await scored.Show("PantheonState", ScoredPantheon());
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
                var state = (CharacterCombatSnapshot)fixture.View!.GetType().BaseType!.GetField("State", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.View)!;
                Assert.Contains("data-board-viewer", await fixture.OpenBoard(state, "nezekan"));
                await Task.Delay(1500);
                File.WriteAllText(Path.Combine(folder, "board-" + language + ".html"), Page(await fixture.LastBoard()));
                // One removed and one added branch by hand.
                var nezekan = fixture.BoardPlanner.State("normal").Group.Boards[0];
                var planned = fixture.BoardPlanner.State("normal").Plan!.NodeIds;
                fixture.BoardPlanner.EditNode("normal", nezekan.Nodes.Last(n => planned.Contains(n.Id) && n.Kind != DaevanionNodeKind.Start).Id, false);
                fixture.BoardPlanner.EditNode("normal", nezekan.Nodes.First(n => !planned.Contains(n.Id)).Id, true);
                await fixture.OpenBoard(state, "nezekan");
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

    private static readonly int DemoDefensePassive = CombatEffectCatalog.Default.PassiveEffects
        .First(rule => rule.StatId == "DefenseRatio" && CombatEffectCatalog.Default.GetSkill(rule.SkillId)?.ClassId == "Cleric" && rule.HasUnconditionalPassiveChain).SkillId;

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
        var display = CharacterDisplayStatProjection.Evaluate(new()
        {
            ClientBuild = 26262663, ClassId = "Cleric", Generation = 7,
            NativeStats = new(raw, CombatKnowledgeStatus.Complete, true, 7, At, "own-full-stat-list") { OmitsZeroKeys = omitsZeroKeys },
            HpMaximum = new(1350, CombatKnowledgeStatus.Complete, true, 7, At, "own-entry-resource-maxima", CharacterDisplayVitalSourceKind.Own),
            MpMaximum = new(600, CombatKnowledgeStatus.Complete, true, 7, At, "own-entry-resource-maxima", CharacterDisplayVitalSourceKind.Own)
        });
        return new()
        {
            ProfileId = "workspace-profile", ClassId = "Cleric", CharacterLevel = 45, IsFresh = true,
            Generation = 7, CurrentCombatScore = 45678, ObservedAt = At, DisplayStats = display,
            NativeStats = new(raw.ToImmutableDictionary(), NetworkCombatSourceStatus.Complete, true, At, 1, "own-full-stat-list"),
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
        private readonly HtmlRenderer _renderer;
        private readonly CharacterCombatStateService _character;
        private HtmlRootComponent _root;
        private CapturedWorkspace? _view;
        public Source Source { get; } = new();
        /// <summary>Sets of the worn cards, as the saved profile lists them.</summary>
        public Dictionary<ArcanaCard, string>? WornSets { get; set; }
        public ArcanaDraft Arcana { get; }
        public UiState Ui { get; } = new();
        public ProgressService? PetProgress { get; }
        public string PlanPath => Path.Combine(_directory, "plans.json");
        public List<string> ChangedSections { get; } = [];

        public Fixture(string language, bool withPetProgress = false)
        {
            static LootTrackerCharacterSnapshot? Resolve(OwnCharacterContext _) => new("workspace-profile", "Unused");
            Arcana = new() { WornSets = (_, _) => WornSets };
            _skills = new(Source, Resolve); _character = new(Source, _skills, Resolve);
            var services = new ServiceCollection(); services.AddLogging(); services.AddSingleton(_character);
            services.AddSingleton<INetworkCharacterCombatSource>(Source);
            services.AddSingleton(Arcana);
            services.AddSingleton<DaevanionBoardEditService>();
            services.AddSingleton(BoardPlanner);
            services.AddSingleton(new DaevanionPlanService(PlanPath, new NoSolve()));
            if (withPetProgress)
            {
                var source = PetIdTable.All.Values.First(pet => pet.Genus == "Cogni" && pet.CatalogId is not null);
                var catalog = new PetCatalog([new() { Id = source.CatalogId!, En = source.En, Genus = "cogni",
                    NumericId = source.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }]);
                PetProgress = new ProgressService(Path.Combine(_directory, "progress.json"), catalog);
                services.AddSingleton(PetProgress);
            }
            _services = services.BuildServiceProvider();
            _renderer = new(_services, _services.GetRequiredService<ILoggerFactory>());
            UiText.Language = language;
        }
        public Task<string> Render(string section = "stat-overview", CharacterCombatSnapshot? snapshot = null, string? faction = null) => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            _root = await _renderer.RenderComponentAsync<CapturedWorkspace>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(CombatScoreWorkspaceView.Section)] = section,
                [nameof(CombatScoreWorkspaceView.Faction)] = faction,
                [nameof(CombatScoreWorkspaceView.SectionChanged)] = EventCallback.Factory.Create<string>(this, (Action<string>)ChangedSections.Add),
                [nameof(CombatScoreWorkspaceView.OpenPets)] = EventCallback.Factory.Create(this, () => Ui.Navigate("pets")),
                [nameof(CombatScoreWorkspaceView.OpenPetCategory)] = EventCallback.Factory.Create<string>(this, (Action<string>)Ui.ShowPetCategory),
                [nameof(CapturedWorkspace.InitialSnapshot)] = snapshot,
                [nameof(CapturedWorkspace.Captured)] = (Action<CapturedWorkspace>)(view => _view = view)
            }));
            return WebUtility.HtmlDecode(_root.ToHtmlString());
        });
        public Task UseGear<TView>(Func<TView, Task> use) where TView : IComponent => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            object? captured = null;
            await _renderer.RenderComponentAsync<TView>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { ["Draft"] = Arcana, ["Active"] = true, ["Captured"] = (Action<object>)(view => captured = view) }
                .Where(p => p.Key != "Active" || typeof(SkillGearView).IsAssignableFrom(typeof(TView))).ToDictionary(p => p.Key, p => p.Value)));
            await use((TView)captured!);
        });
        public DaevanionBoardPlanner BoardPlanner { get; } = new();
        internal Task<string> OpenBoard(CharacterCombatSnapshot snapshot, string? family, CharacterStatScores? scores = null) => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            RenderFragment boards = builder =>
            {
                builder.OpenComponent<CurrentBoards>(0);
                builder.AddComponentParameter(1, nameof(CurrentBoards.Character), snapshot);
                builder.AddComponentParameter(2, nameof(CurrentBoards.Draft), Arcana);
                builder.AddComponentParameter(3, nameof(CurrentBoards.InitialFamily), family);
                builder.CloseComponent();
            };
            var root = await _renderer.RenderComponentAsync<CascadingValue<CharacterStatScores>>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { ["Value"] = scores, ["ChildContent"] = boards }));
            _board = root;
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
        private HtmlRootComponent _board;
        public CapturedWorkspace? View => _view;
        public Task<string> LastBoard() => _renderer.Dispatcher.InvokeAsync(_board.ToHtmlString);
        /// <summary>Puts a source state into the open view that has no service in this fixture.</summary>
        public Task<string> Show(string field, object state)
        {
            _view!.GetType().BaseType!.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_view, state);
            return SetFaction(Factions.Asmodian);
        }
        public Task Block(Action action) => _renderer.Dispatcher.InvokeAsync(action);
        /// <summary>The Stat Overview rests between two updates, so a change shows up a moment later.</summary>
        public async Task ShownSequence(long sequence)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (((CharacterCombatSnapshot)Field("State")!).Sequence != sequence) await Task.Delay(20, timeout.Token);
            await Block(() => { });
        }
        public Task<CountedOverviewHost> RenderCountedOverview(CharacterCombatSnapshot snapshot, CharacterStatSources sources) => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            CountedOverviewHost? host = null;
            await _renderer.RenderComponentAsync<CountedOverviewHost>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { ["Snapshot"] = snapshot, ["Sources"] = sources, ["Captured"] = (Action<CountedOverviewHost>)(view => host = view) }));
            return host!;
        });
        public Task<string> SetFaction(string? faction) => _renderer.Dispatcher.InvokeAsync(() =>
        { _view!.SetFaction(faction); return WebUtility.HtmlDecode(_root.ToHtmlString()); });
        public Task Dispatch(Action action) => _renderer.Dispatcher.InvokeAsync(action);
        public Task<string> Html() => _renderer.Dispatcher.InvokeAsync(() => WebUtility.HtmlDecode(_root.ToHtmlString()));
        public async Task WaitForMinimum()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!(await Markup()).Contains("class=\"sp-amount\"", StringComparison.Ordinal))
                await Task.Delay(30, timeout.Token);
        }
        public Task<string> Markup() => _renderer.Dispatcher.InvokeAsync(_root.ToHtmlString);
        public Task<string> Choose(string section) => _renderer.Dispatcher.InvokeAsync(async () =>
        { await _view!.Click("data-combat-subtab", section); return WebUtility.HtmlDecode(_root.ToHtmlString()); });
        public Task OpenSource(CharacterStatSource source) => _renderer.Dispatcher.InvokeAsync(() => _view!.OpenFrom(source));
        public object? Field(string name) => typeof(CombatScoreWorkspaceView).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_view);
        public Task InvokePetNavigation(string? genus = null) => _renderer.Dispatcher.InvokeAsync(() => _view!.InvokePetNavigation(genus));
        public void Publish(int flatHp, long sequence, bool fresh = true)
        {
            var own = new OwnCharacterContext(new(101, 501, 300, "FixtureHiddenIdentity") { ClassId = "Cleric" }, 7)
                { CombatScore = 45678, ObservedAt = At };
            Source.SkillSnapshot = new(own, ImmutableDictionary<int, OwnSkillLevel>.Empty, true, true, At, sequence, "synthetic-skills");
            Source.CombatSnapshot = new()
            {
                Character = own, ClassId = "Cleric", CharacterLevel = 45, Generation = 7, Sequence = sequence,
                CurrentCombatScore = 45678, ObservedAt = At,
                Stats = new(ImmutableDictionary<ushort, int>.Empty.Add(193, flatHp).Add(196, 1000),
                    NetworkCombatSourceStatus.Complete, fresh, At, sequence, "own-full-stat-list")
            };
            Source.Raise();
        }
        public async ValueTask DisposeAsync()
        {
            await _renderer.DisposeAsync(); await _services.DisposeAsync(); _character.Dispose(); _skills.Dispose();
            UiText.Language = _previousLanguage;
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }
    }

    public sealed class Source : INetworkCharacterCombatSource, INetworkSkillSource
    {
        public bool Running { get; set; } = true;
        public NetworkCharacterCombatSnapshot CombatSnapshot { get; set; } = NetworkCharacterCombatSnapshot.Empty;
        public NetworkSkillSnapshot SkillSnapshot { get; set; } = NetworkSkillSnapshot.Empty;
        public event Action? Changed;
        public event Action? OwnCharacterChanged { add { } remove { } }
        public List<IReadOnlyDictionary<byte, System.Collections.Immutable.ImmutableHashSet<int>>> Offers { get; } = [];
        public bool ResumeDaevanionBoards(OwnCharacterContext own, IReadOnlyDictionary<byte, System.Collections.Immutable.ImmutableHashSet<int>> remembered)
        { Offers.Add(remembered); return false; }
        public void Raise() => Changed?.Invoke();
    }

    /// <summary>A parent that hands the Stat Overview its parameters again on every render, as the main page does.</summary>
    public sealed class CountedOverviewHost : ComponentBase
    {
        [Parameter] public CharacterCombatSnapshot Snapshot { get; set; } = CharacterCombatSnapshot.Empty;
        [Parameter] public CharacterStatSources Sources { get; set; } = CharacterStatSources.Empty;
        [Parameter] public Action<CountedOverviewHost>? Captured { get; set; }
        internal CountedOverview? Overview { get; private set; }
        protected override void OnInitialized() => Captured?.Invoke(this);
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<CountedOverview>(0);
            builder.AddComponentParameter(1, nameof(CombatStatOverviewView.Snapshot), Snapshot);
            builder.AddComponentParameter(2, nameof(CombatStatOverviewView.Sources), Sources);
            builder.AddComponentReferenceCapture(3, view => Overview = (CountedOverview)view);
            builder.CloseComponent();
        }
        internal void Again(CharacterCombatSnapshot? snapshot = null, CharacterStatSources? sources = null)
        { Snapshot = snapshot ?? Snapshot; Sources = sources ?? Sources; StateHasChanged(); }
    }
    public sealed class CountedOverview : CombatStatOverviewView
    {
        internal int Builds { get; private set; }
        internal void Build(RenderTreeBuilder tree) => base.BuildRenderTree(tree);
        internal object? Rows => typeof(CombatStatOverviewView).GetField("AllRows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(this);
        protected override void BuildRenderTree(RenderTreeBuilder builder) { Builds++; base.BuildRenderTree(builder); }
    }

    public sealed class CapturedWorkspace : CombatScoreWorkspaceView
    {
        [Parameter] public CharacterCombatSnapshot? InitialSnapshot { get; set; }
        [Parameter] public Action<CapturedWorkspace>? Captured { get; set; }
        internal async Task OpenFrom(CharacterStatSource source)
        {
            await (Task)typeof(CombatScoreWorkspaceView).GetMethod("OpenSource", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, [source])!;
            StateHasChanged();
        }
        /// <summary>Every request to render this page again.</summary>
        internal int RenderRequests { get; private set; }
        protected override bool ShouldRender() { RenderRequests++; return base.ShouldRender(); }
        internal void SetFaction(string? faction) { Faction = faction; OnParametersSet(); StateHasChanged(); }
        protected override void OnInitialized()
        {
            base.OnInitialized();
            // The breakdowns are only drawn for opened values; most tests read them.
            foreach (var row in CombatStatOverviewCatalog.ActiveMainGroups.Concat(CombatStatOverviewCatalog.ActiveSubGroups).SelectMany(group => group.Rows)) OpenStats.Add(row.Id);
            if (InitialSnapshot is not null)
                typeof(CombatScoreWorkspaceView).GetField("State", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(this, InitialSnapshot);
            Captured?.Invoke(this);
        }
#pragma warning disable BL0006 // Exercise the production button callback, shared by pointer and native keyboard activation.
        public async Task InvokePetNavigation(string? genus)
        {
            using var page = new RenderTreeBuilder();
            typeof(CombatScoreWorkspaceView).GetMethod("BuildRenderTree", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, [page]);
            // The tab content sits inside the cascading combat scores.
            var content = page.GetFrames().Array.Single(frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "ChildContent" && frame.AttributeValue is RenderFragment);
            using var tree = new RenderTreeBuilder();
            ((RenderFragment)content.AttributeValue)(tree);
            var frames = tree.GetFrames();
            var index = Enumerable.Range(0, frames.Count).Single(i => frames.Array[i].FrameType == RenderTreeFrameType.Component
                && frames.Array[i].ComponentType == typeof(CombatSourceCategoryView));
            var name = genus is null ? nameof(CombatSourceCategoryView.OpenPets) : nameof(CombatSourceCategoryView.OpenPetCategory);
            var callback = Enumerable.Range(index + 1, frames.Array[index].ComponentSubtreeLength - 1).Select(i => frames.Array[i])
                .Single(frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == name).AttributeValue;
            if (genus is null) await Assert.IsType<EventCallback>(callback).InvokeAsync();
            else await Assert.IsType<EventCallback<string>>(callback).InvokeAsync(genus);
        }

        public async Task Click(string attribute, string? value = null)
        {
            using var tree = new RenderTreeBuilder();
            typeof(CombatScoreWorkspaceView).GetMethod("BuildRenderTree", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, [tree]);
            var frames = tree.GetFrames();
            var index = Enumerable.Range(0, frames.Count).Single(i => frames.Array[i].FrameType == RenderTreeFrameType.Attribute
                && frames.Array[i].AttributeName == attribute && (value is null || Equals(frames.Array[i].AttributeValue, value)));
            while (frames.Array[index].FrameType != RenderTreeFrameType.Element) index--;
            var callback = Enumerable.Range(index + 1, frames.Array[index].ElementSubtreeLength - 1).Select(i => frames.Array[i])
                .Single(frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "onclick").AttributeValue;
            if (callback is EventCallback<Microsoft.AspNetCore.Components.Web.MouseEventArgs> typed) await typed.InvokeAsync(new());
            else if (callback is EventCallback untyped) await untyped.InvokeAsync();
            else if (callback is Action synchronous) synchronous();
            else if (callback is Func<Task> asynchronous) await asynchronous();
            else throw new InvalidOperationException("Unexpected production button callback.");
            StateHasChanged();
        }
#pragma warning restore BL0006
    }

    private sealed class NoSolve : IDaevanionOptimizer
    {
        public Task<DaevanionOptimizationResult> OptimizeAsync(DaevanionOptimizationRequest request,
            IProgress<DaevanionOptimizationProgress>? progress = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("A workspace render must not start optimization.");
    }
}
