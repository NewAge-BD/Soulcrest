using System.Drawing;
using System.Windows.Forms;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>What the overlay windows of the host receive. The real windows are covered by OverlayPlacementPresentationTests.</summary>
public sealed class OverlayWindowsTests
{
    private static readonly OverlayContext Menu = new(true, true, false, true, false);

    [Fact]
    public Task EveryOverlayIsHiddenShownAgainAndClosed() => RunSta(() =>
    {
        Plain[] windows = [new Interactive(), new Context(), new Plain()];
        using var overlays = Overlays(("loot", windows[0]), ("map", windows[1]), ("merchant", windows[2]));

        overlays.SetForegroundSuppressed(true);
        overlays.SetPlacementHidden(true);
        Assert.All(windows, window => Assert.True(window is { ForegroundSuppressed: true, PlacementHidden: true }));

        overlays.SetForegroundSuppressed(false);
        overlays.SetPlacementHidden(false);
        Assert.All(windows, window => Assert.True(window is { ForegroundSuppressed: false, PlacementHidden: false }));

        overlays.Close();
        Assert.All(windows, window => Assert.True(window.IsDisposed));
    });

    [Fact]
    public Task LaterOverlaysReappearOnTopOfEarlierOnes() => RunSta(() =>
    {
        var reappeared = new List<string>();
        using var overlays = Overlays(
            ("loot", new Plain { Reappeared = () => reappeared.Add("loot") }),
            ("map", new Plain { Reappeared = () => reappeared.Add("map") }));
        overlays.SetForegroundSuppressed(true);

        overlays.SetForegroundSuppressed(false);

        Assert.Equal(["loot", "map"], reappeared);
    });

    [Fact]
    public Task HoldingAltUnlocksOverlaysUntilItIsReleased() => RunSta(() =>
    {
        var loot = new Interactive();
        using var overlays = Overlays(("loot", loot), ("merchant", new Plain()));

        overlays.SetInteractionEnabled(true);
        Assert.True(loot.Interaction);
        overlays.SetInteractionEnabled(false);
        Assert.False(loot.Interaction);
    });

    [Theory] // By default the pet overlay hides in menus and on the world map; boss spawns stay visible everywhere.
    [InlineData("nothing open", false, false, false)]
    [InlineData("menu", true, false, true)]
    [InlineData("world map", true, false, false)]
    [InlineData("menu without tracking", false, false, false)]
    [InlineData("game not observed", false, false, true)]
    public Task ContextUsesEachOverlaysOwnRulesAndTheMapFollowsOnlyItsMenu(string situation, bool lootHidden, bool bossHidden, bool mapHidden) => RunSta(() =>
    {
        var playing = new OverlayContext(true, true, false, false, false);
        var context = situation switch
        {
            "nothing open" => playing,
            "menu" => playing with { EscMenuOpen = true },
            "world map" => playing with { WorldMapOpen = true },
            "menu without tracking" => playing with { EscMenuOpen = true, TrackingRunning = false },
            _ => playing with { TrackingRunning = false, VisualObservationSuspended = true }
        };
        var (loot, boss, map) = (new Interactive(), new Interactive(), new Context());
        using var overlays = Overlays(("loot", loot), ("boss", boss), ("map", map), ("merchant", new Plain()));

        overlays.ApplyContext(new AppSettings(), context);

        Assert.Equal((lootHidden, bossHidden, mapHidden), (loot.Suppressed, boss.Suppressed, map.Suppressed));
    });

    [Fact]
    public Task HotkeyTogglesOnlyTheNamedVisibleLock() => RunSta(() =>
    {
        var (loot, boss) = (new Interactive(), new Interactive());
        using var overlays = Overlays(("loot", loot), ("boss", boss), ("map", new Context()));

        overlays.ToggleManualInteraction("loot");
        Assert.False(loot.Unlocked); // hidden: nothing to unlock

        loot.Show();
        boss.Show();
        overlays.ToggleManualInteraction("loot");
        overlays.ToggleManualInteraction("map"); // has no lock
        overlays.ToggleManualInteraction("unknown");
        Assert.True(loot.Unlocked);
        Assert.False(boss.Unlocked);
    });

    [Fact]
    public Task StartRunsTheOverlaysOwnStartOrPreparesItsHiddenWindow() => RunSta(() =>
    {
        var started = 0;
        var boss = new Interactive();
        using var overlays = new OverlayWindows(
            OverlayWindow.Of("boss", boss), OverlayWindow.Of("merchant", new Plain(), () => started++));

        overlays.Start();

        Assert.True(boss is { IsHandleCreated: true, Visible: false });
        Assert.Equal(1, started);
    });

    [Fact]
    public Task DiagnosisReceivesTheStateOfEveryWindow() => RunSta(() =>
    {
        var loot = new Interactive();
        var runtime = new DiagnosticOverlayRuntime();
        using var overlays = Overlays(("loot", loot), ("merchant", new Plain()));

        loot.Show();
        overlays.Observe(runtime);
        Assert.True(runtime.Get("loot") is { Visible: true, HandleCreated: true, Disposed: false });
        Assert.True(runtime.Get("merchant") is { Visible: false, HandleCreated: false, Disposed: false });

        overlays.Dispose();
        overlays.Observe(runtime);
        Assert.True(runtime.Get("loot") is { Visible: false, Disposed: true });
    });

    [Fact]
    public Task AnOverlayCannotBeListedTwice() => RunSta(() =>
    {
        using var first = new Plain();
        using var second = new Plain();
        Assert.Throws<ArgumentException>(() => Overlays(("merchant", first), ("merchant", second)));
    });

    private static OverlayWindows Overlays(params (string Id, Plain Window)[] windows) =>
        new([.. windows.Select(window => OverlayWindow.Of(window.Id, window.Window))]);

    private class Plain : Form, IOverlayWindow
    {
        public Plain()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(-4000, -4000, 10, 10);
        }

        public bool PlacementHidden { get; private set; }
        public bool ForegroundSuppressed { get; private set; }
        internal Action? Reappeared;
        protected override bool ShowWithoutActivation => true;
        public void SetPlacementHidden(bool hidden) => PlacementHidden = hidden;

        public void SetForegroundSuppressed(bool suppressed)
        {
            if (ForegroundSuppressed && !suppressed) Reappeared?.Invoke();
            ForegroundSuppressed = suppressed;
        }
    }

    private class Context : Plain, IContextOverlayWindow
    {
        public bool Suppressed { get; private set; }
        public void SetSuppressed(bool suppressed) => Suppressed = suppressed;
    }

    private sealed class Interactive : Context, IInteractiveOverlayWindow
    {
        public bool Interaction { get; private set; }
        public bool Unlocked { get; private set; }
        public void SetInteractionEnabled(bool enabled) => Interaction = enabled;
        public void ToggleManualInteractionFromHotkey() => Unlocked = !Unlocked;
    }

    private static Task RunSta(Action action)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); completed.SetResult(); }
            catch (Exception error) { completed.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completed.Task;
    }
}
