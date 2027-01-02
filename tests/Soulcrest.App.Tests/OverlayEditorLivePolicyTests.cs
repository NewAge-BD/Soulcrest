using System.Diagnostics;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class OverlayEditorLivePolicyTests
{
    private static OverlaySettings Enabled => new() { Enabled = true, Widgets = [OverlayCatalog.CreateWidget("clock")] };
    private static readonly OverlayEditorLiveContext Context = new(true, true, false, OverlayTriggerArea.Abyss, new());

    [Fact]
    public void ActivationAndGlobalForegroundRemainIndependentGatesForMandatoryControls()
    {
        Assert.True(OverlayEditorLivePolicy.IsVisible(Enabled, new(), Context));
        Assert.False(OverlayEditorLivePolicy.IsVisible(Enabled with { Enabled = false }, new(), Context));
        Assert.True(OverlayEditorLivePolicy.IsVisible(Enabled with { Widgets = [] }, new(), Context));
        var withoutGame = Context with { GameAvailable = false, GameForeground = false };
        Assert.False(OverlayEditorLivePolicy.IsVisible(Enabled, new(), withoutGame));
        Assert.True(OverlayEditorLivePolicy.IsVisible(Enabled, new(), withoutGame with { AllowBackground = true }));
    }

    [Fact]
    public void SessionVisibilityAndExcludedSessionTriggerDoNotInventStoppedTrackingObservations()
    {
        var settings = Enabled with { Visibility = "session" };
        Assert.False(OverlayEditorLivePolicy.IsVisible(settings, new() { SessionActive = true }, Context));
        Assert.True(OverlayEditorLivePolicy.IsVisible(settings, new() { SessionActive = true, TrackingAvailable = true }, Context));
        settings = settings with { TriggerRules = new() { SessionActive = OverlayTriggerRequirement.Excluded } };
        Assert.False(OverlayEditorLivePolicy.IsVisible(settings, new(), Context));
        Assert.True(OverlayEditorLivePolicy.IsVisible(settings, new() { TrackingAvailable = true }, Context));
    }

    [Theory]
    [InlineData(OverlayTriggerRequirement.Required, true, true)]
    [InlineData(OverlayTriggerRequirement.Required, false, false)]
    [InlineData(OverlayTriggerRequirement.Required, null, false)]
    [InlineData(OverlayTriggerRequirement.Excluded, false, true)]
    [InlineData(OverlayTriggerRequirement.Excluded, true, false)]
    [InlineData(OverlayTriggerRequirement.Excluded, null, false)]
    public void AdditionalWindowRulesRetainKnownFalseAndUnknown(OverlayTriggerRequirement rule, bool? observed, bool expected)
    {
        var settings = Enabled with { TriggerRules = new() { MinimapMissing = rule } };
        Assert.Equal(expected, OverlayEditorLivePolicy.IsVisible(settings, new(), Context with { Visual = new(MinimapMissing: observed) }));
    }

    [Theory]
    [InlineData(OverlayEditorDefaults.OpenWorld, OverlayTriggerArea.OpenWorld)]
    [InlineData(OverlayEditorDefaults.Abyss, OverlayTriggerArea.Abyss)]
    public void TheLootWindowsStayVisibleWhilePlayerTrackingIsSwitchedOff(string preset, OverlayTriggerArea area)
    {
        using var capture = new Soulcrest.App.Capture.GameCaptureService();
        using var tracking = new MapTrackingService(new(), new ProgressService(), capture);
        Assert.False(tracking.Running);
        var settings = OverlayEditorDefaults.CreateSettings(preset) with { Enabled = true };
        var frame = new OverlaySnapshot { TrackingAvailable = true, SessionActive = true };
        var context = Context with { Area = area, Visual = tracking.OverlayVisualContext };
        Assert.True(OverlayEditorLivePolicy.IsVisible(settings, frame, context));
        Assert.Equal(OverlayLiveFailedGates.None, OverlayEditorLiveDiagnostics.Inputs(settings, frame, context, true).FailedGates);
        // Running without a fresh picture remains unknown, and the other conditions still apply.
        Assert.False(OverlayEditorLivePolicy.IsVisible(settings, frame, context with { Visual = new() }));
        Assert.False(OverlayEditorLivePolicy.IsVisible(settings, frame, context with { Area = OverlayTriggerArea.Instances }));
        Assert.False(OverlayEditorLivePolicy.IsVisible(settings, frame with { SessionActive = false }, context));
        // Nothing is claimed about the screen: a window that needs the world map stays hidden.
        var onMap = settings with { TriggerRules = settings.TriggerRules! with { WorldMap = OverlayTriggerRequirement.Required } };
        Assert.False(OverlayEditorLivePolicy.IsVisible(onMap, frame, context));
        Assert.Equal(OverlayLiveFailedGates.WorldMapRule, OverlayEditorLiveDiagnostics.Inputs(onMap, frame, context, false).FailedGates);
    }

    [Theory] // User report 2027-01-01: "No minimap detected", "ESC menu open" and "World map open" did nothing with the tracking off.
    [InlineData(OverlayEditorDefaults.OpenWorld, OverlayTriggerArea.OpenWorld)]
    [InlineData(OverlayEditorDefaults.Abyss, OverlayTriggerArea.Abyss)]
    public void WithoutTrackingTheSharedMenuCheckAnswersAllThreeConditions(string preset, OverlayTriggerArea area)
    {
        using var capture = new Soulcrest.App.Capture.GameCaptureService();
        using var tracking = new MapTrackingService(new(), new ProgressService(), capture);
        var settings = OverlayEditorDefaults.CreateSettings(preset) with { Enabled = true };
        settings = settings with { TriggerRules = settings.TriggerRules! with { WorldMap = OverlayTriggerRequirement.Excluded,
            EscMenu = OverlayTriggerRequirement.Excluded, MinimapMissing = OverlayTriggerRequirement.Excluded } };
        var frame = new OverlaySnapshot { TrackingAvailable = true, SessionActive = true };
        OverlayEditorLiveContext Seeing(GameView? view) => Context with { Area = area, Visual = tracking.OverlayVisualContext.With(view) };
        OverlayLiveFailedGates Gates(OverlaySettings window, GameView? view)
        {
            var visible = OverlayEditorLivePolicy.IsVisible(window, frame, Seeing(view));
            var gates = OverlayEditorLiveDiagnostics.Inputs(window, frame, Seeing(view), visible).FailedGates;
            Assert.Equal(visible, gates == OverlayLiveFailedGates.None);
            return gates;
        }
        GameView play = new(false, false, false), map = new(true, false, false), esc = new(false, true, false), pets = new(false, false, true);

        Assert.Equal(OverlayLiveFailedGates.None, Gates(settings, play));
        Assert.Equal(OverlayLiveFailedGates.WorldMapRule, Gates(settings, map)); // as with tracking: the map is a map, not a missing minimap
        Assert.Equal(OverlayLiveFailedGates.EscMenuRule | OverlayLiveFailedGates.MinimapRule, Gates(settings, esc));
        Assert.Equal(OverlayLiveFailedGates.MinimapRule, Gates(settings, pets));
        Assert.Equal(OverlayLiveFailedGates.None, Gates(settings, null));

        // "Required" works as well, and without an answer it stays unmet.
        var onMap = settings with { TriggerRules = new() { WorldMap = OverlayTriggerRequirement.Required } };
        var inMenu = settings with { TriggerRules = new() { EscMenu = OverlayTriggerRequirement.Required } };
        var covered = settings with { TriggerRules = new() { MinimapMissing = OverlayTriggerRequirement.Required } };
        foreach (var (window, shown) in new[] { (onMap, new[] { map }), (inMenu, [esc]), (covered, [esc, pets]) })
        {
            foreach (var view in new[] { play, map, esc, pets }) Assert.Equal(shown.Contains(view), Gates(window, view) == OverlayLiveFailedGates.None);
            Assert.NotEqual(OverlayLiveFailedGates.None, Gates(window, null));
        }

        // Running tracking speaks for itself, also when it has no fresh picture.
        Assert.Equal(new(), new MapVisualContextSnapshot().With(pets));
        Assert.Equal(new(false, false, false), new MapVisualContextSnapshot(false, false, false).With(pets));
    }

    [Fact]
    public void OnlySwitchedOnWindowsWithAConditionForMapMenuOrMinimapNeedALook()
    {
        Assert.False(OverlayEditorLivePolicy.NeedsView(Enabled));
        Assert.False(OverlayEditorLivePolicy.NeedsView(Enabled with { TriggerRules = new() { Foreground = OverlayTriggerRequirement.Required } }));
        foreach (var rules in new OverlayTriggerRules[] { new() { WorldMap = OverlayTriggerRequirement.Excluded },
            new() { EscMenu = OverlayTriggerRequirement.Required }, new() { MinimapMissing = OverlayTriggerRequirement.Excluded } })
        {
            Assert.True(OverlayEditorLivePolicy.NeedsView(Enabled with { TriggerRules = rules }));
            Assert.False(OverlayEditorLivePolicy.NeedsView(Enabled with { TriggerRules = rules, Enabled = false }));
        }
    }

    [Theory]
    [InlineData(WorldContextStatus.Confirmed, WorldContextKind.Instance, "Abyss", OverlayTriggerArea.Abyss)]
    [InlineData(WorldContextStatus.Confirmed, WorldContextKind.Instance, "Dungeon", OverlayTriggerArea.Instances)]
    [InlineData(WorldContextStatus.Confirmed, WorldContextKind.OpenWorld, null, OverlayTriggerArea.OpenWorld)]
    [InlineData(WorldContextStatus.Stale, WorldContextKind.Instance, "Abyss", null)]
    [InlineData(WorldContextStatus.Transitioning, WorldContextKind.OpenWorld, null, null)]
    public void AreasUseConfirmedRawWorldContext(WorldContextStatus status, WorldContextKind kind, string? category, OverlayTriggerArea? expected)
    {
        var world = new WorldContextSnapshot(status, kind, 1, null, category, null, null, null, 1, null, "fixture");
        Assert.Equal(expected, OverlayEditorLivePolicy.Area(true, world));
        Assert.Null(OverlayEditorLivePolicy.Area(false, world));
    }

    [Fact]
    public void VisualSignalsRequireAnActualFreshFrameAndCurrentRunningContext()
    {
        var now = Stopwatch.GetTimestamp();
        var signal = new MapTrackingService.OverlayVisualSignal(false, now, 4);
        Assert.Equal(false, MapTrackingService.ReadOverlayVisualSignal(signal, 4, true, false, now));
        Assert.Null(MapTrackingService.ReadOverlayVisualSignal(signal, 5, true, false, now));
        Assert.Null(MapTrackingService.ReadOverlayVisualSignal(signal, 4, false, false, now));
        Assert.Null(MapTrackingService.ReadOverlayVisualSignal(signal, 4, true, true, now));
        Assert.Null(MapTrackingService.ReadOverlayVisualSignal(signal with { CapturedAt = 0 }, 4, true, false, now));
        Assert.Null(MapTrackingService.ReadOverlayVisualSignal(signal with { CapturedAt = now + 1 }, 4, true, false, now));
        Assert.Null(MapTrackingService.ReadOverlayVisualSignal(null, 4, true, false, now));
        var expiredAt = now + TimestampDelta(MapTrackingService.OverlayVisualObservationLifetime + TimeSpan.FromMilliseconds(1));
        Assert.Null(MapTrackingService.ReadOverlayVisualSignal(signal, 4, true, false, expiredAt));
    }

    [Fact]
    public void QuietDetectionCadenceAndProcessingDelayDoNotCreateUnknownVisibilityGaps()
    {
        var quietInterval = TimeSpan.FromMilliseconds(MapTrackingService.DetectionIntervalMs(
            found: true, worldMap: false, misses: 0, motionPixels: 0, flowLost: false, stillRuns: 10));
        Assert.Equal(TimeSpan.FromSeconds(2), MapTrackingService.MaximumFrameAge);
        Assert.Equal(quietInterval + MapTrackingService.MaximumFrameAge, MapTrackingService.OverlayVisualObservationLifetime);
        var settings = Enabled with
        {
            TriggerRules = new()
            {
                Areas = [OverlayTriggerArea.OpenWorld], Foreground = OverlayTriggerRequirement.Required,
                SessionActive = OverlayTriggerRequirement.Required, WorldMap = OverlayTriggerRequirement.Excluded,
                EscMenu = OverlayTriggerRequirement.Excluded,
            },
        };
        var frame = new OverlaySnapshot { TrackingAvailable = true, SessionActive = true };
        var context = Context with { Area = OverlayTriggerArea.OpenWorld };
        var capturedAt = Stopwatch.GetTimestamp();
        var signal = new MapTrackingService.OverlayVisualSignal(false, capturedAt, 7);
        // The next idle capture is scheduled two seconds later. While its detectors
        // still process the image, the previous actual observation remains known.
        foreach (var elapsed in new[] { TimeSpan.Zero, quietInterval, quietInterval + TimeSpan.FromMilliseconds(250),
            quietInterval + MapTrackingService.MaximumFrameAge })
        {
            var observed = MapTrackingService.ReadOverlayVisualSignal(signal, 7, true, false, capturedAt + TimestampDelta(elapsed));
            Assert.Equal(false, observed);
            Assert.True(OverlayEditorLivePolicy.IsVisible(settings, frame, context with { Visual = new(observed, observed) }));
        }
        var completedAt = capturedAt + TimestampDelta(quietInterval + TimeSpan.FromMilliseconds(250));
        var openedMenu = signal with { Value = true, CapturedAt = capturedAt + TimestampDelta(quietInterval) };
        var menu = MapTrackingService.ReadOverlayVisualSignal(openedMenu, 7, true, false, completedAt);
        Assert.False(OverlayEditorLivePolicy.IsVisible(settings, frame, context with { Visual = new(false, menu) }));
        // No accepted replacement, unavailable input or changed authority still fails closed.
        var expiredAt = capturedAt + TimestampDelta(MapTrackingService.OverlayVisualObservationLifetime + TimeSpan.FromMilliseconds(1));
        var expired = MapTrackingService.ReadOverlayVisualSignal(signal, 7, true, false, expiredAt);
        Assert.Null(expired);
        Assert.False(OverlayEditorLivePolicy.IsVisible(settings, frame, context with { Visual = new(expired, expired) }));
        Assert.Null(MapTrackingService.ReadOverlayVisualSignal(null, 7, true, false, completedAt));
        Assert.Null(MapTrackingService.ReadOverlayVisualSignal(signal, 8, true, false, completedAt));
    }

    private static long TimestampDelta(TimeSpan elapsed) => (long)Math.Round(elapsed.TotalSeconds * Stopwatch.Frequency);

    [Fact]
    public void RuntimeFeedbackNeverCreatesOrChangesLayoutsAndPublishesOnlyChangedStates()
    {
        var root = Path.Combine(Path.GetTempPath(), "soulcrest-live-state-" + Guid.NewGuid().ToString("N"));
        using var service = new OverlayService(root);
        var events = 0;
        service.Changed += () => events++;
        var id = service.SelectedOverlayId;
        service.SetRuntimeState(id, true);
        service.SetRuntimeState(id, true);
        Assert.True(service.GetState(id).IsVisible);
        Assert.Equal(1, events);
        service.SetRuntimeState(id, false, "fixture error");
        Assert.True(service.GetState(id).IsError);
        Assert.False(service.GetState(id).IsVisible);
        Assert.Null(service.LoadError);
        Assert.False(Directory.Exists(root));
        service.SetRuntimeState(id, false);
        Assert.False(service.GetState(id).IsError);
    }
}
