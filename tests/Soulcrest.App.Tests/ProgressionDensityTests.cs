using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Soulcrest.App.Capture;
using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.Core.Pets;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class ProgressionDensityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DensityDefaultsOffAndTheExplicitChoiceSurvivesGoalsKindsAndRestart(bool enabled)
    {
        await using var fixture = new Fixture();
        Assert.False(fixture.Settings.Current.ProgressionPetsHighestDensity);
        Assert.False(new AppSettings().ProgressionPetsHighestDensity);
        await fixture.Render();
        await fixture.ChangeDensity(enabled);
        foreach (var goal in new[] { "5", "30", "105", "closest" })
        {
            await fixture.View.Change(".tile-field select", goal);
            Assert.Equal(enabled, fixture.Settings.Current.ProgressionPetsHighestDensity);
            var sent = fixture.Js.Calls.Last(c => c.Name == "soulcrestMap.setProgression").Arguments;
            Assert.Equal(enabled, sent[7]);
            Assert.Equal(goal == "closest", sent[4]);
            if (goal != "closest") Assert.Equal(int.Parse(goal), sent[1]);
        }
        await fixture.View.Change(".progression-kinds input", false, "Pets");
        Assert.DoesNotContain("id=\"progression-highest-density\"", await fixture.Html());
        await fixture.View.Change(".progression-kinds input", true, "Pets");
        Assert.Contains("id=\"progression-highest-density\"", await fixture.Html());
        Assert.Equal(enabled, new SettingsService().Current.ProgressionPetsHighestDensity);
    }

    [Theory]
    [InlineData("de", "Höchste Mob-Dichte zuerst", "200 Metern")]
    [InlineData("en", "Highest Mob Density first", "200 metres")]
    public async Task DensityCheckboxAndHelpRenderInBothLanguagesAndClickPushesTheNewState(string language, string label, string radius)
    {
        await using var fixture = new Fixture(language);
        await fixture.Render();
        var before = await fixture.Html();
        Assert.Contains(label, before);
        Assert.Contains(radius, before);
        Assert.Contains("for=\"progression-highest-density\"", before);
        Assert.DoesNotContain("checked", DensityInput(before));
        await fixture.ChangeDensity(true);
        Assert.Contains("checked", DensityInput(await fixture.Html()));
        Assert.True(fixture.Settings.Current.ProgressionPetsHighestDensity);
        Assert.Equal(true, fixture.Js.Calls.Last(c => c.Name == "soulcrestMap.setProgression").Arguments[7]);
        await fixture.ChangeDensity(false);
        Assert.DoesNotContain("checked", DensityInput(await fixture.Html()));
        Assert.Equal(false, fixture.Js.Calls.Last(c => c.Name == "soulcrestMap.setProgression").Arguments[7]);
    }

    [Fact]
    public async Task InteropUsesMonsterCountsForTheExactMapAndProgressUpdatesRefreshItsSoulFilter()
    {
        await using var fixture = new Fixture();
        await fixture.Render();
        await fixture.ChangeDensity(true);
        var initial = fixture.Js.Calls.Last(c => c.Name == "soulcrestMap.setProgression");
        var counts = JsonSerializer.Deserialize<Dictionary<string, int>>((string)initial.Arguments[8]!)!;
        Assert.Equal(55, counts["a"]); // one symbol, 55 monsters, 999 unrelated-map monsters
        Assert.Equal(0, counts["unknown"]);
        await fixture.View.ChooseMap("verteron");
        var destination = fixture.Js.Calls.Last(c => c.Name == "soulcrestMap.setProgression");
        Assert.Equal(3, JsonSerializer.Deserialize<Dictionary<string, int>>((string)destination.Arguments[8]!)!["a"]);
        fixture.Progress.SetSouls("a", 105);
        await fixture.Html(); // drain the component dispatcher after the progress event
        var progressed = fixture.Js.Calls.Last(c => c.Name == "soulcrestMap.setProgression");
        Assert.Equal(105, JsonSerializer.Deserialize<Dictionary<string, int>>((string)progressed.Arguments[2]!)!["a"]);
    }

    [Theory]
    [InlineData(MapSurface.Minimap)]
    [InlineData(MapSurface.Worldmap)]
    public async Task SelectedSouthernPointReachesTheSharedOverlayAndOldMapCallbacksAreIgnored(MapSurface surface)
    {
        await using var fixture = new Fixture();
        await fixture.Render();
        await fixture.ChangeDensity(true);
        await fixture.Callback("altgard", "a", 1000, 1200, "Southern farm");
        var target = Assert.IsType<MapTarget>(fixture.Targets.Progression);
        Assert.Equal("a", target.PetId);
        Assert.Equal(1000, target.X);
        Assert.Equal(1200, target.Y);
        var prepared = RouteOverlayForm.PrepareOverlay("altgard", surface, "en", fixture.Settings.Current,
            fixture.Progress, fixture.Targets, (_, _) => null, (_, _) => null);
        var overlayTarget = Assert.Single(prepared.Targets).Target;
        Assert.Equal(target.X, overlayTarget.X);
        Assert.Equal(target.Y, overlayTarget.Y);
        await fixture.Callback("verteron", "a", 0, 0, "Stale north");
        Assert.Same(target, fixture.Targets.Progression);
        Assert.Equal(0, fixture.Provider.GetRequiredService<GameCaptureService>().Diagnostics.Grabs);
    }

    private static string DensityInput(string html) => Regex.Match(html, "<input\\b[^>]*id=\"progression-highest-density\"[^>]*>").Value;

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "soulcrest-density-" + Guid.NewGuid().ToString("N"));
        private readonly string? _previousMapData = Environment.GetEnvironmentVariable("SOULCREST_MAPDATA");
        private readonly string _previousLanguage = UiText.Language;
        private readonly Dictionary<string, byte[]?> _backups = [];
        private readonly ViewRenderer _renderer;
        public RenderedView View { get; private set; } = null!;
        public ServiceProvider Provider { get; }
        public SettingsService Settings => Provider.GetRequiredService<SettingsService>();
        public MapTargetsService Targets => Provider.GetRequiredService<MapTargetsService>();
        public ProgressService Progress => Provider.GetRequiredService<ProgressService>();
        public RecordingJs Js { get; } = new();

        public Fixture(string language = "en")
        {
            Assert.StartsWith(Path.GetTempPath(), AppPaths.DataDirectory, StringComparison.OrdinalIgnoreCase);
            Directory.CreateDirectory(_folder);
            foreach (var path in new[] { AppPaths.SettingsFile, AppPaths.TargetsFile, AppPaths.RoutesFile, AppPaths.LegacyRoutesFile,
                AppPaths.LearnedPetsFile, AppPaths.LearnedNamesFile, Path.Combine(AppPaths.DataDirectory, "routes.seeded.json"),
                Path.Combine(AppPaths.DataDirectory, "leveling-progress.json") })
            {
                _backups[path] = File.Exists(path) ? File.ReadAllBytes(path) : null;
                if (File.Exists(path)) File.Delete(path);
            }
            File.WriteAllText(Path.Combine(_folder, "manifest.json"), """{"maps":[{"id":"altgard","label":"Altgard","group":"Asmodian","metersPerPixel":1},{"id":"verteron","label":"Verteron","group":"Elyos","metersPerPixel":2}]}""");
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _folder);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<SettingsService>();
            services.AddSingleton<GameCaptureService>();
            services.AddSingleton(new ProgressService(Path.Combine(_folder, "progress.json"), new PetCatalog([
                new PetDefinition { Id = "a", En = "Synthetic Pet A", Genus = "fera", Spawns = new() { ["altgard"] = 1 },
                    Monsters = new() { ["altgard"] = 55, ["verteron"] = 3, ["abyss-reshanta-a"] = 999 } },
                new PetDefinition { Id = "unknown", En = "Synthetic unknown", Genus = "fera" }
            ])));
            services.AddSingleton<NetworkLootService>();
            services.AddSingleton(sp => new TrackerService(sp.GetRequiredService<SettingsService>(), network: null));
            services.AddSingleton<MapTrackingService>();
            services.AddSingleton<MapTargetsService>();
            services.AddSingleton(new ExplorationService(Path.Combine(_folder, "exploration.json"), []));
            services.AddSingleton<UiState>();
            services.AddSingleton<UpdateService>();
            services.AddSingleton(_ => new AlertsService(Path.Combine(_folder, "alerts.json"), runTimer: false));
            services.AddSingleton<IJSRuntime>(Js);
            Provider = services.BuildServiceProvider();
            Settings.Update(s => { s.LootTrackingEnabled = false; s.UiLanguage = s.NameLanguage = language; s.LastMap = "altgard"; s.FollowPlayer = false;
                s.ProgressionEnabled = true; s.ProgressionKinds = ["pets"]; s.ShowRoutesInGame = true; });
            _renderer = new ViewRenderer(Provider, Provider.GetRequiredService<ILoggerFactory>(), afterRender: true);
        }

        public async Task Render() => View = await _renderer.RenderAsync<MapView>();
        public Task<string> Html() => View.Html();
        public Task ChangeDensity(bool enabled) => View.Change("#progression-highest-density", enabled);
        public async Task Callback(string map, string pet, double x, double y, string name)
        {
            var shown = await View.Component<MapView>();
            await View.Run(() => shown.OnProgressionTarget(map, pet, x, y, name));
        }

        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync();
            await Provider.DisposeAsync();
            foreach (var (path, bytes) in _backups)
                if (bytes is null) { if (File.Exists(path)) File.Delete(path); } else { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, bytes); }
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _previousMapData);
            UiText.Language = _previousLanguage;
            Directory.Delete(_folder, true);
        }
    }

    private sealed class RecordingJs : IJSRuntime
    {
        public List<(string Name, object?[] Arguments)> Calls { get; } = [];
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add((identifier, args ?? []));
            return typeof(TValue) == typeof(string)
                ? ValueTask.FromResult((TValue)(object)(identifier == "soulcrestMap.show" ? """{"groups":[],"regions":0,"markers":0}""" : "[]"))
                : ValueTask.FromResult(default(TValue)!);
        }
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }
}
