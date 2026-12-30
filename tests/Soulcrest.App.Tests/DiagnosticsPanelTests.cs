using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Capture;
using Soulcrest.App.Components;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class DiagnosticsPanelTests
{
    [Theory]
    [InlineData("de", "Alle auswählen", "Spielverkehr bei Bedarf aufnehmen")]
    [InlineData("en", "Select all", "Record game traffic when needed")]
    public async Task AllProductFeaturesAreSelectableAndTheRecordingRemainsOptIn(string language, string all, string recording)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render();

        Assert.Contains(all, html);
        Assert.Contains(recording, html);
        Assert.Contains("data-diagnostics-recording=\"Idle\"", html);
        foreach (var feature in DiagnosticFeatureCatalog.All)
            Assert.Contains("data-diagnostic-feature=\"" + feature.Id + "\"><input type=\"checkbox\" checked", html);
        Assert.DoesNotContain("data-diagnostic-result=", html);
        Assert.Contains(UiText.F("{0} ausgewählt", DiagnosticFeatureCatalog.All.Count), html);
        Assert.Equal(0, fixture.Capture.Diagnostics.Grabs);
        fixture.ExportPreview("selection", language, html);
    }

    [Fact]
    public async Task EmptySelectionDisablesChecksAndAGroupStillSelectsItsHiddenSearchMatches()
    {
        await using var fixture = new Fixture("de");
        await fixture.Render();
        await fixture.View.Click(".diagnostics-selection-tools button", UiText.T("Auswahl leeren"));
        var empty = await fixture.View.Html();
        Assert.Contains("Wähle mindestens eine Funktion aus.", empty);
        Assert.Contains("disabled>Auswahl prüfen</button>", empty);
        Assert.Contains("0 ausgewählt", empty);

        var feature = DiagnosticFeatureCatalog.All.First(item => item.Id == "loot-killfeed");
        await fixture.View.Input("input[type='search']", "Killfeed");
        await fixture.View.Change($"[data-diagnostic-group='{feature.Group}'] .diagnostics-group-choice input", true);
        Assert.Contains($"{DiagnosticFeatureCatalog.All.Count(item => item.Group == feature.Group)} ausgewählt", await fixture.View.Html());
        Assert.Contains("data-diagnostic-feature=\"loot-killfeed\"", await fixture.View.Html());
        Assert.DoesNotContain("data-diagnostic-feature=\"loot-pve\"", await fixture.View.Html());
        await fixture.View.Input("input[type='search']", "");
        Assert.Contains("data-diagnostic-feature=\"loot-pve\"><input type=\"checkbox\" checked", await fixture.View.Html());
    }

    [Fact]
    public async Task ATargetedCheckShowsItsDependenciesAndSelectionChangesHideTheOldResults()
    {
        await using var fixture = new Fixture("de");
        await fixture.Render();
        await fixture.View.Click(".diagnostics-selection-tools button", UiText.T("Auswahl leeren"));
        await fixture.Choose("loot-killfeed", true);
        var selected = await fixture.View.Html();
        Assert.Contains("Zusätzlich benötigte Quellen:", selected);
        Assert.Contains("Abyss, AP und Rangpunkte", selected);
        await fixture.View.Click(".diagnostics-actions button", UiText.T("Auswahl prüfen"));

        var checkedHtml = await fixture.View.Html();
        Assert.Contains("data-diagnostic-result=\"loot-killfeed\"", checkedHtml);
        Assert.Contains("data-diagnostic-result=\"loot-abyss\"", checkedHtml);
        Assert.Contains("Benötigte gemeinsame Quelle", checkedHtml);
        Assert.DoesNotContain("data-diagnostic-result=\"combat-pantheon\"", checkedHtml);
        Assert.Equal(0, fixture.Capture.Diagnostics.Grabs);
        fixture.ExportPreview("results", "de", checkedHtml);

        await fixture.Choose("loot-killfeed", false);
        await fixture.Choose("combat-pantheon", true);
        var changed = await fixture.View.Html();
        Assert.DoesNotContain("data-diagnostic-result=", changed);
        Assert.Contains("Auswahl geändert.", changed);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task MerchantCheckShowsItsActualAnalysisReasonAndRequiredSourceWithoutStartingCapture(string language)
    {
        await using var fixture = new Fixture(language);
        await fixture.Render();
        await fixture.View.Click(".diagnostics-selection-tools button", UiText.T("Auswahl leeren"));
        await fixture.Choose("overlay-merchant", true);
        await fixture.View.Click(".diagnostics-actions button", UiText.T("Auswahl prüfen"));
        var html = await fixture.View.Html();
        Assert.Contains("data-diagnostic-result=\"overlay-merchant\"", html);
        Assert.Contains("diagnostics-result-waiting", html);
        Assert.Contains("data-diagnostic-result=\"merchant\"", html);
        Assert.Contains("data-diagnostic-result=\"capture\"", html);
        Assert.Contains("analysisReason", html);
        Assert.Contains("layout-missing", html);
        Assert.DoesNotContain("data-diagnostic-result=\"loot-killfeed\"", html);
        Assert.Equal(0, fixture.Capture.Diagnostics.Grabs);
        fixture.ExportPreview("merchant-missing", language, html);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "soulcrest-diagnostic-panel-" + Guid.NewGuid().ToString("N"));
        private readonly string? _previousMapData = Environment.GetEnvironmentVariable("SOULCREST_MAPDATA");
        private readonly string _previousLanguage = UiText.Language;
        private readonly byte[]? _reportBefore;
        private readonly ServiceProvider _provider;
        private readonly ViewRenderer _renderer;
        public RenderedView View { get; private set; } = null!;
        public GameCaptureService Capture { get; }
        private DiagnosticsService Diagnostics { get; }

        public Fixture(string language)
        {
            Assert.StartsWith(Path.GetTempPath(), AppPaths.DataDirectory, StringComparison.OrdinalIgnoreCase);
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, "manifest.json"), "{\"maps\":[]}");
            File.WriteAllText(Path.Combine(_folder, "pets.json"), "[]");
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _folder);
            UiText.Language = language;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<SettingsService>();
            services.AddSingleton<GameCaptureService>();
            services.AddSingleton<ProgressService>();
            services.AddSingleton<TrackerService>();
            services.AddSingleton<MapTrackingService>();
            services.AddSingleton(provider => new DiagnosticsService(provider.GetRequiredService<SettingsService>(),
                provider.GetRequiredService<GameCaptureService>(), provider.GetRequiredService<TrackerService>(),
                provider.GetRequiredService<MapTrackingService>(), contributors: [new SyntheticContributor()], runTimer: false));
            _provider = services.BuildServiceProvider();
            Capture = _provider.GetRequiredService<GameCaptureService>();
            Diagnostics = _provider.GetRequiredService<DiagnosticsService>();
            var settings = _provider.GetRequiredService<SettingsService>();
            settings.Current.UiLanguage = settings.Current.NameLanguage = UiText.Language = language;
            _reportBefore = File.Exists(Diagnostics.ReportPath) ? File.ReadAllBytes(Diagnostics.ReportPath) : null;
            _renderer = new ViewRenderer(_provider, _provider.GetRequiredService<ILoggerFactory>());
        }

        public async Task<string> Render() => await (View = await _renderer.RenderAsync<DiagnosticsPanel>()).Html();
        public Task<string> Choose(string feature, bool selected) => View.Change($"[data-diagnostic-feature='{feature}'] input", selected);
        public void ExportPreview(string state, string language, string html)
        {
            var directory = Environment.GetEnvironmentVariable("SOULCREST_DIAGNOSTICS_UI_PREVIEW");
            if (string.IsNullOrWhiteSpace(directory)) return;
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, state + "-" + language + ".html"),
                "<!doctype html><html lang=\"" + language + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><link rel=\"stylesheet\" href=\"/css/app.css\"><link rel=\"stylesheet\" href=\"/css/diagnostics.css\"></head><body><div class=\"page info\">" + html + "</div></body></html>");
        }
        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync();
            await _provider.DisposeAsync();
            if (_reportBefore is not null) File.WriteAllBytes(Diagnostics.ReportPath, _reportBefore);
            else if (File.Exists(Diagnostics.ReportPath)) File.Delete(Diagnostics.ReportPath);
            UiText.Language = _previousLanguage;
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _previousMapData);
            Assert.StartsWith(Path.GetTempPath(), Path.GetFullPath(_folder), StringComparison.OrdinalIgnoreCase);
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class SyntheticContributor : IDiagnosticContributor
    {
        public IReadOnlySet<string> FeatureIds { get; } = DiagnosticFeatureCatalog.All.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        public DiagnosticResult Collect(string featureId)
        {
            if (featureId == "overlay-merchant")
            {
                var now = new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
                var stamp = System.Diagnostics.Stopwatch.Frequency * 100;
                var health = new MerchantOverlayHealth(() => stamp, () => now);
                health.SetWorkerState("running");
                health.ObserveOffers(10, null, null);
                health.Observe("layout-missing", stamp);
                return DiagnosticContributors.MerchantOverlaySnapshot(true, new(false, true, false, now), health.Snapshot(), now,
                    [("serviceAvailable", true), ("hasOfferSnapshot", true), ("offers", 10), ("petRowCount", 10)]);
            }
            if (featureId == "merchant")
                return new(featureId, DiagnosticStatus.Healthy, new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero),
                    "Zustand verfügbar, keine Auffälligkeit erkannt.", new Dictionary<string, object?>
                    { ["hasOfferSnapshot"] = true, ["offerCount"] = 10, ["petRowCount"] = 10, ["counterEnabled"] = true });
            return new(featureId,
            featureId == "loot-killfeed" ? DiagnosticStatus.Waiting : featureId == "loot-abyss" ? DiagnosticStatus.Warning : DiagnosticStatus.Healthy,
            new DateTimeOffset(2026, 11, 9, 12, 0, 0, TimeSpan.Zero),
            featureId == "loot-killfeed" ? "Die Funktion wartet auf passende Daten."
                : featureId == "loot-abyss" ? "Unvollständige oder veraltete Daten; Details prüfen." : "In Ordnung",
            new Dictionary<string, object?> { ["sourceAvailable"] = featureId != "loot-killfeed", ["observedAtUtc"] = null });
        }
    }
}
