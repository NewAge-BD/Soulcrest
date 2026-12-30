using System.Text.RegularExpressions;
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
public sealed class MapSurfaceLegendTests
{
    [DiagnosticFact]
    [Trait("Category", "Diagnostic")]
    public async Task ExportActualMonsterDropLegend()
    {
        var json = File.ReadAllText(TestPrerequisites.RequiredValue("SOULCREST_MONSTER_DROP_LEGEND_JSON"));
        var language = TestPrerequisites.RequiredValue("SOULCREST_MONSTER_DROP_LEGEND_LANGUAGE");
        await using var fixture = new Fixture(language, mapJson: json);
        await fixture.Render();
        await fixture.OpenGroup("Pets");
        await fixture.OpenGroup("Locations");
        await fixture.OpenGroup("Resources");
        await fixture.OpenGroup("Monster Drops");
        foreach (var category in language == "de" ? new[] { "Fleisch", "Früchte", "Leder" } : new[] { "Meat", "Fruit", "Leather" })
            await fixture.Change(Label(language, category, MapSurface.Interactive), true);
        await fixture.CollapseRight();
        await fixture.Export(await fixture.Html(), "monster-drops-live");
    }

    [Theory]
    [InlineData("de", MapSurface.Interactive)]
    [InlineData("en", MapSurface.Interactive)]
    [InlineData("de", MapSurface.Minimap)]
    [InlineData("en", MapSurface.Minimap)]
    [InlineData("de", MapSurface.Worldmap)]
    [InlineData("en", MapSurface.Worldmap)]
    public async Task MonsterDropItemsUseStableIdsAndIndependentPersistentSurfaceChoices(string language, MapSurface surface)
    {
        await using var fixture = new Fixture(language, includeDrops: true);
        await fixture.Render();
        var initial = await fixture.Html();
        Assert.DoesNotContain("Fresh Raw Meat", initial);
        Assert.DoesNotContain("Frisches Rohfleisch", initial);
        Assert.False(Assert.Single(await fixture.Controls(), c => c.Label == Label(language, "Monster Drops", surface)).Checked);
        await fixture.OpenGroup("Monster Drops");
        var meat = language == "de" ? "Frisches Rohfleisch" : "Fresh Raw Meat";
        var balaur = language == "de" ? "Zartes Balaurfleisch" : "Soft Balaur Meat";
        var fruit = language == "de" ? "Frische Frucht" : "Fresh Fruit";
        var type = language == "de" ? "Fleisch" : "Meat";
        var html = await fixture.Html();
        Assert.Contains("Monster Drops</span><span class=\"count\">2</span>", html);
        Assert.Contains(fruit, html); // a material type with just one item still has a selectable row
        Assert.Contains("8 Marker", html); // drop metadata never creates additional map markers
        foreach (var column in Surfaces)
            foreach (var item in new[] { meat, balaur, fruit })
                Assert.False(Assert.Single(await fixture.Controls(), c => c.Label == Label(language, item, column)).Checked);

        await fixture.Change(Label(language, meat, surface), true);
        var reloaded = new SettingsService().Current;
        Assert.True(MapLayerVisibility.KindVisible(reloaded, "altgard", surface, "Monster Drops", "Meat", "610531001"));
        Assert.False(MapLayerVisibility.KindVisible(reloaded, "altgard", surface, "Monster Drops", "Meat", "610512002"));
        Assert.Contains("Monster Drops/Meat/610512002", MapLayerVisibility.Selection(reloaded, "altgard", surface)!.HiddenKinds);
        foreach (var other in Surfaces.Where(s => s != surface))
            Assert.False(MapLayerVisibility.KindVisible(reloaded, "altgard", other, "Monster Drops", "Meat", "610531001"));
        Assert.False(MapLayerVisibility.KindVisible(reloaded, "another-map", surface, "Monster Drops", "Meat", "610531001"));
        Assert.False(Assert.Single(await fixture.Controls(), c => c.Label == Label(language, type, surface)).Checked);

        await fixture.ReloadMap();
        Assert.True(Assert.Single(await fixture.Controls(), c => c.Label == Label(language, meat, surface)).Checked);
        Assert.False(Assert.Single(await fixture.Controls(), c => c.Label == Label(language, balaur, surface)).Checked);
        await fixture.ChangeNameLanguage(language == "de" ? "en" : "de");
        await fixture.ReloadMap();
        var translatedMeat = language == "de" ? "Fresh Raw Meat" : "Frisches Rohfleisch";
        var translatedBalaur = language == "de" ? "Soft Balaur Meat" : "Zartes Balaurfleisch";
        Assert.True(Assert.Single(await fixture.Controls(), c => c.Label == Label(language, translatedMeat, surface)).Checked);
        Assert.False(Assert.Single(await fixture.Controls(), c => c.Label == Label(language, translatedBalaur, surface)).Checked);
        await fixture.ChangeNameLanguage(language);
        await fixture.Change(Label(language, type, surface), true);
        Assert.True(Assert.Single(await fixture.Controls(), c => c.Label == Label(language, balaur, surface)).Checked);
        await fixture.Change(Label(language, "Monster Drops", surface), true);
        Assert.True(Assert.Single(await fixture.Controls(), c => c.Label == Label(language, fruit, surface)).Checked);
        await fixture.Export(await fixture.Html(), "monster-drops");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MonsterDropEmptyAndOlderPackagesHaveDistinctLocalizedMessages(bool available)
    {
        await using var fixture = new Fixture("en", includeDrops: true, emptyDrops: true, dropsAvailable: available);
        await fixture.Render();
        await fixture.OpenGroup("Monster Drops");
        var html = await fixture.Html();
        Assert.Contains(available ? "No monster drops are confirmed for this map." : "Update the map data to use Monster Drops.", html);
        Assert.DoesNotContain(available ? "Update the map data to use Monster Drops." : "No monster drops are confirmed for this map.", html);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task EveryGroupCategoryAndResourceKindHasThreeLocalizedSurfaceControls(string language)
    {
        await using var fixture = new Fixture(language);
        await fixture.Render();
        var controls = await fixture.Controls();
        Assert.Equal(30, controls.Count); // three groups, five categories and two kinds, on three surfaces
        var names = new[] { "Pets", "Cogni", "Fera", "Resources", language == "de" ? "Edelstein" : "Gem",
            language == "de" ? "Kraut" : "Herb", language == "de" ? "Rubin" : "Ruby",
            language == "de" ? "Diamant" : "Diamond", "Locations", "Kibelisk" };
        foreach (var name in names)
        {
            var labels = Surfaces.Select(surface => Label(language, name, surface)).ToArray();
            foreach (var label in labels)
                Assert.Single(controls, control => control.Label == label);
            Assert.Equal(labels, controls.Where(control => labels.Contains(control.Label, StringComparer.Ordinal)).Select(control => control.Label));
        }
        Assert.True(Assert.Single(controls, control => control.Label == Label(language, "Fera", MapSurface.Minimap)).Checked);
        Assert.False(Assert.Single(controls, control => control.Label == Label(language, "Fera", MapSurface.Interactive)).Checked);
        var html = await fixture.Html();
        Assert.Contains(language == "de" ? "Anzeigen auf" : "Show on", html);
        Assert.Contains("title=\"" + SurfaceLabel(language, MapSurface.Interactive) + "\"", html);
        Assert.Contains("title=\"" + SurfaceLabel(language, MapSurface.Worldmap) + "\"", html);
        await fixture.Export(html);
        foreach (var label in names.SelectMany(name => Surfaces.Select(surface => Label(language, name, surface))))
        {
            await fixture.Change(label, true);
            Assert.True(Assert.Single(await fixture.Controls(), control => control.Label == label).Checked);
            await fixture.Change(label, false);
            Assert.False(Assert.Single(await fixture.Controls(), control => control.Label == label).Checked);
        }
    }

    [Theory]
    [InlineData(MapSurface.Interactive)]
    [InlineData(MapSurface.Minimap)]
    [InlineData(MapSurface.Worldmap)]
    public async Task CubeGroupsControlsAreSeparateOrderedAndPersistForEachSurface(MapSurface surface)
    {
        await using var fixture = new Fixture("en", includeCubes: true);
        await fixture.Render();
        var controls = await fixture.Controls();
        Assert.Equal(39, controls.Count);
        foreach (var column in Surfaces)
        {
            var cube = controls.FindIndex(control => control.Label == Label("en", "Hidden Cube", column));
            var groups = controls.FindIndex(control => control.Label == Label("en", "Cube Groups", column));
            Assert.True(cube >= 0);
            Assert.Equal(cube + 3, groups); // immediately following row, with the same three surface columns
        }
        var html = await fixture.Html();
        Assert.Contains("13 Marker", html); // two groups never count as two additional map markers
        Assert.Contains("Collectibles</span><span class=\"count\">5</span>", html);
        await fixture.Export(html, "cube-groups");
        await fixture.Change(Label("en", "Cube Groups", surface), true);
        Assert.True(Category(fixture.Settings.Current, surface, "Collectibles", "Cube Groups"));
        Assert.False(Category(fixture.Settings.Current, surface, "Collectibles", "Hidden Cube"));
        foreach (var other in Surfaces.Where(other => other != surface))
            Assert.False(Category(fixture.Settings.Current, other, "Collectibles", "Cube Groups"));
        await fixture.Change(Label("en", "Hidden Cube", surface), true);
        Assert.True(Category(fixture.Settings.Current, surface, "Collectibles", "Hidden Cube"));
        await fixture.Change(Label("en", "Hidden Cube", surface), false);
        Assert.True(Category(fixture.Settings.Current, surface, "Collectibles", "Cube Groups"));
        var reloaded = new SettingsService().Current;
        Assert.True(Category(reloaded, surface, "Collectibles", "Cube Groups"));
        Assert.False(Category(reloaded, surface, "Collectibles", "Hidden Cube"));
        foreach (var other in Surfaces.Where(other => other != surface))
        {
            Assert.False(Category(reloaded, other, "Collectibles", "Cube Groups"));
            Assert.False(Category(reloaded, other, "Collectibles", "Hidden Cube"));
        }
        await fixture.Change(Label("en", "Hidden Cube", surface), true);
        await fixture.Change(Label("en", "Cube Groups", surface), false);
        reloaded = new SettingsService().Current;
        Assert.True(Category(reloaded, surface, "Collectibles", "Hidden Cube"));
        Assert.False(Category(reloaded, surface, "Collectibles", "Cube Groups"));
    }

    [Theory]
    [InlineData("group")]
    [InlineData("category")]
    [InlineData("kind")]
    public async Task FirstInteractiveEditFreezesBothLegacyNativeViewsAndMinimapKindEditSurvivesReload(string firstEdit)
    {
        await using var fixture = new Fixture("en");
        await fixture.Render();
        var settings = fixture.Settings;
        Assert.Empty(settings.Current.MapMinimapLayers);
        Assert.Empty(settings.Current.MapWorldmapLayers);
        var initialNative = NativeSignature(settings.Current, MapSurface.Minimap);
        Assert.Equal(initialNative, NativeSignature(settings.Current, MapSurface.Worldmap));

        var name = firstEdit switch { "group" => "Resources", "category" => "Gem", _ => "Diamond" };
        await fixture.Change(Label("en", name, MapSurface.Interactive), false);

        Assert.NotNull(MapLayerVisibility.Selection(settings.Current, "altgard", MapSurface.Minimap));
        Assert.NotNull(MapLayerVisibility.Selection(settings.Current, "altgard", MapSurface.Worldmap));
        Assert.Equal(initialNative, NativeSignature(settings.Current, MapSurface.Minimap));
        Assert.Equal(initialNative, NativeSignature(settings.Current, MapSurface.Worldmap));
        Assert.False(Kind(settings.Current, MapSurface.Interactive, "Diamond"));
        var interactive = InteractiveSignature(settings.Current);

        // Ruby was hidden by the old shared preference. Only the minimap is changed by this callback.
        await fixture.Change(Label("en", "Ruby", MapSurface.Minimap), true);
        Assert.True(Kind(settings.Current, MapSurface.Minimap, "Ruby"));
        Assert.False(Kind(settings.Current, MapSurface.Worldmap, "Ruby"));
        Assert.False(Kind(settings.Current, MapSurface.Interactive, "Ruby"));
        Assert.Equal(initialNative, NativeSignature(settings.Current, MapSurface.Worldmap));
        Assert.Equal(interactive, InteractiveSignature(settings.Current));
        var minimap = NativeSignature(settings.Current, MapSurface.Minimap);
        var controls = await fixture.Controls();
        Assert.True(Assert.Single(controls, control => control.Label == Label("en", "Ruby", MapSurface.Minimap)).Checked);
        Assert.False(Assert.Single(controls, control => control.Label == Label("en", "Ruby", MapSurface.Worldmap)).Checked);
        Assert.False(Assert.Single(controls, control => control.Label == Label("en", "Ruby", MapSurface.Interactive)).Checked);

        var reloaded = new SettingsService().Current;
        Assert.Equal(minimap, NativeSignature(reloaded, MapSurface.Minimap));
        Assert.Equal(initialNative, NativeSignature(reloaded, MapSurface.Worldmap));
        Assert.Equal(interactive, InteractiveSignature(reloaded));
        Assert.Null(MapLayerVisibility.Selection(reloaded, "another-map", MapSurface.Minimap));
        Assert.Null(MapLayerVisibility.Selection(reloaded, "another-map", MapSurface.Worldmap));
    }

    [Theory]
    [InlineData(MapSurface.Minimap)]
    [InlineData(MapSurface.Worldmap)]
    public async Task NativeGroupAndCategoryCallbacksAffectOnlyTheirChosenSurface(MapSurface surface)
    {
        await using var fixture = new Fixture("en");
        await fixture.Render();
        var other = surface == MapSurface.Minimap ? MapSurface.Worldmap : MapSurface.Minimap;
        var initialOther = NativeSignature(fixture.Settings.Current, other);
        var initialInteractive = InteractiveSignature(fixture.Settings.Current);

        await fixture.Change(Label("en", "Resources", surface), false);
        Assert.False(Category(fixture.Settings.Current, surface, "Resources", "Gem"));
        Assert.False(Category(fixture.Settings.Current, surface, "Resources", "Herb"));
        await fixture.Change(Label("en", "Herb", surface), true);
        Assert.True(Category(fixture.Settings.Current, surface, "Resources", "Herb"));
        Assert.False(Category(fixture.Settings.Current, surface, "Resources", "Gem"));
        Assert.Equal(initialOther, NativeSignature(fixture.Settings.Current, other));
        Assert.Equal(initialInteractive, InteractiveSignature(fixture.Settings.Current));
        var reloaded = new SettingsService().Current;
        Assert.True(Category(reloaded, surface, "Resources", "Herb"));
        Assert.False(Category(reloaded, surface, "Resources", "Gem"));
        Assert.Equal(initialOther, NativeSignature(reloaded, other));
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task VisiblePetLevelChoicesInvertSavedHideFlagsWithoutChangingOtherFilters(string language)
    {
        await using var fixture = new Fixture(language);
        fixture.Settings.Update(settings =>
        {
            settings.HideLevel1 = true;
            settings.HideLevel2 = false;
            settings.HideLevel3 = true;
            settings.ExclusivePetsOnly = true;
        });
        await fixture.Render();
        var settings = fixture.Settings;
        var minimap = NativeSignature(settings.Current, MapSurface.Minimap);
        var worldmap = NativeSignature(settings.Current, MapSurface.Worldmap);
        var interactive = InteractiveSignature(settings.Current);
        var controls = await fixture.Controls("pet-level-option");
        Assert.Equal(3, controls.Count);
        Assert.False(Assert.Single(controls, control => control.Label == PetLevelLabel(language, 1)).Checked);
        Assert.True(Assert.Single(controls, control => control.Label == PetLevelLabel(language, 2)).Checked);
        Assert.False(Assert.Single(controls, control => control.Label == PetLevelLabel(language, 3)).Checked);
        Assert.Equal(30, (await fixture.Controls()).Count); // the three map-surface columns stay independent
        Assert.False(settings.Current.HidesLevel(0));
        await fixture.Export(await fixture.Html(), "levels-mixed");

        for (var level = 1; level <= 3; level++)
        {
            var otherLevels = Enumerable.Range(1, 3).Where(other => other != level)
                .ToDictionary(other => other, other => settings.Current.HidesLevel(other));
            foreach (var visible in new[] { true, false })
            {
                await fixture.Change(PetLevelLabel(language, level), visible, "pet-level-option");
                var reloaded = new SettingsService().Current;
                Assert.Equal(!visible, settings.Current.HidesLevel(level));
                Assert.Equal(!visible, reloaded.HidesLevel(level));
                Assert.Equal(visible, Assert.Single(await fixture.Controls("pet-level-option"),
                    control => control.Label == PetLevelLabel(language, level)).Checked);
                foreach (var (other, hidden) in otherLevels)
                {
                    Assert.Equal(hidden, settings.Current.HidesLevel(other));
                    Assert.Equal(hidden, reloaded.HidesLevel(other));
                }
                Assert.False(settings.Current.HidesLevel(0));
                Assert.False(reloaded.HidesLevel(0));
                Assert.True(settings.Current.ExclusivePetsOnly);
                Assert.True(reloaded.ExclusivePetsOnly);
                Assert.Equal(minimap, NativeSignature(settings.Current, MapSurface.Minimap));
                Assert.Equal(worldmap, NativeSignature(settings.Current, MapSurface.Worldmap));
                Assert.Equal(interactive, InteractiveSignature(settings.Current));
                Assert.Equal(minimap, NativeSignature(reloaded, MapSurface.Minimap));
                Assert.Equal(worldmap, NativeSignature(reloaded, MapSurface.Worldmap));
                Assert.Equal(interactive, InteractiveSignature(reloaded));
            }
        }
        Assert.All(await fixture.Controls("pet-level-option"), control => Assert.False(control.Checked));
        await fixture.Export(await fixture.Html(), "levels-none");
        for (var level = 1; level <= 3; level++)
            await fixture.Change(PetLevelLabel(language, level), true, "pet-level-option");
        Assert.All(await fixture.Controls("pet-level-option"), control => Assert.True(control.Checked));
        var allShownReloaded = new SettingsService().Current;
        Assert.All(Enumerable.Range(0, 4), level => Assert.False(allShownReloaded.HidesLevel(level)));
        Assert.True(allShownReloaded.ExclusivePetsOnly);
        await fixture.Export(await fixture.Html(), "levels-all");
    }

    private static readonly MapSurface[] Surfaces = [MapSurface.Minimap, MapSurface.Interactive, MapSurface.Worldmap];
    private static string SurfaceLabel(string language, MapSurface surface) => surface switch
    {
        MapSurface.Minimap => "Minimap",
        MapSurface.Worldmap => language == "de" ? "Worldmap" : "World map",
        _ => language == "de" ? "Interaktive Karte" : "Interactive map",
    };
    private static string Label(string language, string name, MapSurface surface) => language == "de"
        ? $"{name} auf {SurfaceLabel(language, surface)} anzeigen" : $"Show {name} on {SurfaceLabel(language, surface)}";
    private static string PetLevelLabel(string language, int level) => language == "de"
        ? level == 3 ? "Stufe 3 (MAX) anzeigen" : $"Stufe {level} anzeigen"
        : level == 3 ? "Show level 3 (MAX) pets" : $"Show level {level} pets";
    private static bool Category(AppSettings settings, MapSurface surface, string group, string category) =>
        MapLayerVisibility.CategoryVisible(settings, "altgard", surface, group, category);
    private static bool Kind(AppSettings settings, MapSurface surface, string kind) =>
        MapLayerVisibility.KindVisible(settings, "altgard", surface, "Resources", "Gem", kind);
    private static string NativeSignature(AppSettings settings, MapSurface surface) => string.Join("|",
        new[] { Category(settings, surface, "Pets", "Cogni"), Category(settings, surface, "Pets", "Fera"),
            Category(settings, surface, "Resources", "Gem"), Category(settings, surface, "Resources", "Herb"),
            Category(settings, surface, "Locations", "Kibelisk"), Kind(settings, surface, "Ruby"), Kind(settings, surface, "Diamond") });
    private static string InteractiveSignature(AppSettings settings) => string.Join("|", settings.MapCategories["altgard"].Order(StringComparer.Ordinal))
        + ";" + string.Join("|", settings.MapHiddenKinds["altgard"].Order(StringComparer.Ordinal));

    private sealed record Checkbox(string Label, bool Checked);

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "soulcrest-map-legend-" + Guid.NewGuid().ToString("N"));
        private readonly string? _previousMapData = Environment.GetEnvironmentVariable("SOULCREST_MAPDATA");
        private readonly string _previousLanguage = UiText.Language;
        private readonly Dictionary<string, byte[]?> _backups = [];
        private readonly ServiceProvider _provider;
        private readonly ViewRenderer _renderer;
        private RenderedView _view = null!;
        private readonly string _language;
        public SettingsService Settings { get; }

        public Fixture(string language, bool includeCubes = false, bool includeDrops = false, bool emptyDrops = false, bool dropsAvailable = true, string? mapJson = null)
        {
            _language = language;
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, "manifest.json"), """{"maps":[{"id":"altgard","label":"Altgard","group":"Asmodian"},{"id":"verteron","label":"Verteron","group":"Elyos"}]}""");
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _folder);
            foreach (var path in new[] { AppPaths.SettingsFile, AppPaths.TargetsFile, AppPaths.RoutesFile, AppPaths.LegacyRoutesFile,
                Path.Combine(AppPaths.DataDirectory, "routes.seeded.json"), Path.Combine(AppPaths.DataDirectory, "leveling-progress.json") })
            {
                _backups.Add(path, File.Exists(path) ? File.ReadAllBytes(path) : null);
                File.Delete(path);
            }
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<SettingsService>();
            services.AddSingleton<GameCaptureService>();
            services.AddSingleton<ProgressService>();
            services.AddSingleton<NetworkLootService>();
            services.AddSingleton<TrackerService>();
            services.AddSingleton<MapTrackingService>();
            services.AddSingleton<MapTargetsService>();
            services.AddSingleton<BossRushService>();
            services.AddSingleton(_ => new AlertsService(Path.Combine(_folder, "alerts.json"), runTimer: false));
            services.AddSingleton(new ExplorationService(Path.Combine(_folder, "exploration.json"), []));
            services.AddSingleton<UiState>();
            services.AddSingleton<UpdateService>();
            services.AddSingleton<IJSRuntime>(new LegendJs(includeCubes, includeDrops, emptyDrops, dropsAvailable, mapJson));
            _provider = services.BuildServiceProvider();
            Settings = _provider.GetRequiredService<SettingsService>();
            Settings.Update(settings =>
            {
                settings.UiLanguage = settings.NameLanguage = language;
                settings.LastMap = "altgard";
                settings.ShowPetsInGame = settings.ShowResourcesInGame = true;
                settings.MapCategories = new() { ["altgard"] = ["Pets/Cogni", "Resources/Gem"] };
                settings.MapHiddenKinds = new() { ["altgard"] = ["Resources/Gem/Ruby"] };
                settings.MapMinimapLayers = [];
                settings.MapWorldmapLayers = [];
            });
            _renderer = new ViewRenderer(_provider, _provider.GetRequiredService<ILoggerFactory>(), afterRender: true);
        }

        public async Task Render()
        {
            _view = await _renderer.RenderAsync<MapView>();
            foreach (var group in new[] { "Resources", "Collectibles" })
                if ((await Html()).Contains("<span class=\"name\">" + group + "</span>", StringComparison.Ordinal)) await OpenGroup(group);
        }

        public Task ChangeNameLanguage(string language) => _view.Run(() => Settings.Update(settings => settings.NameLanguage = language));
        public Task CollapseRight() => _view.Click(".side-toggle.right");
        public Task OpenGroup(string group) => _view.ToggleLegendGroup(group);

        /// <summary>Leaves the map and returns, which loads its legend and the saved choices again.</summary>
        public async Task ReloadMap()
        {
            await _view.ChooseMap("verteron");
            await _view.ChooseMap("altgard");
        }

        public async Task<List<Checkbox>> Controls(string labelClass = "legend-choice") => Regex.Matches(await Html(),
                "<label class=\"(?<class>[^\"]*)\"[^>]*><input type=\"checkbox\" aria-label=\"(?<label>[^\"]*)\"(?<rest>[^>]*)>")
            .Where(match => match.Groups["class"].Value.Split(' ').Contains(labelClass))
            .Select(match => new Checkbox(match.Groups["label"].Value, match.Groups["rest"].Value.Contains("checked", StringComparison.Ordinal))).ToList();

        public Task Change(string label, bool value, string labelClass = "legend-choice") =>
            _view.Change("." + labelClass + " input[aria-label='" + label + "']", value);

        public Task<string> Html() => _view.Html();

        public async Task Export(string html, string? suffix = null)
        {
            var output = Environment.GetEnvironmentVariable("SOULCREST_MAP_LEGEND_PREVIEW");
            if (string.IsNullOrWhiteSpace(output)) return;
            Directory.CreateDirectory(output);
            await File.WriteAllTextAsync(Path.Combine(output, $"map-legend-{_language}{(suffix is null ? "" : "-" + suffix)}.html"), "<!doctype html><html lang=\"" + _language
                + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
                + "<link rel=\"stylesheet\" href=\"/css/app.css\"><link rel=\"stylesheet\" href=\"/css/map-legend.css\">"
                + "<style>html,body{height:100%;margin:0}.mapview{height:100vh}"
                + "#map{background:linear-gradient(135deg,#1b302c,#253c32)}</style></head><body>" + html + "</body></html>");
        }

        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync();
            await _provider.DisposeAsync();
            foreach (var (path, bytes) in _backups)
            {
                if (bytes is null) File.Delete(path); else File.WriteAllBytes(path, bytes);
            }
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _previousMapData);
            UiText.Language = _previousLanguage;
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class LegendJs(bool includeCubes, bool includeDrops, bool emptyDrops, bool dropsAvailable, string? mapJson) : IJSRuntime
    {
        private const string Map = """
            {"groups":[
              {"name":"Pets","categories":[
                {"index":0,"name":"Cogni","count":2,"hidden":false,"color":"#f97316"},
                {"index":1,"name":"Fera","count":1,"hidden":false,"color":"#eab308"}]},
              {"name":"Resources","categories":[
                {"index":2,"name":"Gem","de":"Edelstein","count":3,"hidden":false,"color":"#60a5fa","kinds":[
                  {"name":"Ruby","de":"Rubin","count":1},{"name":"Diamond","de":"Diamant","count":2}]},
                {"index":3,"name":"Herb","de":"Kraut","count":1,"hidden":true,"color":"#4ade80"}]},
              {"name":"Locations","categories":[
                {"index":4,"name":"Kibelisk","count":1,"hidden":true,"color":"#a78bfa"}]}],"regions":1,"markers":8}
            """;
        private static readonly string CubeMap = Map.Replace("],\"regions\":1,\"markers\":8}",
            ", {\"name\":\"Collectibles\",\"categories\":["
            + "{\"index\":5,\"name\":\"Hidden Cube\",\"count\":5,\"hidden\":true,\"color\":\"#c084fc\"},"
            + "{\"index\":6,\"name\":\"Cube Groups\",\"de\":\"Cube Groups\",\"count\":2,\"hidden\":true,\"color\":\"#c084fc\"}]}],\"regions\":1,\"markers\":13}", StringComparison.Ordinal);
        private static readonly string Drops = """
            {"name":"Monster Drops","count":2,"categories":[
              {"index":7,"name":"Meat","de":"Fleisch","count":2,"hidden":true,"color":"#f59e0b","icon":"/mapdata/icons/gamingtools/ui/resource/texture/item/etc/icon_item_craft_drop_meat_a_001.png","kinds":[
                {"key":"610531001","name":"Fresh Raw Meat","de":"Frisches Rohfleisch","icon":"/mapdata/icons/gamingtools/ui/resource/texture/item/etc/icon_item_craft_drop_meat_a_001.png","count":2},
                {"key":"610512002","name":"Soft Balaur Meat","de":"Zartes Balaurfleisch","icon":"/mapdata/icons/gamingtools/ui/resource/texture/item/etc/icon_item_craft_drop_meat_a_002.png","count":1}]},
              {"index":8,"name":"Fruit","de":"Früchte","count":1,"hidden":true,"color":"#f59e0b","kinds":[
                {"key":"610531002","name":"Fresh Fruit","de":"Frische Frucht","count":1}]}]}
            """;
        private string Response()
        {
            if (mapJson is not null) return mapJson;
            var map = includeCubes ? CubeMap : Map;
            if (!includeDrops) return map;
            var root = System.Text.Json.Nodes.JsonNode.Parse(map)!;
            root["groups"]!.AsArray().Add(System.Text.Json.Nodes.JsonNode.Parse(emptyDrops ? "{\"name\":\"Monster Drops\",\"count\":0,\"categories\":[]}" : Drops));
            root["monsterDropsAvailable"] = dropsAvailable;
            return root.ToJsonString();
        }
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => typeof(TValue) == typeof(string)
            ? ValueTask.FromResult((TValue)(object)(identifier == "soulcrestMap.show" ? Response() : "[]"))
            : ValueTask.FromResult(default(TValue)!);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }
}
