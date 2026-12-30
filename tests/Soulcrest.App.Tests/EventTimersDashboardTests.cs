using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class EventTimersDashboardTests
{
    [Theory]
    [InlineData("de", "Einstellungen")]
    [InlineData("en", "Settings")]
    public async Task WorkspaceUsesFourAccessibleCompactRowsWithLocalArtworkAndUniqueControlIds(string language, string settings)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render();
        Assert.Equal(4, Regex.Matches(html, "data-event-options=").Count);
        Assert.Empty(Expanded(html));
        Assert.DoesNotContain("workspace-event-cards", html);
        Assert.DoesNotContain("workspace-event-select", html);
        Assert.Contains(settings, html);
        foreach (var id in new[] { "shugo", "rift", "invasion", "abyss" })
        {
            Assert.Contains("data-event-options=\"" + id + "\"", html);
            Assert.Contains("aria-controls=\"alerts-event-details-" + id + "\"", html);
            Assert.Contains("id=\"alerts-event-details-" + id + "\"", html);
            Assert.Contains(TimerOverlayIcons.BrowserSource(id), html);
        }
        var ids = Regex.Matches(html, "\\bid=\"([^\"]+)\"").Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("event-timeline-portal", html);
        Assert.Equal(2, Regex.Matches(html, "class=\"workspace-reset-select\"").Count);
        Assert.Empty(fixture.Alerts.Items);
        Assert.Equal(0, fixture.SoundPlaybacks);
        await fixture.Export(html, "collapsed");
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task NativeSummaryCallbacksKeepSeveralRowsOpenAcrossSecondTicksAndTimelineSelection(string language)
    {
        await using var fixture = new Fixture(language);
        await fixture.Render();
        await fixture.ClickSummary("rift");
        await fixture.ClickSummary("invasion");
        Assert.Equal(new[] { "invasion", "rift" }, Expanded(await fixture.View.Html()));
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(1);
        await fixture.Update();
        Assert.Equal(new[] { "invasion", "rift" }, Expanded(await fixture.View.Html()));
        Assert.Contains("00:54:59", await fixture.View.Html());
        await fixture.SelectTimeline("abyss");
        Assert.Equal(new[] { "abyss", "invasion", "rift" }, Expanded(await fixture.View.Html()));
        Assert.Equal("abyss", Assert.Single(fixture.Selections));
        await fixture.ClickSummary("rift");
        Assert.Equal(new[] { "abyss", "invasion" }, Expanded(await fixture.View.Html()));
        Assert.Empty(fixture.Alerts.Items);
        Assert.Equal(0, fixture.SoundPlaybacks);
        await fixture.Export(await fixture.View.Html(), "multiple-expanded");
    }

    [Theory]
    [InlineData("de", "Spacetime Rift offen", "Portal schließt in", "Startet in")]
    [InlineData("en", "Spacetime Rift Open", "Portal closes in", "Starts in")]
    public async Task RiftSummaryUsesTenMinuteDisplayPhaseWhileTimelineRetainsTheSixtyMinuteCalendar(string language, string openTitle, string closes, string starts)
    {
        await using var fixture = new Fixture(language);
        fixture.Clock.UtcNow = new(2026, 10, 12, 18, 5, 0, TimeSpan.Zero);
        var html = await fixture.Render();
        var row = Summary(html, "rift");
        Assert.Contains(openTitle, row);
        Assert.Contains(closes, row);
        Assert.Contains("00:05:00", row);
        await fixture.ClickSummary("rift");
        await fixture.Export(await fixture.View.Html(), "rift-open");
        fixture.Clock.UtcNow = new(2026, 10, 12, 18, 10, 0, TimeSpan.Zero);
        await fixture.Update();
        html = await fixture.View.Html();
        row = Summary(html, "rift");
        Assert.DoesNotContain(openTitle, row);
        Assert.Contains(starts, row);
        Assert.Contains("02:50:00", row);
        Assert.Contains("rift", Expanded(html));
        var source = fixture.Alerts.EventTimers.Single(timer => timer.Definition.Id == "rift");
        Assert.True(source.Window.IsActive);
        Assert.Equal(TimeSpan.FromMinutes(60), source.Window.EndsAt - source.Window.StartsAt);
        Assert.Contains("20:00 – 21:00", html);
        Assert.Contains("event-timeline-portal", html);
        var detailsAt = html.IndexOf("data-event-details=\"rift\"", StringComparison.Ordinal);
        var details = html[detailsAt..html.IndexOf("</section>", detailsAt, StringComparison.Ordinal)];
        Assert.Matches("<li><span>[^<]*23:00</span><span>23:10</span></li>", details);
        Assert.Empty(fixture.Alerts.Items);
        await fixture.Export(html, "rift-after10");
    }

    [Theory]
    [InlineData("de", "Nächster Start in")]
    [InlineData("en", "Next start in")]
    public async Task ActiveInvasionCountsDownToTheNextStartWhileDetailsAndCalendarKeepTheCurrentEnd(string language, string nextStartLabel)
    {
        await using var fixture = new Fixture(language);
        fixture.Clock.UtcNow = new(2026, 10, 12, 18, 35, 0, TimeSpan.Zero);
        var start = new DateTimeOffset(2026, 10, 12, 18, 30, 0, TimeSpan.Zero);
        var end = start.AddMinutes(15);
        var nextStart = start.AddHours(1);
        var before = fixture.Alerts.EventTimers.Single(timer => timer.Definition.Id == "invasion");
        var calendarBefore = System.Text.Json.JsonSerializer.Serialize(before.Definition.Schedule);
        var remindersBefore = System.Text.Json.JsonSerializer.Serialize(fixture.Alerts.Items);

        var html = await fixture.Render();
        var row = Summary(html, "invasion");
        Assert.Contains(nextStartLabel, row);
        Assert.Contains("00:55:00", row);
        Assert.DoesNotContain("00:10:00", row);
        await fixture.ClickSummary("invasion");
        html = await fixture.View.Html();
        Assert.Contains("invasion", Expanded(html));
        var detailsAt = html.IndexOf("data-event-details=\"invasion\"", StringComparison.Ordinal);
        var details = html[detailsAt..html.IndexOf("</section>", detailsAt, StringComparison.Ordinal)];
        var schedule = Regex.Match(details, "class=\"event-detail-schedule\">([\\s\\S]*?)</div>").Value;
        Assert.Contains("20:30</b>", schedule);
        Assert.Contains("20:45</b>", schedule);
        Assert.Matches("<li><span>[^<]*21:30</span><span>21:45</span></li>", details);
        Assert.Contains("20:30 – 20:45", html); // The timeline still depicts the original fifteen-minute occurrence.

        var source = fixture.Alerts.EventTimers.Single(timer => timer.Definition.Id == "invasion");
        Assert.True(source.Window.IsActive);
        Assert.Equal(start, source.Window.StartsAt);
        Assert.Equal(end, source.Window.EndsAt);
        Assert.Equal(nextStart, source.Window.NextAt);
        Assert.Equal(TimeSpan.FromMinutes(15), source.Window.EndsAt - source.Window.StartsAt);
        Assert.Equal(before.Window, source.Window);
        var display = EventTimerDisplay.From(source);
        Assert.True(display.IsActive);
        Assert.Equal(source.Window, display.Window);
        Assert.Equal(nextStart, display.CountdownAt);
        Assert.Equal(calendarBefore, System.Text.Json.JsonSerializer.Serialize(source.Definition.Schedule));
        Assert.Equal(remindersBefore, System.Text.Json.JsonSerializer.Serialize(fixture.Alerts.Items));
        Assert.Empty(fixture.Alerts.Items);
        Assert.Empty(fixture.Previews);
        Assert.Equal(0, fixture.SoundPlaybacks);
        await fixture.Export(html, "invasion-next-start");
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task InlineControlsUseTheOriginalReminderCallbacksAndTheExplicitTestDoesNotFireOnOpening(string language)
    {
        await using var fixture = new Fixture(language);
        var reminder = fixture.Alerts.GetEventReminder("shugo") with { Enabled = true, ShowOverlay = true };
        Assert.True(fixture.Alerts.Save(reminder));
        var before = System.Text.Json.JsonSerializer.Serialize(fixture.Alerts.Items);
        await fixture.RenderDetails("shugo");
        Assert.Empty(fixture.Previews);
        Assert.Empty(fixture.Edits);
        await fixture.View.Click("[data-warning-value='5']");
        Assert.Empty(Assert.Single(fixture.ReminderChanges).WarningMinutes); // toggles the saved 5-minute warning off
        await fixture.View.Click(".event-detail-test");
        Assert.Equal("shugo", Assert.Single(fixture.Previews));
        await fixture.View.Click(".event-detail-edit");
        Assert.Equal("shugo", Assert.Single(fixture.Edits));
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(fixture.Alerts.Items));
        Assert.Equal(0, fixture.SoundPlaybacks);
    }

    private static string[] Expanded(string html) => Regex.Matches(html, "<details[^>]*data-event-options=\"([^\"]+)\"[^>]*\\bopen(?:[ =>])")
        .Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal).ToArray();
    private static string Summary(string html, string id)
    {
        var at = html.IndexOf("data-event-options=\"" + id + "\"", StringComparison.Ordinal);
        Assert.True(at >= 0);
        var start = html.IndexOf("<summary", at, StringComparison.Ordinal);
        return html[start..(html.IndexOf("</summary>", start, StringComparison.Ordinal) + "</summary>".Length)];
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "soulcrest-event-ui-" + Guid.NewGuid().ToString("N"));
        private readonly string _previousLanguage = UiText.Language;
        private readonly string _language;
        private readonly ServiceProvider _provider;
        private readonly ViewRenderer _renderer;
        public RenderedView View { get; private set; } = null!;
        public ManualTime Clock { get; } = new();
        public AlertsService Alerts { get; }
        public List<string> Selections { get; } = [];
        public List<string> Previews { get; } = [];
        public List<string> Edits { get; } = [];
        public List<EventAlert> ReminderChanges { get; } = [];
        public int SoundPlaybacks { get; private set; }

        public Fixture(string language)
        {
            _language = language;
            UiText.Language = language;
            Directory.CreateDirectory(_directory);
            Alerts = new(Path.Combine(_directory, "alerts.json"), Clock, runTimer: false);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<UiState>();
            services.AddSingleton(Alerts);
            services.AddSingleton(new AlertSoundPlayer(() => throw new InvalidOperationException("No playback expected"), _ => SoundPlaybacks++));
            _provider = services.BuildServiceProvider();
            _renderer = new(_provider, _provider.GetRequiredService<ILoggerFactory>());
        }

        public async Task<string> Render() => await (View = await _renderer.RenderAsync<EventTimersDashboard>(
            (nameof(EventTimersDashboard.WorkspaceMode), true),
            (nameof(EventTimersDashboard.Timers), Alerts.EventTimers),
            (nameof(EventTimersDashboard.Now), Clock.GetUtcNow()),
            (nameof(EventTimersDashboard.SelectedEventChanged), EventCallback.Factory.Create<string>(this, Selections.Add)))).Html();
        public Task Update() => View.Set((nameof(EventTimersDashboard.Timers), Alerts.EventTimers), (nameof(EventTimersDashboard.Now), Clock.GetUtcNow()));
        public Task ClickSummary(string id) => View.Click($"[data-event-options='{id}'] .workspace-event-summary");
        public Task SelectTimeline(string id) => View.ClickFirst($"[data-event-timeline='{id}'] button");
        public async Task RenderDetails(string id) => View = await _renderer.RenderAsync<EventTimerDetails>(
            (nameof(EventTimerDetails.Timer), Alerts.EventTimers.Single(timer => timer.Definition.Id == id)),
            (nameof(EventTimerDetails.Embedded), true),
            (nameof(EventTimerDetails.Id), "synthetic-details-" + id),
            (nameof(EventTimerDetails.ReminderSaved), EventCallback.Factory.Create<EventAlert>(this, ReminderChanges.Add)),
            (nameof(EventTimerDetails.PreviewReminder), EventCallback.Factory.Create<string>(this, Previews.Add)),
            (nameof(EventTimerDetails.EditReminder), EventCallback.Factory.Create<string>(this, Edits.Add)));
        public async Task Export(string html, string state)
        {
            if (Environment.GetEnvironmentVariable("SOULCREST_ALERTS_UI_PREVIEW") is not { Length: > 0 } output) return;
            Directory.CreateDirectory(output);
            await File.WriteAllTextAsync(Path.Combine(output, $"alerts-events-{state}-{_language}.html"), "<!doctype html><html lang=\"" + _language + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><link rel=\"stylesheet\" href=\"/css/app.css\"><link rel=\"stylesheet\" href=\"/css/alerts.css\"><link rel=\"stylesheet\" href=\"/css/boss-timers.css\"><link rel=\"stylesheet\" href=\"/css/alerts-workspace.css\"></head><body><div class=\"page alerts-page alerts-workspace\">" + html + "</div></body></html>");
        }
        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync();
            await _provider.DisposeAsync();
            Alerts.Dispose();
            UiText.Language = _previousLanguage;
            Directory.Delete(_directory, true);
        }
    }
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 10, 12, 18, 5, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
