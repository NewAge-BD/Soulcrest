using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class OverlayInteractionPanelTests : IDisposable
{
    private readonly Dictionary<string, byte[]?> _originalFiles = [];
    private readonly string _originalLanguage = UiText.Language;

    public OverlayInteractionPanelTests()
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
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
            OverlayEnabled = false, BossRushEnabled = false, BossAlertsEnabled = false,
            LevelingOverlayEnabled = false,
            CheckUpdatesOnStart = false, LootTrackingEnabled = false
        });
    }

    public void Dispose()
    {
        foreach (var (path, contents) in _originalFiles)
        {
            if (contents is null) File.Delete(path);
            else File.WriteAllBytes(path, contents);
        }
        UiText.Language = _originalLanguage;
    }

    [Theory]
    [InlineData("loot")]
    [InlineData("boss")]
    [InlineData("leveling")]
    [InlineData("alerts")]
    public Task AltInteractionChangesNativeHitTestingWithoutShowingPanelsOrSavingSettings(string field) => RunOnSta(() =>
    {
        using var main = new MainForm(); // No Show: capture and WebView startup remain inactive.
        var panel = main.Overlays.Get<Form>(field);
        var settings = main.Services.GetRequiredService<SettingsService>();
        var before = File.ReadAllBytes(AppPaths.SettingsFile);
        var changes = 0;
        settings.Changed += () => changes++;

        AssertNativeStyle(panel, clickThrough: true);
        Assert.False(panel.Visible);
        SetInteraction(panel, true);
        SetInteraction(panel, true); // Repeated polling must be idempotent.
        AssertNativeStyle(panel, clickThrough: false);
        SetInteraction(panel, false);
        SetInteraction(panel, false);
        AssertNativeStyle(panel, clickThrough: true);

        Assert.False(panel.Visible);
        Assert.False(main.Visible);
        Assert.Equal(0, changes);
        Assert.Equal(before, File.ReadAllBytes(AppPaths.SettingsFile));
    });

    private static void AssertNativeStyle(Form panel, bool clickThrough)
    {
        var style = NativeMethods.GetWindowLongPtr(panel.Handle, NativeMethods.GWL_EXSTYLE);
        Assert.Equal(clickThrough, (style & NativeMethods.WS_EX_TRANSPARENT) != 0);
        Assert.NotEqual((nint)0, style & NativeMethods.WS_EX_NOACTIVATE);
    }

    [Theory]
    [InlineData("loot")]
    [InlineData("boss")]
    [InlineData("leveling")]
    [InlineData("alerts")]
    public Task AltInteractionSurvivesWinFormsStyleRefreshAndHandleRecreation(string field) => RunOnSta(() =>
    {
        using var main = new MainForm();
        var panel = main.Overlays.Get<Form>(field);
        _ = panel.Handle;
        SetInteraction(panel, true);
        panel.UpdateStyles();
        AssertNativeStyle(panel, clickThrough: false);
        panel.RecreateHandle();
        AssertNativeStyle(panel, clickThrough: false);
        SetInteraction(panel, false);
        panel.UpdateStyles();
        AssertNativeStyle(panel, clickThrough: true);
    });

    private static void SetInteraction(Form panel, bool enabled)
    {
        switch (panel)
        {
            case PetOverlayForm pet: pet.SetInteractionEnabled(enabled); break;
            case BossOverlayForm boss: boss.SetInteractionEnabled(enabled); break;
            case LevelingOverlayForm leveling: leveling.SetInteractionEnabled(enabled); break;
            case AlertsOverlayForm alerts: alerts.SetInteractionEnabled(enabled); break;
            default: throw new InvalidOperationException("Unexpected overlay panel.");
        }
    }

    [RequiresTheory(TestRequirement.InteractiveDesktop)]
    [InlineData("loot")]
    [InlineData("boss")]
    [InlineData("leveling")]
    [InlineData("alerts")]
    public Task WindowsRoutesPointerToThePanelOnlyWhileInteractionIsEnabled(string field) => RunOnSta(() =>
    {
        using var main = new MainForm();
        var panel = main.Overlays.Get<Form>(field);
        var area = (Screen.AllScreens.FirstOrDefault(screen => !screen.Primary) ?? Screen.PrimaryScreen!).WorkingArea;
        using var behind = new PassiveTestBackground
        {
            FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, TopMost = true,
            StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(area.Left + 40, area.Top + 40, 400, 200)
        };
        behind.Show();
        panel.Bounds = behind.Bounds;
        if (panel is PetOverlayForm pet)
        {
            var settings = main.Services.GetRequiredService<SettingsService>();
            settings.Current.OverlayEnabled = true;
            settings.Current.OverlayX = behind.Left;
            settings.Current.OverlayY = behind.Top;
            var progress = main.Services.GetRequiredService<ProgressService>();
            progress._recent.Insert(0,
                new(DateTimeOffset.Now, "synthetic-pointer-pet", 1, "network", "synthetic notification"));
            pet.RefreshLayout();
        }
        if (panel is AlertsOverlayForm strip)
        {
            // Choose a known icon explicitly and probe its filled brow above the transparent mouth.
            main._settings.Current.TimerOverlayTimerIds = ["event:catalog:shugo"];
            // A per-pixel strip has no hit surface until its real selected timers are presented.
            _ = strip.Handle;
            strip.RefreshPanel();
            Assert.True(strip.Visible);
            strip.Location = behind.Location;
        }
        panel.Show();
        panel.Update();
        // A background-free strip receives unlocked input only on its visible icon/text pixels.
        var localPoint = panel is AlertsOverlayForm ? new Point(22, 15) : new Point(70, 30);
        var point = panel.PointToScreen(localPoint);
        Assert.Equal(behind.Handle, WindowHit.At(point));
        SetInteraction(panel, true);
        var hit = WindowHit.At(point);
        Assert.True(panel.Handle == hit, $"{field}: expected {panel.Handle}, actual {hit}, behind {behind.Handle}; bounds {panel.Bounds}, client {panel.ClientSize}, dpi {panel.DeviceDpi}, point {point}, origin {panel.PointToScreen(Point.Empty)}, style {NativeMethods.GetWindowLongPtr(panel.Handle, NativeMethods.GWL_EXSTYLE)}");
        Assert.Equal((nint)NativeMethods.MA_NOACTIVATE,
            SendMessage(panel.Handle, NativeMethods.WM_MOUSEACTIVATE, behind.Handle, 0));
        panel.UpdateStyles();
        Assert.Equal(panel.Handle, WindowHit.At(point));
        SetInteraction(panel, false);
        Assert.Equal(behind.Handle, WindowHit.At(point));
    });

    [Theory]
    [InlineData((int)Keys.LMenu)]
    [InlineData((int)Keys.RMenu)]
    [InlineData((int)Keys.Menu)]
    public void EitherAltKeyEnablesInteractionOnlyWhileCurrentlyDown(int key)
    {
        Assert.True(OverlayInteraction.IsAltDown(value => value == key ? unchecked((short)0x8000) : (short)0));
        Assert.False(OverlayInteraction.IsAltDown(value => value == key ? (short)1 : (short)0));
        Assert.False(OverlayInteraction.IsAltDown(_ => 0));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    public void AStaleRawReleaseCannotOverrideAPressedKey(bool? observed, bool queried, bool held) =>
        Assert.Equal(held, OverlayInteraction.ResolveHeld(observed, queried));

    [Fact]
    public Task RawInputRegistrationFollowsTheRecreatedHostWindow() => RunOnSta(() =>
    {
        using var main = new MainForm();
        main._overlaysStarted = true;
        var original = main.Handle;
        Assert.Equal(original, RegisteredKeyboardTarget());
        main.RecreateHandle();
        Assert.NotEqual(original, main.Handle);
        Assert.Equal(main.Handle, RegisteredKeyboardTarget());
    });

    private static nint RegisteredKeyboardTarget()
    {
        uint count = 0;
        var size = (uint)Marshal.SizeOf<OverlayRawInputDevice>();
        Assert.Equal(0u, GetRegisteredRawInputDevices(0, ref count, size));
        var buffer = Marshal.AllocHGlobal(checked((int)(count * size)));
        try
        {
            var copied = GetRegisteredRawInputDevices(buffer, ref count, size);
            Assert.NotEqual(uint.MaxValue, copied);
            for (var index = 0; index < copied; index++)
            {
                var device = Marshal.PtrToStructure<OverlayRawInputDevice>(buffer + checked(index * (int)size));
                if (device.UsagePage == 1 && device.Usage == 6) return device.Target;
            }
            throw new InvalidOperationException("No registered keyboard input target.");
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("user32.dll")]
    private static extern uint GetRegisteredRawInputDevices(nint devices, ref uint count, uint size);

    [Theory]
    [InlineData("aion2")]
    [InlineData("soulcrest-legacy")]
    public Task RawAltEnablesNativeLevelingButtonsAndDragAndReleaseCancelsInput(string theme) => RunOnSta(() =>
    {
        new SettingsService().Update(settings => settings.OverlayTheme = theme);
        RouteFile.Save(AppPaths.RoutesFile, new[]
        {
            new SavedRoute("input-test", "Input test",
                [new RouteStop("altgard", 100, 200, "First", "NPCs", null),
                    new RouteStop("altgard", 200, 300, "Second", "NPCs", null)],
                Category: LevelingRouteStyle.Category)
        });
        var keyboard = OverlayInteraction.Keyboard;
        try
        {
            using var main = new MainForm();
            var targets = main.Services.GetRequiredService<MapTargetsService>();
            var settings = main.Services.GetRequiredService<SettingsService>();
            settings.Current.LevelingOverlayEnabled = true;
            targets.StartRoute("input-test");
            var panel = main.Overlays.Get<LevelingOverlayForm>("leveling");
            _ = panel.Handle;
            panel.RefreshPanel();
            keyboard.ProcessKeyboard(1, OverlayKeyboardInput.AltKey, 0x38, 0);
            main.SetOverlayInteractionEnabled(OverlayInteraction.IsAltHeld);
            var snapshot = panel._snapshot!;
            var button = LevelingOverlayForm.ButtonBounds(LevelingOverlayAction.Next, snapshot.Window.Count, OverlayThemeDefinition.Resolve(theme));
            var click = new Point((int)button.X + 10, (int)button.Y + 10);
            SendMessage(panel.Handle, 0x0201, 1, MousePoint(click));
            SendMessage(panel.Handle, 0x0202, 0, MousePoint(click));
            Assert.Equal(new RouteProgress(1, 2), targets.GetRouteProgress("input-test"));

            var before = panel.Location;
            SendMessage(panel.Handle, 0x0201, 1, MousePoint(new Point(30, 30)));
            SendMessage(panel.Handle, 0x0200, 1, MousePoint(new Point(70, 60)));
            Assert.Equal(new Point(before.X + 40, before.Y + 30), panel.Location);
            keyboard.ProcessKeyboard(1, OverlayKeyboardInput.AltKey, 0x38, OverlayKeyboardInput.KeyBreak);
            main.SetOverlayInteractionEnabled(OverlayInteraction.IsAltHeld);
            Assert.False(panel.Capture);
            Assert.Equal(panel.Left, settings.Current.LevelingOverlayX);
            Assert.Equal(panel.Top, settings.Current.LevelingOverlayY);
            SendMessage(panel.Handle, 0x0201, 1, MousePoint(click));
            SendMessage(panel.Handle, 0x0202, 0, MousePoint(click));
            Assert.Equal(new RouteProgress(1, 2), targets.GetRouteProgress("input-test"));
        }
        finally { keyboard.Stop(); }
    });

    private static nint MousePoint(Point point) => (nint)((point.Y << 16) | (point.X & 0xffff));

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, int message, nint wParam, nint lParam);

    /// <summary>Own hit-test surface that never activates or takes keyboard focus.</summary>
    private sealed class PassiveTestBackground : Form
    {
        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= NativeMethods.WS_EX_NOACTIVATE;
                return parameters;
            }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == NativeMethods.WM_MOUSEACTIVATE)
            {
                message.Result = NativeMethods.MA_NOACTIVATE;
                return;
            }
            base.WndProc(ref message);
        }
    }

    private static async Task RunOnSta(Action action)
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
