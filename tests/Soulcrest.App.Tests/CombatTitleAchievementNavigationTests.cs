using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Combat;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>Production component callbacks and typed metadata only; no host, network or user profile.</summary>
[Collection("Settings file")]
public sealed class CombatTitleAchievementNavigationTests
{
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task ATitleRouteNavigatesToItsExactFamilyAndRequiredStageAfterAnotherFilter(string language)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.RenderView();
        Assert.Equal(new[] { 11, 22, 33 }, AchievementIds(html).Order());
        html = await fixture.Click("data-achievement-category-filter", "Challenge");
        Assert.Equal(new[] { 33 }, AchievementIds(html));
        html = await fixture.Update(new(22, 222));
        Assert.Equal(new[] { 22 }, AchievementIds(html));
        Assert.Contains("data-achievement-linked-family=\"22\"", html);
        Assert.Contains("data-achievement-stage=\"222\"", Card(html, 22));
        Assert.Contains("data-current-stage-scope=\"Catalogue\"", Card(html, 22));
        Assert.Contains("data-achievement-title-link=\"1001\"", Card(html, 22));
        Assert.DoesNotContain("data-achievement-title-link=\"1002\"", Card(html, 22));
        Assert.DoesNotContain("data-achievement-title-link=\"1003\"", Card(html, 22));
        Assert.DoesNotContain("disabled", Regex.Match(Card(html, 22), "<button[^>]*data-achievement-title-link=\"1001\"[^>]*>").Value);
    }

    [Fact]
    public async Task NormalParameterUpdatesKeepTheManualStageWhileANewNavigationRequestCanChooseAnother()
    {
        await using var fixture = new Fixture("en");
        var request = new CombatAchievementNavigationRequest(22, 222);
        await fixture.RenderView(request);
        var html = await fixture.ChangeStage(22, 223);
        Assert.Contains("data-achievement-stage=\"223\"", Card(html, 22));
        html = await fixture.Update(request);
        Assert.Equal(new[] { 22 }, AchievementIds(html));
        Assert.Contains("data-achievement-stage=\"223\"", Card(html, 22));
        html = await fixture.Update(new(22, 221));
        Assert.Contains("data-achievement-stage=\"221\"", Card(html, 22));
    }

    [Fact]
    public async Task ANavigationWithoutAStageReturnsToAutomaticSelectionInsteadOfKeepingAnOlderRequiredTier()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.RenderView(new(22, 222));
        Assert.Contains("data-achievement-stage=\"222\"", Card(html, 22));
        html = await fixture.Update(new(22));
        Assert.Equal(new[] { 22 }, AchievementIds(html));
        Assert.Contains("data-achievement-stage=\"221\"", Card(html, 22));
        Assert.DoesNotContain("data-achievement-follow-current", Card(html, 22));
    }

    [Fact]
    public async Task ShowAllAndNormalFilterButtonsLeaveTheLinkedFamilySelection()
    {
        await using var fixture = new Fixture("en");
        await fixture.RenderView(new(22, 222));
        var html = await fixture.ClickText(UiText.T("Alle Erfolge anzeigen"));
        Assert.Equal(new[] { 11, 22, 33 }, AchievementIds(html).Order());
        Assert.DoesNotContain("data-achievement-linked-family=", html);
        await fixture.Update(new(22, 222));
        html = await fixture.Click("data-achievement-progress-filter", "All");
        Assert.Equal(new[] { 11, 22, 33 }, AchievementIds(html).Order());
        Assert.DoesNotContain("data-achievement-linked-family=", html);
        await fixture.Update(new(22, 222));
        html = await fixture.Click("data-achievement-category-filter", "Growth");
        Assert.Equal(new[] { 11, 22 }, AchievementIds(html).Order());
        Assert.DoesNotContain("data-achievement-linked-family=", html);
    }

    [Fact]
    public async Task InvalidNavigationIdsNeverCreateAnUnmappedCardOrStage()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.RenderView(new(99999, 9999901));
        Assert.Equal(new[] { 11, 22, 33 }, AchievementIds(html).Order());
        Assert.DoesNotContain("data-achievement-linked-family=", html);
        html = await fixture.Update(new(22, 222));
        Assert.Contains("data-achievement-stage=\"222\"", Card(html, 22));
        html = await fixture.Update(new(22, 9999901));
        Assert.Equal(new[] { 22 }, AchievementIds(html));
        Assert.Contains("data-achievement-stage=\"221\"", Card(html, 22));
        Assert.DoesNotContain("data-achievement-stage=\"9999901\"", html);
    }

    [Fact]
    public async Task InverseTitleRewardsUseExactFamilyStageAndBuildAndInvokeTheTitleId()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.RenderRewards(22, 222, 42);
        Assert.Equal(new[] { 1001 }, TitleIds(html));
        await fixture.ClickReward(1001);
        Assert.Equal(new[] { 1001 }, fixture.OpenedTitles);
        html = await fixture.RenderRewards(33, 222, 42);
        Assert.Equal(new[] { 1002 }, TitleIds(html));
        html = await fixture.RenderRewards(22, 221, 42);
        Assert.Equal(new[] { 1003 }, TitleIds(html));
        html = await fixture.RenderRewards(22, 222, 43);
        Assert.Empty(TitleIds(html));
        html = await fixture.RenderRewards(22, 222, 42, titleBuild: 43);
        Assert.Empty(TitleIds(html));
        html = await fixture.RenderRewards(22, 222, 42, unlockBuild: 43);
        Assert.Empty(TitleIds(html));
    }

    [Fact]
    public async Task MatchingNamesAndQuestRewardsNeverProduceAdditionalAchievementTitleLinks()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.RenderRewards(22, 222, 42);
        Assert.Equal(new[] { 1001 }, TitleIds(html));
        Assert.Contains(">Shared title name</span>", html);
        Assert.DoesNotContain("data-achievement-title-link=\"1004\"", html);
    }

    private static int[] AchievementIds(string html) => Regex.Matches(html, "data-achievement-card=\"(\\d+)\"")
        .Select(match => int.Parse(match.Groups[1].Value)).ToArray();
    private static int[] TitleIds(string html) => Regex.Matches(html, "data-achievement-title-link=\"(\\d+)\"")
        .Select(match => int.Parse(match.Groups[1].Value)).ToArray();
    private static string Card(string html, int id) => Regex.Match(html,
        "<article\\b[^>]*data-achievement-card=\"" + id + "\"[^>]*>.*?</article>", RegexOptions.Singleline).Value;

    private static CombatAchievementDisplayCatalog Achievements() => CombatAchievementDisplayCatalog.FromJson(JsonSerializer.Serialize(new
    {
        schema = 1, metadataBuild = 42, referenceOnly = true, doesNotEstablishCompletionOrClaim = true,
        categories = new[] { new CombatAchievementCategoryDefinition("Growth", "Wachstum", "Progress"),
            new CombatAchievementCategoryDefinition("Challenge", "Herausforderung", "Challenge") },
        groups = Array.Empty<CombatAchievementGroupDefinition>(),
        achievements = new[] { 11, 22, 33 }.Select(id => new CombatAchievementDisplayDefinition(id,
            id == 33 ? "Challenge" : "Growth", null, "Gleicher Familienname", "Shared family name",
            "Bedingung", "Condition", null, 10, [])
        {
            Stages = Enumerable.Range(1, 3).Select(ordinal => new CombatAchievementDisplayStage(id * 10 + ordinal,
                "Stufe " + ordinal, "Stage " + ordinal, "Bedingung " + ordinal, "Condition " + ordinal,
                null, ordinal * 10, [])).ToArray(),
        }).ToArray(),
    }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

    private static CombatTitleDisplayCatalog Titles(int build = 42) => CombatTitleDisplayCatalog.FromJson(JsonSerializer.Serialize(new
    {
        schema = 2, metadataBuild = build, presentationOnly = true, doesNotEstablishOwnershipOrEffectApplicability = true,
        titles = new[] { 1001, 1002, 1003, 1004 }.Select(id => new CombatTitleDisplayDefinition(id,
            "Gleicher Titelname", "Shared title name", "Attack") { Grade = "Common", Origin = "Growth" }).ToArray(),
    }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

    private static CombatTitleUnlockCatalog Unlocks(int build = 42) => CombatTitleUnlockCatalog.FromJson(JsonSerializer.Serialize(new
    {
        schema = 1, metadataBuild = build, referenceOnly = true,
        doesNotEstablishAvailabilityOwnershipCompletionOrClaim = true,
        titles = new[]
        {
            new CombatTitleUnlockDefinition(1001, [7001], [Route("AchievementRewardItem", 22, 222, 7001)]),
            new CombatTitleUnlockDefinition(1002, [7002], [Route("AchievementRewardItem", 33, 222, 7002)]),
            new CombatTitleUnlockDefinition(1003, [7003], [Route("AchievementRewardItem", 22, 221, 7003)]),
            new CombatTitleUnlockDefinition(1004, [7004], [Route("QuestRewardItem", 22, null, 7004)]),
        },
    }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    private static CombatTitleUnlockRoute Route(string kind, int source, int? stage, int item) =>
        new(kind, source, stage, item, "Gleiche Quelle", "Shared source", "Gleiche Bedingung", "Shared condition");

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _language = UiText.Language;
        private readonly ServiceProvider _provider;
        private readonly ViewRenderer _renderer;
        private RenderedView? _view;
        private RenderedView? _rewards;
        private long _sequence;
        public List<int> OpenedTitles { get; } = [];
        public Fixture(string language)
        {
            UiText.Language = language;
            var services = new ServiceCollection(); services.AddLogging(); _provider = services.BuildServiceProvider();
            _renderer = new(_provider, _provider.GetRequiredService<ILoggerFactory>());
        }
        public async Task<string> RenderView(CombatAchievementNavigationRequest? navigation = null)
        {
            _view = await _renderer.RenderAsync<CombatAchievementsView>(new Dictionary<string, object?>
                {
                    [nameof(CombatAchievementsView.Snapshot)] = CharacterCombatSnapshot.Empty with { ProfileId = "synthetic-navigation-profile" },
                    [nameof(CombatAchievementsView.Catalog)] = Achievements(), [nameof(CombatAchievementsView.TitleCatalog)] = Titles(),
                    [nameof(CombatAchievementsView.TitleUnlockCatalog)] = Unlocks(), [nameof(CombatAchievementsView.Navigation)] = navigation,
                    [nameof(CombatAchievementsView.ShowTitle)] = EventCallback.Factory.Create<int>(OpenedTitles, (int id) => OpenedTitles.Add(id)),
                });
            return await _view.Html();
        }
        public async Task<string> RenderRewards(int family, int stage, int build, int titleBuild = 42, int unlockBuild = 42)
        {
            _rewards = await _renderer.RenderAsync<CombatAchievementTitleRewards>(new Dictionary<string, object?>
                {
                    [nameof(CombatAchievementTitleRewards.FamilyId)] = family, [nameof(CombatAchievementTitleRewards.StageId)] = stage,
                    [nameof(CombatAchievementTitleRewards.MetadataBuild)] = build, [nameof(CombatAchievementTitleRewards.Catalog)] = Titles(titleBuild),
                    [nameof(CombatAchievementTitleRewards.UnlockCatalog)] = Unlocks(unlockBuild),
                    [nameof(CombatAchievementTitleRewards.ShowTitle)] = EventCallback.Factory.Create<int>(OpenedTitles, (int id) => OpenedTitles.Add(id)),
                });
            return await _rewards.Html();
        }
        public Task<string> Update(CombatAchievementNavigationRequest? navigation) => _view!.Set((nameof(CombatAchievementsView.Navigation), navigation),
            (nameof(CombatAchievementsView.Snapshot), CharacterCombatSnapshot.Empty with { ProfileId = "synthetic-navigation-profile", Sequence = ++_sequence }));
        public Task<string> ChangeStage(int family, int stage) => _view!.Change($"[data-achievement-stage-select='{family}']", stage.ToString());
        public Task<string> Click(string attribute, string value) => _view!.Click($"[{attribute}='{value}']");
        public Task<string> ClickText(string text) => _view!.Click("button", text);
        public Task ClickReward(int id) => _rewards!.Click($"[data-achievement-title-link='{id}']");
        public async ValueTask DisposeAsync()
        { await _renderer.CloseAsync(); await _provider.DisposeAsync(); UiText.Language = _language; }
    }
}
