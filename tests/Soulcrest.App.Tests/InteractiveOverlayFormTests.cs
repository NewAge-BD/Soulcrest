using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>What every lockable overlay can rely on: lock, Alt, hiding, dragging and scaling, driven by real mouse messages.</summary>
[Collection("Settings file")]
public sealed class InteractiveOverlayFormTests : IDisposable
{
    private const int MouseMove = 0x0200, MouseDown = 0x0201, MouseUp = 0x0202;
    private static readonly Point Inside = new(100, 50);
    private readonly byte[]? _settingsFile = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;

    public void Dispose()
    {
        if (_settingsFile is null) File.Delete(AppPaths.SettingsFile);
        else File.WriteAllBytes(AppPaths.SettingsFile, _settingsFile);
    }

    [Fact]
    public Task ADragMovesTheUnlockedWindowAndIsSavedOnceOnRelease() => RunSta(panel =>
    {
        panel.Mouse(MouseDown, Inside);
        panel.Mouse(MouseMove, new(140, 70));
        Assert.Equal(new Point(0, 0), panel.Location);
        panel.Mouse(MouseUp, Inside);

        panel.ToggleManualInteractionFromHotkey();
        panel.Mouse(MouseDown, Inside);
        panel.Mouse(MouseMove, new(140, 70));
        Assert.Equal(new Point(40, 20), panel.Location);
        Assert.Empty(panel.Saved);
        panel.Mouse(MouseUp, Inside);
        panel.Mouse(MouseMove, new(180, 90));
        Assert.Equal(new Point(40, 20), panel.Location);
        Assert.Equal([(new Point(40, 20), 1d)], panel.Saved);
    });

    [Theory]
    [InlineData(2, 2, -40, -20, -40, -20)]
    [InlineData(197, 2, 40, -20, 0, -20)]
    [InlineData(2, 97, -40, 20, -40, 0)]
    [InlineData(197, 97, 40, 20, 0, 0)]
    [InlineData(197, 97, 40, 0, 0, 0)]
    [InlineData(197, 97, 0, 20, 0, 0)]
    public Task ACornerScalesTheWindowWhileTheOppositeCornerStaysPut(int x, int y, int dx, int dy, int left, int top) => RunSta(panel =>
    {
        panel.ToggleManualInteractionFromHotkey();
        panel.MouseOnScreen = new(500, 500);
        panel.Mouse(MouseDown, new(x, y));
        panel.MouseOnScreen = new(500 + dx, 500 + dy);
        panel.Mouse(MouseMove, new(x, y));
        Assert.Equal(new Rectangle(left, top, 240, 120), panel.Bounds);
        panel.Mouse(MouseUp, new(x, y));
        Assert.Equal([(new Point(left, top), 1.2)], panel.Saved);
    });

    [Fact]
    public Task ReleasingAltEndsTheGestureAndSavesItOnce() => RunSta(panel =>
    {
        panel.Alt(true);
        Assert.False(OverlayInput.ClickThrough(panel));
        panel.Mouse(MouseDown, Inside);
        panel.Mouse(MouseMove, new(110, 60));
        panel.Alt(false);
        panel.Alt(false);
        Assert.True(OverlayInput.ClickThrough(panel));
        Assert.False(panel.Capture);
        Assert.Equal([(new Point(10, 10), 1d)], panel.Saved);
    });

    [Fact]
    public Task AMissedAltReleaseIsCaughtUpByTheNextMouseMessage() => RunSta(panel =>
    {
        panel.Alt(true);
        panel.Mouse(MouseDown, Inside);
        panel.AltDown = false;
        panel.Mouse(MouseMove, new(140, 70));
        Assert.True(panel.Locked);
        Assert.False(panel.Capture);
        Assert.Equal([(new Point(0, 0), 1d)], panel.Saved);
    });

    [Fact]
    public Task AnExplicitLockWinsOverAHeldAltKeyUntilItIsReleased() => RunSta(panel =>
    {
        panel.Alt(true);
        panel.ToggleManualInteraction();
        panel.Alt(true);
        Assert.True(OverlayInput.ClickThrough(panel));
        panel.Alt(false);
        panel.Alt(true);
        Assert.False(OverlayInput.ClickThrough(panel));
    });

    [Theory]
    [InlineData("placement")]
    [InlineData("foreground")]
    public Task HidingForTheHostDropsAGestureWithoutSaving(string reason) => RunSta(panel =>
    {
        panel.ToggleManualInteractionFromHotkey();
        panel.Mouse(MouseDown, Inside);
        panel.Mouse(MouseMove, new(140, 70));
        SetHidden(panel, reason, true);
        Assert.False(panel.Capture);
        SetHidden(panel, reason, false);
        panel.ToggleManualInteractionFromHotkey();
        panel.Mouse(MouseMove, new(180, 90));
        panel.Mouse(MouseUp, Inside);
        Assert.Equal(new Point(40, 20), panel.Location);
        Assert.Empty(panel.Saved);
    });

