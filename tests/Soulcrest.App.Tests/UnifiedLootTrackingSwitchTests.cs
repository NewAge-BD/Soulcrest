using System.Drawing;
using OpenCvSharp;
using Soulcrest.App.Capture;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Instances;
using Soulcrest.Core.Pets;
using Xunit;

namespace Soulcrest.App.Tests;

// User decision 2027-01-01: recordings need no minimap data, and the switch for player tracking comes first.
// These tests use the services as the app connects them, with the real tracking loop on synthetic pictures.
public sealed partial class UnifiedLootTrackerServiceTests
{
    [Fact]
    public async Task TrackingSwitchedOffOnTheMinimapStaysOffWhileLootIsRecorded()
    {
        await using var f = new TrackingFixture();
        f.Buttons.ToggleTracking();
        Assert.True(f.Tracking.Running);
        Assert.True(SpinWait.SpinUntil(() => f.Frames > 0, TimeSpan.FromSeconds(5)));
        f.Source.Drop(7, 2, 1); await f.Ready();
        Assert.True(f.Loot.SourceAvailable); // recording in a confirmed open world
        Assert.Equal(LootTrackerSessionStatus.Live, Assert.Single(f.Loot.Snapshot.Sessions).Status);

        f.Buttons.ToggleTracking();
        f.AssertOff();
        var ended = f.Tracking._loop!;
        await ended.WaitAsync(TimeSpan.FromSeconds(5));
        var frames = f.Frames;

        f.Source.Drop(7, 3, 2); await f.Ready();
        Assert.Equal(5, Assert.Single(f.Loot.Snapshot.Sessions).ItemCount);
        f.AssertOff();
        f.Settings.Update(s => s.OverlayX++); await f.Ready();
        f.AssertOff();
        f.World.Invalidate(WorldContextStatus.Transitioning, 1, "synthetic-load"); await f.Ready();
        f.Enter(200); await f.Ready();
        f.AssertOff();
        var area = f.Tracking.Region;
        f.Source.Switch(2); f.Bind(); f.Enter(100); await f.Ready();
        Assert.NotEqual(area, f.Tracking.Region); // the other character has the minimap elsewhere
        f.AssertOff();
        f.Source.Drop(7, 4, 1); f.Source.Harvest(1, new NetworkGatheringItem(8, 1)); await f.Ready();
        var session = Assert.Single(f.Loot.Snapshot.Sessions, row => row.Status == LootTrackerSessionStatus.Live);
        Assert.Equal((5, 1), (session.ItemCount, session.HarvestCount)); // counted without any position
        Assert.Empty(session.RouteSegments); Assert.Empty(session.GatherVisits);
        Assert.Equal(("", false), (session.Location, session.LocationApproximate)); // and no place is guessed
        Assert.False(f.Loot.StatusIsError); Assert.Null(f.Loot.RecordingFault);
        f.AssertOff();
        Assert.Same(ended, f.Tracking._loop);
        Assert.Equal(frames, f.Frames);

        f.Buttons.ToggleTracking();
        Assert.True(f.Tracking.Running);
        var started = f.Tracking._loop;
        Assert.NotSame(ended, started);
        f.Settings.Update(s => s.OverlayX++); f.Enter(200); await f.Ready();
        Assert.Same(started, f.Tracking._loop);
        Assert.Equal(0, f.Capture.Diagnostics.Grabs); // synthetic pictures only
    }

    [Theory]
    [InlineData(100)] // open world
    [InlineData(300)] // Abyss
    public async Task ARecordingNeverStartsTrackingThatWasOffWhenTheAppStarted(int nativeMap)
    {
        await using var f = new TrackingFixture(nativeMap);
        await f.Ready();
        f.Source.Drop(7, 2, 1); f.Source.Harvest(1, new NetworkGatheringItem(8, 1)); await f.Ready();
        Assert.Equal(3, Assert.Single(f.Loot.Snapshot.Sessions).ItemCount);
        f.AssertOff();
        Assert.Null(f.Tracking._loop);
        Assert.Equal((0, 0L), (f.Frames, f.Capture.Diagnostics.Grabs));
        Assert.False(f.Tracking.StatusIsError);
    }

