using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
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

    /// <summary>User request 2027-01-01: whatever the history shows can still be seen later, so a restart must not change the page.</summary>
    [Fact]
    public async Task AnOpenedSessionLooksExactlyTheSameAfterItWasSavedAndReadAgain()
    {
        var root = Path.Combine(Path.GetTempPath(), "Soulcrest-LootHistoryTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var drops = LootTabSessionsTests.Session((LootTabSessionsTests.Material, 3), (LootTabSessionsTests.UniqueGear, 1), (LootTabSessionsTests.BoundItem, 9), (LootTabSessionsTests.Material, 2));
            LootTrackerTimelineEvent Income(LootTrackerTimelineEventKind kind, long amount) => new(Guid.NewGuid().ToString("N"), kind, drops.StartedAt.AddSeconds(9), TimeSpan.FromSeconds(9)) { Amount = amount };
            var session = drops with
            {
                Kind = LootTrackerSessionKind.Mixed, Location = "Altgard", LastLootAt = drops.StartedAt.AddMinutes(12), EndedAt = drops.StartedAt.AddMinutes(12), SoulCount = 0,
                KinaUnbound = 1_500, KinaBound = 90_000, AbyssPoints = 300, RankPointsGained = 40, RankPointsLost = 15,
                TimelineEvents = [.. drops.TimelineEvents.Concat([Income(LootTrackerTimelineEventKind.KinaUnbound, 1_500), Income(LootTrackerTimelineEventKind.KinaBound, 90_000),
                    Income(LootTrackerTimelineEventKind.AbyssPoints, 300), Income(LootTrackerTimelineEventKind.RankPoints, 40), Income(LootTrackerTimelineEventKind.RankPoints, -15)])
                    .Select(fact => fact with { Origin = LootTrackerActivityOrigin.Pve })]
            };
            // One priced drop, one without an offer and one that was never recorded.
            ExchangeLootValuationEntry[] receipts = [LootTabSessionsTests.Price(session, 0, 100), LootTabSessionsTests.Receipt(session, 1) with { Status = ExchangeLootValueStatus.Unknown }];
            new UnifiedLootSessionStore(root).Save(session);
            var read = new UnifiedLootSessionStore(root).Read(); Assert.Empty(read.Issues);
            async Task<string> Show(LootTrackerSession shown) => await Render("de", new([shown], Now), openId: shown.Id, market: new Dictionary<string, LootSessionMarketValue>
                { [shown.Id] = new LootSessionMarketValues((_, _) => null).Project(shown, receipts) });
            var before = await Show(session);
            Assert.Contains("<b>264</b>", before); Assert.Contains("data-session-gaps", before); Assert.Contains("Preisstand", before); Assert.Contains("Altgard", before);
            Assert.Equal([("300", "1.500")], Cells(before, "abyss-points")); Assert.Equal([("+25", "+125")], Cells(before, "rank-points"));
            Assert.Contains("<dd>40</dd>", before); Assert.Contains("<dd>15</dd>", before);
            Assert.Equal(before, await Show(Assert.Single(read.Sessions)));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("de")] [InlineData("en")]
    public async Task ExportPreview(string language)
    {
        var deleted = new LootLifetimeTotals { Sessions = 132, Items = 9_412, KinaUnbound = 1_930_400, KinaBound = 2_204_950,
            Loot = [new("Item:510116011", "saved name", 5_204) { MarketKina = 3_205_664 }, new("Item:630512004", "saved name", 4_208)],
            Days = [new(new(2026, 12, 24), 3) { KinaBound = 96_400, MarketKina = 141_000 }] };
        var html = await Render(language, ExampleSnapshot() with { Deleted = deleted }, "Loot-Session läuft.", open: 1, market: ExampleMarket(),
            filter: new() { KinaPeriod = LootKinaPeriod.Custom, KinaFrom = new(2026, 12, 24), KinaTo = new(2026, 12, 25) });
        Assert.Contains("class=\"live open\"", html);
        Assert.DoesNotContain("loot-tile-unknown", html);
        if (Environment.GetEnvironmentVariable("SOULCREST_LOOT_SIMPLE_PREVIEW") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        var css = Path.Combine(TestPrerequisites.RepositoryRoot, "src", "Soulcrest.App", "wwwroot", "css");
        var styles = string.Join("\n", new[] { "app.css", "overlay.css", "loot-tracker.css", "app-themes.css" }.Select(name => File.ReadAllText(Path.Combine(css, name))));
        await File.WriteAllTextAsync(Path.Combine(output, "loot-" + language + ".html"),
            "<!doctype html><html lang=\"" + language + "\"><head><meta charset=\"utf-8\"><base href=\"" + new Uri(Path.Combine(css, "..") + Path.DirectorySeparatorChar) + "\"><style>" + styles + "</style></head><body>" + html + "</body></html>");
    }

    [Theory]
    [InlineData("de", "1.500", "1 ohne bekannte Kina")]
    [InlineData("en", "1,500", "1 without known Kina")]
    public async Task KinaIsAddedPerKindAndNeverCountsAnUnknownSessionAsZero(string language, string unbound, string note)
    {
        var html = await Render(language, new([Session(1, 1) with { KinaUnbound = 1000, KinaBound = 200 },
            Session(2, 1) with { KinaUnbound = 500 }, Session(3, 1)], Now));
        Assert.Equal((unbound, "200"), KinaTotals(html));
        Assert.Contains("title=\"" + note + "\"", html);
        // Twelve minutes each: both kinds have their own rate and are never mixed.
        Assert.Equal([language == "de" ? "5.000" : "5,000", language == "de" ? "2.500" : "2,500", "—"], Rates(html, "unbound"));
        Assert.Equal([language == "de" ? "1.000" : "1,000", "—", "—"], Rates(html, "bound"));
        Assert.Equal(("—", "—"), KinaTotals(await Render(language, new([Session(3, 1)], Now))));
    }

    /// <summary>User request 2027-01-02: "from day X to day Y I farmed this much"; the two kinds stand side by side without further text.</summary>
    [Fact]
    public async Task ThePeriodLimitsTheKinaAndTheSessionListAndSaysWhichDaysItMeans()
    {
        static string Date(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        static (string, string) Fields(string html) => (Field(html, "from"), Field(html, "to"));
        static string Field(string html, string name) => Regex.Match(html, $"id=\"loot-kina-{name}\"[^>]*value=\"([^\"]*)\"").Groups[1].Value;
        var today = LootLifetimeDay.Of(Now);
        LootTrackerSession Before(int days, long bound) => Session(days * 24, 10) with { KinaBound = bound, Loot = [Item(LootTabSessionsTests.Material, 10)] };
        var deleted = new LootLifetimeTotals { Sessions = 5, KinaBound = 90_000 }.Add(LootLifetimeTotals.Of(Before(2, 20)));
        await using var page = await Page.Open(new([Before(1, 1), Before(3, 300), Before(10, 4_000)], Now) { Deleted = deleted });
        var html = await page.View.Html();
        Assert.Equal(("—", "94.321"), KinaTotals(html)); Assert.Contains("Gewonnene Kina insgesamt", html); Assert.Equal(("", ""), Fields(html));
        Assert.Matches("data-period=\"All\" aria-pressed=\"true\"", html); Assert.Contains("Kina der letzten 3 Sessions<", html);
        Assert.Contains("Eine Session zählt zu dem Tag, an dem sie begann. 5 gelöschte Sessions haben kein Datum und zählen nur bei „Gesamt“.", html);
        // One tile for the item of all sessions and one in each row.
        async Task Drawn(int rows, int tiles) => Assert.Equal((rows, tiles), (await page.View.Renders<LootSessionRow>(), await page.View.Renders<LootItemTile>()));
        await Drawn(3, 4);

        html = await page.View.Click("[data-period='Week']");
        Assert.Equal(("—", "321"), KinaTotals(html)); Assert.Contains("Gewonnene Kina im Zeitraum", html); Assert.Equal((Date(today.AddDays(-6)), Date(today)), Fields(html));
        Assert.Contains("data-testid=\"loot-total-items\">40<", html); Assert.Contains("Kina der letzten 2 Sessions im Zeitraum", html);
        // User decision 2027-01-02: the list shows the sessions behind the Kina above. Neither the rows that stay nor the items are drawn again.
        Assert.Equal(2, Regex.Matches(html, "data-session=\"").Count); Assert.Matches("Sessions im Zeitraum<small data-testid=\"loot-listed\">2</small>", html);
        await Drawn(2, 3);

        html = await page.View.Change("#loot-kina-from", Date(today.AddDays(-2)));
        Assert.Equal(("—", "21"), KinaTotals(html)); Assert.DoesNotMatch("data-period=\"\\w+\" aria-pressed=\"true\"", html);
        Assert.Equal(new() { KinaPeriod = LootKinaPeriod.Custom, KinaFrom = today.AddDays(-2), KinaTo = today }, page.Filter);
        await page.View.Change("#loot-kina-to", "0002-12-24"); Assert.Equal(today, page.Filter.KinaTo); // the year is still being typed
        html = await page.View.Change("#loot-kina-to", Date(today.AddDays(-2)));
        Assert.Equal(("—", "20"), KinaTotals(html)); Assert.Contains("Keine gespeicherte Session in diesem Zeitraum.", html); // its only session is deleted
        Assert.Equal(("—", "4.320"), KinaTotals(await page.View.Change("#loot-kina-from", "")));
        html = await page.View.Change("#loot-kina-to", ""); Assert.Equal(new(), page.Filter); Assert.Equal(("—", "94.321"), KinaTotals(html));
        html = await page.View.Change("#loot-kina-from", Date(today.AddDays(-1))); Assert.Equal((Date(today.AddDays(-1)), Date(today)), Fields(html));
        await Drawn(1, 2); // the items never follow the period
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
        Assert.Equal([("60", "300"), ("5", "25")], Cells(html, "items")); Assert.Equal([("1.000", "5.000"), ("—", "—")], Cells(html, "unbound"));
        // The row above shows every amount already; repeating it was confusing (user, 2027-01-01).
        Assert.Contains("Azpha", detail); Assert.DoesNotContain("<dl>", detail); Assert.DoesNotContain("loot-why", detail); Assert.DoesNotContain("data-session-gaps", detail);
        Assert.Contains("Für diese Session sind keine Items gespeichert.", await Render("de", new([Session(2, 5)], Now), open: 2));
    }

    /// <summary>User decision 2027-01-01: always in the Abyss, in other sessions only if some occurred; unknown is never zero.</summary>
    [Theory]
    [InlineData("de", "18.640", "93.200", "-1.000")]
    [InlineData("en", "18,640", "93,200", "-1,000")]
    public async Task AbyssAndRankPointsAlwaysShowInTheAbyssAndElsewhereOnlyIfSomeOccurred(string language, string points, string hourly, string loss)
    {
        static LootTrackerSession Abyss(int hours) => Session(hours, 1) with { Kind = LootTrackerSessionKind.Abyss };
        var html = await Render(language, new([Abyss(1) with { AbyssPoints = 18_640, RankPointsGained = 10, RankPointsLost = 210 }, Abyss(2),
            Abyss(3) with { AbyssPoints = 0, RankPointsGained = 0, RankPointsLost = 0 }, Session(4, 1) with { AbyssPoints = 315 },
            Session(5, 1) with { AbyssPoints = 0, RankPointsGained = 0, RankPointsLost = 0 }, Session(6, 1) with { RankPointsGained = 0, RankPointsLost = 7 }, Session(7, 1)], Now));
        Assert.Equal([(points, hourly), ("—", "—"), ("0", "0"), ("315", language == "de" ? "1.575" : "1,575"), ("", ""), ("", ""), ("", "")], Cells(html, "abyss-points"));
        Assert.Equal([("−200", loss.Replace('-', '−')), ("—", "—"), ("0", "0"), ("", ""), ("", ""), ("−7", "−35"), ("", "")], Cells(html, "rank-points"));
        Assert.Contains(language == "de" ? "<span>Abyss-Punkte</span><span>Rangpunkte</span>" : "<span>Abyss Points</span><span>Rank points</span>", html);
        foreach (var icon in Regex.Matches(html, "<b>[^<]+<img src=\"([^\"]+)\"").Select(match => match.Groups[1].Value).Distinct())
            Assert.True(File.Exists(Path.Combine(TestPrerequisites.RepositoryRoot, "src", "Soulcrest.App", "wwwroot", icon)), icon);
    }

    [Fact]
    public async Task ASessionShowsFourItemsAndHowManyMoreThereAre()
    {
        int[] items = [LootTabSessionsTests.Material, LootTabSessionsTests.UniqueGear, LootTabSessionsTests.GreenGear, LootTabSessionsTests.BoundItem, LootTabSessionsTests.BlueGear, LootTabSessionsTests.CommonGear];
        var html = await Render("de", new([Session(1, 6) with { Loot = [.. items.Select(item => Item(item, 1))] }, Session(2, 4) with { Loot = [.. items.Take(4).Select(item => Item(item, 1))] }], Now));
        var strips = Regex.Matches(html, "loot-simple-strip\">(.*?)data-session-items", RegexOptions.Singleline).Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal([4, 4], strips.Select(strip => Regex.Matches(strip, "data-loot-id").Count));
        Assert.Contains("loot-strip-more\">+2<", strips[0]); Assert.DoesNotContain("loot-strip-more", strips[1]);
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
        Assert.Equal(("6.400", "200"), KinaTotals(html)); // without a note on the market share (user decision 2027-01-02)
        Assert.DoesNotContain("Ungebunden enthält", html); Assert.Matches("data-detail=\"market\".*?<b>5.400</b>.*?<small>27.000 /h</small>", html);
        Assert.Equal(["32.000"], Rates(html, "unbound"));
        var row = Regex.Match(html, "<button[^>]*loot-simple-row.*?</button>", RegexOptions.Singleline).Value;
        Assert.Equal(["loot-icons/" + Icon(930100031), "loot-icons/" + Icon(930100001)],
            Regex.Matches(row, "loot-kina-icon\".*?src=\"([^\"]+)\"", RegexOptions.Singleline).Select(match => match.Groups[1].Value));
        Assert.Single(Regex.Matches(row, Regex.Escape("+ ?")));

        // The reasons wait behind one small question mark (user decision 2027-01-01) that opens exactly the note of this session.
        var market = Regex.Match(html, "data-detail=\"market\".*?</dl>", RegexOptions.Singleline).Value;
        Assert.Matches($"<em>\\+</em><button[^>]*popovertarget=\"loot-gaps-{session.Id}\"[^>]*aria-label=\"Warum „\\+ \\?“\"[^>]*>\\?</button>", market);
        Assert.Single(Regex.Matches(html, "popovertarget=")); Assert.Contains($"<section class=\"loot-gaps\" id=\"loot-gaps-{session.Id}\" popover=\"auto\" data-session-gaps>", html);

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
        Assert.DoesNotContain("+ ?", html); Assert.Contains("data-gap=\"NotRecorded\"", html);
        Assert.Matches("data-detail=\"market\".*?<b>—</b><button[^>]*aria-label=\"Warum der Wert fehlt\"", html); Assert.DoesNotContain("Geschätzt, in den", html);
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

    /// <summary>The settings file is written in the background; a click right after a typed number must keep the number (code review 2027-01-01).</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task AChangeDuringARunningSaveKeepsTheOneBeforeItAndIsSavedAfterIt(bool firstSaveWorks)
    {
        var writes = System.Threading.Channels.Channel.CreateUnbounded<(LootTabFilter Filter, TaskCompletionSource<bool> Done)>();
        async Task<(LootTabFilter Filter, TaskCompletionSource<bool> Done)> Next() => await writes.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
        await using var page = await Page.Open(new([Session(1, 1)], Now), filter =>
        { var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously); writes.Writer.TryWrite((filter, done)); return done.Task; });
        var typed = page.View.Change("#loot-minimum-length", "10"); var clicked = page.View.Change("[data-gear='legend']", false);
        Assert.Matches("id=\"loot-minimum-length\"[^>]*value=\"10\"", await page.View.Html()); // shown at once, not only after the write
        var first = await Next(); Assert.Equal(new() { MinimumMinutes = 10 }, first.Filter);
        Assert.False(writes.Reader.TryRead(out _));
        first.Done.SetResult(firstSaveWorks);
        var second = await Next(); Assert.Equal(new() { MinimumMinutes = 10, LegendGear = false }, second.Filter);
        second.Done.SetResult(true); await Task.WhenAll(typed, clicked);
        Assert.Equal(new() { MinimumMinutes = 10, LegendGear = false }, page.Filter); Assert.False(writes.Reader.TryRead(out _));
    }

    [Fact]
    public async Task AFailedSaveShowsTheSavedFilterAgainAndTheNextChangeBuildsOnIt()
    {
        var works = false;
        await using var page = await Page.Open(new([Session(1, 1)], Now), _ => Task.FromResult(works));
        Assert.Matches("id=\"loot-minimum-length\"[^>]*value=\"0\"", await page.View.Change("#loot-minimum-length", "10"));
        works = true; await page.View.Change("[data-gear='rare']", false);
        Assert.Equal(new() { RareGear = false }, page.Filter);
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
        Assert.Equal(-120, LootTrackerPresentation.NetPerHour(-60, TimeSpan.FromMinutes(30))); Assert.Null(LootTrackerPresentation.NetPerHour(-60, TimeSpan.Zero)); Assert.Null(LootTrackerPresentation.NetPerHour(null, TimeSpan.FromHours(1)));
        Assert.Equal(["9999", "10K", "999K", "1M"], new[] { 9999L, 10_999, 999_999, 1_999_999 }.Select(LootTrackerSimpleView.Short));
        Assert.Empty(LootTrackerPresentation.OrderedItems(default(System.Collections.Immutable.ImmutableArray<LootTrackerLoot>)));
    }

    [Theory]
    [InlineData("de", "aus 103 Sessions, 1 davon gespeichert", "1.040")]
    [InlineData("en", "from 103 sessions, 1 of them saved", "1,040")]
    public async Task TheTotalSaysHowManyOfItsSessionsAreStillSaved(string language, string note, string total)
    {
        var html = await Render(language, new([Session(1, 1_000)], Now) { Deleted = new() { Sessions = 102, Items = 40 } });
        Assert.Contains(note, Regex.Replace(html, "<[^>]+>", "")); Assert.Contains("data-testid=\"loot-total-items\">" + total + "<", html);
    }

    /// <summary>User decision 2027-01-02: the number only says how many sessions the list shows.</summary>
    [Fact]
    public async Task TheNumberOfListedSessionsAndTheShortestLengthAreSettings()
    {
        await using var panel = await Panel.Open();
        var html = await panel.Change("#loot-maximum-sessions", "250");
        Assert.Contains("id=\"loot-maximum-sessions\" type=\"number\" min=\"0\" max=\"10000\" step=\"1\" value=\"250\"", html);
        await panel.Change("#loot-minimum-minutes", "0");
        foreach (var (field, invalid) in new[] { ("#loot-maximum-sessions", "10001"), ("#loot-maximum-sessions", "-1"), ("#loot-minimum-minutes", "1441"), ("#loot-minimum-minutes", "") })
            Assert.Contains("Bitte eine ganze Zahl ab 0 eingeben.", await panel.Change(field, invalid));
        var saved = new SettingsService();
        Assert.Equal((new(20, 0), 250), (saved.GetLootRetention(), saved.Current.LootTab.ListedSessions));

        html = await Render("de", new([Session(3, 10), Session(1, 10), Session(2, 10)], Now), filter: new() { ListedSessions = 2 });
        Assert.Equal(["session-1", "session-2"], Regex.Matches(html, "data-session=\"([^\"]+)\"").Select(match => match.Groups[1].Value));
        Assert.Contains("2 von 3", html); Assert.Contains("data-testid=\"loot-total-items\">30<", html);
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
        /// <param name="write">Stands for writing the settings file; false means that it failed.</param>
        internal static async Task<Page> Open(LootTrackerSnapshot snapshot, Func<LootTabFilter, Task<bool>>? write = null)
        {
            var page = new Page();
            UiText.Language = "de";
            page._provider = new ServiceCollection().AddLogging().BuildServiceProvider();
            page._renderer = new(page._provider, page._provider.GetRequiredService<ILoggerFactory>());
            page.View = await page._renderer.RenderAsync<Parent>((nameof(Parent.Snapshot), snapshot), (nameof(Parent.Saved), (Action<LootTabFilter>)(filter => page.Filter = filter)), (nameof(Parent.Write), write));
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
        [Parameter] public Func<LootTabFilter, Task<bool>>? Write { get; set; }
        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
        {
            builder.OpenComponent<LootTrackerSimpleView>(0);
            builder.AddComponentParameter(1, nameof(LootTrackerSimpleView.Snapshot), Snapshot);
            builder.AddComponentParameter(2, nameof(LootTrackerSimpleView.Filter), _filter);
            builder.AddComponentParameter(3, nameof(LootTrackerSimpleView.SourceStatus), SourceStatus);
            builder.AddComponentParameter(4, nameof(LootTrackerSimpleView.FilterChanged), EventCallback.Factory.Create<LootTabFilter>(this, Save));
            builder.CloseComponent();
        }
        private async Task Save(LootTabFilter filter)
        {
            if (Write is not null && !await Write(filter)) return;
            _filter = filter; Saved?.Invoke(filter);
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
            var settings = new SettingsService();
            settings.Update(s => s.UiLanguage = "de"); // every save applies the saved language again
            _provider = new ServiceCollection().AddLogging().AddSingleton(settings).BuildServiceProvider();
            _renderer = new(_provider, _provider.GetRequiredService<ILoggerFactory>());
        }
        internal static async Task<Panel> Open()
        {
            var panel = new Panel();
            panel._view = await panel._renderer.RenderAsync<LootTrackerSettingsPanel>();
            return panel;
        }
        internal Task<string> Threshold(string value) => Change("#loot-small-threshold", value);
        internal Task<string> Change(string field, string value) => _view.Change(field, value);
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
            Status = i == 0 ? LootTrackerSessionStatus.Live : LootTrackerSessionStatus.Completed, Elapsed = TimeSpan.FromMinutes(74 - i * 7),
            AbyssPoints = i switch { 1 => 18_640, 3 => 315, 5 => 9_310, _ => null }, RankPointsGained = i switch { 1 => 1_450, 5 => 420, _ => null },
            RankPointsLost = i switch { 1 => 230, 5 => 610, _ => null }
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
    private static (string Unbound, string Bound) KinaTotals(string html) => (KinaTotal(html, "unbound"), KinaTotal(html, "bound"));
    private static string KinaTotal(string html, string kind) => Regex.Match(html, $"data-testid=\"loot-total-{kind}\">.*?<b>([^<]+)</b>", RegexOptions.Singleline).Groups[1].Value;
    private static IEnumerable<string> Rates(string html, string kind) => Cells(html, kind).Select(cell => cell.Rate);
    /// <summary>Total and hourly value of one column, newest session first; empty where the column says nothing about a session.</summary>
    private static IEnumerable<(string Total, string Rate)> Cells(string html, string kind) =>
        Regex.Matches(html, $"data-session-{kind}>(.*?)(?=<span class=\"loot-cell\"|<span class=\"loot-simple-chevron\")", RegexOptions.Singleline).Select(match => match.Groups[1].Value)
            .Select(cell => Regex.Match(cell, "<b>([^<]+)") is { Success: true } total
                ? (total.Groups[1].Value, Regex.Match(cell, "<small>([^<]+) /h</small>") is { Success: true } rate ? rate.Groups[1].Value : "—") : ("", ""));

    private static LootTrackerLoot Item(int id, long quantity) =>
        new("Item:" + id, "saved name", LootTrackerLootKind.Item, quantity);

    private static LootTrackerSession Session(int hoursAgo, long? items) => new()
    {
        Id = "session-" + hoursAgo, UnifiedVersion = 1, Kind = LootTrackerSessionKind.Mixed, Status = LootTrackerSessionStatus.Completed,
        StartedAt = Now.AddHours(-hoursAgo), Elapsed = TimeSpan.FromMinutes(12), ItemCount = items, Location = "Altgard"
    };

    private static async Task<string> Render(string language, LootTrackerSnapshot snapshot, string? status = null, int? open = null,
        IReadOnlyDictionary<string, LootSessionMarketValue>? market = null, string? openId = null, LootTabFilter? filter = null)
    {
        var before = UiText.Language;
        try
        {
            var settings = new SettingsService(); // loading the settings also applies their saved language
            UiText.Language = language;
            await using var provider = new ServiceCollection().AddLogging().AddSingleton(settings).BuildServiceProvider();
            await using var renderer = new ViewRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            var view = await renderer.RenderAsync<LootTrackerSimpleView>((nameof(LootTrackerSimpleView.Snapshot), snapshot),
                (nameof(LootTrackerSimpleView.SourceStatus), status), (nameof(LootTrackerSimpleView.Market), market), (nameof(LootTrackerSimpleView.Filter), filter ?? new()), (nameof(LootTrackerSimpleView.SettingsContent),
                    (RenderFragment)(builder => { builder.OpenComponent<LootTrackerSettingsPanel>(0); builder.CloseComponent(); })));
            openId ??= open is { } hours ? "session-" + hours : null;
            return openId is not null ? await view.Click($"[data-session='{openId}'] .loot-simple-row") : await view.Html();
        }
        finally { UiText.Language = before; }
    }
}
