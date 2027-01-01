using System.Collections.Immutable;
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
        var html = await Render(language, ExampleSnapshot(), "Loot-Session läuft.", open: 1, market: ExampleMarket());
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
        // Twelve minutes each: both kinds have their own rate and are never mixed.
        Assert.Equal([language == "de" ? "5.000" : "5,000", language == "de" ? "2.500" : "2,500", "—"], Rates(html, "unbound"));
        Assert.Equal([language == "de" ? "1.000" : "1,000", "—", "—"], Rates(html, "bound"));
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
        Assert.Contains("<b>5.000</b>", detail); Assert.Contains("<dd>300</dd>", detail); Assert.Contains("Azpha", detail);
        Assert.Contains("Für diese Session sind keine Items gespeichert.", await Render("de", new([Session(2, 5)], Now), open: 2));
    }

    /// <summary>User decisions 2027-01-01: Market-Kina is unbound Kina, each kind shows its own icon, and opened items show their value.</summary>
    [Fact]
    public async Task MarketKinaCountsAsUnboundAndAnOpenedSessionNamesEveryItemWithoutAValue()
    {
        var session = Session(1, 66) with { KinaUnbound = 1_000, KinaBound = 200,
            Loot = [Item(LootTabSessionsTests.Material, 3), Item(LootTabSessionsTests.UniqueGear, 2), Item(LootTabSessionsTests.GreenGear, 1), Item(LootTabSessionsTests.BoundItem, 60)] };
        var html = await Render("de", new([session], Now), open: 1, market: Market(session.Id,
            (LootTabSessionsTests.Material, new(5_000, 1, LootValueGap.NoOffer)), (LootTabSessionsTests.UniqueGear, new(null, 2, LootValueGap.Unverified)),
            (LootTabSessionsTests.GreenGear, new(400, 0, LootValueGap.None))));
        Assert.Contains("data-testid=\"loot-total-kina\">6.600<", html);
        Assert.Contains("Ungebunden enthält 5.400 Market-Kina (geschätzt)", html); Assert.Contains("davon Market-Kina 5.400 (geschätzt)", html);
        Assert.Equal(["32.000"], Rates(html, "unbound"));
        var row = Regex.Match(html, "<button[^>]*loot-simple-row.*?</button>", RegexOptions.Singleline).Value;
        Assert.Equal(["loot-icons/" + Icon(930100031), "loot-icons/" + Icon(930100001)],
            Regex.Matches(row, "loot-kina-icon\".*?src=\"([^\"]+)\"", RegexOptions.Singleline).Select(match => match.Groups[1].Value));
        Assert.Single(Regex.Matches(row, Regex.Escape("+ ?")));

        var gaps = Regex.Match(html, "data-session-gaps>(.*?)</section>", RegexOptions.Singleline).Groups[1].Value;
        var reasons = gaps.Split("data-gap=")[1..];
        Assert.Equal(2, reasons.Length);
        Assert.StartsWith("\"Unverified\"", reasons[0]); Assert.Contains("RMT-Filter", reasons[0]); Assert.Contains("Dolch des Schwarzen Drachenkönigs × 2", reasons[0]);
        Assert.StartsWith("\"NoOffer\"", reasons[1]); Assert.Contains("Veredelungsstein × 1", reasons[1]); Assert.DoesNotContain("Azpha", gaps);

        var tiles = html[html.IndexOf("</section>", html.IndexOf("data-session-gaps", StringComparison.Ordinal), StringComparison.Ordinal)..];
        string Value(int item) => Regex.Replace(Regex.Match(tiles, $"data-loot-id=\"Item:{item}\".*?data-item-value>(.*?)<(?:i|/span></span>)", RegexOptions.Singleline).Groups[1].Value, "<[^>]+>|\\s", "");
        Assert.Equal("5.000+?", Value(LootTabSessionsTests.Material)); Assert.Equal("400", Value(LootTabSessionsTests.GreenGear));
        Assert.StartsWith("Wertunbekannt", Value(LootTabSessionsTests.UniqueGear)); Assert.StartsWith("OhneMarktwert", Value(LootTabSessionsTests.BoundItem));
    }

    [Fact]
    public async Task ASessionWithoutAnyKnownValueShowsADashAndStillExplainsIt()
    {
        var session = Session(1, 1) with { Loot = [Item(LootTabSessionsTests.Material, 1)] };
        var html = await Render("de", new([session], Now), open: 1, market: Market(session.Id, (LootTabSessionsTests.Material, new(null, 1, LootValueGap.NotRecorded))));
        Assert.Equal(["—"], Rates(html, "unbound"));
        Assert.DoesNotContain("+ ?", html); Assert.Contains("Warum der Wert fehlt", html); Assert.Contains("data-gap=\"NotRecorded\"", html);
    }

    [Fact]
    public async Task TheGearSwitchesAndTheMinimumLengthAskForTheirSetting()
    {
        await using var page = await Page.Open(new([Session(1, 9) with { Elapsed = TimeSpan.FromMinutes(4),
            Loot = [Item(LootTabSessionsTests.GreenGear, 2), Item(LootTabSessionsTests.BlueGear, 3), Item(LootTabSessionsTests.CommonGear, 4)] }, Session(2, 1)], Now));
        Assert.Contains("data-testid=\"loot-total-items\">10<", await page.View.Html());
        Assert.Contains("data-testid=\"loot-total-items\">8<", await page.View.Change("[data-gear='rare']", false));
        Assert.Contains("data-testid=\"loot-total-items\">5<", await page.View.Change("[data-gear='legend']", false));
        Assert.Contains("data-testid=\"loot-total-items\">1<", await page.View.Change("[data-gear='common']", false));
        Assert.Contains("durch die Gear-Schalter ausgeblendet", await page.View.Click("[data-session='session-1'] .loot-simple-row"));

        var html = await page.View.Click("[data-length='5']");
        Assert.DoesNotContain("data-session=\"session-1\"", html); Assert.Contains("data-session=\"session-2\"", html);
        Assert.Contains("data-testid=\"loot-listed\">1 von 2<", html);
        Assert.Contains("aus 2 gespeicherten Sessions", html); // the totals keep the hidden one
        Assert.Contains("Keine Session dauert mindestens 13 Minuten.", await page.View.Change("#loot-minimum-length", "13"));
        Assert.Contains("data-session=\"session-1\"", await page.View.Click("[data-length='0']"));
        Assert.Equal(new() { LegendGear = false, RareGear = false, CommonGear = false }, page.Filter);
    }

    [Fact]
    public async Task AClockUpdateOfTheRunningSessionDrawsNoOtherRowAndNoItemAgain()
    {
        var live = Session(1, 3) with { Status = LootTrackerSessionStatus.Live, Loot = [Item(LootTabSessionsTests.Material, 3)] };
        var finished = Session(2, 5) with { Loot = [Item(LootTabSessionsTests.GreenGear, 5)] };
        await using var page = await Page.Open(new([live, finished], Now));
        var (rows, tiles) = (await page.View.Renders<LootSessionRow>(), await page.View.Renders<LootItemTile>());
        await page.View.Set((nameof(LootTrackerSimpleView.Snapshot), new LootTrackerSnapshot([live with { Elapsed = TimeSpan.FromMinutes(13) }, finished], Now.AddMinutes(1))));
        Assert.Contains("13:00", await page.View.Html());
        Assert.Equal(rows + 1, await page.View.Renders<LootSessionRow>());
        Assert.Equal(tiles, await page.View.Renders<LootItemTile>());
        await page.View.Set((nameof(LootTrackerSimpleView.SourceStatus), "Loot-Session läuft."));
        Assert.Equal(rows + 1, await page.View.Renders<LootSessionRow>());
    }

    [Fact]
    public void AmountsStayInRange()
    {
        Assert.Equal(long.MaxValue, LootTrackerPresentation.AddKnown(long.MaxValue, 5));
        Assert.Equal(5, LootTrackerPresentation.AddKnown(-1, 5)); Assert.Null(LootTrackerPresentation.AddKnown(null, -1));
        Assert.Equal(["9999", "10K", "999K", "1M"], new[] { 9999L, 10_999, 999_999, 1_999_999 }.Select(LootTrackerSimpleView.Short));
        Assert.Empty(LootTrackerPresentation.OrderedItems(default(System.Collections.Immutable.ImmutableArray<LootTrackerLoot>)));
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

    /// <summary>The tab with a parent that keeps the filter, like the live view does.</summary>
    private sealed class Page : IAsyncDisposable
    {
        private readonly string _language = UiText.Language;
        private ServiceProvider _provider = null!;
        private ViewRenderer _renderer = null!;
        internal RenderedView View = null!;
        internal LootTabFilter Filter = new();
        internal static async Task<Page> Open(LootTrackerSnapshot snapshot)
        {
            var page = new Page();
            UiText.Language = "de";
            page._provider = new ServiceCollection().AddLogging().BuildServiceProvider();
            page._renderer = new(page._provider, page._provider.GetRequiredService<ILoggerFactory>());
            page.View = await page._renderer.RenderAsync<Parent>((nameof(Parent.Snapshot), snapshot), (nameof(Parent.Saved), (Action<LootTabFilter>)(filter => page.Filter = filter)));
            return page;
        }
        public async ValueTask DisposeAsync() { await _renderer.CloseAsync(); await _provider.DisposeAsync(); UiText.Language = _language; }
    }

    private sealed class Parent : ComponentBase
    {
        private LootTabFilter _filter = new();
        [Parameter] public LootTrackerSnapshot Snapshot { get; set; } = LootTrackerSnapshot.Empty;
        [Parameter] public string? SourceStatus { get; set; }
        [Parameter] public Action<LootTabFilter>? Saved { get; set; }
        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
        {
            builder.OpenComponent<LootTrackerSimpleView>(0);
            builder.AddComponentParameter(1, nameof(LootTrackerSimpleView.Snapshot), Snapshot);
            builder.AddComponentParameter(2, nameof(LootTrackerSimpleView.Filter), _filter);
            builder.AddComponentParameter(3, nameof(LootTrackerSimpleView.SourceStatus), SourceStatus);
            builder.AddComponentParameter(4, nameof(LootTrackerSimpleView.FilterChanged), EventCallback.Factory.Create<LootTabFilter>(this, filter => { _filter = filter; Saved?.Invoke(filter); }));
            builder.CloseComponent();
        }
    }

    private sealed class Panel : IAsyncDisposable
    {
        private readonly string _language = UiText.Language;
        private readonly byte[]? _saved = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        private readonly ServiceProvider _provider;
        private readonly ViewRenderer _renderer;
        private RenderedView _view = null!;
        private Panel()
        {
            _provider = new ServiceCollection().AddLogging().AddSingleton(new SettingsService()).BuildServiceProvider();
            UiText.Language = "de";
            _renderer = new(_provider, _provider.GetRequiredService<ILoggerFactory>());
        }
        internal static async Task<Panel> Open()
        {
            var panel = new Panel();
            panel._view = await panel._renderer.RenderAsync<LootTrackerSettingsPanel>();
            return panel;
        }
        internal Task<string> Threshold(string value)
        {
            UiText.Language = "de"; // a test that reloads the settings also reloads their language
            return _view.Change("#loot-small-threshold", value);
        }
        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync(); await _provider.DisposeAsync();
            if (_saved is null) File.Delete(AppPaths.SettingsFile); else await File.WriteAllBytesAsync(AppPaths.SettingsFile, _saved);
            UiText.Language = _language;
        }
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
            KinaUnbound = i % 4 == 1 ? 184_220 + i * 9_000 : null, KinaBound = i % 4 == 1 ? null : 1_264_300 - i * 97_450 + i % 3 * 310_000,
            Location = places[i % places.Length], Kind = i % 4 == 1 ? LootTrackerSessionKind.Abyss : LootTrackerSessionKind.Mixed,
            Status = i == 0 ? LootTrackerSessionStatus.Live : LootTrackerSessionStatus.Completed, Elapsed = TimeSpan.FromMinutes(74 - i * 7)
        }).ToArray();
        return new([.. sessions], Now);
    }

    /// <summary>Invented prices for the example sessions; some drops have none, as in real sessions.</summary>
    internal static IReadOnlyDictionary<string, LootSessionMarketValue> ExampleMarket() => ExampleSnapshot().Sessions.ToDictionary(session => session.Id, session =>
        new LootSessionMarketValue(session.Loot.Select(row => (row.Id, Value: (row.Id, session.StartedAt.Hour % 2) switch
        {
            ("Item:110330020", 1) => new LootItemMarketValue(null, row.Quantity, LootValueGap.Unverified),
            ("Item:110330020", _) => new(61_600 * row.Quantity, 0, LootValueGap.None),
            ("Item:210730039", 1) => new(null, row.Quantity, LootValueGap.NoOffer),
            ("Item:210730039", _) => new(88_000 * row.Quantity, 0, LootValueGap.None),
            ("Item:510116011", _) => new(616 * row.Quantity, 0, LootValueGap.None),
            ("Item:511490001", _) => new(1_320 * row.Quantity, 0, LootValueGap.None),
            ("Item:110240015", _) => new(17_160 * row.Quantity, 0, LootValueGap.None),
            ("Item:210550013", _) => new(4_224 * row.Quantity, 0, LootValueGap.None),
            _ => null
        })).Where(row => row.Value is not null).ToImmutableDictionary(row => row.Id, row => row.Value!), session.StartedAt, session.StartedAt + session.Elapsed));

    private static Dictionary<string, LootSessionMarketValue> Market(string session, params (int Item, LootItemMarketValue Value)[] items) =>
        new() { [session] = new(items.ToImmutableDictionary(row => "Item:" + row.Item, row => row.Value), Now, Now) };
    private static string Icon(int item) => MonsterLootIconCatalog.Default.ItemAsset(item)!.Split('/')[^1];
    private static IEnumerable<string> Rates(string html, string kind) =>
        Regex.Matches(html, $"data-session-{kind}-hour.*?<b>([^<]+)</b>", RegexOptions.Singleline).Select(match => match.Groups[1].Value);

    private static LootTrackerLoot Item(int id, long quantity) =>
        new("Item:" + id, "saved name", LootTrackerLootKind.Item, quantity);

    private static LootTrackerSession Session(int hoursAgo, long? items) => new()
    {
        Id = "session-" + hoursAgo, UnifiedVersion = 1, Kind = LootTrackerSessionKind.Mixed, Status = LootTrackerSessionStatus.Completed,
        StartedAt = Now.AddHours(-hoursAgo), Elapsed = TimeSpan.FromMinutes(12), ItemCount = items, Location = "Altgard"
    };

    private static async Task<string> Render(string language, LootTrackerSnapshot snapshot, string? status = null, int? open = null,
        IReadOnlyDictionary<string, LootSessionMarketValue>? market = null)
    {
        var before = UiText.Language;
        try
        {
            var settings = new SettingsService(); // loading the settings also applies their saved language
            UiText.Language = language;
            await using var provider = new ServiceCollection().AddLogging().AddSingleton(settings).BuildServiceProvider();
            await using var renderer = new ViewRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            var view = await renderer.RenderAsync<LootTrackerSimpleView>((nameof(LootTrackerSimpleView.Snapshot), snapshot),
                (nameof(LootTrackerSimpleView.SourceStatus), status), (nameof(LootTrackerSimpleView.Market), market), (nameof(LootTrackerSimpleView.SettingsContent),
                    (RenderFragment)(builder => { builder.OpenComponent<LootTrackerSettingsPanel>(0); builder.CloseComponent(); })));
            return open is { } hours ? await view.Click($"[data-session='session-{hours}'] .loot-simple-row") : await view.Html();
        }
        finally { UiText.Language = before; }
    }
}
