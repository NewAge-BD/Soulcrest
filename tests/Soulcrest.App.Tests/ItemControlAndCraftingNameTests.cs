using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MouseEventArgs = Microsoft.AspNetCore.Components.Web.MouseEventArgs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Soulcrest.Core.Crafting;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class ItemControlAndCraftingNameTests
{
    private static int KnownItem => CraftingCatalog.Default.Items.First(item => ItemNamePresentation.ForItem(item.Id).IsKnown).Id;
    private static ItemSelectOption[] Options => [new(1, KnownItem, "Alpha"), new(2, KnownItem, "Beta"), new(3, int.MaxValue, "Gamma <unsafe>")];

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task SelectRendersKnownNameColorsAndNeutralUnknownsWithoutNativeOptions(string language)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render<ItemSelect>(new() { ["Options"] = Options, ["Value"] = 1,
            ["Label"] = "Synthetic choice" });
        Assert.Contains("role=\"combobox\"", html); Assert.Contains("aria-expanded=\"false\"", html);
        Assert.Contains("color:" + ItemNamePresentation.ForItem(KnownItem).CssColor, html);
        Assert.DoesNotContain("<select", html); Assert.DoesNotContain("<option", html);
        await fixture.View.Click("[role='combobox']");
        html = await fixture.View.Markup();
        Assert.Contains("role=\"listbox\"", html); Assert.Contains("aria-expanded=\"true\"", html);
        Assert.Equal(3, Regex.Matches(html, "role=\"option\"").Count);
        var unknown = Regex.Match(html, "<div(?=[^>]*data-item-select-option=\"3\")[^>]*>.*?</div>", RegexOptions.Singleline).Value;
        Assert.Contains("Gamma &lt;unsafe&gt;", unknown);
        Assert.DoesNotContain("data-item-grade", unknown); Assert.DoesNotContain("color:", unknown);
        Assert.DoesNotContain("<unsafe>", html);
    }

    [Fact]
    public async Task KeyboardNavigationCommitsExactValuesAndEscapeKeepsThePreviousChoice()
    {
        await using var fixture = new Fixture("en");
        var values = new List<int>();
        await fixture.Render<ItemSelect>(new() { ["Options"] = Options, ["Value"] = 1, ["Label"] = "Synthetic choice",
            ["ValueChanged"] = EventCallback.Factory.Create<int>(this, value => values.Add(value)) });
        Task Key(string key) => fixture.View.Press("[role='combobox']", key);
        await Key("ArrowDown"); await Key("ArrowDown"); await Key("Escape");
        Assert.Empty(values); Assert.DoesNotContain("role=\"listbox\"", await fixture.View.Markup());
        await Key("ArrowDown"); await Key("End"); await Key("Enter");
        Assert.Equal(new[] { 3 }, values); Assert.DoesNotContain("role=\"listbox\"", await fixture.View.Markup());
        await Key("ArrowDown"); await Key("b"); await Key("Tab");
        Assert.Equal(new[] { 3, 2 }, values);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task RichProducerLabelsColorOnlyTheItemAndKeepTheirAccessibleLocalizedText(string language)
    {
        await using var fixture = new Fixture(language);
        const string itemText = "Alpha <unsafe>";
        var label = UiText.F("Herstellungsweg für {0}", itemText);
        await fixture.Render<ItemSelect>(new()
        {
            [nameof(ItemSelect.Options)] = Options, [nameof(ItemSelect.Label)] = label,
            [nameof(ItemSelect.LabelContent)] = (RenderFragment)(builder =>
            {
                builder.OpenComponent<ItemNameFormat>(0);
                builder.AddAttribute(1, nameof(ItemNameFormat.FormatKey), "Herstellungsweg für {0}");
                builder.AddAttribute(2, nameof(ItemNameFormat.ItemId), KnownItem);
                builder.AddAttribute(3, nameof(ItemNameFormat.Text), itemText);
                builder.CloseComponent();
            })
        });
        var html = await fixture.View.Markup();
        Assert.Contains("aria-label=\"" + label + "\"", WebUtility.HtmlDecode(html));
        Assert.Single(Regex.Matches(html, "data-item-name=\"true\""));
        Assert.Contains("color:" + ItemNamePresentation.ForItem(KnownItem).CssColor, html);
        Assert.Contains("Alpha &lt;unsafe&gt;", html);
        Assert.DoesNotContain("<unsafe>", html);
        Assert.Contains(label, WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "")));
    }

    [Fact]
    public async Task PointerSelectionAndDisabledStatePreserveTheSameCallbackContract()
    {
        await using var fixture = new Fixture("en");
        var selected = 0;
        await fixture.Render<ItemSelect>(new() { ["Options"] = Options, ["Value"] = 1, ["Label"] = "Synthetic choice",
            ["ValueChanged"] = EventCallback.Factory.Create<int>(this, value => selected = value) });
        await fixture.View.Click("[role='combobox']");
        await fixture.View.Click("[data-item-select-option='2']");
        Assert.Equal(2, selected); Assert.DoesNotContain("role=\"listbox\"", await fixture.View.Markup());
        await fixture.Render<ItemSelect>(new() { ["Options"] = Options, ["Value"] = 1, ["Label"] = "Synthetic choice", ["Disabled"] = true });
        Assert.True(await fixture.View.IsDisabled("[role='combobox']"));
    }

    [Fact]
    public async Task TooltipKeepsEscapedColoredContentAvailableForHoverAndKeyboardWithoutJavascript()
    {
        await using var fixture = new Fixture("en");
        var html = await fixture.Render<ItemTooltip>(new() { ["ItemId"] = KnownItem, ["Text"] = "Ore <unsafe>", ["Id"] = "synthetic-tooltip", ["ChildContent"] = (RenderFragment)(builder => builder.AddContent(0, "icon")) });
        Assert.Contains("aria-describedby=\"synthetic-tooltip\"", html); Assert.Contains("tabindex=\"0\"", html);
        Assert.Contains("role=\"tooltip\"", html); Assert.Contains("Ore &lt;unsafe&gt;", html);
        Assert.Contains("color:" + ItemNamePresentation.ForItem(KnownItem).CssColor, html);
        Assert.DoesNotContain("title=", html); Assert.DoesNotContain("<unsafe>", html);
        await fixture.View.FocusIn("[data-item-tooltip]");
        Assert.DoesNotContain(" hidden", TooltipTag(await fixture.View.Markup()));
        await fixture.View.Press("[data-item-tooltip]", "Escape");
        Assert.Contains(" hidden", TooltipTag(await fixture.View.Markup()));
        await fixture.View.FocusOut("[data-item-tooltip]");
        await fixture.View.Hover("[data-item-tooltip]");
        Assert.DoesNotContain(" hidden", TooltipTag(await fixture.View.Markup()));
    }

    [Fact]
    public async Task TooltipCanStayInsideAnExistingButtonAndContainMultipleNames()
    {
        await using var fixture = new Fixture("en");
        await fixture.Render<ItemTooltip>(new() { ["Focusable"] = false, ["ParentFocus"] = true,
            ["Id"] = "synthetic-parent-tooltip", ["Label"] = "Two items", ["ChildContent"] = (RenderFragment)(builder => builder.AddContent(0, "icon")),
            ["TooltipContent"] = (RenderFragment)(builder =>
            {
                builder.OpenComponent<ItemName>(0); builder.AddAttribute(1, "ItemId", KnownItem); builder.AddAttribute(2, "Text", "First item"); builder.CloseComponent();
                builder.AddContent(3, " × 2 · ");
                builder.OpenComponent<ItemName>(4); builder.AddAttribute(5, "ItemId", int.MaxValue); builder.AddAttribute(6, "Text", "Second item"); builder.CloseComponent();
            }) });
        var html = await fixture.View.Markup();
        Assert.Contains("data-parent-focus=\"true\"", html); Assert.DoesNotContain("tabindex=", html);
        Assert.DoesNotContain("<button", html); Assert.Contains("role=\"tooltip\"", html);
        Assert.Equal(2, Regex.Matches(html, "data-item-name=\"true\"").Count);
        Assert.Contains("First item", html); Assert.Contains("Second item", html);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task ProductionCraftingHeadingsAndIngredientNamesUseTheSharedItemPalette(string language)
    {
        await using var fixture = new Fixture(language);
        var catalog = CraftingCatalog.Default; var recipe = catalog.FindRecipe(524084001)!;
        var state = new CraftingCalculatorSnapshot { Profession = "Cooking", Subcategory = "Food", SelectedRecipeId = recipe.Id,
            Faction = "Asmodians", ObservedLevels = CraftingCatalog.Professions.ToImmutableDictionary(profession => profession, _ => 100) };
        await fixture.Render<CraftingCalculatorView>(new() { ["Catalog"] = catalog, ["State"] = state });
        var html = WebUtility.HtmlDecode(await fixture.View.Markup());
        var name = CraftingCalculatorPresentation.Name(catalog.FindItem(recipe.OutputItemId));
        var color = ItemNamePresentation.ForItem(recipe.OutputItemId).CssColor;
        Assert.NotNull(color);
        Assert.Matches("<h2><span(?=[^>]*data-item-name=\"true\")(?=[^>]*style=\"color:" + Regex.Escape(color) + "\")[^>]*>" + Regex.Escape(name) + "</span></h2>", html);
        foreach (var ingredient in recipe.Ingredients)
        {
            var ingredientName = CraftingCalculatorPresentation.Name(catalog.FindItem(ingredient.ItemId));
            var ingredientColor = ItemNamePresentation.ForItem(ingredient.ItemId).CssColor;
            Assert.NotNull(ingredientColor);
            Assert.Matches("<span(?=[^>]*data-item-name=\"true\")(?=[^>]*style=\"color:" + Regex.Escape(ingredientColor) + "\")[^>]*>" + Regex.Escape(ingredientName) + "</span>", html);
        }
        Assert.DoesNotContain("<select", html); Assert.Contains("role=\"combobox\"", html);
    }

    private static string TooltipTag(string html) => Regex.Match(html, "<span(?=[^>]*role=\"tooltip\")[^>]*>").Value;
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
        public async ValueTask DisposeAsync() { await _renderer.CloseAsync(); await _provider.DisposeAsync(); UiText.Language = _previous; }
    }
}
