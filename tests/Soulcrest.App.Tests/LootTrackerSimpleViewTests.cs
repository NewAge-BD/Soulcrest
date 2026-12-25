using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class LootTrackerSimpleViewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("de", "1.250", "aus 3 gespeicherten Sessions · 1 ohne bekannte Itemmenge")]
    [InlineData("en", "1,250", "from 3 saved sessions · 1 without a known item count")]
    public async Task TheTotalAddsKnownItemsOfAllSessionsAndNamesUnknownOnes(string language, string total, string note)
    {
        var html = await Render(language, new([Session(1, 1000), Session(2, 250), Session(3, null)], Now));
        Assert.Contains("data-testid=\"loot-total-items\">" + total + "<", html);
        Assert.Contains(note, Regex.Replace(html, "<[^>]+>", ""));
    }

    [Fact]
    public async Task SessionsAreListedNewestFirstAndLimitedToOnePage()
    {
        var sessions = Enumerable.Range(1, 25).Select(hours => Session(hours, hours)).Reverse().ToArray();
        var html = await Render("de", new([.. sessions], Now));
        var ids = Regex.Matches(html, "data-session=\"([^\"]+)\"").Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(Enumerable.Range(1, LootTrackerSimpleView.PageSize).Select(hours => "session-" + hours), ids);
        Assert.Contains("Weitere Sessions anzeigen (5)", html);
        Assert.Contains("data-testid=\"loot-total-items\">325<", html); // the hidden rows still count
    }

    [Fact]
    public async Task AHistoryStillBeingReadIsNotShownAsZeroItems()
    {
        var html = await Render("de", LootTrackerSnapshot.Empty);
        Assert.Contains("data-testid=\"loot-total-items\">—<", html);
        Assert.Contains("Gespeicherte Sessions werden geladen", html);
        Assert.DoesNotContain("Noch keine Sessions", html);
        Assert.Contains("Noch keine Sessions", await Render("de", new([], Now)));
    }

    [Theory]
    [InlineData("de")] [InlineData("en")]
    public async Task ExportPreview(string language)
    {
        var html = await Render(language, ExampleSnapshot(), "Loot-Session läuft.", open: 1);
        Assert.Contains("class=\"live\"", html);
        Assert.DoesNotContain("loot-tile-unknown", html);
        if (Environment.GetEnvironmentVariable("SOULCREST_LOOT_SIMPLE_PREVIEW") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        var css = Path.Combine(TestPrerequisites.RepositoryRoot, "src", "Soulcrest.App", "wwwroot", "css");
        var styles = string.Join("\n", new[] { "app.css", "overlay.css", "loot-tracker.css", "app-themes.css" }.Select(name => File.ReadAllText(Path.Combine(css, name))));
        await File.WriteAllTextAsync(Path.Combine(output, "loot-" + language + ".html"),
            "<!doctype html><html lang=\"" + language + "\"><head><meta charset=\"utf-8\"><base href=\"" + new Uri(Path.Combine(css, "..") + Path.DirectorySeparatorChar) + "\"><style>" + styles + "</style></head><body>" + html + "</body></html>");
    }

    [Theory]
    [InlineData("de", "1.700", "Ungebunden 1.500 · Gebunden 200 · 1 ohne bekannte Kina")]
    [InlineData("en", "1,700", "Unbound 1,500 · Bound 200 · 1 without known Kina")]
    public async Task KinaAddsBothKindsAndNeverCountsAnUnknownSessionAsZero(string language, string total, string note)
    {
        var html = await Render(language, new([Session(1, 1) with { KinaUnbound = 1000, KinaBound = 200 },
            Session(2, 1) with { KinaUnbound = 500 }, Session(3, 1)], Now));
        Assert.Contains("data-testid=\"loot-total-kina\">" + total + "<", html);
        Assert.Contains(note, Regex.Replace(html, "<[^>]+>", ""));
        Assert.Equal([language == "de" ? "1.200" : "1,200", "500", "—"],
            Regex.Matches(html, "data-session-kina[^>]*>([^<]+)<").Select(match => match.Groups[1].Value));
        Assert.Contains("data-testid=\"loot-total-kina\">—<", await Render(language, new([Session(3, 1)], Now)));
    }

    [Fact]
    public async Task EqualItemsOfAllSessionsShareOneTileWithIconNameAndAmount()
    {
        var soul = new LootTrackerLoot("PetSoul:1", "Soul", LootTrackerLootKind.Soul, 99);
        var html = await Render("de", new([Session(1, 1203) with { Loot = [Item(630670003, 1200), Item(210120024, 3), soul] },
            Session(2, 50) with { Loot = [Item(630670003, 50)] }], Now));
        var tiles = Regex.Match(html, "data-testid=\"loot-items\">(.*?)</section>", RegexOptions.Singleline).Groups[1].Value;
        // The rarer item comes first, souls are no items.
        Assert.Equal(["Item:210120024", "Item:630670003"], Regex.Matches(tiles, "data-loot-id=\"([^\"]+)\"").Select(match => match.Groups[1].Value));
        Assert.Contains("<b>1.250</b>", tiles); Assert.Contains("Azpha (Gebunden)", tiles); Assert.DoesNotContain("saved name", tiles);
        Assert.Equal(2, Regex.Matches(tiles, "src=\"loot-icons/").Count);
        Assert.DoesNotContain("loot-simple-detail", html);
    }

    [Fact]
    public async Task AnOpenedSessionListsAllItsItemsAndRates()
    {
        var session = Session(1, 60) with { KinaUnbound = 1000, Loot = [Item(630670003, 60)] };
        var html = await Render("de", new([session, Session(2, 5)], Now), open: 1);
        var detail = Regex.Match(html, "loot-simple-detail\">(.*?)</li>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("<dd>5.000</dd>", detail); Assert.Contains("<dd>300</dd>", detail); Assert.Contains("Azpha", detail);
        Assert.Contains("Für diese Session sind keine Items gespeichert.", await Render("de", new([Session(2, 5)], Now), open: 2));
    }

    [Fact]
    public void AmountsStayInRange()
    {
        Assert.Equal(long.MaxValue, LootTrackerPresentation.AddKnown(long.MaxValue, 5));
        Assert.Equal(5, LootTrackerPresentation.AddKnown(-1, 5)); Assert.Null(LootTrackerPresentation.AddKnown(null, -1));
        Assert.Equal(["9999", "10K", "999K", "1M"], new[] { 9999L, 10_999, 999_999, 1_999_999 }.Select(LootTrackerSimpleView.Short));
        Assert.Empty(LootTrackerPresentation.OrderedItems(default(System.Collections.Immutable.ImmutableArray<LootTrackerLoot>)));
    }

    public sealed class OpenedView : LootTrackerSimpleView
    {
        [Parameter] public string? OpenSession { get; set; }
        protected override void OnInitialized() { base.OnInitialized(); if (OpenSession is not null) Toggle(OpenSession); }
    }

    /// <summary>The number the user typed is the policy the automatic cleanup reads.</summary>
    [Fact]
    public async Task TheItemThresholdKeepsItsLastValidValue()
    {
        await using var panel = await Panel.Open();
        await panel.Threshold("5000000000");
        Assert.Equal(5_000_000_000, new SettingsService().Current.LootTrackerSmallSessionItemThreshold);
        foreach (var invalid in new[] { "-1", "1.5", "1e3", "not a number", "9223372036854775808", "" })
        {
            Assert.Contains("Bitte eine ganze Zahl ab 0 eingeben.", await panel.Threshold(invalid));
            Assert.Equal(5_000_000_000, new SettingsService().Current.LootTrackerSmallSessionItemThreshold);
        }
        await panel.Threshold("0");
        Assert.Equal(0, new SettingsService().Current.LootTrackerSmallSessionItemThreshold);
    }

    [Fact]
    public async Task AFailedSaveIsShownAndKeepsThePreviousThreshold()
    {
        await using var panel = await Panel.Open();
        await panel.Threshold("750");
        File.Delete(AppPaths.SettingsFile); Directory.CreateDirectory(AppPaths.SettingsFile);
        try
        {
            var html = await panel.Threshold("20");
            Assert.Contains("Einstellung konnte nicht gespeichert werden.", html);
            Assert.Contains("value=\"750\"", html);
        }
        finally { Directory.Delete(AppPaths.SettingsFile); }
    }

    private sealed class Panel : IAsyncDisposable
    {
        private readonly string _language = UiText.Language;
        private readonly byte[]? _saved = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        private readonly ServiceProvider _provider;
        private readonly HtmlRenderer _renderer;
        private Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent _root;
        private CapturedPanel? _panel;
        private Panel()
        {
            _provider = new ServiceCollection().AddLogging().AddSingleton(new SettingsService()).BuildServiceProvider();
            UiText.Language = "de";
            _renderer = new(_provider, _provider.GetRequiredService<ILoggerFactory>());
        }
        internal static async Task<Panel> Open()
        {
            var panel = new Panel();
            panel._root = await panel._renderer.Dispatcher.InvokeAsync(() => panel._renderer.RenderComponentAsync<CapturedPanel>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Captured"] = (Action<CapturedPanel>)(value => panel._panel = value) })));
            return panel;
        }
        internal Task<string> Threshold(string value) => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            UiText.Language = "de"; // a test that reloads the settings also reloads their language
            await _panel!.Enter(value);
            return WebUtility.HtmlDecode(_root.ToHtmlString());
        });
        public async ValueTask DisposeAsync()
        {
            await _renderer.DisposeAsync(); await _provider.DisposeAsync();
            if (_saved is null) File.Delete(AppPaths.SettingsFile); else await File.WriteAllBytesAsync(AppPaths.SettingsFile, _saved);
            UiText.Language = _language;
        }
    }

    public sealed class CapturedPanel : LootTrackerSettingsPanel
    {
        [Parameter] public Action<CapturedPanel>? Captured { get; set; }
        protected override void OnInitialized() { base.OnInitialized(); Captured?.Invoke(this); }
        internal async Task Enter(string value) { await ChangeThreshold(new() { Value = value }); StateHasChanged(); }
    }

    internal static LootTrackerSnapshot ExampleSnapshot()
    {
        string[] places = ["Altgard", "Reshanta", "Morheim", "Beluslan", "Verteron", "Eltnen"];
        // Existing catalogue items with invented amounts.
        (int Id, int Amount, int Every)[] drops = [(210120024, 1, 4), (536400001, 14, 2), (531900011, 3, 3), (110330020, 1, 3), (210730039, 1, 5),
            (510116011, 86, 2), (511490001, 41, 3), (110240015, 2, 2), (210640031, 3, 2), (210550013, 6, 1), (630512004, 212, 1), (210660034, 9, 1), (115060025, 5, 2), (630670003, 640, 1)];
        var sessions = Enumerable.Range(0, 9).Select(i =>
        {
            var loot = drops.Where((drop, index) => (index + i) % drop.Every == 0)
                .Select(drop => Item(drop.Id, drop.Amount == 1 ? 1 : Math.Max(1, drop.Amount * (12 - i) / 8))).ToArray();
            return Session(i * 5 + 1, loot.Sum(row => row.Quantity)) with { Loot = [.. loot] };
        }).Select((session, i) => session with
        {
            KinaUnbound = i % 4 == 1 ? null : 1_264_300 - i * 97_450 + i % 3 * 310_000, KinaBound = i % 4 == 1 ? 184_220 + i * 9_000 : i % 3 == 0 ? 42_800 : null,
            Location = places[i % places.Length], Kind = i % 4 == 1 ? LootTrackerSessionKind.Abyss : LootTrackerSessionKind.Mixed,
            Status = i == 0 ? LootTrackerSessionStatus.Live : LootTrackerSessionStatus.Completed, Elapsed = TimeSpan.FromMinutes(74 - i * 7)
        }).ToArray();
        return new([.. sessions], Now);
    }

    private static LootTrackerLoot Item(int id, long quantity) =>
        new("Item:" + id, "saved name", LootTrackerLootKind.Item, quantity);

    private static LootTrackerSession Session(int hoursAgo, long? items) => new()
    {
        Id = "session-" + hoursAgo, UnifiedVersion = 1, Kind = LootTrackerSessionKind.Mixed, Status = LootTrackerSessionStatus.Completed,
        StartedAt = Now.AddHours(-hoursAgo), Elapsed = TimeSpan.FromMinutes(12), ItemCount = items, Location = "Altgard"
    };

    private static async Task<string> Render(string language, LootTrackerSnapshot snapshot, string? status = null, int? open = null)
    {
        var before = UiText.Language;
        try
        {
            var settings = new SettingsService(); // loading the settings also applies their saved language
            UiText.Language = language;
            await using var provider = new ServiceCollection().AddLogging().AddSingleton(settings).BuildServiceProvider();
            await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            return WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<OpenedView>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Snapshot"] = snapshot, ["SourceStatus"] = status, ["OpenSession"] = open is { } hours ? "session-" + hours : null,
                    ["SettingsContent"] = (RenderFragment)(builder => { builder.OpenComponent<LootTrackerSettingsPanel>(0); builder.CloseComponent(); })
                }))).ToHtmlString()));
        }
        finally { UiText.Language = before; }
    }
}
