using System.Collections;
using System.Drawing;
using System.Reflection;
using OpenCvSharp;
using Soulcrest.App.Capture;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class DetectedMapContextTests : IDisposable, IClassFixture<DetectedMapContextTests.ReferenceCache>
{
    private static readonly Rectangle SmallMap = new(1792, 960, 518, 469);
    private static readonly Rectangle Screen = new(0, 0, 2560, 1440);
    private readonly byte[]? _settings = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;

    public void Dispose()
    {
        if (_settings is null) File.Delete(AppPaths.SettingsFile);
        else File.WriteAllBytes(AppPaths.SettingsFile, _settings);
    }

    [Fact]
    public void StoredMapPreferenceDoesNotBecomeDetectedEvidence()
    {
        var settings = new SettingsService();
        settings.Current.LootTrackingEnabled = false;
        settings.Current.LastMap = "verteron";
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(settings, new ProgressService(), capture);
        Assert.Null(tracking.DetectedMap);
        Assert.Null(tracking.Position);
        Assert.False(tracking.Running);
    }

    [RequiresFact(TestRequirement.MapData)]
    public void MatchFinishedAfterTheFrameAgeLimitIsDiscardedAndTheNextFrameIsFound()
    {
        using var capture = new GameCaptureService();
        using var tracking = Tracker(capture);
        using var normal = Frame("live-2026-10-03-screen.png");
        // Exactly what a loaded computer does to a search: the picture is too old once it finishes.
        tracking.SearchStartedForTests = (_, _) => Thread.Sleep(MapTrackingService.MaximumFrameAge + TimeSpan.FromMilliseconds(50));
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        Assert.Null(tracking.Position);
        Assert.Null(tracking.DetectedMap);
        tracking.SearchStartedForTests = null;
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        Assert.NotNull(tracking.Position);
        Assert.NotNull(tracking.DetectedMap);
    }

    [RequiresFact(TestRequirement.MapData)]
    public void RealMinimapAndWorldMapPublishDifferentKindsOfEvidenceWithoutMovingThePlayer()
    {
        using var capture = new GameCaptureService();
        using var tracking = Tracker(capture);
        using var normal = Frame("live-2026-10-03-screen.png");
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        var player = Assert.IsType<PlayerPosition>(tracking.Position);
        var minimap = Assert.IsType<DetectedMapContext>(tracking.DetectedMap);
        Assert.Equal("verteron", minimap.MapId);
        Assert.False(minimap.WorldMap);
        Assert.Equal(player.At, minimap.At);

        using var world = Frame("live-2026-10-03-lost-screen.png");
        tracking.ProcessMiniMapFrame(SmallMap, Screen, world, CancellationToken.None);
        var opened = Assert.IsType<DetectedMapContext>(tracking.DetectedMap);
        Assert.Equal("verteron", opened.MapId);
        Assert.True(opened.WorldMap);
        Assert.True(opened.At >= minimap.At);
        Assert.Same(player, tracking.Position);

        using var transform = Mat.FromArray(new double[,] { { 1, 0, -60 }, { 0, 1, -30 } });
        using var panned = new Mat();
        Cv2.WarpAffine(world, panned, transform, world.Size());
        tracking.ProcessMiniMapFrame(SmallMap, Screen, panned, CancellationToken.None);
        var moved = Assert.IsType<DetectedMapContext>(tracking.DetectedMap);
        Assert.True(moved.WorldMap);
        Assert.True(moved.At >= opened.At);
        Assert.Same(player, tracking.Position);

        // The first missing world-map fix is held, with the original evidence time. Closing clears it.
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        Assert.Same(moved, tracking.DetectedMap);
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        Assert.False(tracking.WorldMapOpen);
        Assert.Null(tracking.DetectedMap);
        Assert.Same(player, tracking.Position);
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        Assert.False(Assert.IsType<DetectedMapContext>(tracking.DetectedMap).WorldMap);
        tracking.Shutdown();
        Assert.Null(tracking.DetectedMap);
    }

    [RequiresFact(TestRequirement.MapData)]
    public void HeldMinimapDoesNotRefreshItsEvidenceAndLoadImmediatelyInvalidatesIt()
    {
        var context = new WorldContextService();
        using var capture = new GameCaptureService();
        using var tracking = Tracker(capture, context);
        using var normal = Frame("live-2026-10-03-screen.png");
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        var identity = Assert.IsType<DetectedMapContext>(tracking.DetectedMap);
        using var empty = new Mat(normal.Size(), normal.Type(), Scalar.All(40));
        tracking.ProcessMiniMapFrame(SmallMap, Screen, empty, CancellationToken.None);
        Assert.True(tracking.Found);
        Assert.Same(identity, tracking.DetectedMap);
        var notifications = 0;
        tracking.Changed += () => notifications++;
        context.Invalidate(WorldContextStatus.Transitioning, 1, "synthetic-entry");
        Assert.Null(tracking.DetectedMap);
        Assert.Equal(1, notifications);
        context.Invalidate(WorldContextStatus.Transitioning, 1, "synthetic-entry");
        Assert.Equal(1, notifications);
    }

    [RequiresFact(TestRequirement.MapData)]
    public void MenuInvalidFrameAndInstanceClearIdentityWithoutStartingCapture()
    {
        using var capture = new GameCaptureService();
        using var tracking = Tracker(capture);
        using var normal = Frame("live-2026-10-03-screen.png");
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        Assert.NotNull(tracking.DetectedMap);
        tracking.UpdateEscMenuContext(true);
        Assert.Null(tracking.DetectedMap);
        tracking.UpdateEscMenuContext(false);
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        Assert.NotNull(tracking.DetectedMap);
        tracking.ProcessMiniMapFrame(new Rectangle(-10, -10, 100, 100), Screen, normal, CancellationToken.None);
        Assert.Null(tracking.DetectedMap);
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        Assert.NotNull(tracking.DetectedMap);
        tracking.UpdateInstanceContext(false, false, TimeSpan.FromSeconds(31), null);
        Assert.True(tracking.InInstance);
        Assert.Null(tracking.DetectedMap);
        Assert.Equal(0, capture.Diagnostics.Grabs);
        Assert.False(tracking.Running);
    }

    [RequiresTheory(TestRequirement.MapData)]
    [InlineData(false)]
    [InlineData(true)]
    public void LoadingOrStopDuringACompletedMatchCannotRepublishItsCapturedPosition(bool stop)
    {
        var settings = new SettingsService();
        settings.Current.LootTrackingEnabled = false;
        settings.Current.LastMap = "verteron";
        settings.Current.MiniMapZoom = null;
        var context = new WorldContextService();
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(settings, new ProgressService(), capture, context);
        LoadReferences(tracking);
        var invalidated = false;
        // SIFT has succeeded when the remembered zoom changes, but publication has not happened.
        // This deterministic notification reproduces a concurrent load/stop at that boundary.
        settings.Changed += () =>
        {
            if (invalidated || settings.Current.MiniMapZoom is null) return;
            invalidated = true;
            if (stop) tracking.Shutdown();
            else context.Invalidate(WorldContextStatus.Transitioning, 1, "synthetic-entry");
        };
        using var normal = Frame("live-2026-10-03-screen.png");
        tracking.ProcessMiniMapFrame(SmallMap, Screen, normal, CancellationToken.None);
        Assert.True(invalidated);
        Assert.Null(tracking.Position);
        Assert.Null(tracking.DetectedMap);
        Assert.False(tracking.Found);
        Assert.Null(tracking.Placement);
        Assert.Equal(0, capture.Diagnostics.Grabs);
    }

    [RequiresTheory(TestRequirement.MapData)]
    [InlineData(false)]
    [InlineData(true)]
    public void FrameCapturedBeforeLoadingCannotRefreshMinimapOrWorldMapEvidence(bool worldMap)
    {
        var context = new WorldContextService();
        using var capture = new GameCaptureService();
        using var tracking = Tracker(capture, context);
        using var frame = Frame(worldMap ? "live-2026-10-03-lost-screen.png" : "live-2026-10-03-screen.png");
        tracking.ProcessMiniMapFrame(SmallMap, Screen, frame, CancellationToken.None);
        var identity = Assert.IsType<DetectedMapContext>(tracking.DetectedMap);
        Assert.Equal(worldMap, identity.WorldMap);
        var position = tracking.Position;
        context.Invalidate(WorldContextStatus.Transitioning, 1, "synthetic-entry");
        // The loop snapshots this generation before capture and passes it into the worker.
        tracking.ProcessMiniMapFrame(SmallMap, Screen, frame, CancellationToken.None, contextGeneration: 0);
        Assert.Null(tracking.DetectedMap);
        Assert.Same(position, tracking.Position);
    }

    [RequiresTheory(TestRequirement.MapData)]
    [InlineData(false)]
    [InlineData(true)]
    public void BackgroundScreenCaptureClearsEvidenceAndRejectsAnAlreadyRunningMatch(bool worldMap)
    {
        using var capture = new GameCaptureService();
        using var tracking = Tracker(capture);
        using var frame = Frame(worldMap ? "live-2026-10-03-lost-screen.png" : "live-2026-10-03-screen.png");
        tracking.ProcessMiniMapFrame(SmallMap, Screen, frame, CancellationToken.None);
        var position = tracking.Position;
        Assert.NotNull(tracking.DetectedMap);

        Assert.False(tracking.AcceptCaptureContext(gameWindowOnly: false, gameForeground: false, TimeSpan.Zero));
        Assert.False(tracking.Found);
        Assert.False(tracking.WorldMapOpen);
        Assert.Null(tracking.DetectedMap);
        Assert.Null(tracking.Placement);
        Assert.Same(position, tracking.Position); // retained for a grey last-known marker only
        Assert.False(tracking.InInstance); // another foreground window does not establish a dungeon

        // A previous worker must not publish its completed map match after the source was rejected.
        tracking.ProcessMiniMapFrame(SmallMap, Screen, frame, CancellationToken.None, contextGeneration: 0);
        Assert.False(tracking.Found);
        Assert.Null(tracking.DetectedMap);
        Assert.Equal(0, capture.Diagnostics.Grabs);

        // Recovery uses the new generation and the same image matching, without a tracking restart.
        Assert.True(tracking.AcceptCaptureContext(gameWindowOnly: true, gameForeground: false, TimeSpan.Zero));
        tracking.ProcessMiniMapFrame(SmallMap, Screen, frame, CancellationToken.None);
        Assert.True(tracking.Found);
        Assert.NotNull(tracking.DetectedMap);
    }

    [Fact]
    public void RejectedSourceAlsoInvalidatesTheFirstMatchBeforeAnyContextWasPublished()
    {
        using var capture = new GameCaptureService();
        using var tracking = Tracker(capture);
        Assert.Null(tracking.DetectedMap);
        Assert.False(tracking.AcceptCaptureContext(gameWindowOnly: false, gameForeground: false, TimeSpan.Zero));
        using var frame = Frame("live-2026-10-03-screen.png");
        tracking.ProcessMiniMapFrame(SmallMap, Screen, frame, CancellationToken.None, contextGeneration: 0);
        Assert.Null(tracking.Position);
        Assert.Null(tracking.DetectedMap);
        Assert.False(tracking.Found);
        Assert.Equal(0, capture.Diagnostics.Grabs);
    }

    [RequiresTheory(TestRequirement.MapData)]
    [InlineData(true, false)] // isolated game-window capture stays usable while Soulcrest has focus
    [InlineData(true, true)]
    [InlineData(false, true)] // monitor/GDI fallback remains usable with the game in front
    public void CurrentQualifiedCaptureKeepsVerifiedMapEvidence(bool gameWindowOnly, bool gameForeground)
    {
        using var capture = new GameCaptureService();
        using var tracking = Tracker(capture);
        using var frame = Frame("live-2026-10-03-screen.png");
        tracking.ProcessMiniMapFrame(SmallMap, Screen, frame, CancellationToken.None);
        var identity = Assert.IsType<DetectedMapContext>(tracking.DetectedMap);
        var position = tracking.Position;
        Assert.True(tracking.AcceptCaptureContext(gameWindowOnly, gameForeground, TimeSpan.FromMilliseconds(100)));
        Assert.True(tracking.Found);
        Assert.Same(identity, tracking.DetectedMap);
        Assert.Same(position, tracking.Position);
        Assert.Equal(0, capture.Diagnostics.Grabs);
    }

    [RequiresTheory(TestRequirement.MapData)]
    [InlineData(true)]
    [InlineData(false)]
    public void OldOrUnknownCaptureCannotRefreshPlayerEvidence(bool gameWindowOnly)
    {
        using var capture = new GameCaptureService();
        using var tracking = Tracker(capture);
        using var frame = Frame("live-2026-10-03-screen.png");
        tracking.ProcessMiniMapFrame(SmallMap, Screen, frame, CancellationToken.None);
        var position = tracking.Position;
        Assert.False(tracking.AcceptCaptureContext(gameWindowOnly, gameForeground: true,
            MapTrackingService.MaximumFrameAge + TimeSpan.FromMilliseconds(1)));
        Assert.Null(tracking.DetectedMap);
        Assert.False(tracking.Found);
        Assert.Same(position, tracking.Position);
        Assert.False(tracking.AcceptCaptureContext(gameWindowOnly, gameForeground: true, TimeSpan.MaxValue));
        Assert.False(tracking.AcceptCaptureContext(gameWindowOnly, gameForeground: true, TimeSpan.FromMilliseconds(-1)));
        Assert.Equal(0, capture.Diagnostics.Grabs);
    }

    private static MapTrackingService Tracker(GameCaptureService capture, WorldContextService? context = null)
    {
        var settings = new SettingsService();
        settings.Current.LootTrackingEnabled = false;
        settings.Current.LastMap = "verteron";
        settings.Current.MiniMapZoom = null;
        var tracking = new MapTrackingService(settings, new ProgressService(), capture, context);
        LoadReferences(tracking);
        return tracking;
    }

    /// <summary>
    /// Loads the coarse reference before the first picture, as the running app does in the background. Loaded
    /// inside the first search it counted towards the two-second frame age, and the match was discarded.
    /// </summary>
    private static void LoadReferences(MapTrackingService tracking, bool fine = false)
    {
        if (TestPrerequisites.MapDataDirectory is null) return; // the tests that need the package are skipped
        object? Private(string method, params object?[] arguments) => typeof(MapTrackingService)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(tracking, arguments);
        object Locators(string field) => typeof(MapTrackingService)
            .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tracking)!;
        var map = ((IEnumerable)Private("LoadMaps")!).Cast<object>()
            .FirstOrDefault(definition => (string)definition.GetType().GetProperty("Id")!.GetValue(definition)! == "verteron");
        if (map is null) return;
        Private("Load", map, map.GetType().GetProperty("CoarseZoom")!.GetValue(map), Locators("_coarse"), CancellationToken.None);
        if (fine)
            Private("Load", map, map.GetType().GetProperty("FineZoom")!.GetValue(map), Locators("_fine"), CancellationToken.None);
    }

    /// <summary>
    /// Builds both reference files once. A found map loads the fine one in the background; without the file
    /// every test started its own keypoint build, and the leftovers slowed down the following tests.
    /// </summary>
    public sealed class ReferenceCache
    {
        public ReferenceCache()
        {
            using var capture = new GameCaptureService();
            using var tracking = new MapTrackingService(new SettingsService(), new ProgressService(), capture);
            LoadReferences(tracking, fine: true);
        }
    }

    private static Mat Frame(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "map-tracking", name);
        Assert.True(File.Exists(path), $"Required fixture missing: {path}");
        var frame = Cv2.ImRead(path);
        Assert.False(frame.Empty());
        return frame;
    }
}
