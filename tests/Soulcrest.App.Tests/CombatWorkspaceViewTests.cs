using System.Collections.Immutable;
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
            Assert.Equal(103, Regex.Matches(html, "data-pantheon-decor=").Count);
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
        html = await fixture.Html();
        Assert.Contains("data-display-value=\"1430\"", Row(html, "HPMax"));

        await fixture.Dispatch(() => fixture.Publish(1300, 3, fresh: false));
        html = await fixture.Html();
        Assert.Contains("data-display-status=\"Stale\"", Row(html, "HPMax"));
        Assert.Contains("data-display-value=\"\"", Row(html, "HPMax"));

        await fixture.Dispatch(() => { fixture.Source.Running = false; fixture.Source.Raise(); });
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

    public sealed class CapturedGear : SkillGearView
    {
        [Parameter] public Action<object> Captured { get; set; } = null!;
        protected override void OnInitialized() => Captured(this);
        internal CharacterEquipmentItem[] Worn { set => Equipped = value; }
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
            Equipment = new(new([SeasonTwoMace(), ExampleEarrings()]), NetworkCombatSourceStatus.Partial, true, At, 1, "fixture"), MarchutanPoints = 45, PointPools = [new(DaevanionBudgetPool.Normal, Total: 376, Status: NetworkCombatSourceStatus.Complete)] },
            faction: Factions.Asmodian);
        var wwwroot = Path.Combine(repository, "src", "Soulcrest.App", "wwwroot");
        var css = string.Join("\n", new[] { "css/app.css", "combat-score-calculator.css", "daevanion-calculator.css", "daevanion-board.css", "pantheon.css", "css/arcana.css", "css/skill-planner.css", "css/board-planner.css" }
            .Select(file => File.ReadAllText(Path.Combine(wwwroot, file))));
        var baseUri = new Uri(wwwroot + Path.DirectorySeparatorChar).AbsoluteUri;
        Directory.CreateDirectory(folder);
        // A new user without automatic slots sees the setup hint.
        await fixture.Choose("skill-planner");
        await Task.Delay(4000);
        var setup = await fixture.Markup();
        Assert.Contains("data-planner-setup", setup); Assert.DoesNotContain("workspace-profile", setup);
        File.WriteAllText(Path.Combine(folder, "workspace-planner-setup-" + language + ".html"), Page(setup));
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
        public ArcanaDraft Arcana { get; } = new();
        public UiState Ui { get; } = new();
        public ProgressService? PetProgress { get; }
        public string PlanPath => Path.Combine(_directory, "plans.json");
        public List<string> ChangedSections { get; } = [];

        public Fixture(string language, bool withPetProgress = false)
        {
            static LootTrackerCharacterSnapshot? Resolve(OwnCharacterContext _) => new("workspace-profile", "Unused");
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
        public Task<string> OpenBoard(CharacterCombatSnapshot snapshot, string? family) => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await _renderer.RenderComponentAsync<CurrentBoards>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { [nameof(CurrentBoards.Character)] = snapshot, [nameof(CurrentBoards.Draft)] = Arcana, [nameof(CurrentBoards.InitialFamily)] = family }));
            _board = root;
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
        private HtmlRootComponent _board;
        public CapturedWorkspace? View => _view;
        public Task<string> LastBoard() => _renderer.Dispatcher.InvokeAsync(_board.ToHtmlString);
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

    public sealed class CapturedWorkspace : CombatScoreWorkspaceView
    {
        [Parameter] public CharacterCombatSnapshot? InitialSnapshot { get; set; }
        [Parameter] public Action<CapturedWorkspace>? Captured { get; set; }
        internal void SetFaction(string? faction) { Faction = faction; OnParametersSet(); StateHasChanged(); }
        protected override void OnInitialized()
        {
            base.OnInitialized();
            if (InitialSnapshot is not null)
                typeof(CombatScoreWorkspaceView).GetField("State", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(this, InitialSnapshot);
            Captured?.Invoke(this);
        }
#pragma warning disable BL0006 // Exercise the production button callback, shared by pointer and native keyboard activation.
        public async Task InvokePetNavigation(string? genus)
        {
            using var tree = new RenderTreeBuilder();
            typeof(CombatScoreWorkspaceView).GetMethod("BuildRenderTree", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, [tree]);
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