    [Fact]
    public Task AGameMenuOpeningDuringADragKeepsTheWindowWhereItIs() => RunSta(panel =>
    {
        panel.ToggleManualInteractionFromHotkey();
        panel.Mouse(MouseDown, Inside);
        panel.Mouse(MouseMove, new(140, 70));
        panel.SetSuppressed(true);
        Assert.False(panel.Capture);
        Assert.Equal([(new Point(40, 20), 1d)], panel.Saved);
    });

    [Theory]
    [InlineData("placement")]
    [InlineData("foreground")]
    [InlineData("context")]
    public Task AHiddenWindowStaysHiddenAndNeedsAFreshAltPressAfterwards(string reason) => RunSta(panel =>
    {
        panel.ToggleManualInteractionFromHotkey();
        panel.Alt(true);
        SetHidden(panel, reason, true);
        panel.Show();
        panel.ToggleManualInteractionFromHotkey();
        panel.Alt(true);
        Assert.False(panel.Visible);
        Assert.False(panel.LockButton.Visible);
        Assert.True(OverlayInput.ClickThrough(panel));

        SetHidden(panel, reason, false);
        Assert.True(panel.Visible);
        Assert.True(panel.LockButton.Visible);
        panel.Alt(true);
        Assert.True(OverlayInput.ClickThrough(panel));
        panel.Alt(false);
        panel.Alt(true);
        Assert.False(OverlayInput.ClickThrough(panel));
    });

    [Fact]
    public Task EveryReasonForHidingCountsOnItsOwn() => RunSta(panel =>
    {
        string[] reasons = ["placement", "foreground", "context"];
        foreach (var reason in reasons) SetHidden(panel, reason, true);
        foreach (var reason in reasons)
        {
            Assert.False(panel.Visible);
            SetHidden(panel, reason, false);
        }
        Assert.True(panel.Visible);
    });

    [Fact]
    public Task TheRecordingSettingReachesTheWindowAndItsLock() => RunSta(panel =>
    {
        Assert.Equal(NativeMethods.WDA_EXCLUDEFROMCAPTURE, Affinity(panel));
        Assert.Equal(NativeMethods.WDA_EXCLUDEFROMCAPTURE, Affinity(panel.LockButton));
        panel.Settings.Current.OverlaysInRecordings = true;
        panel.Refreshed();
        Assert.Equal(NativeMethods.WDA_NONE, Affinity(panel));
        Assert.Equal(NativeMethods.WDA_NONE, Affinity(panel.LockButton));
    });

    [Fact]
    public Task ClicksNeverTakeTheFocusFromTheGame() => RunSta(panel =>
        Assert.Equal((nint)NativeMethods.MA_NOACTIVATE, SendMessage(panel.Handle, NativeMethods.WM_MOUSEACTIVATE, 0, 0)));

    private static void SetHidden(InteractiveOverlayForm panel, string reason, bool hidden)
    {
        if (reason == "placement") panel.SetPlacementHidden(hidden);
        else if (reason == "foreground") panel.SetForegroundSuppressed(hidden);
        else panel.SetSuppressed(hidden);
    }

    private static uint Affinity(Form window)
    {
        Assert.True(GetWindowDisplayAffinity(window.Handle, out var affinity));
        return affinity;
    }

    private static async Task RunSta(Action<Sample> action)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var settings = new SettingsService();
                settings.Current.OverlaysInRecordings = false;
                using var panel = new Sample(settings);
                panel.Show();
                action(panel);
                completed.SetResult();
            }
            catch (Exception error) { completed.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    /// <summary>The smallest overlay: a 200 × 100 window without any content.</summary>
    private sealed class Sample : ResizableOverlayForm
    {
        internal Sample(SettingsService settings) : base(settings)
        {
            _scale = 1;
            Bounds = new(Point.Empty, MeasureWindow());
        }
        internal SettingsService Settings => _settings;
        internal List<(Point Location, double Scale)> Saved { get; } = [];
        internal bool AltDown;
        internal Point MouseOnScreen;
        internal void Alt(bool down) { AltDown = down; SetInteractionEnabled(down); }
        internal void Mouse(int message, Point point) =>
            SendMessage(Handle, message, message == InteractiveOverlayFormTests.MouseUp ? 0 : 1, (point.Y << 16) | (point.X & 0xffff));
        internal void Refreshed() => ApplyRecordingVisibility();

        private protected override bool AltHeld => AltDown;
        private protected override Point Pointer => MouseOnScreen;
        private protected override Rectangle LockBounds() => new(170, 5, 20, 20);
        private protected override Size MeasureWindow() => new((int)Math.Round(200 * _scale), (int)Math.Round(100 * _scale));
        private protected override double NormalizeScale(double scale) => Math.Clamp(scale, .5, 2);
        private protected override void SavePlacement(AppSettings settings, Point location, double scale) => Saved.Add((location, scale));
        internal override void RefreshOverlay() { if (!Hidden) Show(); }
        private protected override void RedrawOverlay() { }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
}
