using System.Reflection;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class OverlaySuppressionTests : IDisposable
{
    private readonly Dictionary<string, byte[]?> _originalFiles = [];
    private readonly HashSet<string> _originalDefects;
    private readonly string _originalLanguage = UiText.Language;

    public OverlaySuppressionTests()
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        _originalDefects = Directory.GetFiles(AppPaths.DataDirectory, "settings.json.defekt-*").ToHashSet();
        foreach (var path in new[]
        {
            AppPaths.SettingsFile, AppPaths.RoutesFile, AppPaths.TargetsFile,
            Path.Combine(AppPaths.DataDirectory, "exploration.json"),
            Path.Combine(AppPaths.DataDirectory, "leveling-progress.json")
        })
        {
            _originalFiles.Add(path, File.Exists(path) ? File.ReadAllBytes(path) : null);
            File.Delete(path);
        }
        JsonFile.Save(AppPaths.SettingsFile, new AppSettings
        {
            OverlayEnabled = true,
            OverlayX = 100,
            OverlayY = 100,
            LevelingOverlayEnabled = true,
            LevelingOverlayX = 500,
            LevelingOverlayY = 100,
            CheckUpdatesOnStart = false,
            BossRushEnabled = true,
            BossOverlayEnabled = true,
            LootTrackingEnabled = false
        });
        RouteFile.Save(AppPaths.RoutesFile, new[]
        {
            new SavedRoute("first", "First route",
                [new RouteStop("altgard", 100, 200, "Quest one", "NPCs", null),
                    new RouteStop("altgard", 200, 300, "Quest two", "NPCs", null)],
                Category: LevelingRouteStyle.Category),
            new SavedRoute("second", "Second route",
                [new RouteStop("altgard", 300, 400, "Quest three", "NPCs", null)],
                Category: LevelingRouteStyle.Category)
        });
    }

    public void Dispose()
    {
        foreach (var (path, contents) in _originalFiles)
        {
            if (contents is null) File.Delete(path);
            else File.WriteAllBytes(path, contents);
        }
        foreach (var path in Directory.GetFiles(AppPaths.DataDirectory, "settings.json.defekt-*"))
            if (!_originalDefects.Contains(path)) File.Delete(path);
        UiText.Language = _originalLanguage;
    }

    [Fact]
    public Task HostHidesOnlyLootAndLevelingForMapOrInstanceAndTogglesSavedPreference() => RunSta(() =>
    {
        using var host = new MainForm();
        var map = host.Services.GetRequiredService<MapTrackingService>();
        var targets = host.Services.GetRequiredService<MapTargetsService>();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var pet = Panel<PetOverlayForm>(host, "loot");
        SeedSoulNotification(host, pet);
        var leveling = Panel<LevelingOverlayForm>(host, "leveling");
        var boss = Panel<BossOverlayForm>(host, "boss");
        targets.StartRoute("first");
        pet.Show();
        boss.Show();
        _ = leveling.Handle;
        leveling.RefreshPanel();
        map.Running = true;
        map.Found = true;
        map._worldMapOpen = true;
        host.UpdateOverlayState();
        Assert.False(pet.Visible);
        Assert.False(leveling.Visible);
        Assert.True(boss.Visible);
        Assert.True(settings.Current.OverlayEnabled);
        host.ToggleOverlay();
        Assert.False(settings.Current.OverlayEnabled);
        map._worldMapOpen = false;
        host.UpdateOverlayState();
        Assert.False(pet.Visible);
        Assert.True(leveling.Visible);
        host.ToggleOverlay();
        Assert.True(pet.Visible);
        map.UpdateInstanceContext(false, false, TimeSpan.FromSeconds(30), null);
        host.UpdateOverlayState();
        Assert.False(pet.Visible);
        Assert.False(leveling.Visible);
        Assert.True(boss.Visible);
        map.UpdateInstanceContext(true, false, TimeSpan.Zero, null);
        host.UpdateOverlayState();
        Assert.True(pet.Visible);
        Assert.True(leveling.Visible);
        Assert.Equal(new RouteProgress(0, 2), targets.GetRouteProgress("first"));
    });

    [Fact]
    public Task SuppressionHidesPanelsCancelsInputAndSurvivesShowAndRefreshWithoutChangingProgress() => RunSta(() =>
    {
        using var host = new MainForm(); // No host show: no capture, hotkeys, WebView startup or network.
        var targets = host.Services.GetRequiredService<MapTargetsService>();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var exploration = host.Services.GetRequiredService<ExplorationService>();
        var pet = Panel<PetOverlayForm>(host, "loot");
        SeedSoulNotification(host, pet);
        var leveling = Panel<LevelingOverlayForm>(host, "leveling");
        targets.StartRoute("first");
        pet.Show();
        _ = leveling.Handle;
        leveling.RefreshPanel();
        Assert.True(pet.Visible);
        Assert.True(leveling.Visible);
        var petPosition = pet.Location;
        var levelingPosition = leveling.Location;
        var saved = _originalFiles.Keys.ToDictionary(path => path, path => File.Exists(path) ? File.ReadAllBytes(path) : null);

        leveling._pressed = LevelingOverlayAction.Next;
        leveling._pressedRouteId = "first";
        leveling._pressedCharacterId = exploration.ActiveId;
        leveling._pressedProgress = targets.GetRouteProgress("first");
        pet.Capture = true;
        leveling.Capture = true;
        pet.SetSuppressed(true);
        leveling.SetSuppressed(true);
        Assert.False(pet.Visible);
        Assert.False(leveling.Visible);
        Assert.False(pet.Capture);
        Assert.False(leveling.Capture);
        Assert.Equal(LevelingOverlayAction.None, leveling._pressed);
        Assert.Null(leveling._pressedRouteId);

        pet.Show();
        leveling.Show();
        pet.RefreshLayout();
        leveling.RefreshPanel();
        pet.SetInteractionEnabled(true);
        leveling.SetInteractionEnabled(true);
        Assert.False(pet.Visible);
        Assert.False(leveling.Visible);
        Assert.True(pet.Locked);
        Assert.True(OverlayInput.ClickThrough(leveling));
        Assert.Equal(new RouteProgress(0, 2), targets.GetRouteProgress("first"));

        pet.SetSuppressed(false);
        leveling.SetSuppressed(false);
        Assert.True(pet.Visible);
        Assert.True(leveling.Visible);
        Assert.Equal(petPosition, pet.Location);
        Assert.Equal(levelingPosition, leveling.Location);
        Assert.True(settings.Current.OverlayEnabled);
        Assert.True(settings.Current.LevelingOverlayEnabled);
        foreach (var (path, bytes) in saved)
            Assert.Equal(bytes, File.Exists(path) ? File.ReadAllBytes(path) : null);
    });

    [Fact]
    public Task RestorationUsesCurrentPreferenceAndActiveRouteInsteadOfStaleVisibility() => RunSta(() =>
    {
        using var host = new MainForm();
        var targets = host.Services.GetRequiredService<MapTargetsService>();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var pet = Panel<PetOverlayForm>(host, "loot");
        SeedSoulNotification(host, pet);
        var leveling = Panel<LevelingOverlayForm>(host, "leveling");
        targets.StartRoute("first");
        pet.Show();
        _ = leveling.Handle;
        leveling.RefreshPanel();
        pet.SetSuppressed(true);
        leveling.SetSuppressed(true);
        settings.Current.OverlayEnabled = false;
        targets.StopRoute("first");
        pet.SetSuppressed(false);
        leveling.SetSuppressed(false);
        Assert.False(pet.Visible);
        Assert.False(leveling.Visible);

        pet.SetSuppressed(true);
        leveling.SetSuppressed(true);
        settings.Current.OverlayEnabled = true;
        targets.StartRoute("second");
        pet.SetSuppressed(false);
        leveling.SetSuppressed(false);
        Assert.True(pet.Visible);
        Assert.True(leveling.Visible);
        Assert.Equal("second", leveling._snapshot!.RouteId);

        leveling.SetSuppressed(true);
        settings.Current.LevelingOverlayEnabled = false;
        leveling.SetSuppressed(false);
        Assert.False(leveling.Visible);
        Assert.Equal("second", targets.ActiveLevelingRouteId);
        Assert.Equal(new RouteProgress(0, 1), targets.GetRouteProgress("second"));
    });

    [Fact]
    public Task ConfiguredMenuLossHidesPanelsAndLocksUntilTheMinimapReturns() => RunSta(() =>
    {
        using var host = new MainForm();
        var map = host.Services.GetRequiredService<MapTrackingService>();
        var targets = host.Services.GetRequiredService<MapTargetsService>();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var pet = Panel<PetOverlayForm>(host, "loot");
        SeedSoulNotification(host, pet);
        var leveling = Panel<LevelingOverlayForm>(host, "leveling");
        var boss = Panel<BossOverlayForm>(host, "boss");
        targets.StartRoute("first");
        pet.Show(); boss.Show();
        _ = leveling.Handle;
        leveling.RefreshPanel();
        var saved = _originalFiles.Keys.ToDictionary(p => p, p => File.Exists(p) ? File.ReadAllBytes(p) : null);
        map.Running = true;
        map.Found = true;
        host.UpdateOverlayState();
        Assert.All(new Form[] { pet, leveling, boss }, panel => Assert.True(panel.Visible));
        boss.ToggleManualInteraction();
        // Boss defaults allow every context; this test deliberately configures a restrictive policy.
        settings.Current.OverlayVisibility["boss"] = new(false, false, false, false);
        map.Found = false; // same loss that hides map markers
        host.UpdateOverlayState();
        foreach (var panel in new InteractiveOverlayForm[] { pet, leveling, boss })
        {
            Assert.False(panel.Visible);
            Assert.False(panel.LockButton.Visible);
            panel.Show(); // hotkeys/refresh cannot leak the HUD into a menu
            panel.SetInteractionEnabled(true);
            Assert.False(panel.Visible);
        }
        boss.RefreshPanel();
        Assert.False(boss.Visible);
        Assert.False(boss.ManualInteractionEnabled);
        Assert.True(OverlayInput.ClickThrough(boss));
        settings.Current.BossOverlayVisible = false; // a preference changed while hidden is respected
        map.Found = true;
        host.UpdateOverlayState();
        Assert.True(pet.Visible); Assert.True(leveling.Visible); Assert.False(boss.Visible);
        settings.Current.BossOverlayVisible = true;
        boss.RefreshPanel();
        Assert.True(boss.Visible);
        Assert.Equal(new RouteProgress(0, 2), targets.GetRouteProgress("first"));
        foreach (var (path, bytes) in saved)
            Assert.Equal(bytes, File.Exists(path) ? File.ReadAllBytes(path) : null);
        // Stopping tracking cannot leave menus inferred forever.
        map.Found = false;
        host.UpdateOverlayState();
        Assert.False(pet.Visible);
        map.Running = false;
        host.UpdateOverlayState();
        Assert.True(pet.Visible); Assert.True(leveling.Visible); Assert.True(boss.Visible);
    });

    [Fact] // User report 2027-01-01: with the tracking switched off, overlays stayed over the world map and every menu.
    public Task WithoutTrackingTheSharedMenuCheckAppliesTheVisibilityRules() => RunSta(() =>
    {
        using var host = new MainForm();
        _ = host.Handle;
        var map = host.Services.GetRequiredService<MapTrackingService>();
        var view = host.Services.GetRequiredService<GameViewService>();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var pet = Panel<PetOverlayForm>(host, "loot");
        SeedSoulNotification(host, pet);
        settings.Current.OverlayVisibility["loot"] = new(false, false, true, false);
        host.UpdateOverlayState();
        pet.Show();
        Assert.False(map.Running);
        bool Shown(GameView? seen) { view.Publish(seen); Application.DoEvents(); return pet.Visible; }

        Assert.True(Shown(new(false, false, false)));
        Assert.False(Shown(new(true, false, false)));
        Assert.True(Shown(new(false, false, false)));
        Assert.False(Shown(new(false, true, false)));
        Assert.False(Shown(new(false, false, true)));
        Assert.True(Shown(null)); // nothing seen is no open menu
        settings.Current.OverlayVisibility["loot"] = new(true, false, true, false);
        Assert.True(Shown(new(true, false, false))); // allowed over the world map
        Assert.False(Shown(new(false, false, true)));

        // Running tracking speaks for itself again.
        map.Running = true; map.Found = true;
        host.UpdateOverlayState();
        Assert.True(pet.Visible);
    });

    [Fact]
    public Task InteractionTickDoesNotPollContextButMapEventsApplyVisibility() => RunSta(() =>
    {
        using var host = new MainForm();
        _ = host.Handle; // Dispatch events without showing the host or starting capture.
        var map = host.Services.GetRequiredService<MapTrackingService>();
        var pet = Panel<PetOverlayForm>(host, "loot");
        SeedSoulNotification(host, pet);
        pet.Show();
        map.Running = true;
        map.Found = true;
        host.UpdateOverlayState();
        Assert.True(pet.Visible);

        // A timer tick only handles input/foreground. A map notification applies context rules.
        map.Found = false;
        host.UpdateOverlayInteractionState();
        Assert.True(pet.Visible);
        map.UpdateEscMenuContext(true);
        Application.DoEvents();
        Assert.False(pet.Visible);
    });

    [RequiresTheory(TestRequirement.PrivateInstanceCatalog)]
    [InlineData(true, 600001)]
    [InlineData(false, 600001)]
    [InlineData(true, 111005)]
    [InlineData(false, 111005)]
    public Task NetworkInstanceUsesSavedInstanceChoiceWithoutObservedUiFlags(bool mapRunning, int mapDataId) => RunSta(() =>
    {
        using var host = new MainForm();
        _ = host.Handle;
        var map = host.Services.GetRequiredService<MapTrackingService>();
        var world = host.Services.GetRequiredService<WorldContextService>();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var pet = Panel<PetOverlayForm>(host, "loot");
        var boss = Panel<BossOverlayForm>(host, "boss");
        var route = Panel<RouteOverlayForm>(host, "map");
        SeedSoulNotification(host, pet);
        settings.Current.LootTrackingEnabled = true; // No tracker start in this host test.
        settings.Current.OverlayVisibility["loot"] = new(false, false, true, false);
        settings.Current.OverlayVisibility["boss"] = new(false, false, false, false);
        map.Running = mapRunning;
        map.Found = false;
        map._worldMapOpen = true;
        map._escMenuOpen = true;
        pet.Show(); boss.Show();

        // World notification is authoritative immediately, before delayed map/UI work can finish.
        world.ObserveOwn(mapDataId, 1, DateTimeOffset.UtcNow);
        Application.DoEvents();
        Assert.True(pet.Visible);
        Assert.False(boss.Visible);
        Assert.True(route._suppressed);
        Assert.True(map.NetworkSuspended);
        settings.Update(s => s.OverlayVisibility["loot"] = s.OverlayVisibility["loot"] with { Instances = false });
        Application.DoEvents();
        Assert.False(pet.Visible); // Settings events apply without an interaction timer tick.
        settings.Update(s => s.OverlayVisibility["loot"] = s.OverlayVisibility["loot"] with { Instances = true });
        Application.DoEvents();
        Assert.True(pet.Visible);

        world.Invalidate(WorldContextStatus.Stale, 2, "synthetic-gap");
        Application.DoEvents();
        Assert.Null(map.NetworkInInstance);
        Assert.True(pet.Visible);
        Assert.True(boss.Visible); // Unknown is neither an observed missing minimap nor an instance.
        Assert.True(route._suppressed); // Geometry stays disabled.
    });

    [RequiresFact(TestRequirement.PrivateInstanceCatalog)]
    public Task ReentrantWorldChangeFromVisibilityCallbackReappliesEveryHudWithoutTimerPolling() => RunSta(() =>
    {
        using var host = new MainForm();
        _ = host.Handle;
        var map = host.Services.GetRequiredService<MapTrackingService>();
        var world = host.Services.GetRequiredService<WorldContextService>();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var targets = host.Services.GetRequiredService<MapTargetsService>();
        var pet = Panel<PetOverlayForm>(host, "loot");
        var leveling = Panel<LevelingOverlayForm>(host, "leveling");
        var route = Panel<RouteOverlayForm>(host, "map");
        SeedSoulNotification(host, pet);
        targets.StartRoute("first");
        settings.Current.LootTrackingEnabled = true;
        settings.Current.OverlayVisibility["loot"] = new(false, false, true, false);
        settings.Current.OverlayVisibility["leveling"] = new(false, false, true, false);
        world.ObserveOwn(1110, 1, DateTimeOffset.UtcNow);
        Application.DoEvents();
        map.Running = true;
        map.Found = true;
        pet.Show();
        _ = leveling.Handle;
        leveling.RefreshPanel();
        host.UpdateOverlayState();
        Assert.True(pet.Visible);
        Assert.True(leveling.Visible);

        var switched = false;
        pet.VisibleChanged += (_, _) =>
        {
            if (pet.Visible || switched) return;
            switched = true;
            world.ObserveOwn(600001, 2, DateTimeOffset.UtcNow);
        };
        map._worldMapOpen = true;
        // Hiding the first HUD publishes a new context midway through this old world-map apply.
        host.UpdateOverlayState();
        Application.DoEvents();
        Assert.True(switched);
        Assert.Equal(600001, world.Snapshot.MapDataId);
        Assert.True(pet.Visible);
        Assert.True(leveling.Visible);
        Assert.True(route._suppressed);
        Assert.Equal(new RouteProgress(0, 2), targets.GetRouteProgress("first"));
    });

    [Fact]
    public Task HostReleasesAllContextSubscriptionsOnDispose() => RunSta(() =>
    {
        var host = new MainForm();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var map = host.Services.GetRequiredService<MapTrackingService>();
        var world = host.Services.GetRequiredService<WorldContextService>();
        foreach (var publisher in new object[] { settings, map, world })
            Assert.True(HostSubscriberCount(publisher, host) > 0);
        host.Dispose();
        foreach (var publisher in new object[] { settings, map, world })
            Assert.Equal(0, HostSubscriberCount(publisher, host));
    });

    [Fact]
    public Task EscMenuHidesRestrictedHudAndMapWhileBossSpawnsRemainAllowed() => RunSta(() =>
    {
        using var host = new MainForm();
        var map = host.Services.GetRequiredService<MapTrackingService>();
        var targets = host.Services.GetRequiredService<MapTargetsService>();
        var pet = Panel<PetOverlayForm>(host, "loot");
        SeedSoulNotification(host, pet);
        var leveling = Panel<LevelingOverlayForm>(host, "leveling");
        var boss = Panel<BossOverlayForm>(host, "boss");
        var routes = Panel<RouteOverlayForm>(host, "map");
        targets.StartRoute("first"); pet.Show(); boss.Show();
        _ = leveling.Handle; leveling.RefreshPanel();
        map.Running = true;
        map.Found = true;
        var oldGeneration = map.ContextGeneration;
        var oldPosition = new PlayerPosition("altgard", 100, 200, DateTimeOffset.UtcNow) { ContextGeneration = oldGeneration };
        map.Position = oldPosition;
        map.DetectedMap = new DetectedMapContext("altgard", false, oldPosition.At) { ContextGeneration = oldGeneration };
        Assert.True(map.CanUsePlayerPosition);
        var saved = _originalFiles.Keys.ToDictionary(p => p, p => File.Exists(p) ? File.ReadAllBytes(p) : null);
        map.UpdateEscMenuContext(true);
        host.UpdateOverlayState();
        Assert.False(map.Found); // Opening ESC revokes even a previously recognized minimap.
        Assert.True(map.ContextGeneration > oldGeneration);
        Assert.Null(map.Placement);
        Assert.Null(map.DetectedMap);
        Assert.Same(oldPosition, map.Position); // Last-known grey marker only.
        Assert.False(map.CanUsePlayerPosition);
        foreach (var panel in new Form[] { pet, leveling, routes })
        {
            Assert.False(panel.Visible);
            panel.Show();
            Assert.False(panel.Visible);
        }
        Assert.True(boss.Visible);
        foreach (var panel in new Form[] { pet, leveling })
            Assert.False(((InteractiveOverlayForm)panel).LockButton.Visible);
        Assert.Null(routes.Compose());
        map.UpdateEscMenuContext(false);
        host.UpdateOverlayState();
        Assert.False(map.Found);
        Assert.False(map.CanUsePlayerPosition);
        Assert.False(pet.Visible); Assert.False(leveling.Visible); Assert.True(boss.Visible);
        // Closing ESC alone cannot revive the old map. Simulate a new successful image match.
        var freshPosition = new PlayerPosition("altgard", 100, 200, DateTimeOffset.UtcNow) { ContextGeneration = map.ContextGeneration };
        map.Position = freshPosition;
        map.DetectedMap = new DetectedMapContext("altgard", false, freshPosition.At) { ContextGeneration = map.ContextGeneration };
        map.Found = true;
        Assert.True(map.CanUsePlayerPosition);
        host.UpdateOverlayState();
        Assert.True(pet.Visible); Assert.True(leveling.Visible); Assert.True(boss.Visible);
        Assert.Equal(new RouteProgress(0, 2), targets.GetRouteProgress("first"));
        foreach (var (path, bytes) in saved)
            Assert.Equal(bytes, File.Exists(path) ? File.ReadAllBytes(path) : null);
    });

    [Fact]
    public Task TimerContextChoicesControlOnlyTheStripAndRespectInstanceAndEscPermissionsSeparately() => RunSta(() =>
    {
        using var host = new MainForm(); // No host show: no game capture, WebView startup or network.
        var map = host.Services.GetRequiredService<MapTrackingService>();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var strip = Panel<AlertsOverlayForm>(host, "alerts");
        var notifications = Panel<AlertNotificationsForm>(host, "notifications");
        var boss = Panel<BossOverlayForm>(host, "boss");
        settings.Current.TimerOverlayTimerIds = ["event:catalog:shugo"];
        var before = File.ReadAllBytes(AppPaths.SettingsFile);
        _ = strip.Handle;
        strip.RefreshPanel();
        notifications.Show();
        Assert.True(strip.Visible);
        map.Running = true;
        map.Found = false;
        map._worldMapOpen = true;
        host.UpdateOverlayState();
        Assert.True(strip.Visible); // Worldmap is allowed by default, even without the minimap.
        strip.ToggleManualInteraction();
        Assert.True(strip.ManualInteractionEnabled);
        settings.Current.OverlayVisibility["alerts"] = settings.Current.OverlayVisibility["alerts"] with { WorldMap = false };
        host.UpdateOverlayState();
        Assert.False(strip.Visible);
        Assert.False(strip.ManualInteractionEnabled);
        Assert.False(strip.LockButton.Visible);
        strip.Show(); strip.RefreshPanel();
        Assert.False(strip.Visible);
        settings.Current.OverlayVisibility["alerts"] = settings.Current.OverlayVisibility["alerts"] with { WorldMap = true };
        host.UpdateOverlayState();
        Assert.True(strip.Visible);
        map._worldMapOpen = false;
        host.UpdateOverlayState();
        Assert.False(strip.Visible); // Unexplained minimap loss follows the Menu permission.
        settings.Current.OverlayVisibility["alerts"] = settings.Current.OverlayVisibility["alerts"] with { Menu = true };
        host.UpdateOverlayState();
        Assert.True(strip.Visible);
        boss.Show();
        Assert.True(boss.Visible); // Boss defaults allow all four contexts independently.
        settings.Current.OverlayVisibility["alerts"] = settings.Current.OverlayVisibility["alerts"] with { Menu = false };
        map.UpdateInstanceContext(false, false, TimeSpan.FromSeconds(30), null);
        Assert.True(map.InInstance);
        host.UpdateOverlayState();
        Assert.False(strip.Visible);
        settings.Current.OverlayVisibility["alerts"] = settings.Current.OverlayVisibility["alerts"] with { Instances = true };
        host.UpdateOverlayState();
        Assert.True(strip.Visible); // An allowed instance is not hidden by the missing minimap again.
        map.UpdateEscMenuContext(true);
        host.UpdateOverlayState();
        Assert.False(strip.Visible); // Explicit ESC inside an instance needs both choices.
        settings.Current.OverlayVisibility["alerts"] = settings.Current.OverlayVisibility["alerts"] with { Menu = true };
        host.UpdateOverlayState();
        Assert.True(strip.Visible);
        Assert.True(notifications.Visible);
        settings.Current.OverlayVisibility["alerts"] = new(false, false, false, false);
        map.Running = false;
        host.UpdateOverlayState();
        Assert.True(strip.Visible); // Stale context cannot suppress with tracking stopped.
        Assert.Equal(before, File.ReadAllBytes(AppPaths.SettingsFile));
    });

    [Fact]
    public Task StoppedTrackingIgnoresStaleWorldMapMenuAndInstanceContexts() => RunSta(() =>
    {
        using var host = new MainForm();
        var map = host.Services.GetRequiredService<MapTrackingService>();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var targets = host.Services.GetRequiredService<MapTargetsService>();
        var pet = Panel<PetOverlayForm>(host, "loot");
        var boss = Panel<BossOverlayForm>(host, "boss");
        var leveling = Panel<LevelingOverlayForm>(host, "leveling");
        SeedSoulNotification(host, pet);
        targets.StartRoute("first");
        _ = leveling.Handle;
        leveling.RefreshPanel();
        pet.Show(); boss.Show();
        settings.Current.OverlayVisibility["boss"] = new(false, false, false, false);
        map.Running = true;
        map.Found = false;
        map._worldMapOpen = true;
        map.UpdateInstanceContext(false, false, TimeSpan.FromSeconds(30), null);
        map.UpdateEscMenuContext(true);
        host.UpdateOverlayState();
        Assert.All(new Form[] { pet, boss, leveling }, form => Assert.False(form.Visible));
        map.Running = false;
        host.UpdateOverlayState();
        Assert.All(new Form[] { pet, boss, leveling }, form => Assert.True(form.Visible));
        Assert.Equal(new RouteProgress(0, 2), targets.GetRouteProgress("first"));
    });

    [Fact]
    public Task PlacementRestorationPreservesSavedOffScreenCoordinatesAndUsesCurrentPetLayout() => RunSta(() =>
    {
        using var host = new MainForm();
        var settings = host.Services.GetRequiredService<SettingsService>();
        var targets = host.Services.GetRequiredService<MapTargetsService>();
        var leveling = Panel<LevelingOverlayForm>(host, "leveling");
        var pet = Panel<PetOverlayForm>(host, "loot");
        SeedSoulNotification(host, pet);
        targets.StartRoute("first");
        _ = leveling.Handle;
        leveling.RefreshPanel();
        pet.Show();
        pet.SetPlacementHidden(true);
        leveling.SetPlacementHidden(true);
        settings.Update(s =>
        {
            s.LevelingOverlayX = 80000; s.LevelingOverlayY = -70000;
            s.OverlayX = -1100; s.OverlayY = 180; s.OverlayScale = 1.5;
        });
        var before = File.ReadAllBytes(AppPaths.SettingsFile);
        pet.SetPlacementHidden(false);
        leveling.SetPlacementHidden(false);
        Assert.Equal((-1100, 180), (pet.Left, pet.Top));
        Assert.Equal(540, pet.Width);
        Assert.Equal((80000, -70000), (settings.Current.LevelingOverlayX, settings.Current.LevelingOverlayY));
        Assert.Equal(before, File.ReadAllBytes(AppPaths.SettingsFile));
        Assert.True(leveling.Visible);
        Assert.Equal(new RouteProgress(0, 2), targets.GetRouteProgress("first"));
    });

    private static void SeedSoulNotification(MainForm host, PetOverlayForm pet)
    {
        // These cases exercise HUD suppression with an actual notification, not the now-hidden empty header.
        var progress = host.Services.GetRequiredService<ProgressService>();
        progress._recent.Insert(0,
            new(DateTimeOffset.Now, "synthetic-visibility-pet", 1, "network", "synthetic notification"));
        pet.RefreshLayout();
    }

    private static T Panel<T>(MainForm host, string name) where T : Form =>
        host.Overlays.Get<T>(name);
    // An event keeps its subscribers to itself, and a leak has no other visible sign here.
    private static int HostSubscriberCount(object publisher, MainForm host) =>
        ((MulticastDelegate?)publisher.GetType().GetField("Changed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(publisher))?.GetInvocationList()
            .Count(callback => ReferenceEquals(callback.Target, host)) ?? 0;

    private static async Task RunSta(Action action)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); completed.SetResult(); }
            catch (Exception error) { completed.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }
}
