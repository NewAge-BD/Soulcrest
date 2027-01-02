using Soulcrest.App.Capture;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Soulcrest.Core.Instances;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>Both kinds of overlays judge by the same facts about the game.</summary>
[Collection("Settings file")]
public sealed class GameSituationTests : IDisposable
{
    private const int OpenWorld = 100, Dungeon = 200, Abyss = 300;
    private static readonly Rectangle Window = new(0, 0, 2560, 1440);
    private static readonly GameView WorldMap = new(true, false, false);
    private readonly SettingsService _settings = new();
    private readonly WorldContextService _world = new(InstanceCatalog.FromJson("""
        {"schemaVersion":1,"maps":[
          {"id":100,"kind":"openWorld","soulcrestMapId":"altgard","sourceRefs":["synthetic"]},
          {"id":200,"kind":"instance","category":"Dungeon","sourceRefs":["synthetic"]},
          {"id":300,"kind":"instance","category":"Abyss","soulcrestMapId":"abyss","sourceRefs":["synthetic"]}],"dungeons":[]}
        """));
    private readonly GameCaptureService _capture = new();
    private readonly MapTrackingService _map;
    private readonly GameViewService _view;
    private readonly GameSituation _situation;
    private OverlaySettings _editorWindow = new() { Enabled = true, TriggerRules = new() };
    private int _looks;

    public GameSituationTests()
    {
        _settings.Current.LootTrackingEnabled = true;
        _settings.Current.OverlayShowMode = "foreground";
        foreach (var overlay in OverlayRegistry.All.Where(overlay => overlay.CanPlace)) OverlayVisibilityPolicy.Set(_settings.Current, overlay.Id, new());
        _map = new(_settings, new ProgressService(), _capture, _world);
        _view = new(_ => { _looks++; return WorldMap; }, work => work(), System.Diagnostics.Stopwatch.GetTimestamp);
        _situation = new(_settings, _world, _map, _view, () => [new OverlayInstance { Settings = _editorWindow }]);
    }

    [Theory] // The Abyss is an area of its own for the editor windows; the fixed overlays keep their open-world rules there.
    [InlineData(OpenWorld, false, OverlayTriggerArea.OpenWorld)]
    [InlineData(Dungeon, true, OverlayTriggerArea.Instances)]
    [InlineData(Abyss, false, OverlayTriggerArea.Abyss)]
    public void AConfirmedAreaReachesBothKindsOfOverlays(int map, bool instance, OverlayTriggerArea area)
    {
        _world.ObserveOwn(map, 1, DateTimeOffset.UtcNow);
        Assert.Equal(instance, _situation.ForOverlays().NetworkInInstance);
        Assert.Equal(area, _situation.ForEditorWindows().Area);
    }

    [Fact]
    public void WithoutNetworkTrackingNoAreaIsConfirmed()
    {
        _world.ObserveOwn(Dungeon, 1, DateTimeOffset.UtcNow);
        _settings.Current.LootTrackingEnabled = false;
        Assert.Null(_situation.ForOverlays().NetworkInInstance);
        Assert.False(_situation.ForOverlays().VisualObservationSuspended);
        Assert.Null(_situation.ForEditorWindows().Area);
    }

    [Fact]
    public void AnUnknownAreaSuspendsThePictureForTheFixedOverlays()
    {
        Assert.True(_situation.ForOverlays().VisualObservationSuspended);
        _world.ObserveOwn(OpenWorld, 1, DateTimeOffset.UtcNow);
        Assert.False(_situation.ForOverlays().VisualObservationSuspended);
    }

    [Fact]
    public void TheMenuCheckAnswersOnlyWhileTrackingIsOff()
    {
        _view.Publish(WorldMap);
        Assert.True(_situation.ForOverlays() is { MenuCheck: true, WorldMapOpen: true });
        Assert.True(_situation.ForEditorWindows().Visual.WorldMap);
        _map.Running = true; _map.Found = true;
        Assert.True(_situation.ForOverlays() is { MenuCheck: false, TrackingRunning: true, MinimapFound: true, WorldMapOpen: false });
        Assert.Null(_situation.ForEditorWindows().Visual.WorldMap); // no fresh picture of its own yet
    }

    [Fact] // Crafting hides the whole HUD without opening a window.
    public void AHiddenHudCountsAsAMissingMinimapForBothKindsOfOverlays()
    {
        _view.Publish(new GameView(false, false, false));
        Assert.True(_situation.ForOverlays().MinimapFound); Assert.False(_situation.ForEditorWindows().Visual.MinimapMissing);
        _view.Publish(new GameView(false, false, false, HudHidden: true));
        Assert.True(_situation.ForOverlays() is { MinimapFound: false, WorldMapOpen: false, EscMenuOpen: false });
        Assert.True(_situation.ForEditorWindows().Visual is { MinimapMissing: true, WorldMap: false, EscMenu: false });
    }

    [Fact]
    public void TheGameWindowAndItsForegroundAreObserved()
    {
        Assert.True(_situation.ForEditorWindows() is { GameAvailable: false, GameForeground: false, AllowBackground: false });
        _situation.Observe(Window, inForeground: true, mayLook: true);
        Assert.Equal(Window, _situation.Window);
        Assert.True(_situation.ForEditorWindows() is { GameAvailable: true, GameForeground: true });
        _settings.Current.OverlayShowMode = "always";
        _situation.Observe(Window, inForeground: false, mayLook: true);
        Assert.True(_situation.ForEditorWindows() is { GameAvailable: true, GameForeground: false, AllowBackground: true });
        _situation.Observe(null, inForeground: false, mayLook: true);
        Assert.False(_situation.ForEditorWindows().GameAvailable);
    }

    [Fact]
    public void ThePictureIsReadOnlyWhileARuleNeedsItAndTrackingIsOff()
    {
        void Observe(bool mayLook = true) => _situation.Observe(Window, inForeground: true, mayLook);
        Observe(); Assert.Equal(0, _looks);

        _editorWindow = _editorWindow with { TriggerRules = new() { WorldMap = OverlayTriggerRequirement.Excluded } };
        Observe(mayLook: false); Assert.Equal(0, _looks);
        _map.Running = true; Observe(); Assert.Equal(0, _looks);
        _map.Running = false; Observe(); Assert.Equal(1, _looks);

        // A rule of a fixed overlay is enough as well.
        _editorWindow = _editorWindow with { Enabled = false };
        Observe(); Assert.Equal(1, _looks); Assert.Null(_view.Current);
        _settings.Current.OverlayEnabled = true;
        OverlayVisibilityPolicy.Set(_settings.Current, "loot", new(WorldMap: false));
        Observe(); Assert.Equal(2, _looks);
    }

    public void Dispose() { _map.Dispose(); _capture.Dispose(); }
}
