using System.Collections.Immutable;
using System.Net;
using System.Reflection;
using System.Text.Json;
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
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class CombatWingsViewTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BaseOwnedBonusesStackOnceWithoutEquippedValuesAndKeepUnitsIndependent()
    {
        var catalog = Catalog();
        var result = CombatWingsPresentation.OwnedPassives(catalog, [1, 1, 2], true, "en");
        Assert.Equal(CombatKnowledgeStatus.Complete, result.Status);
        Assert.Equal(15m, result.Rows.Single(row => row.Key == new CombatTitlePassiveKey("Attack", "Points")).Value);
        Assert.Equal(2m, result.Rows.Single(row => row.Key == new CombatTitlePassiveKey("AttackPercent", "Percent")).Value);
        Assert.Equal(2, result.Rows.Single(row => row.Key.Unit == "Points").WingCount);
        var unknown = CombatWingsPresentation.OwnedPassives(catalog, [1, 999], true, "en");
        Assert.Equal(CombatKnowledgeStatus.Partial, unknown.Status);
        Assert.All(unknown.Rows, row => Assert.Null(row.Value));
    }

    [Fact]
    public void MissingBonusesUseOnlyUnownedBaseWingsOfKnownFaction()
    {
        var result = CombatWingsPresentation.MissingPassives(Catalog(), [1], true, Factions.Elyos, "en");
        Assert.Equal(CombatKnowledgeStatus.Complete, result.Status);
        var attack = Assert.Single(result.Rows);
        Assert.Equal(5m, attack.Value); Assert.Equal(1, attack.WingCount);
        foreach (var resultUnknown in new[]
        {
            CombatWingsPresentation.MissingPassives(Catalog(), [1], false, Factions.Elyos, "en"),
            CombatWingsPresentation.MissingPassives(Catalog(), [1], true, null, "en")
        })
        {
            Assert.Equal(CombatKnowledgeStatus.Partial, resultUnknown.Status);
            Assert.All(resultUnknown.Rows, row => Assert.Null(row.Value));
        }
        var empty = CombatWingsPresentation.OwnedPassives(Catalog(), [], true, "en");
        Assert.Equal(CombatKnowledgeStatus.Complete, empty.Status); Assert.Empty(empty.Rows);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task MissingStatUsesProductionCallbackAndLeavesActiveWingVisible(string language)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render(Snapshot([1]));
        Assert.Equal(new[] { 1, 2, 4 }, WingIds(html));
        Assert.Contains("icons/combat/wings/example.png", html);
        Assert.DoesNotContain("offensive-tab", html);
        Assert.Contains("data-wing-owned-count=\"1\"", html);
        Assert.Contains("cw-wing-owned", WingCard(html, 1));
        Assert.DoesNotContain("cw-wing-owned", WingCard(html, 2));
        Assert.Contains("data-wing-owned-stat-value=\"10\"", html);
        Assert.Contains("data-wing-missing-stat-value=\"5\"", html);
        Assert.Contains("data-equipped-wing=\"1\"", html);
        Assert.DoesNotContain("255", html); // Stored enchantment never appears in the base UI.
        html = await fixture.Click("data-wing-passive-filter", "Attack|Points");
        Assert.Equal(new[] { 2 }, WingIds(html));
        Assert.Contains("data-equipped-wing=\"1\"", html);
        Assert.Contains("data-wing-passive-selection=\"Attack|Points\"", html);
        Assert.Contains("ct-effect-selected", html);
        html = await fixture.Click("data-wing-clear-passive-filter", "clear");
        Assert.Equal(new[] { 1, 2, 4 }, WingIds(html));
        html = await fixture.Click("data-wing-ownership-filter", "Owned");
        Assert.Equal(new[] { 1 }, WingIds(html));
        Assert.Contains("data-equipped-wing=\"1\"", html);
    }

    [Fact]
    public async Task HistoricalOwnershipNeverRestoresCurrentEquipmentOrLeaksAcrossProfiles()
    {
        await using var fixture = new Fixture();
        var saved = new ProfileWingSnapshot("fixture-one", Wings([1]), At.AddDays(-1), "own-wing-ownership-list");
        var snapshot = Snapshot([1]) with { IsFresh = false };
        var html = await fixture.Render(snapshot, saved);
        Assert.Contains("data-wing-ownership-source=\"Saved\"", html);
        Assert.Contains("data-saved-wing-count=\"1\"", html);
        Assert.Contains("cw-wing-owned", WingCard(html, 1));
        Assert.DoesNotContain("cw-wing-owned", WingCard(html, 2));
        Assert.DoesNotContain("data-wing-owned-count", html);
        Assert.DoesNotContain("data-equipped-wing", html);
        Assert.DoesNotContain("fixture-one", html);
        await fixture.Click("data-wing-passive-filter", "Attack|Points");
        await fixture.Update(CharacterCombatSnapshot.Empty with { ProfileId = "fixture-two" }, saved);
        html = await fixture.Html();
        Assert.DoesNotContain("data-wing-passive-selection", html);
        Assert.Contains("data-wing-ownership-source=\"Unknown\"", html);
        Assert.DoesNotContain("data-saved-wing-count", html);
        Assert.DoesNotContain("data-wing-owned=\"NotOwned\"", html);
        Assert.DoesNotContain("data-wing-owned=\"SavedOwned\"", html);
        Assert.DoesNotContain("data-wing-missing-stat-value=", html);
    }

    [Fact]
    public async Task EquipmentAndOwnershipStayIndependentAndUnknownDoesNotBecomeZero()
    {
        await using var fixture = new Fixture();
        var snapshot = Snapshot([1]);
        snapshot = snapshot with { WingOwnership = NetworkCombatDomain<CharacterWingOwnership>.Unknown };
        var html = await fixture.Render(snapshot);
        Assert.Contains("data-equipped-wing=\"1\"", html);
        Assert.DoesNotContain("data-wing-owned-count", html);
        Assert.Contains("data-wing-owned=\"Unknown\"", html);
        Assert.DoesNotContain("cw-wing-owned", WingCard(html, 1));
        Assert.DoesNotContain("data-wing-missing-stat-value=", html);
        await fixture.Update(Snapshot([]) with { EquippedWing = new(new(0, null, null), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") });
        html = await fixture.Html();
        Assert.Contains("data-wing-owned-count=\"0\"", html);
        Assert.Contains("data-equipped-wing=\"0\"", html);
        await fixture.Update(Snapshot([1]) with { EquippedWing = new(new(null, null, 2), NetworkCombatSourceStatus.Partial, true, At, 1, "fixture-skin-only") });
        html = await fixture.Html();
        Assert.DoesNotContain("data-equipped-wing", html);
        Assert.Contains("data-wing-equipped-awaiting-current", html);
        Assert.Contains("data-wing-owned-count=\"1\"", html);
    }

    [Fact]
    public async Task ClickShowsTheOriginUntilClosedOrTheCharacterChanges()
    {
        await using var fixture = new Fixture();
        var html = await fixture.Render(Snapshot([30201900]), catalog: CombatWingDisplayCatalog.Default);
        Assert.DoesNotContain("data-wing-origin=", html);
        html = await fixture.Click("data-wing-select-id", "30201900");
        Assert.Contains("data-wing-detail-id=\"30201900\"", html);
        Assert.Contains("aria-pressed=\"true\"", WingCard(html, 30201900));
        Assert.Contains("Ferocious Horn Den", html); Assert.Contains("Conquest: Normal · Hard", html);
        Assert.Contains("10× Radiant Odyle", html);
        Assert.DoesNotContain("data-equipped-wing", html);
        html = await fixture.Click("data-wing-select-id", "30202300");
        Assert.Contains("data-wing-origin-status=\"Unknown\"", html);
        html = await fixture.Click("data-wing-close-detail", "close");
        Assert.DoesNotContain("data-wing-origin=", html); Assert.Contains("data-equipped-wing=", html);
        await fixture.Click("data-wing-select-id", "30201900");
        await fixture.Update(Snapshot([30201900]) with { ProfileId = "fixture-two" });
        Assert.DoesNotContain("data-wing-origin=", await fixture.Html());
    }

    [Fact]
    public async Task ShopWingSwitchHidesOnlyTurquoiseWingsAndIsRemembered()
    {
        using var stored = new CombatWingOriginTests.PriceFixture(); // restores the settings file
        stored.Settings.Current.HideShopWings = false;
        var catalog = CombatWingDisplayCatalog.Default; var snapshot = Snapshot([30201900]);
        await using (var fixture = new Fixture(settings: stored.Settings))
        {
            var before = WingIds(await fixture.Render(snapshot, catalog: catalog));
            Assert.Equal(54, before.Length);
            await fixture.Click("data-wing-select-id", "30202300");
            var html = await fixture.HideShop(true);
            Assert.Equal(before.Where(id => catalog.Find(id)!.Grade != "Special"), WingIds(html));
            Assert.Equal(31, WingIds(html).Length);
            Assert.DoesNotContain("data-wing-origin=", html);
            Assert.DoesNotContain("data-wing-grade=\"Special\"", await fixture.Click("data-wing-ownership-filter", "Missing"));
        }
        Assert.True(new SettingsService().Current.HideShopWings);
        await using var reopened = new Fixture(settings: stored.Settings);
        Assert.Equal(31, WingIds(await reopened.Render(snapshot, catalog: catalog)).Length);
        Assert.Equal(54, WingIds(await reopened.HideShop(false)).Length);
    }

    [Fact]
    public async Task FailedSaveIsReportedAndTheSwitchKeepsTheStoredValue()
    {
        using var stored = new CombatWingOriginTests.PriceFixture(); // restores the settings file
        stored.Settings.SetHideShopWings(true); stored.Settings.SetHideShopWings(false); // the file exists
        await using var fixture = new Fixture(settings: stored.Settings);
        await fixture.Render(Snapshot([30201900]), catalog: CombatWingDisplayCatalog.Default);
        await fixture.Click("data-wing-select-id", "30202300");
        string html;
        using (new FileStream(AppPaths.SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            html = await fixture.HideShop(true);
        Assert.Contains("data-wing-hide-shop-error", html); Assert.Contains("data-wing-hide-shop=\"false\"", html);
        Assert.Equal(54, WingIds(html).Length); Assert.Contains("data-wing-detail-id=\"30202300\"", html);
        html = await fixture.HideShop(true);
        Assert.DoesNotContain("data-wing-hide-shop-error", html); Assert.Equal(31, WingIds(html).Length);
    }

    [Fact]
    public async Task SelectedWingShowsTheMarketTotal()
    {
        using var prices = new CombatWingOriginTests.PriceFixture();
        await prices.Service.RefreshAsync();
        await using var fixture = new Fixture(prices: prices.Service);
        await fixture.Render(Snapshot([30201900]), catalog: CombatWingDisplayCatalog.Default);
        var html = await fixture.Click("data-wing-select-id", "30201900");
        Assert.Contains("data-wing-price-total=\"10709975\"", html);
        Assert.Contains("10,709,975 Kina", html); Assert.Contains("1,022,998 Kina each", html);
        html = await fixture.Click("data-wing-select-id", "30101200");
        Assert.Contains("data-wing-price-total=\"unknown\"", html); Assert.Contains("No offer", html);
    }

    [Fact]
    public async Task ListSortsByEitherScoreInEveryFilterAndRemembersIt()
    {
        using var stored = new CombatWingOriginTests.PriceFixture(); // restores the settings file
        stored.Settings.Current.HideShopWings = false; stored.Settings.Current.WingSort = "nonsense";
        var catalog = CombatWingDisplayCatalog.Default;
        var snapshot = CombatWorkspaceViewTests.CollectionSnapshot();
        var scores = CharacterStatScores.Create(snapshot, CharacterStatSources.Create(snapshot, [], null, null, GenusInsightSnapshot.Empty))!;
        await using (var fixture = new Fixture(settings: stored.Settings))
        {
            var html = await fixture.Render(snapshot, catalog: catalog, faction: Factions.Asmodian, scores: scores);
            var byGrade = OrderedIds(html);
            Assert.Contains("data-wing-sort=\"Grade\"", html);
            Assert.Equal(CombatWingsPresentation.CollectionIds(catalog, null, Factions.Asmodian, "en"), byGrade);
            foreach (var (sort, part) in new[] { ("Equipped", "ct-card-equipped"), ("Owned", "ct-card-owned") })
            {
                html = await fixture.Sort(sort);
                Assert.Contains("data-wing-sort=\"" + sort + "\"", html);
                Assert.NotEqual(byGrade, OrderedIds(html));
                Assert.Equal(byGrade.Order(), OrderedIds(html).Order());
                AssertDescending(html, part);
                foreach (var filter in new[] { "Owned", "Missing" }) AssertDescending(await fixture.Click("data-wing-ownership-filter", filter), part);
                await fixture.Click("data-wing-ownership-filter", "All");
            }
            Assert.Equal(byGrade, OrderedIds(await fixture.Sort("Grade")));
            await fixture.Sort("Equipped");
        }
        Assert.Equal("Equipped", new SettingsService().Current.WingSort);
        await using var reopened = new Fixture(settings: stored.Settings);
        AssertDescending(await reopened.Render(snapshot, catalog: catalog, faction: Factions.Asmodian, scores: scores), "ct-card-equipped");

        static void AssertDescending(string html, string part)
        {
            var values = OrderedIds(html).Select(id => Regex.Match(WingCard(html, id), "class=\"" + part + "\".*?data-score-tag=\"(-?\\d+)\"[^>]*>([^<]*)<", RegexOptions.Singleline))
                .Where(match => match.Success).Select(match => match.Groups[2].Value.Contains(" 0 CP", StringComparison.Ordinal) ? 0 : int.Parse(match.Groups[1].Value)).ToArray();
            Assert.True(values.Length > 3);
            Assert.Equal(values.OrderDescending(), values);
        }
    }

    [Fact]
    public void UnknownScoresComeLastAndEqualOnesKeepTheirOrder()
    {
        var scores = new Dictionary<int, CombatScoreShare?> { [1] = null, [2] = new(-5, 0), [3] = new(7, 0), [4] = new(7.2, 0), [5] = new(0, 0) };
        Assert.Equal([3, 4, 5, 2, 1], CombatWingsPresentation.ByScore([1, 2, 3, 4, 5], id => scores[id]));
    }

    [Fact]
    public async Task CardScoresAreCalculatedOnceUntilTheirSourcesChange()
    {
        var snapshot = CombatWorkspaceViewTests.CollectionSnapshot();
        var scores = CharacterStatScores.Create(snapshot, CharacterStatSources.Create(snapshot, [], null, null, GenusInsightSnapshot.Empty))!;
        await using var fixture = new Fixture();
        await fixture.Render(snapshot, catalog: CombatWingDisplayCatalog.Default, faction: Factions.Asmodian, scores: scores);
        var before = fixture.CardScores;
        Assert.NotNull(before);
        await fixture.Sort("Owned"); await fixture.Click("data-wing-ownership-filter", "Missing"); await fixture.Update(snapshot with { });
        Assert.Same(before, fixture.CardScores);
        await fixture.Update(snapshot with { EquippedWing = new(new(0, null, null), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") });
        Assert.NotSame(before, fixture.CardScores);
    }

    [Fact]
    public async Task SavedValuesWithOtherWingsStillCompareWithTheWornOnes()
    {
        var catalog = CombatWingDisplayCatalog.Default;
        var values = CombatWorkspaceViewTests.CollectionSnapshot();
        var scores = CharacterStatScores.Create(values, CharacterStatSources.Create(values, [], null, null, GenusInsightSnapshot.Empty))!;
        int old = scores.Sources.ValuesWing!.Value;
        // Another wing with a clearly different score is worn by now, the values are still the saved ones.
        var worn = catalog.Entries.Values.Where(wing => wing.Race == catalog.Find(old)!.Race && wing.EquippedEffects is { Count: > 0 })
            .MaxBy(wing => Math.Abs(scores.Replacing(wing.EquippedEffects!, catalog.Find(old)!.EquippedEffects!)?.Value ?? 0))!.Id;
        var now = values with { EquippedWing = new(new(worn, null, null), NetworkCombatSourceStatus.Complete, true, At, 2, "fixture") };
        await using var fixture = new Fixture();
        await fixture.Render(values, catalog: catalog, faction: Factions.Asmodian, scores: scores);
        var html = await fixture.Render(now, catalog: catalog, faction: Factions.Asmodian, scores: scores);
        double change = scores.Replacing(catalog.Find(worn)!.EquippedEffects!, catalog.Find(old)!.EquippedEffects!)!.Value.Value;
        Assert.True(Math.Abs(change) > 5);
        Assert.Equal(0, Equipped(html, worn));
        // Going back to the wings of the values is exactly the opposite of the change to the worn ones.
        Assert.InRange(Equipped(html, old)!.Value, -change - 1, -change + 1);

        // Without the wings of the saved values the comparison is unknown.
        var unknown = CharacterStatScores.Create(values, scores.Sources with { ValuesWing = null })!;
        html = await fixture.Render(now, catalog: catalog, faction: Factions.Asmodian, scores: unknown);
        Assert.Null(Equipped(html, worn)); Assert.Null(Equipped(html, old));

        static int? Equipped(string html, int id) => Regex.Match(WingCard(html, id), "class=\"ct-card-equipped\".*?data-score-tag=\"(-?\\d*)\"", RegexOptions.Singleline) is { Success: true } match
            ? match.Groups[1].Value.Length == 0 ? null : int.Parse(match.Groups[1].Value) : throw new InvalidOperationException("no score tag");
    }

    [DiagnosticTheory]
    [Trait("Category", "Diagnostic")]
    [InlineData("de")]
    [InlineData("en")]
    public async Task ExportAnonymousProductionWings(string language)
    {
        var folder = Path.GetFullPath(TestPrerequisites.RequiredValue("SOULCREST_COMBAT_WINGS_UI_EXPORT"));
        var repository = TestPrerequisites.RepositoryRoot;
        Assert.StartsWith(Path.GetFullPath(Path.Combine(repository, "output", "social-media")) + Path.DirectorySeparatorChar,
            folder, StringComparison.OrdinalIgnoreCase);
        var catalog = CombatWingDisplayCatalog.Default;
        var active = catalog.Entries.Values.First(wing => wing.NameEn.Contains("Talisra", StringComparison.OrdinalIgnoreCase));
        var owned = catalog.Entries.Values.Where(wing => wing.Race == active.Race && wing.Grade is "Common" or "Rare")
            .Take(5).Select(wing => wing.Id).Append(active.Id).Distinct().ToArray();
        var snapshot = Snapshot(owned) with { EquippedWing = new(new(active.Id, null, null), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture") };
        using var prices = new CombatWingOriginTests.PriceFixture();
        await prices.Service.RefreshAsync();
        await using var fixture = new Fixture(language, prices.Service);
        await fixture.Render(snapshot, catalog: catalog, faction: active.Race == "Light" ? Factions.Elyos : Factions.Asmodian);
        await fixture.HideShop(true);
        await fixture.Click("data-wing-select-id", active.Race == "Light" ? "30201900" : "40201900");
        var markup = await fixture.Markup();
        Assert.DoesNotContain("fixture-one", markup);
        var wwwroot = Path.Combine(repository, "src", "Soulcrest.App", "wwwroot");
        var css = string.Join("\n", new[] { "css/app.css", "combat-score-calculator.css" }.Select(file => File.ReadAllText(Path.Combine(wwwroot, file))));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "wings-" + language + ".html"),
            "<!doctype html><html lang=\"" + language + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><base href=\""
            + WebUtility.HtmlEncode(new Uri(wwwroot + Path.DirectorySeparatorChar).AbsoluteUri) + "\"><style>" + css
            + "\nhtml,body{height:auto;overflow:visible}body{padding:24px;background:#0e141e}.cw-wings{max-width:1650px;margin:auto}</style></head><body>" + markup + "</body></html>");
    }

    private static int[] WingIds(string html) => Regex.Matches(html, "data-wing-id=\"(\\d+)\"").Select(match => int.Parse(match.Groups[1].Value)).Order().ToArray();
    private static int[] OrderedIds(string html) => Regex.Matches(html, "data-wing-id=\"(\\d+)\"").Select(match => int.Parse(match.Groups[1].Value)).ToArray();
    private static string WingCard(string html, int id) => Regex.Match(html, "<article\\b[^>]*data-wing-id=\"" + id + "\"[^>]*>.*?</article>", RegexOptions.Singleline).Value;
    private static ImmutableDictionary<int, byte> Wings(IEnumerable<int> ids) => ids.ToImmutableDictionary(id => id, _ => (byte)255);
    private static CharacterCombatSnapshot Snapshot(int[] ids) => new()
    {
        ProfileId = "fixture-one", IsFresh = true, Generation = 7,
        WingOwnership = new(new(Wings(ids)), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture"),
        EquippedWing = new(new(1, 255, 2), NetworkCombatSourceStatus.Complete, true, At, 1, "fixture")
    };
    private static CombatWingDisplayCatalog Catalog()
    {
        static CombatTitleDisplayEffect Effect(string stat, decimal value, string unit = "Points") => new(stat, stat, stat, value, unit);
        static CombatWingDisplayEntry Wing(int id, string race, params CombatTitleDisplayEffect[] owned) =>
            new(id, "Flügel " + id, "Wing " + id, race, "Common", "icons/combat/wings/example.png")
            { EquippedEffects = [Effect("Attack", 900)], OwnedEffects = owned };
        return CombatWingDisplayCatalog.FromJson(JsonSerializer.Serialize(new
        {
            schema = 1, metadataBuild = 26425393, presentationOnly = true, doesNotEstablishOwnershipOrEffectApplicability = true,
            wings = new[] { Wing(1, "Light", Effect("Attack", 10), Effect("AttackPercent", 2, "Percent")), Wing(2, "Light", Effect("Attack", 5)),
                Wing(3, "Dark", Effect("Attack", 100)), Wing(4, "Light") }
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _previousLanguage = UiText.Language;
        private readonly ServiceProvider _provider;
        private readonly HtmlRenderer _renderer;
        private HtmlRootComponent _root;
        private CapturedWings? _view;
        public Fixture(string language = "en", CombatWingPriceService? prices = null, SettingsService? settings = null)
        {
            UiText.Language = language;
            var services = new ServiceCollection(); services.AddLogging(); if (prices is not null) services.AddSingleton(prices); if (settings is not null) services.AddSingleton(settings); _provider = services.BuildServiceProvider();
            _renderer = new(_provider, _provider.GetRequiredService<ILoggerFactory>());
        }
        public Task<string> Render(CharacterCombatSnapshot snapshot, ProfileWingSnapshot? saved = null, CombatWingDisplayCatalog? catalog = null, string? faction = Factions.Elyos, CharacterStatScores? scores = null) => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            _root = await _renderer.RenderComponentAsync<CapturedWings>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(CapturedWings.Snapshot)] = snapshot, [nameof(CapturedWings.SavedWings)] = saved,
                [nameof(CapturedWings.Catalog)] = catalog ?? Catalog(), [nameof(CapturedWings.Faction)] = faction, [nameof(CapturedWings.Scores)] = scores,
                [nameof(CapturedWings.Captured)] = (Action<CapturedWings>)(view => _view = view)
            }));
            return WebUtility.HtmlDecode(_root.ToHtmlString());
        });
        public Task<string> Html() => _renderer.Dispatcher.InvokeAsync(() => WebUtility.HtmlDecode(_root.ToHtmlString()));
        public Task<string> Markup() => _renderer.Dispatcher.InvokeAsync(_root.ToHtmlString);
        public Task<string> Click(string attribute, string value) => _renderer.Dispatcher.InvokeAsync(async () =>
        { await _view!.Click(attribute, value); return WebUtility.HtmlDecode(_root.ToHtmlString()); });
        public object? CardScores => typeof(CombatWingsView).GetField("_cardScores", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_view);
        public Task<string> Sort(string sort) => _renderer.Dispatcher.InvokeAsync(() =>
        { _view!.Sort(sort); return WebUtility.HtmlDecode(_root.ToHtmlString()); });
        public Task<string> HideShop(bool hide) => _renderer.Dispatcher.InvokeAsync(() =>
        { _view!.HideShop(hide); return WebUtility.HtmlDecode(_root.ToHtmlString()); });
        public Task Update(CharacterCombatSnapshot snapshot, ProfileWingSnapshot? saved = null) => _renderer.Dispatcher.InvokeAsync(() => _view!.Update(snapshot, saved));
        public async ValueTask DisposeAsync() { await _renderer.DisposeAsync(); await _provider.DisposeAsync(); UiText.Language = _previousLanguage; }
    }

    public sealed class CapturedWings : CombatWingsView
    {
        [Parameter] public Action<CapturedWings>? Captured { get; set; }
        protected override void OnInitialized() => Captured?.Invoke(this);
        internal void Sort(string sort)
        {
            typeof(CombatWingsView).GetMethod("SetSort", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, [sort]);
            StateHasChanged();
        }
        internal void HideShop(bool hide)
        {
            typeof(CombatWingsView).GetMethod("SetHideShopWings", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, [hide]);
            StateHasChanged();
        }
        internal void Update(CharacterCombatSnapshot snapshot, ProfileWingSnapshot? saved) { Snapshot = snapshot; SavedWings = saved; OnParametersSet(); StateHasChanged(); }
#pragma warning disable BL0006 // Exercise the production callback used by pointer and keyboard activation.
        public async Task Click(string attribute, string value)
        {
            using var tree = new RenderTreeBuilder();
            typeof(CombatWingsView).GetMethod("BuildRenderTree", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, [tree]);
            var frames = tree.GetFrames();
            var index = Enumerable.Range(0, frames.Count).Single(i => frames.Array[i].FrameType == RenderTreeFrameType.Attribute
                && frames.Array[i].AttributeName == attribute && Equals(frames.Array[i].AttributeValue, value));
            while (frames.Array[index].FrameType != RenderTreeFrameType.Element) index--;
            var callback = Enumerable.Range(index + 1, frames.Array[index].ElementSubtreeLength - 1).Select(i => frames.Array[i])
                .Single(frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "onclick").AttributeValue;
            if (callback is EventCallback<Microsoft.AspNetCore.Components.Web.MouseEventArgs> typed) await typed.InvokeAsync(new());
            else if (callback is EventCallback untyped) await untyped.InvokeAsync();
            else if (callback is Action synchronous) synchronous();
            else if (callback is Func<Task> asynchronous) await asynchronous();
            else throw new InvalidOperationException("Unexpected Wing callback.");
            StateHasChanged();
        }
#pragma warning restore BL0006
    }
}
