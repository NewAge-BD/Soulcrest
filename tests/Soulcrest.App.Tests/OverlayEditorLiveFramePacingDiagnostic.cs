using System.Diagnostics;
using System.Drawing;
using Microsoft.Extensions.DependencyInjection;
using Soulcrest.App.Overlay;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Xunit;
using Xunit.Abstractions;

namespace Soulcrest.App.Tests;

/// <summary>Opt-in: production host, renderer and layered windows with synthetic drops, placed outside every monitor.</summary>
[Collection("Settings file")]
public sealed class OverlayEditorLiveFramePacingDiagnostic(ITestOutputHelper output)
{
    [DiagnosticTheory]
    [Trait("Category", "Diagnostic")]
    [InlineData(1)]
    [InlineData(2)]
    public Task AnimatedLootWindowsKeepTheirFrameRateThroughRegularValueUpdates(int windows) => OverlayEditorNativeTestHarness.RunSta(async () =>
    {
        OverlayEditorNativeTestHarness.ValidateIsolation(); OverlayEditorNativeTestHarness.EnsureFrameworkAssets();
        var services = new ServiceCollection(); services.AddLogging(); services.AddWindowsFormsBlazorWebView();
        await using var provider = services.BuildServiceProvider();
        var root = Path.Combine(Path.GetTempPath(), "Soulcrest-frame-pacing-" + Guid.NewGuid().ToString("N"));
        var probes = new List<Probe>();
        try
        {
            using var editor = new OverlayService(root, new OverlayCollectionSettings());
            for (var index = 0; index < windows; index++)
            {
                if (index > 0) await editor.CreateOverlayAsync("Second");
                await editor.SaveAsync(editor.Settings with
                {
                    Enabled = true, Width = 360, Height = 440, Scale = .975,
                    Widgets = [OverlayCatalog.CreateWidget("drop-list") with { Width = 360, Height = 440 }],
                });
            }
            using var owner = new Control(); _ = owner.Handle;
            using var source = new Source();
            OverlayMonitor monitor = new("outside", "Outside", new(-30000, -30000, 2560, 1440), new(-30000, -30000, 2560, 1400));
            using var host = new OverlayEditorLiveHostCoordinator(owner, editor, source, new OverlayEditorLiveRenderer(provider),
                (_, _) => true, () => [monitor], () => monitor, () => false,
                () => { var probe = new Probe(new OverlayEditorLiveWindow()); probes.Add(probe); return probe; });
            host.Start();
            var ready = Stopwatch.StartNew();
            while ((probes.Count < windows || probes.Any(probe => probe.Frames.Count < 5)) && ready.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(50);
            Assert.All(probes, probe => Assert.True(probe.Frames.Count >= 5));
            foreach (var probe in probes) probe.Frames.Clear();
            var uiGaps = new List<double>();
            var cpu = Process.GetCurrentProcess().TotalProcessorTime;
            var measured = Stopwatch.StartNew();
            var last = Stopwatch.GetTimestamp();
            using var heartbeat = new System.Windows.Forms.Timer { Interval = 15 };
            heartbeat.Tick += (_, _) => { uiGaps.Add(Stopwatch.GetElapsedTime(last).TotalMilliseconds); last = Stopwatch.GetTimestamp(); };
            heartbeat.Start();
            for (var second = 0; second < 8; second++) { await Task.Delay(1000); source.Advance(); }
            measured.Stop();
            var load = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds / measured.Elapsed.TotalSeconds;
            foreach (var probe in probes)
            {
                var gaps = probe.Frames.Zip(probe.Frames.Skip(1), (a, b) => Stopwatch.GetElapsedTime(a, b).TotalMilliseconds).Order().ToArray();
                output.WriteLine("windows {0}: {1:0.0} fps, gap median {2:0.0} p95 {3:0.0} max {4:0.0} ms, hides {5}", windows,
                    probe.Frames.Count / measured.Elapsed.TotalSeconds, gaps[gaps.Length / 2], gaps[(int)(gaps.Length * .95)], gaps[^1], probe.Hides);
                output.WriteLine("  longest pause pixel change of 255: {0}", string.Join(" ", probe.PauseChanges));
                output.WriteLine("  longest fps gaps (at ms): {0}", string.Join("  ", probe.Frames.Zip(probe.Frames.Skip(1),
                    (a, b) => (At: Stopwatch.GetElapsedTime(probe.Frames[0], a).TotalMilliseconds, Gap: Stopwatch.GetElapsedTime(a, b).TotalMilliseconds))
                    .OrderByDescending(gap => gap.Gap).Take(5).Select(gap => $"{gap.Gap:0} @{gap.At:0}")));
            }
            output.WriteLine("host CPU {0:P0} of one core; UI timer gap p95 {1:0.0} max {2:0.0} ms", load,
                uiGaps.Order().ElementAt((int)(uiGaps.Count * .95)), uiGaps.Max());
            if (Environment.GetEnvironmentVariable("SOULCREST_FRAME_PACING_PNG") is { Length: > 0 } path) probes[0].Save(path);
            Assert.All(probes, probe => Assert.Equal(0, probe.Hides));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    });

    private sealed class Source : IOverlayEditorPresentationSource
    {
        private OverlaySnapshot _frame = OverlaySnapshot.DemoFor("en") with { ItemAnimationsEnabled = true };
        public event Action? Changed;
        internal void Advance()
        {
            _frame = _frame with { ClockUtcNow = _frame.ClockUtcNow.AddSeconds(1), SessionElapsed = _frame.SessionElapsed + TimeSpan.FromSeconds(1) };
            Changed?.Invoke();
        }
        public OverlaySnapshot Capture(bool examples = false, string? language = null) => _frame;
        public IDisposable Acquire(bool examples = false, bool market = false) => new Lease();
        public void Dispose() { }
        private sealed class Lease : IDisposable { public void Dispose() { } }
    }

    private sealed class Probe(OverlayEditorLiveWindow window) : IOverlayEditorLiveSurface
    {
        internal List<long> Frames { get; } = [];
        internal int Hides { get; private set; }
        public bool Visible => window.Visible;
        public event Action? GeometryInvalidated { add => window.GeometryInvalidated += value; remove => window.GeometryInvalidated -= value; }
        public event Action<bool>? LockRequested { add => window.LockRequested += value; remove => window.LockRequested -= value; }
        public event Action<OverlayLivePlacement>? PlacementCompleted { add => window.PlacementCompleted += value; remove => window.PlacementCompleted -= value; }
        public void HideFrame() { if (window.Visible) Hides++; window.HideFrame(); }
        public void ShowFrame(Bitmap image, Rectangle bounds, bool visibleInRecordings)
        {
            window.ShowFrame(image, bounds, visibleInRecordings);
            var now = Stopwatch.GetTimestamp();
            // A pause only matters when it hid movement: compare the pixels on both sides.
            if (_previous?.Size == image.Size && Frames.Count > 0 && Stopwatch.GetElapsedTime(Frames[^1], now).TotalMilliseconds > 150)
                PauseChanges.Add(LargestDifference(_previous, image));
            Frames.Add(now);
            _previous?.Dispose(); _previous = new Bitmap(image);
        }
        private Bitmap? _previous;
        internal void Save(string path) => _previous?.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        internal List<int> PauseChanges { get; } = [];
        private static int LargestDifference(Bitmap left, Bitmap right)
        {
            var largest = 0;
            for (var y = 0; y < left.Height; y += 2)
                for (var x = 0; x < left.Width; x += 2)
                {
                    var a = left.GetPixel(x, y); var b = right.GetPixel(x, y);
                    largest = Math.Max(largest, Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B))));
                }
            return largest;
        }
        public void ConfigureInteraction(OverlayInstance instance, Size logicalSize, OverlayMonitor monitor, string themeId, double? displayedScale = null) =>
            window.ConfigureInteraction(instance, logicalSize, monitor, themeId, displayedScale);
        public void CompletePlacement(string? error) => window.CompletePlacement(error);
        public void CompleteLock(string? error) => window.CompleteLock(error);
        public void Dispose() { _previous?.Dispose(); window.Dispose(); }
    }
}
