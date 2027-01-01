using System.Drawing;
using OpenCvSharp;
using Soulcrest.App.Capture;
using Soulcrest.App.Services;
using Soulcrest.Core.Instances;
using Soulcrest.Ocr.MapTracking;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class MapRecorderTrackingTests : IDisposable
{
    private readonly byte[]? _settings = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;

    private static SettingsService Settings(bool manual = false)
    {
        var settings = new SettingsService();
        settings.Current.MapTrackingActive = manual;
        settings.Current.LootTrackingEnabled = false;
        return settings;
    }

    private static void FakeLoop(MapTrackingService tracking, Action? started = null)
    {
        tracking.TrackingPrerequisitesForTests = () => true;
        tracking.TrackingLoopForTests = token =>
        {
            started?.Invoke();
            return Task.Delay(Timeout.Infinite, token);
        };
    }

    [Fact]
    public void OnlyTheSwitchStartsTheOneLoopAndEndsIt()
    {
        var settings = Settings();
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(settings, new ProgressService(), capture, Context());
        var starts = 0;
        FakeLoop(tracking, () => Interlocked.Increment(ref starts));
        settings.Update(s => s.OverlayX++);
        Assert.False(tracking.Running);
        Assert.Null(tracking._loop);
        tracking.Start();
        tracking.Start();
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref starts) == 1, TimeSpan.FromSeconds(3)));
        Assert.True(tracking.Running);
        Assert.True(settings.Current.MapTrackingActive);
        var loop = tracking._loop!;
        tracking.Stop();
        Assert.False(tracking.Running);
        Assert.False(settings.Current.MapTrackingActive);
        Assert.True(SpinWait.SpinUntil(() => loop.IsCompleted, TimeSpan.FromSeconds(3)));
        settings.Update(s => s.OverlayX++);
        Assert.False(tracking.Running);
        Assert.Same(loop, tracking._loop);
        Assert.Equal(1, starts);
        Assert.Equal(0, capture.Diagnostics.Grabs);
    }

    [Fact]
    public void ReadingAPositionForARecordingNeitherStartsNorKeepsTheTracking()
    {
        var settings = Settings(manual: true);
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(settings, new ProgressService(), capture);
        FakeLoop(tracking);
        Assert.False(tracking.TryGetRecorderPositionSnapshot(out _));
        Assert.False(tracking.Running);
        tracking.Start();
        Publish(tracking, DateTimeOffset.UtcNow);
        Assert.True(tracking.TryGetRecorderPositionSnapshot(out _));
        tracking.Stop();
        Assert.False(tracking.TryGetRecorderPositionSnapshot(out _)); // nothing is guessed from the last position
        Assert.False(tracking.Running);
        Assert.False(tracking.StatusIsError);
    }

    [Fact]
    public void ClosingTheAppEndsTheLoopAndKeepsTheSwitch()
    {
        var settings = Settings();
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(settings, new ProgressService(), capture);
        FakeLoop(tracking);
        tracking.Start();
        tracking.Shutdown();
        Assert.False(tracking.Running);
        Assert.True(settings.Current.MapTrackingActive); // the next start of the app resumes it
        settings.Update(s => s.OverlayX++);
        Assert.False(tracking.Running);
    }

    [Fact]
    public void MissingSetupSuppliesNoRecorderPositionAndStartsNoCapture()
    {
        var settings = Settings();
        settings.Current.MapRegion = null;
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(settings, new ProgressService(), capture);
        tracking.Start();
        Assert.False(tracking.Running);
        Assert.False(tracking.TryGetRecorderPositionSnapshot(out _));
        Assert.False(settings.Current.MapTrackingActive);
        Assert.True(tracking.StatusIsError);
        Assert.Equal(0, capture.Diagnostics.Grabs);
    }

    [Fact]
    public void AtomicSnapshotContainsMatchingQualityAndGenerationsAndLoadRevokesIt()
    {
        var settings = Settings();
        settings.Current.LootTrackingEnabled = true;
        var world = Context();
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(settings, new ProgressService(), capture, world);
        world.ObserveOwn(100, 7, DateTimeOffset.UtcNow);
        Publish(tracking, DateTimeOffset.UtcNow);
        Assert.True(tracking.TryGetRecorderPositionSnapshot(out var snapshot));
        Assert.Same(tracking.Position, snapshot.Position);
        Assert.Equal(tracking.ContextGeneration, snapshot.MapGeneration);
        Assert.Equal(world.Snapshot.Generation, snapshot.WorldGeneration);
        Assert.Equal(7, snapshot.BindingGeneration);
        Assert.Equal(50, snapshot.Inliers);
        Assert.Equal(0.25, snapshot.MatchError);
        world.Invalidate(WorldContextStatus.Transitioning, 8, "synthetic-load");
        Assert.False(tracking.TryGetRecorderPositionSnapshot(out _));
        Assert.Equal(100, snapshot.Position.X);
        Assert.Equal(7, snapshot.BindingGeneration);
        Assert.Equal(0, capture.Diagnostics.Grabs);
    }

    [Fact]
    public void PublicPackageWithoutLocationFactsKeepsOwnAuthorityOnAFreshVisualPosition()
    {
        var settings = Settings(); settings.Current.LootTrackingEnabled = true;
        var world = new WorldContextService(InstanceCatalog.Empty);
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(settings, new ProgressService(), capture, world);
        world.ObserveOwn(100, 7, DateTimeOffset.UtcNow);
        Publish(tracking, DateTimeOffset.UtcNow);
        Assert.False(world.HasLocationFacts);
        Assert.Equal(MapTrackingMode.VisualFallback, tracking.Mode);
        Assert.True(tracking.TryGetRecorderPositionSnapshot(out var snapshot));
        Assert.Equal(7, snapshot.BindingGeneration);
        Assert.Equal(world.Snapshot.Generation, snapshot.WorldGeneration);
        world.Invalidate(WorldContextStatus.Stale, 8, "synthetic-gap");
        Assert.False(tracking.TryGetRecorderPositionSnapshot(out _));
        Assert.Equal(0, capture.Diagnostics.Grabs);
    }

    [Fact]
    public void ExplicitVisualFallbackCannotReuseAnOldNetworkBinding()
    {
        var world = new WorldContextService(InstanceCatalog.Empty);
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(Settings(), new ProgressService(), capture, world);
        world.ObserveOwn(100, 7, DateTimeOffset.UtcNow);
        Publish(tracking, DateTimeOffset.UtcNow);
        Assert.True(tracking.TryGetRecorderPositionSnapshot(out var snapshot));
        Assert.Null(snapshot.BindingGeneration);
        Assert.Null(snapshot.WorldGeneration);
        Assert.Equal(0, capture.Diagnostics.Grabs);
    }

    [Theory]
    [InlineData("stale")]
    [InlineData("future")]
    [InlineData("world-map")]
    [InlineData("wrong-map")]
    [InlineData("generation")]
    [InlineData("negative")]
    [InlineData("nan")]
    public void UnqualifiedPositionsNeverEnterTheRecorder(string invalid)
    {
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(Settings(), new ProgressService(), capture);
        var at = DateTimeOffset.UtcNow;
        Publish(tracking, invalid == "stale" ? at.AddSeconds(-3) : invalid == "future" ? at.AddSeconds(3) : at);
        if (invalid == "world-map") tracking._worldMapOpen = true;
        if (invalid == "wrong-map") tracking.DetectedMap = tracking.DetectedMap! with { MapId = "other" };
        if (invalid == "generation") tracking.Position = tracking.Position! with { ContextGeneration = -1 };
        if (invalid == "negative") tracking.Position = tracking.Position! with { X = -1 };
        if (invalid == "nan") tracking.Position = tracking.Position! with { Y = double.NaN };
        Assert.False(tracking.TryGetRecorderPositionSnapshot(out _));
        Assert.Equal(0, capture.Diagnostics.Grabs);
    }

    [Fact]
    public void PublishedWorldRevisionRejectsOldPositionBeforeItsMapCallbackRuns()
    {
        var settings = Settings(); settings.Current.LootTrackingEnabled = true;
        var world = Context();
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(settings, new ProgressService(), capture, world);
        world.ObserveOwn(100, 1, DateTimeOffset.UtcNow);
        Publish(tracking, DateTimeOffset.UtcNow);
        var gate = tracking._flowGate;
        Task? publication = null;
        Monitor.Enter(gate);
        try
        {
            publication = Task.Run(() => world.Invalidate(WorldContextStatus.Stale, 2, "synthetic-gap"));
            Assert.True(SpinWait.SpinUntil(() => world.Snapshot.Status == WorldContextStatus.Stale, TimeSpan.FromSeconds(3)));
            Assert.False(tracking.TryGetRecorderPositionSnapshot(out _));
        }
        finally
        {
            Monitor.Exit(gate);
            Assert.True(publication?.Wait(TimeSpan.FromSeconds(3)) ?? false);
        }
    }

    private static WorldContextService Context() => new(InstanceCatalog.FromJson("""
        {"schemaVersion":1,"maps":[{"id":100,"kind":"openWorld","soulcrestMapId":"synthetic",
        "sourceRefs":["synthetic"]}],"dungeons":[]}
        """));

    private static void Publish(MapTrackingService tracking, DateTimeOffset at)
    {
        tracking.Running = true;
        tracking.Found = true;
        tracking.Position = new PlayerPosition("synthetic", 100, 200, at)
        { ContextGeneration = tracking.ContextGeneration };
        tracking.DetectedMap = new DetectedMapContext("synthetic", false, at)
        { ContextGeneration = tracking.ContextGeneration };
        tracking.Placement = new MapPlacement("synthetic",
            new MapFix(1, 0, 0, 0, 1, 0, 50, 60, 0.25, false), 1, new Rectangle(0, 0, 300, 200), new Point2d(150, 100))
        { ContextGeneration = tracking.ContextGeneration };
    }

    public void Dispose()
    {
        if (_settings is null) File.Delete(AppPaths.SettingsFile);
        else File.WriteAllBytes(AppPaths.SettingsFile, _settings);
    }
}
