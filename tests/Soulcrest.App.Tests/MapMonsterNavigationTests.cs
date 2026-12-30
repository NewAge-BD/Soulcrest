using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Soulcrest.App.Capture;
using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Pets;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class MapMonsterNavigationTests
{
    [Theory]
    [InlineData(false, "altgard")]
    [InlineData(true, "verteron")]
    public async Task ChoosingOneLocalizedResultFocusesAllItsNamesAndPrefersFreshPlayerMapWithoutChangingFilters(bool trackingEnabled, string expectedMap)
    {
        await using var fixture = new Fixture();
        await fixture.Render();
        var tracking = fixture.Provider.GetRequiredService<MapTrackingService>();
        tracking.Observe("verteron", running: trackingEnabled);
        var filters = fixture.FilterSignature();
        var progressBefore = File.ReadAllBytes(fixture.ProgressPath);
        fixture.Js.Calls.Clear();
        await fixture.View.Input(".side-top .search", "Zwilling");
        var html = await fixture.Html();
        Assert.Contains("Zwillingsmonster", html);
        Assert.DoesNotContain("Twin East", html);
        await fixture.View.Click(".searchresults button", "Zwillingsmonster · Monster");

        var focus = Assert.Single(fixture.Js.Calls, call => call.Name == "soulcrestMap.focusMonster");
        Assert.Equal(new[] { "Twin East", "Twin West" }, Assert.IsAssignableFrom<IEnumerable<string>>(Assert.Single(focus.Arguments)));
        var showIndex = fixture.Js.Calls.FindIndex(call => call.Name == "soulcrestMap.show");
        var focusIndex = fixture.Js.Calls.FindIndex(call => call.Name == "soulcrestMap.focusMonster");
        if (trackingEnabled)
        {
            Assert.True(showIndex >= 0 && focusIndex > showIndex);
            Assert.Equal(expectedMap, fixture.Js.Calls[showIndex].Arguments[0]);
        }
        else Assert.Equal(-1, showIndex);
        Assert.Equal(expectedMap, fixture.Settings.Current.LastMap);
        Assert.Equal(filters, fixture.FilterSignature());
        Assert.Equal(progressBefore, File.ReadAllBytes(fixture.ProgressPath));
        Assert.Equal(trackingEnabled, tracking.Running);
        Assert.True(tracking.Found);
        Assert.Equal("verteron", tracking.Position!.MapId);
        Assert.Equal(0, fixture.Provider.GetRequiredService<GameCaptureService>().Diagnostics.Grabs);
        Assert.DoesNotContain(fixture.Js.Calls, call => call.Name is "soulcrestMap.flyToMarker" or "soulcrestMap.flyToTarget");
        html = await fixture.Html();
        Assert.Contains("data-monster-search=\"Twin East\"", html);
        // Regression: MapId="_mapId" passed the literal text, so no farm-map button was ever marked as active.
        Assert.Equal(expectedMap == "altgard" ? "Altgard" : "Verteron", Assert.Single(PressedMapButtons(html)));
        Assert.DoesNotContain("class=\"searchresults\"", html);
        await fixture.Export(html, "selected-" + expectedMap);
        var view = await fixture.View.Component<MapView>();
        await fixture.View.Run(() =>
        {
            view.OnNameFocused("Stale NPC callback", 999);
            view.OnPetFocused("fixture-pet", 999, 999);
        });
        Assert.Equal(html, await fixture.Html()); // late marker callbacks cannot replace the selected monster card

        fixture.Js.Calls.Clear();
        await fixture.View.Click(".monster-search-maps button", "Abyss");
        showIndex = fixture.Js.Calls.FindIndex(call => call.Name == "soulcrestMap.show");
        var petIndex = fixture.Js.Calls.FindIndex(call => call.Name == "soulcrestMap.focusPet");
        Assert.True(showIndex >= 0 && petIndex > showIndex);
        Assert.Equal("abyss", fixture.Js.Calls[showIndex].Arguments[0]);
        Assert.Equal(new[] { "fixture-pet", "fixture-legacy" }, Assert.IsAssignableFrom<IEnumerable<string>>(fixture.Js.Calls[petIndex].Arguments[0]));
        Assert.Equal(true, fixture.Js.Calls[petIndex].Arguments[1]);
        Assert.Equal("abyss", fixture.Settings.Current.LastMap);
        Assert.Equal(filters, fixture.FilterSignature());
        Assert.Equal(progressBefore, File.ReadAllBytes(fixture.ProgressPath));
        Assert.Equal(trackingEnabled, tracking.Running);
        html = await fixture.Html();
        Assert.Contains("data-monster-search=\"Twin East\"", html);
        Assert.Contains("2 Pet-Spawns · 3 Quellmonster auf Abyss", html);
        Assert.Equal("Abyss", Assert.Single(PressedMapButtons(html)));
        await fixture.Export(html, "variant-abyss");
        Assert.Contains("<option value=\"unrelated\"", html); // selectable in general, but without this monster
        Assert.DoesNotContain("Unrelated", Regex.Match(html, "<div class=\"monster-search-maps\".*?</div>", RegexOptions.Singleline).Value);
    }

    [Fact]
    public async Task SameNamedNpcKeepsItsOwnResultWhileAnExplicitAliasPetDuplicateIsRemoved()
    {
        await using var fixture = new Fixture();
        await fixture.Render();
        fixture.Js.SearchResponse = """[{"I":0,"Name":"Zwillingsmonster","Cat":"Normal","Monster":true},{"I":42,"Name":"Zwillingsmonster","Cat":"Quest NPC","Group":"NPCs"},{"I":43,"Name":"Zwillingsmonster","Cat":"Fera","Group":"Pets","PetId":"fixture-legacy"}]""";
        await fixture.View.Input(".side-top .search", "Zwilling");
        fixture.Js.Calls.Clear();
        Assert.Equal(2, Regex.Matches(Regex.Match(await fixture.Html(), "<div class=\"searchresults\">.*?</div>", RegexOptions.Singleline).Value, "<button").Count);
        await fixture.View.Click(".searchresults button", "Zwillingsmonster · Quest NPC");
        var fly = Assert.Single(fixture.Js.Calls, call => call.Name == "soulcrestMap.flyToMarker");
        Assert.Equal(42, Assert.Single(fly.Arguments));
        Assert.DoesNotContain(fixture.Js.Calls, call => call.Name is "soulcrestMap.focusMonster" or "soulcrestMap.focusPet");
        Assert.DoesNotContain("data-monster-search", await fixture.Html());
    }

    private static string[] PressedMapButtons(string html)
    {
        var maps = Regex.Match(html, "<div class=\"monster-search-maps\".*?</div>", RegexOptions.Singleline);
        Assert.True(maps.Success, "The monster card must render its farm-map buttons.");
        var buttons = Regex.Matches(maps.Value, "<button[^>]*>([^<]*)</button>").ToArray();
        Assert.True(buttons.Length >= 2, "The fixture must offer several farm maps to distinguish the active one.");
        return buttons.Where(button => button.Value.Contains("aria-pressed=\"true\"") && button.Value.Contains("class=\"is-active\""))
            .Select(button => button.Groups[1].Value).ToArray();
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "soulcrest-monster-navigation-" + Guid.NewGuid().ToString("N"));
        private readonly string? _previousMapData = Environment.GetEnvironmentVariable("SOULCREST_MAPDATA");
        private readonly string _previousLanguage = UiText.Language;
        private readonly Dictionary<string, byte[]?> _backups = [];
        private readonly ViewRenderer _renderer;
        public string ProgressPath => Path.Combine(_folder, "progress.json");
        public ServiceProvider Provider { get; }
        public RenderedView View { get; private set; } = null!;
        public RecordingJs Js { get; } = new();
        public SettingsService Settings => Provider.GetRequiredService<SettingsService>();

        public Fixture()
        {
            Assert.StartsWith(Path.GetTempPath(), AppPaths.DataDirectory, StringComparison.OrdinalIgnoreCase);
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, "manifest.json"), """{"maps":[{"id":"altgard","label":"Altgard","group":"Asmodian"},{"id":"verteron","label":"Verteron","group":"Elyos"},{"id":"abyss","label":"Abyss","group":"Abyss"},{"id":"unrelated","label":"Unrelated","group":"Abyss"}]}""");
            WriteMap("altgard", "Twin East");
            WriteMap("verteron", "Twin West");
            WriteMap("abyss", "Other Variant");
            WriteMap("unrelated", "Unrelated Beast");
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _folder);
            foreach (var path in new[] { AppPaths.SettingsFile, AppPaths.TargetsFile, AppPaths.RoutesFile, AppPaths.LegacyRoutesFile,
                Path.Combine(AppPaths.DataDirectory, "routes.seeded.json"), Path.Combine(AppPaths.DataDirectory, "leveling-progress.json") })
            {
                _backups.Add(path, File.Exists(path) ? File.ReadAllBytes(path) : null);
                File.Delete(path);
            }
            File.WriteAllText(ProgressPath, """{"SchemaVersion":3,"pets":{}}""");
            var catalog = new PetCatalog([new PetDefinition { Id = "fixture-pet", En = "Fixture Pet", De = "Beispiel-Pet", Genus = "fera",
                Monsters = new() { ["altgard"] = 1, ["verteron"] = 1, ["abyss"] = 1 } }],
                new Dictionary<string, string> { ["fixture-legacy"] = "fixture-pet" });
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<SettingsService>();
            services.AddSingleton<GameCaptureService>();
            services.AddSingleton(new ProgressService(ProgressPath, catalog));
            services.AddSingleton<NetworkLootService>();
            services.AddSingleton<TrackerService>();
            services.AddSingleton<MapTrackingService>();
            services.AddSingleton<MapTargetsService>();
            services.AddSingleton(_ => new AlertsService(Path.Combine(_folder, "alerts.json"), runTimer: false));
            services.AddSingleton(new ExplorationService(Path.Combine(_folder, "exploration.json"), []));
            services.AddSingleton<UiState>();
            services.AddSingleton<UpdateService>();
            services.AddSingleton<IJSRuntime>(Js);
            Provider = services.BuildServiceProvider();
            Settings.Update(settings =>
            {
                settings.LootTrackingEnabled = false; // Synthetic image navigation has no live network source.
                settings.UiLanguage = settings.NameLanguage = UiText.Language = "de";
                settings.LastMap = "altgard";
                settings.FollowPlayer = false;
                settings.ProgressionEnabled = false;
                settings.HideLevel1 = true;
                settings.HideLevel2 = false;
                settings.HideLevel3 = true;
                settings.ExclusivePetsOnly = true;
                settings.MapCategories = new() { ["altgard"] = ["Pets/Fera"], ["verteron"] = ["Monsters/Normal"] };
                settings.MapHiddenKinds = new() { ["altgard"] = ["Resources/Gem/Ruby"] };
                settings.MapMinimapLayers = new() { ["altgard"] = new(["Pets/Fera"], []) };
                settings.MapWorldmapLayers = new() { ["altgard"] = new([], ["Resources/Gem/Ruby"]) };
            });
            _renderer = new ViewRenderer(Provider, Provider.GetRequiredService<ILoggerFactory>(), afterRender: true);
        }

        private void WriteMap(string map, string name)
        {
            var folder = Path.Combine(_folder, map);
            Directory.CreateDirectory(folder);
            var data = JsonSerializer.Serialize(new { categories = new[] { new { group = "Monsters", name = "Normal", icon = 0 } },
                icons = new[] { "icons/fixture.png" }, markers = new object?[][] { [0, 100, 200, name, name switch { "Other Variant" => "Andere Variante", "Unrelated Beast" => "Fremdes Biest", _ => "Zwillingsmonster" }, 0,
                    map switch { "abyss" => "fixture-legacy", "unrelated" => null, _ => "fixture-pet" }] } });
            File.WriteAllText(Path.Combine(folder, "data.js"), "window.SoulcrestMaps[\"" + map + "\"] = " + data + ";");
        }

        public string FilterSignature() => JsonSerializer.Serialize(new { Settings.Current.FollowPlayer, Settings.Current.ProgressionEnabled,
            Settings.Current.HideLevel1, Settings.Current.HideLevel2, Settings.Current.HideLevel3, Settings.Current.ExclusivePetsOnly,
            Settings.Current.MapCategories, Settings.Current.MapHiddenKinds, Settings.Current.MapMinimapLayers, Settings.Current.MapWorldmapLayers });

        public async Task Render() => View = await _renderer.RenderAsync<MapView>();
        public Task<string> Html() => View.Html();
        public async Task Export(string html, string suffix)
        {
            var output = Environment.GetEnvironmentVariable("SOULCREST_MONSTER_PREVIEW");
            if (string.IsNullOrWhiteSpace(output)) return;
            Directory.CreateDirectory(output);
            await File.WriteAllTextAsync(Path.Combine(output, "monster-map-de-" + suffix + ".html"), "<!doctype html><html lang=\"de\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><link rel=\"stylesheet\" href=\"/css/app.css\"><link rel=\"stylesheet\" href=\"/css/map-legend.css\"><link rel=\"stylesheet\" href=\"/css/monster-search.css\"><style>html,body{height:100%;margin:0}.mapview{height:100vh}#map{background:linear-gradient(135deg,#1b302c,#253c32)}</style></head><body>" + html + "</body></html>");
        }
        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync();
            await Provider.DisposeAsync();
            foreach (var (path, bytes) in _backups) { if (bytes is null) File.Delete(path); else File.WriteAllBytes(path, bytes); }
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _previousMapData);
            UiText.Language = _previousLanguage;
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class RecordingJs : IJSRuntime
    {
        public List<(string Name, object?[] Arguments)> Calls { get; } = [];
        public string SearchResponse { get; set; } = """[{"I":0,"Name":"Zwillingsmonster","Cat":"Normal","Monster":true}]""";
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add((identifier, args ?? []));
            if (typeof(TValue) == typeof(string))
            {
                var value = identifier switch { "soulcrestMap.show" => """{"groups":[],"regions":0,"markers":3}""",
                    "soulcrestMap.search" => SearchResponse, "soulcrestMap.focusPet" => """{"pets":2,"monsters":3}""", _ => "[]" };
                return ValueTask.FromResult((TValue)(object)value);
            }
            if (typeof(TValue) == typeof(int) && identifier == "soulcrestMap.focusMonster") return ValueTask.FromResult((TValue)(object)2);
            return ValueTask.FromResult(default(TValue)!);
        }
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }
}