    private sealed class TrackingFixture : IAsyncDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("soulcrest-tracking-switch-").FullName;
        private readonly string? _mapData = Environment.GetEnvironmentVariable("SOULCREST_MAPDATA");
        private readonly byte[]? _settings = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        private readonly string _recordings = Path.Combine(AppPaths.DataDirectory, "loot-tracker");
        private readonly bool _hadRecordings;
        private readonly ManualTime _clock = new(DateTimeOffset.UtcNow.AddSeconds(-5));
        private readonly ExplorationService _exploration;
        private readonly GameHudService _hud;
        private int _frames;
        internal int Frames => Volatile.Read(ref _frames);
        internal SettingsService Settings { get; }
        internal FakeSource Source { get; }
        internal GameCaptureService Capture { get; } = new();
        internal WorldContextService World { get; } = new(InstanceCatalog.FromJson("""
            {"schemaVersion":1,"maps":[
            {"id":100,"kind":"openWorld","soulcrestMapId":"synthetic-a","sourceRefs":["synthetic"]},
            {"id":200,"kind":"openWorld","soulcrestMapId":"synthetic-b","sourceRefs":["synthetic"]},
            {"id":300,"kind":"instance","category":"Abyss","soulcrestMapId":"synthetic-c","sourceRefs":["synthetic"]}],"dungeons":[]}
            """));
        internal MapTrackingService Tracking { get; }
        internal MinimapButtonsService Buttons { get; }
        internal UnifiedLootTrackerService Loot { get; }

        internal TrackingFixture(int nativeMap = 100)
        {
            _hadRecordings = Directory.Exists(_recordings);
            File.WriteAllText(Path.Combine(_root, "manifest.json"), """{"version":"synthetic-switch","maps":[]}""");
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _root);
            Settings = new();
            var current = Settings.Current;
            current.MapTrackingActive = false; current.MapRegion = null;
            current.LootTrackingEnabled = current.MonsterLootTrackingEnabled = current.LifeskillTrackingEnabled = current.AbyssTrackingEnabled = true;
            current.LootTrackerSmallSessionItemThreshold = 0;
            Source = new(_clock) { InInstance = nativeMap == 300 };
            _exploration = new(Path.Combine(_root, "exploration.json"), []);
            _hud = new(Settings, _exploration, () => GameHudFile.Settings(-2, (1, GameHudFile.Character(GameHudFile.Hud())),
                (2, GameHudFile.Character(GameHudFile.Hud(x: -28.25, y: 90, width: 590, height: 506)))), () => new Rectangle(0, 0, 2560, 1440));
            Bind(); Enter(nativeMap);
            var progress = new ProgressService(Path.Combine(_root, "progress.json"), new PetCatalog([]));
            Tracking = new(Settings, progress, Capture, World, _hud)
            {
                CaptureFrameForTests = (_, _) =>
                {
                    Interlocked.Increment(ref _frames);
                    GameCaptureService.GrabbedFrameAt = 0; // an old picture: the loop looks again after 250 ms
                    return new Mat(4, 4, MatType.CV_8UC3, Scalar.All(70));
                }
            };
            Buttons = new(Tracking, new MapTargetsService(), null!, Settings); // the network source serves Boss Rush only
            Loot = new(Settings, Source, Source, Source, Source, _exploration, World, Tracking, progress, startAfter: TimeSpan.Zero);
        }

        /// <summary>Waits for the recording and lets the source continue at the recording's own clock.</summary>
        internal async Task Ready() { await Loot.FlushAsync(); _clock.Advance(DateTimeOffset.UtcNow - _clock.GetUtcNow()); }
        internal void Bind() => _exploration.BindNetworkContext(new(Source.OwnCharacter!.Identity, Source.OwnCharacter.Generation, 1, _clock.GetUtcNow()));
        internal void Enter(int nativeMap) => World.ObserveOwn(nativeMap, Source.OwnCharacter!.Generation, _clock.GetUtcNow());

        internal void AssertOff()
        {
            Assert.False(Tracking.Running);
            Assert.False(Settings.Current.MapTrackingActive);
            Assert.Equal(MinimapTrackingState.Off, Buttons.State.Tracking);
        }

        public async ValueTask DisposeAsync()
        {
            await Loot.DisposeAsync();
            Buttons.Dispose(); Tracking.Dispose(); _hud.Dispose(); Capture.Dispose();
            Environment.SetEnvironmentVariable("SOULCREST_MAPDATA", _mapData);
            if (_settings is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, _settings);
            if (!_hadRecordings && Directory.Exists(_recordings)) Directory.Delete(_recordings, recursive: true);
            Directory.Delete(_root, recursive: true);
        }
    }
}
