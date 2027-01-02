using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Soulcrest.App.Capture;
using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class ExplorationMapNavigationTests
{
    [Fact]
    public void ExplorationFocusIsOneShotAndIndependentOfBossAndPetRequests()
    {
        var ui = new UiState();
        var place = Place;
        var boss = new MapTarget("boss", "altgard", 10, 20, "Boss", "Boss", null);
        ui.ShowBossOnMap(boss);
        ui.ShowPetOnMap("pet-id");
        var changes = 0;
        ui.Changed += () => changes++;
        ui.ShowExplorationOnMap(place);
        Assert.Equal("map", ui.Tab);
        Assert.Equal(1, changes);
        Assert.Equal(place, ui.TakePendingExplorationFocus());
        Assert.Null(ui.TakePendingExplorationFocus());
        Assert.Equal(boss, ui.TakePendingBossFocus());
        Assert.Equal("pet-id", ui.TakePendingPetFocus());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FocusingAPlaceSwitchesMapBeforeItsCatalogueMarkerAndLeavesTrackingAndBossModeAlone(bool followPlayer)
    {
        await using var scenario = new Scenario();
        var settings = scenario.Provider.GetRequiredService<SettingsService>();
        var tracking = scenario.Provider.GetRequiredService<MapTrackingService>();
        var targets = scenario.Provider.GetRequiredService<MapTargetsService>();
        var exploration = scenario.Provider.GetRequiredService<ExplorationService>();
        settings.Current.LastMap = "altgard";
        settings.Current.FollowPlayer = followPlayer;
        settings.Current.BossRushEnabled = true;
        var boss = new MapTarget("boss:1110:111001", "altgard", 10, 20, "Boss", "Boss", null, BossSpawnId: 111001, BossRole: "next");
        targets.SetBossNavigationTargets([boss]);
        var done = exploration.Completed;
        if (followPlayer) tracking.Observe("altgard");
        scenario.Provider.GetRequiredService<UiState>().ShowExplorationOnMap(Place);
        var view = await scenario.Render(active: true);

        var show = scenario.Js.Calls.FindLastIndex(c => c.Name == "soulcrestMap.show");
        var fly = scenario.Js.Calls.FindIndex(c => c.Name == "soulcrestMap.flyToMarker");
        Assert.True(show >= 0 && fly > show);
        Assert.Equal("verteron", scenario.Js.Calls[show].Arguments[0]);
        Assert.Equal(42, scenario.Js.Calls[fly].Arguments[0]);
        // A manually requested place on another map must survive further positions from the player's map.
        if (followPlayer) await view.Run(() => tracking.Observe("altgard"));
        Assert.Equal("verteron", await view.ShownMap());
        Assert.Equal("verteron", settings.Current.LastMap);
        Assert.Equal(followPlayer, settings.Current.FollowPlayer);
        Assert.True(settings.Current.BossRushEnabled);
        Assert.Same(boss, Assert.Single(targets.BossNavigationTargets));
        Assert.Equal(followPlayer, tracking.Running);
        Assert.Equal(0, scenario.Provider.GetRequiredService<GameCaptureService>().Diagnostics.Grabs);
        Assert.Equal(done.Order(), exploration.Completed.Order());
        Assert.DoesNotContain(scenario.Js.Calls, call => call.Name == "soulcrestMap.flyToTarget");
    }

    [Fact]
    public async Task UnknownPlaceCannotFocusAnUnrelatedMarkerIndex()
    {
        await using var scenario = new Scenario();
        scenario.Provider.GetRequiredService<SettingsService>().Current.LastMap = "altgard";
        var ui = scenario.Provider.GetRequiredService<UiState>();
        ui.ShowExplorationOnMap(Place with { Id = "unknown" });
        var view = await scenario.Render(active: true);
        Assert.Null(ui.TakePendingExplorationFocus()); // the request was handled
        Assert.Equal("altgard", await view.ShownMap());
        Assert.DoesNotContain(scenario.Js.Calls, call => call.Name == "soulcrestMap.flyToMarker");
    }

    [Fact]
    public async Task ProgressionFollowsARealAltgardToAbyssMoveWithPlayerFollowingDisabledAndRejectsOldCallbacks()
    {
        await using var scenario = new Scenario();
        var settings = scenario.Provider.GetRequiredService<SettingsService>();
        var tracking = scenario.Provider.GetRequiredService<MapTrackingService>();
        var targets = scenario.Provider.GetRequiredService<MapTargetsService>();
        settings.Current.LastMap = "altgard";
        settings.Current.FollowPlayer = false;
        settings.Current.ProgressionEnabled = true;
        var view = await scenario.Render();
        await view.Run(() => tracking.Observe("altgard"));
        var previous = new MapTarget("progression", "altgard", 10, 20, "Old target", "Pet", null, PetId: "old-pet");
        targets.SetProgression(previous);
        scenario.Js.Calls.Clear();

        await view.Run(() => tracking.Observe(AbyssPlace.Map));
        Assert.Equal(AbyssPlace.Map, settings.Current.LastMap);
        Assert.Null(targets.Progression); // discarded before JS can report the destination's next place
        Assert.Contains(scenario.Js.Calls, call => call.Name == "soulcrestMap.show" && Equals(call.Arguments[0], AbyssPlace.Map));
        Assert.Contains(scenario.Js.Calls, call => call.Name == "soulcrestMap.setProgression" && Equals(call.Arguments[0], true));
        Assert.False(settings.Current.FollowPlayer);
        var map = await view.Component<MapView>();
        await view.Run(() =>
            map.OnProgressionTarget(AbyssPlace.Map, AbyssPlace.Id, AbyssPlace.X, AbyssPlace.Y, AbyssPlace.En));
        var next = Assert.IsType<MapTarget>(targets.Progression);
        Assert.Equal(AbyssPlace.Map, next.MapId);
        await view.Run(() =>
        {
            map.OnProgressionTarget("altgard", "old-pet", 10, 20, "Old target");
            map.OnProgressionTarget("altgard", null, 0, 0, null);
        });
        Assert.Same(next, targets.Progression);
        Assert.Empty(scenario.Provider.GetRequiredService<ExplorationService>().Completed);
        Assert.Equal(0, scenario.Provider.GetRequiredService<GameCaptureService>().Diagnostics.Grabs);
    }

    [Fact]
    public async Task EnablingProgressionAlignsWithAnAlreadyObservedPlayerMapWithoutPlayerFollowing()
    {
        await using var scenario = new Scenario();
        var settings = scenario.Provider.GetRequiredService<SettingsService>();
        var tracking = scenario.Provider.GetRequiredService<MapTrackingService>();
        var targets = scenario.Provider.GetRequiredService<MapTargetsService>();
        settings.Current.LastMap = "altgard";
        settings.Current.FollowPlayer = false;
        settings.Current.ProgressionEnabled = false;
        var view = await scenario.Render();
        await view.Run(() => tracking.Observe(AbyssPlace.Map));
        Assert.Equal("altgard", await view.ShownMap()); // seen, but without following or progression no reason to switch
        targets.SetProgression(new MapTarget("progression", "altgard", 10, 20, "Old target", "Pet", null, PetId: "old-pet"));
        await view.Change("input[role='switch']", true, UiText.T("Progressionsmodus"));
        Assert.True(settings.Current.ProgressionEnabled);
        Assert.False(settings.Current.FollowPlayer);
        Assert.Equal(AbyssPlace.Map, settings.Current.LastMap);
        Assert.Null(targets.Progression);
        Assert.Contains(scenario.Js.Calls, call => call.Name == "soulcrestMap.show" && Equals(call.Arguments[0], AbyssPlace.Map));
        Assert.Equal(0, scenario.Provider.GetRequiredService<GameCaptureService>().Diagnostics.Grabs);
    }

    [Theory] // The player last opened another map in Soulcrest and then starts the mode in the game.
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartingProgressionAtTheMinimapLeadsTheHiddenPageToThePlayersMap(bool positionKnown)
    {
        await using var scenario = new Scenario();
        var settings = scenario.Provider.GetRequiredService<SettingsService>();
        var tracking = scenario.Provider.GetRequiredService<MapTrackingService>();
        (settings.Current.LastMap, settings.Current.FollowPlayer, settings.Current.ProgressionEnabled) = ("altgard", false, false);
        using var buttons = new MinimapButtonsService(tracking, scenario.Provider.GetRequiredService<MapTargetsService>(), scenario.Provider.GetRequiredService<TrackerService>(), settings);
        var view = await scenario.Render(active: false);
        await view.Run(() => tracking.Observe(AbyssPlace.Map));
        if (!positionKnown) await view.Run(() => tracking.Observe(AbyssPlace.Map, DateTimeOffset.UtcNow.AddSeconds(-20)));
        Assert.Equal("altgard", await view.ShownMap());
        buttons.ToggleProgression();
        if (!positionKnown)
        {
            Assert.Equal("altgard", await view.ShownMap()); // nothing is guessed
            await view.Run(() => tracking.Observe(AbyssPlace.Map));
        }
        Assert.Equal(AbyssPlace.Map, await view.ShownMap());
        Assert.Equal(true, scenario.Js.Calls.Last(call => call.Name == "soulcrestMap.setProgression").Arguments[0]);
        Assert.False(settings.Current.FollowPlayer);
        Assert.Equal(0, scenario.Provider.GetRequiredService<GameCaptureService>().Diagnostics.Grabs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WorldMapBrowsingOrExpiredEvidenceCannotRedirectProgression(bool worldMap)
    {
        await using var scenario = new Scenario();
        var settings = scenario.Provider.GetRequiredService<SettingsService>();
        var tracking = scenario.Provider.GetRequiredService<MapTrackingService>();
        var targets = scenario.Provider.GetRequiredService<MapTargetsService>();
        settings.Current.LastMap = "altgard";
        settings.Current.FollowPlayer = false;
        settings.Current.ProgressionEnabled = true;
        var view = await scenario.Render();
        await view.Run(() => tracking.Observe("altgard"));
        var previous = new MapTarget("progression", "altgard", 10, 20, "Current target", "Pet", null, PetId: "current-pet");
        targets.SetProgression(previous);
        scenario.Js.Calls.Clear();
        await view.Run(() =>
        {
            if (worldMap) tracking.OpenWorldMap(AbyssPlace.Map);
            else tracking.Observe(AbyssPlace.Map, DateTimeOffset.UtcNow.AddSeconds(-20));
        });
        Assert.Equal("altgard", settings.Current.LastMap);
        Assert.Same(previous, targets.Progression);
        Assert.DoesNotContain(scenario.Js.Calls, call => call.Name == "soulcrestMap.show");
    }

    [Theory]
    [InlineData("lost")]
    [InlineData("expired")]
    [InlineData("world-map")]
    [InlineData("instance")]
    [InlineData("stopped")]
    public async Task HistoricalAbyssPositionCannotCenterOrAdvertiseAValidPlayer(string state)
    {
        await using var scenario = new Scenario();
        var settings = scenario.Provider.GetRequiredService<SettingsService>();
        var tracking = scenario.Provider.GetRequiredService<MapTrackingService>();
        settings.Current.LastMap = "altgard";
        settings.Current.FollowPlayer = true;
        settings.Current.ProgressionEnabled = true;
        var view = await scenario.Render();
        scenario.Js.Calls.Clear();
        await view.Run(() =>
        {
            // Set before the position arrives, which would otherwise count as valid for a moment.
            if (state == "instance") tracking.UpdateInstanceContext(found: false, worldMap: false, TimeSpan.FromMinutes(1), null);
            if (state == "world-map") tracking.OpenWorldMap("altgard");
            tracking.Observe(AbyssPlace.Map, state == "expired" ? DateTimeOffset.UtcNow.AddSeconds(-20) : null,
                running: state != "stopped", found: state != "lost");
        });
        await view.Click("button", UiText.T("⌖ Zum Spieler"));

        Assert.Equal("altgard", settings.Current.LastMap);
        Assert.DoesNotContain(scenario.Js.Calls, call => call.Name is "soulcrestMap.show" or "soulcrestMap.centerOnPlayer");
        var marker = Assert.Single(scenario.Js.Calls, call => call.Name == "soulcrestMap.setPlayer");
        Assert.Equal(false, marker.Arguments[3]); // no following the frozen/expired player
        Assert.Equal(false, marker.Arguments[4]); // last-known marker is grey
        Assert.Equal(0, scenario.Provider.GetRequiredService<GameCaptureService>().Diagnostics.Grabs);
    }

    [Fact]
    public async Task ReturningFromAbyssUsesFreshAltgardEvidenceAndIgnoresTheOldAbyssPosition()
    {
        await using var scenario = new Scenario();
        var settings = scenario.Provider.GetRequiredService<SettingsService>();
        var tracking = scenario.Provider.GetRequiredService<MapTrackingService>();
        settings.Current.LastMap = AbyssPlace.Map;
        settings.Current.FollowPlayer = true;
        settings.Current.ProgressionEnabled = true;
        var view = await scenario.Render();
        await view.Run(() => tracking.Observe(AbyssPlace.Map));
        scenario.Js.Calls.Clear();

        await view.Run(() => tracking.Observe("altgard"));
        Assert.Equal("altgard", settings.Current.LastMap);
        Assert.Contains(scenario.Js.Calls, call => call.Name == "soulcrestMap.show" && Equals(call.Arguments[0], "altgard"));
        scenario.Js.Calls.Clear();

        await view.Run(() => tracking.Observe(AbyssPlace.Map, DateTimeOffset.UtcNow.AddSeconds(-20)));
        await view.Click("button", UiText.T("⌖ Zum Spieler"));
        Assert.Equal("altgard", settings.Current.LastMap);
        Assert.DoesNotContain(scenario.Js.Calls, call => call.Name is "soulcrestMap.show" or "soulcrestMap.centerOnPlayer");
    }

    [Fact]
    public async Task MapStatusCallbacksCannotClearDungeonsAndOnlyCorrectKibelisksForTheRenderedProfile()
    {
        await using var scenario = new Scenario();
        var settings = scenario.Provider.GetRequiredService<SettingsService>();
        settings.Current.LastMap = "altgard";
        var exploration = scenario.Provider.GetRequiredService<ExplorationService>();
        var character = exploration.ActiveId;
        var view = await scenario.Render();
        var map = await view.Component<MapView>();
        await view.Run(() =>
        {
            map.OnKibeliskBound("altgard", character, AltgardDungeon.Id, true);
            map.OnKibeliskBound("verteron", character, KibeliskPlace.Id, true);
            map.OnKibeliskBound("altgard", "other-profile", KibeliskPlace.Id, true);
        });
        Assert.Empty(exploration.Completed);
        await view.Run(() => map.OnKibeliskBound("altgard", character, KibeliskPlace.Id, true));
        Assert.Equal(new[] { KibeliskPlace.Id }, exploration.Completed);
        exploration.Add("Synthetic second profile");
        await view.Run(() => map.OnKibeliskBound("altgard", character, KibeliskPlace.Id, false));
        Assert.Empty(exploration.Completed);
        exploration.Select(character);
        Assert.Equal(new[] { KibeliskPlace.Id }, exploration.Completed);
        await view.Run(() => map.OnKibeliskBound("altgard", character, KibeliskPlace.Id, false));
        Assert.Empty(exploration.Completed);
    }

    private static ExplorationPlace KibeliskPlace => new("altgard|kibelisk|Fixture Kibelisk", "altgard", "kibelisk", 3, "Fixture Kibelisk", null, 100, 200);
    private static ExplorationPlace AltgardDungeon => new("altgard|dungeon|Fixture Dungeon", "altgard", "dungeon", 4, "Fixture Dungeon", null, 200, 200);
    private static ExplorationPlace Place => new("verteron|dungeon|Test Entrance", "verteron", "dungeon", 42, "Test Entrance", null, 400, 500);
    private static ExplorationPlace AbyssPlace => new("abyss-reshanta-a|stronghold|Fixture Stronghold", "abyss-reshanta-a", "stronghold", 17, "Fixture Stronghold", null, 1200, 1300);

    private sealed class Scenario : IAsyncDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "soulcrest-map-navigation-" + Guid.NewGuid());
        private readonly string? _previousMapData = Environment.GetEnvironmentVariable("SOULCREST_MAPDATA");
        private readonly Dictionary<string, byte[]?> _backups = [];
        private readonly string _previousLanguage = UiText.Language;
        public ServiceProvider Provider { get; }
        private readonly ViewRenderer _renderer;
        public RecordingJs Js { get; } = new();

        public Scenario()
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, "manifest.json"), """{"maps":[{"id":"altgard","label":"Altgard","group":"Asmodian"},{"id":"verteron","label":"Verteron","group":"Elyos"},{"id":"abyss-reshanta-a","label":"Abyss","group":"Abyss"}]}""");
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _folder);
            foreach (var path in new[] { AppPaths.SettingsFile, AppPaths.TargetsFile, AppPaths.RoutesFile,
                Path.Combine(AppPaths.DataDirectory, "routes.seeded.json"), Path.Combine(AppPaths.DataDirectory, "leveling-progress.json") })
                _backups.Add(path, File.Exists(path) ? File.ReadAllBytes(path) : null);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<SettingsService>();
            services.AddSingleton<GameCaptureService>();
            services.AddSingleton<ProgressService>();
            services.AddSingleton<NetworkLootService>();
            services.AddSingleton<TrackerService>();
            services.AddSingleton<MapTrackingService>();
            services.AddSingleton<MapTargetsService>();
            // This fixture owns synthetic navigation targets; no live boss reducer should replace
            // them on a settings change. The real boss/map integration is covered by BossRushViewTests.
            services.AddSingleton(sp => new AlertsService(Path.Combine(_folder, "alerts.json"), runTimer: false));
            services.AddSingleton(new ExplorationService(Path.Combine(_folder, "exploration.json"), [Place, AbyssPlace, KibeliskPlace, AltgardDungeon]));
            services.AddSingleton<UiState>();
            services.AddSingleton<UpdateService>();
            services.AddSingleton<IJSRuntime>(Js);
            Provider = services.BuildServiceProvider();
            Provider.GetRequiredService<SettingsService>().Current.LootTrackingEnabled = false;
            _renderer = new ViewRenderer(Provider, Provider.GetRequiredService<ILoggerFactory>(), afterRender: true);
        }

        public Task<RenderedView> Render(bool active = false) => _renderer.RenderAsync<MapView>((nameof(MapView.Active), active));

        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync();
            await Provider.DisposeAsync();
            foreach (var (path, bytes) in _backups)
            {
                if (bytes is null) File.Delete(path);
                else File.WriteAllBytes(path, bytes);
            }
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
            if (typeof(TValue) == typeof(string))
            {
                var result = identifier == "soulcrestMap.show" ? """{"groups":[],"regions":0,"markers":100}""" : "[]";
                return ValueTask.FromResult((TValue)(object)result);
            }
            return ValueTask.FromResult(default(TValue)!);
        }
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }
}
