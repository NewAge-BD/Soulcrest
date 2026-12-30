using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Soulcrest.Core.Crafting;
using Xunit;
using MouseEventArgs = Microsoft.AspNetCore.Components.Web.MouseEventArgs;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class CraftingCalculatorViewTests
{
    [Theory]
    [InlineData("de", "Beispielklinge", "Ziel-Craftvorgänge", "Erwarteter Profit")]
    [InlineData("en", "Example blade", "Target crafting attempts", "Expected profit")]
    public async Task LocalizedPureViewShowsTargetAttemptsSeparateComboAndWholePlanMetrics(string language,
        string item, string quantityLabel, string profitLabel)
    {
        await using var fixture = new Fixture(language);
        var state = State() with
        {
            Result = new()
            {
                Status = CraftingPlanStatus.Complete, Samples = 100_000, ExpectedCost = 100, P90Cost = 300,
                ExpectedNetRevenue = 880, ExpectedProfit = 780,
                Shopping = [new(2, 2, 50, 100, CraftingPriceSource.Manual)],
                Steps = [new(1, 2, 1, 1, .5m, .25m)], Outputs = [new(1, .6m, 528m), new(4, .4m, 352m)], Byproducts = [new(3, .5m, 44m)]
            },
            ProfileId = "SYNTHETIC-PRIVATE-PROFILE-NEVER-RENDER", SimulatedLevels = new Dictionary<string, int> { ["Blacksmithing"] = 50 }.ToImmutableDictionary()
        };
        var html = WebUtility.HtmlDecode(await fixture.Render<CraftingCalculatorView>(new()
        {
            [nameof(CraftingCalculatorView.Catalog)] = Catalog(), [nameof(CraftingCalculatorView.State)] = state
        }));
        Assert.Contains(item, html); Assert.Contains(quantityLabel, html); Assert.Contains(profitLabel, html);
        Assert.DoesNotContain("craft-budget", html); Assert.DoesNotContain("90-%", html); Assert.DoesNotContain("90%", html);
        Assert.Contains("data-crafting-calculator", html); Assert.Contains("data-crafting-combo=\"4\"", html);
        Assert.Equal(6, Regex.Matches(html, "data-crafting-profession=").Count);
        Assert.Contains("100,000", language == "en" ? html : html.Replace("100.000", "100,000"));
        Assert.DoesNotContain(state.ProfileId, html);
        // COMBO stays automatic. Checkboxes only select parts for the requested batch source edit.
        Assert.All(Regex.Matches(html, "<input(?=[^>]*type=\"checkbox\")[^>]*>").Cast<Match>(),
            checkbox => Assert.Contains("data-crafting-map-selection", checkbox.Value));
        Assert.Contains("data-crafting-output=\"1\"", html); Assert.Contains("data-crafting-output=\"4\"", html);
        Assert.Contains(language == "de" ? "Fehlschläge zählen mit" : "Failures count", html);
        Assert.DoesNotContain(language == "de" ? ">Zielmenge<" : ">Target quantity<", html);
        Assert.Contains("value=\"50\"", html); // Simulation is displayed separately from observed proficiency.
    }

    [Fact]
    public async Task PureViewEventsDeliverRecipeTargetAttemptsSearchAndSimulatedLevel()
    {
        await using var fixture = new Fixture("de");
        var selected = 0; var target = 0; var quantity = 0; var samples = 0; var query = ""; var profession = "";
        CraftingLevelSelection? level = null;
        await fixture.Render<CraftingCalculatorView>(new()
        {
            [nameof(CraftingCalculatorView.Catalog)] = Catalog(), [nameof(CraftingCalculatorView.State)] = State(),
            [nameof(CraftingCalculatorView.ProfessionChanged)] = EventCallback.Factory.Create<string>(this, value => profession = value),
            [nameof(CraftingCalculatorView.RecipeSelected)] = EventCallback.Factory.Create<int>(this, value => selected = value),
            [nameof(CraftingCalculatorView.TargetChanged)] = EventCallback.Factory.Create<int>(this, value => target = value),
            [nameof(CraftingCalculatorView.AttemptsChanged)] = EventCallback.Factory.Create<int>(this, value => quantity = value),
            [nameof(CraftingCalculatorView.SimulationSamplesChanged)] = EventCallback.Factory.Create<int>(this, value => samples = value),
            [nameof(CraftingCalculatorView.QueryChanged)] = EventCallback.Factory.Create<string>(this, value => query = value),
            [nameof(CraftingCalculatorView.LevelChanged)] = EventCallback.Factory.Create<CraftingLevelSelection>(this, value => level = value)
        });
        await fixture.View.Click("[data-crafting-profession='Alchemy']");
        await fixture.View.Click("[data-crafting-recipe='1']");
        await fixture.View.Change("[data-crafting-target-quantity]", "17");
        await fixture.View.Input("[type='search']", "Werkstoff");
        await fixture.View.Change($"[aria-label='{UiText.F("Rechenlevel für {0}", "Blacksmithing")}']", "63");
        await fixture.View.Choose("[data-crafting-target-variant]", 4);
        Assert.Equal("Alchemy", profession); Assert.Equal(1, selected); Assert.Equal(4, target);
        await fixture.View.Change("[data-crafting-simulation-samples]", "2500");
        Assert.Equal(2500, samples);
        Assert.Equal(17, quantity); Assert.Equal("Werkstoff", query); Assert.Equal(new("Blacksmithing", 63), level);
    }

    [Fact]
    public async Task TreeShowsNestedSchemaWhileSourceAndReplacementRemainExplicitCallbacks()
    {
        await using var fixture = new Fixture("en");
        CraftingSourceSelection? source = null; CraftingReplacementSelection? replacement = null;
        var html = await fixture.Render<CraftingRecipeTree>(new()
        {
            [nameof(CraftingRecipeTree.Catalog)] = Catalog(), [nameof(CraftingRecipeTree.Recipe)] = Catalog().FindRecipe(1),
            [nameof(CraftingRecipeTree.State)] = State(), [nameof(CraftingRecipeTree.ExpandAll)] = true,
            [nameof(CraftingRecipeTree.SourceChanged)] = EventCallback.Factory.Create<CraftingSourceSelection>(this, value => source = value),
            [nameof(CraftingRecipeTree.ReplacementChanged)] = EventCallback.Factory.Create<CraftingReplacementSelection>(this, value => replacement = value)
        });
        Assert.Contains("data-crafting-node=\"2\"", html); Assert.Contains("data-crafting-combo=\"4\"", html);
        Assert.DoesNotContain("value=\"buy\"", html); Assert.Contains("data-crafting-owned-quantity=\"2\"", html); Assert.Contains("COMBO", html);
        await fixture.View.Click("[data-crafting-use-subrecipe='2']");
        await fixture.View.Choose("[data-crafting-replacement='1:2']", 5);
        Assert.Equal(new(2, 2), source); Assert.Equal(new(1, 2, 5), replacement);
    }

    [Fact]
    public async Task UnknownEconomicsRemainDashesAndRecursiveSchemaTerminates()
    {
        await using var fixture = new Fixture("en");
        var html = WebUtility.HtmlDecode(await fixture.Render<CraftingCalculatorView>(new()
        {
            [nameof(CraftingCalculatorView.Catalog)] = Catalog(), [nameof(CraftingCalculatorView.State)] = State() with
            { Result = new() { Status = CraftingPlanStatus.Unknown, Issues = [new("MechanicsUnqualified", RecipeId: 1)] } }
        }));
        var metrics = Regex.Match(html, "<div class=\"craft-metrics[^\"]*\">(.*?)<div class=\"craft-status", RegexOptions.Singleline).Value;
        Assert.Equal(4, Regex.Matches(metrics, "<strong>— <small>Kina</small></strong>").Count);
        Assert.DoesNotContain("0 <small>Kina", metrics);
        html = await fixture.Render<CraftingRecipeTree>(new()
        {
            [nameof(CraftingRecipeTree.Catalog)] = Catalog(), [nameof(CraftingRecipeTree.Recipe)] = Catalog().FindRecipe(1),
            [nameof(CraftingRecipeTree.State)] = State(), [nameof(CraftingRecipeTree.Ancestors)] = ImmutableHashSet.Create(1)
        });
        Assert.Contains("data-crafting-tree-boundary", html); Assert.DoesNotContain("data-crafting-node=", html);
    }

    [DiagnosticTheory]
    [Trait("Category", "Diagnostic")]
    [InlineData("de")]
    [InlineData("en")]
    public async Task ExportProductionCraftingViewWithAnonymousManualPrices(string language)
    {
        var folder = Path.GetFullPath(TestPrerequisites.RequiredValue("SOULCREST_CRAFTING_UI_EXPORT"));
        var repository = TestPrerequisites.RepositoryRoot;
        Assert.StartsWith(Path.GetFullPath(Path.Combine(repository, "output", "social-media")) + Path.DirectorySeparatorChar,
            folder, StringComparison.OrdinalIgnoreCase);
        var catalog = CraftingCatalog.Default;
        var levels = CraftingCatalog.Professions.ToImmutableDictionary(profession => profession, _ => 100);
        var recipe = catalog.Recipes.Where(row => row.Profession == "Blacksmithing" && row.Subcategory == "Greatsword"
                && !catalog.IsComboRecipe(row.Id) && row.MechanicsQualified && row.Faction == "Asmodians")
            .OrderBy(row => row.RequiredProficiency).First();
        // Anonymous illustrative prices, deliberately distinct from a live market valuation.
        var prices = catalog.Items.ToImmutableDictionary(row => row.Id,
            row => new CraftingPrice(row.Id, row.Id == recipe.OutputItemId ? 40_000m : row.Id switch
            { 610710001 => 3_500m, 610530001 => 600m, 610610013 => 5_000m, 610620013 => 1_400m, 630541001 => 400m, _ => 2_000m }, CraftingPriceSource.Manual));
        if (recipe.ComboRecipeId is { } comboId && catalog.FindRecipe(comboId) is { } combo)
            prices = prices.SetItem(combo.OutputItemId, new(combo.OutputItemId, 70_000m, CraftingPriceSource.Manual));
        var request = new CraftingPlanRequest
        {
            RecipeId = recipe.Id, TargetAttempts = 100, Samples = 50_000, Faction = "Asmodians", ProficiencyLevels = levels,
            BuyPrices = prices, SellPrices = prices
        };
        var result = new CraftingCalculator(catalog).Calculate(request);
        Assert.Equal(CraftingPlanStatus.Complete, result.Status);
        await using var fixture = new Fixture(language);
        var html = await fixture.Render<CraftingCalculatorView>(new()
        {
            [nameof(CraftingCalculatorView.Catalog)] = catalog,
            [nameof(CraftingCalculatorView.State)] = new CraftingCalculatorSnapshot
            {
                SelectedRecipeId = recipe.Id, TargetItemId = recipe.OutputItemId, TargetAttempts = 100,
                Faction = "Asmodians", ObservedLevels = levels, SimulatedLevels = levels, BuyPrices = prices, SellPrices = prices,
                ServerName = language == "de" ? "Beispielmarkt" : "Example market", Result = result, Status = "Beispielrechnung mit manuellen Preisen."
            }
        });
        var wwwroot = Path.Combine(repository, "src", "Soulcrest.App", "wwwroot");
        var css = string.Join("\n", new[] { "css/app.css", "combat-score-calculator.css", "crafting-calculator.css" }
            .Select(file => File.ReadAllText(Path.Combine(wwwroot, file))));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "crafting-" + language + ".html"),
            "<!doctype html><html lang=\"" + language + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
            + "<base href=\"" + WebUtility.HtmlEncode(new Uri(wwwroot + Path.DirectorySeparatorChar).AbsoluteUri)
            + "\"><style>" + css + "\nhtml,body{height:auto;min-height:100%;margin:0}</style></head><body>" + html + "</body></html>");
    }

    private static CraftingCalculatorSnapshot State() => new()
    {
        SelectedRecipeId = 1, TargetItemId = 1, Faction = "Asmodians", ServerName = "Synthetic market",
        Profession = "Blacksmithing", Subcategory = "Greatsword", ProficiencyFresh = true,
        ObservedLevels = new Dictionary<string, int> { ["Blacksmithing"] = 41, ["Armorsmithing"] = 27,
            ["Handicrafting"] = 100, ["Alchemy"] = 100, ["Cooking"] = 63 }.ToImmutableDictionary()
    };
    private static CraftingCatalog Catalog() => new("synthetic-ui", [
        new() { Id = 1, NameEn = "Example blade", NameDe = "Beispielklinge", IsTradable = true },
        new() { Id = 2, NameEn = "Example ingot", NameDe = "Beispielbarren", IsTradable = true },
        new() { Id = 3, NameEn = "Example ore", NameDe = "Beispielerz", IsTradable = true },
        new() { Id = 4, NameEn = "Splendent example blade", NameDe = "Glänzende Beispielklinge", IsTradable = true },
        new() { Id = 5, NameEn = "Alternative ingot", NameDe = "Alternativer Barren", IsTradable = true }
    ], [
        new() { Id = 1, Profession = "Blacksmithing", Subcategory = "Greatsword", Faction = "Asmodians", RequiredProficiency = 20,
            OutputItemId = 1, OutputQuantity = 1, Ingredients = [new() { ItemId = 2, Quantity = 2, ReplacementItemIds = [5] }],
            ComboRecipeId = 4, ComboActivationChance = .25m, SuccessRates = Enumerable.Repeat(.8m, 81).ToImmutableArray(), CraftingFee = 0, MechanicsQualified = true },
        new() { Id = 2, Profession = "Blacksmithing", Subcategory = "Materials", RequiredProficiency = 1,
            OutputItemId = 2, OutputQuantity = 1, Ingredients = [new() { ItemId = 3, Quantity = 3 }],
            SuccessRates = Enumerable.Repeat(.99m, 100).ToImmutableArray(), CraftingFee = 0, MechanicsQualified = true },
        new() { Id = 4, Profession = "Blacksmithing", Subcategory = "Greatsword", RequiredProficiency = 20,
            OutputItemId = 4, OutputQuantity = 1, SuccessRates = Enumerable.Repeat(.8m, 81).ToImmutableArray(), CraftingFee = 0, MechanicsQualified = true }
    ]);

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _previous;
        private readonly ServiceProvider _provider;
        private readonly ViewRenderer _renderer;
        public RenderedView View { get; private set; } = null!;
        public Fixture(string language)
        {
            _previous = UiText.Language; UiText.Language = language;
            _provider = new ServiceCollection().AddLogging().BuildServiceProvider();
            _renderer = new(_provider, _provider.GetRequiredService<ILoggerFactory>());
        }
        public async Task<string> Render<T>(Dictionary<string, object?> parameters) where T : IComponent
        {
            View = await _renderer.RenderAsync<T>(parameters);
            return await View.Markup();
        }
        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync(); await _provider.DisposeAsync(); UiText.Language = _previous;
        }
    }
}
