using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>Unshown host and isolated test data: no capture, WebView startup or game input.</summary>
[Collection("Settings file")]
public sealed class OverlayPlacementPresentationTests : IDisposable
{
    private readonly Dictionary<string, byte[]?> _backups = [];
    private readonly string _language = UiText.Language;

    public OverlayPlacementPresentationTests()
    {
        Assert.StartsWith(Path.GetTempPath(), AppPaths.DataDirectory, StringComparison.OrdinalIgnoreCase);
        Directory.CreateDirectory(AppPaths.DataDirectory);
        foreach (var path in new[]
        {
            AppPaths.SettingsFile, AppPaths.RoutesFile, AppPaths.LegacyRoutesFile, AppPaths.TargetsFile,
            Path.Combine(AppPaths.DataDirectory, "exploration.json"), AppPaths.ProgressFile,
            Path.Combine(AppPaths.DataDirectory, "leveling-progress.json")
        })
        {
            _backups.Add(path, File.Exists(path) ? File.ReadAllBytes(path) : null);
            File.Delete(path);
        }
        JsonFile.Save(AppPaths.SettingsFile, new AppSettings
        {
            OverlayEnabled = true, OverlayX = 100, OverlayY = 100,
            BossRushEnabled = true, BossOverlayEnabled = true, BossOverlayVisible = true,
            BossAlertsEnabled = false, BossAlertSound = false,
            LevelingOverlayEnabled = true, EventTimelineOverlayEnabled = true,
            TimerOverlayTimerIds = ["event:catalog:shugo"],
            CheckUpdatesOnStart = false, LootTrackingEnabled = false, OverlayShowMode = "always"
        });
    }

    [Theory]
    [InlineData("foreground", false, true)]
    [InlineData("foreground", true, false)]
    [InlineData("always", false, false)]
    [InlineData("always", true, false)]
    public Task HostAppliesTheSharedForegroundChoiceToEveryOverlay(string mode, bool foreground, bool suppressed) => RunSta(() =>
    {
        using var host = new MainForm();
        var settings = host.Services.GetRequiredService<SettingsService>();
        settings.Current.OverlayShowMode = mode;
        SeedPetNotification(host);
        var before = File.ReadAllBytes(AppPaths.SettingsFile);
        foreach (var id in host.Overlays.Ids) host.Overlays.Get<Form>(id).Show();
        Assert.True(host.Overlays.Get<Form>("loot").Visible);

        host.UpdateForegroundVisibility(foreground);

        if (suppressed) Assert.All(host.Overlays.Ids, id => Assert.False(host.Overlays.Get<Form>(id).Visible, id));
        else Assert.True(host.Overlays.Get<Form>("loot").Visible);
        Assert.Equal(before, File.ReadAllBytes(AppPaths.SettingsFile));
    });

    [Fact]
    public Task HostManagesEveryRegisteredOverlayAccordingToItsSettings() => RunSta(() =>
    {
        using var host = new MainForm();
        SeedPetNotification(host);
        Assert.Empty(OverlayRegistry.All.Select(overlay => overlay.Id).Except(host.Overlays.Ids));

        var lockable = OverlayHotkeys.Actions.Where(action => action.Unlock)
            .Select(action => host.Overlays.Get<Form>(action.Id[..^".unlock".Length])).ToArray();
        host.SetOverlayInteractionEnabled(true);
        // Genus Insight has nothing to show here and therefore stays locked.
        Assert.All(lockable, panel => Assert.Equal(panel is GenusInsightOverlayForm, OverlayInput.ClickThrough(panel)));
        host.SetOverlayInteractionEnabled(false);
        Assert.All(lockable, panel => Assert.True(OverlayInput.ClickThrough(panel), panel.Text));

        // Every overlay with visibility rules obeys them.
        var settings = new AppSettings { OverlayVisibility = new(StringComparer.Ordinal) };
        var placeable = OverlayRegistry.All.Where(overlay => overlay.CanPlace).Select(overlay => overlay.Id).ToArray();
        foreach (var id in placeable)
        {
            settings.OverlayVisibility[id] = new(false, false, false, false);
            host.Overlays.Get<Form>(id).Show();
        }
        Assert.True(host.Overlays.Get<Form>("loot").Visible);
        host.Overlays.ApplyContext(settings, new OverlayContext(true, true, false, true, false));
        Assert.All(placeable, id => Assert.False(host.Overlays.Get<Form>(id).Visible, id));
    });

    [Theory]
    [InlineData("loot")]
    [InlineData("boss")]
    [InlineData("leveling")]
    [InlineData("alerts")]
    [InlineData("notifications")]
    [InlineData("event-timeline")]
    [InlineData("map")]
    [InlineData("merchant")]
    public Task PlacementHidesEveryLiveSurfaceAndLocksUntilAFreshAltPress(string name) => RunSta(() =>
    {
        using var host = new MainForm();
        var panel = host.Overlays.Get<Form>(name);
        SeedPetNotification(host);
        _ = panel.Handle;
        panel.Show();
        var overlay = (IOverlayWindow)panel;
        var interactive = panel as IInteractiveOverlayWindow;
        interactive?.SetInteractionEnabled(true);
        var settingsBefore = File.ReadAllBytes(AppPaths.SettingsFile);
        overlay.SetPlacementHidden(true);
        panel.Show();
        Refresh(panel);
        (panel as IContextOverlayWindow)?.SetSuppressed(false);
        interactive?.SetInteractionEnabled(true);
        interactive?.ToggleManualInteractionFromHotkey();
        Assert.False(panel.Visible);
        Assert.False(panel.Capture);
        if (interactive is not null)
        {
            Assert.True(OverlayInput.ClickThrough(panel));
            Assert.False(((InteractiveOverlayForm)panel).LockButton.Visible);
        }
        overlay.SetPlacementHidden(false);
        if (interactive is not null)
        {
            Assert.True(OverlayInput.ClickThrough(panel));
            interactive.SetInteractionEnabled(true);
            Assert.True(OverlayInput.ClickThrough(panel));
            interactive.SetInteractionEnabled(false);
            interactive.SetInteractionEnabled(true);
            Assert.False(OverlayInput.ClickThrough(panel));
            interactive.SetInteractionEnabled(false);
        }
        Assert.Equal(settingsBefore, File.ReadAllBytes(AppPaths.SettingsFile));
    });

    [Theory]
    [InlineData("loot", false)]
    [InlineData("loot", true)]
    [InlineData("boss", false)]
    [InlineData("boss", true)]
    [InlineData("alerts", false)]
    [InlineData("alerts", true)]
    [InlineData("notifications", false)]
    [InlineData("notifications", true)]
    [InlineData("event-timeline", false)]
    [InlineData("event-timeline", true)]
    [InlineData("achievements", false)]
    [InlineData("achievements", true)]
    public Task ADragIsDroppedForPlacementAndKeptWhenTheGameHidesTheOverlay(string name, bool hiddenByGame) => RunSta(() =>
    {
        using var host = new MainForm();
        var panel = host.Overlays.Get<InteractiveOverlayForm>(name);
        SeedPetNotification(host);
        _ = panel.Handle;
        Refresh(panel);
        panel.ToggleManualInteractionFromHotkey();
        var before = panel.Location;
        var settings = File.ReadAllBytes(AppPaths.SettingsFile);
        SendMouse(panel, 0x0201, new(30, 20));
        SendMouse(panel, 0x0200, new(50, 35));
        Assert.Equal(new Point(before.X + 20, before.Y + 15), panel.Location);
        if (hiddenByGame) panel.SetSuppressed(true); else panel.SetPlacementHidden(true);
        Assert.False(panel.Capture);
        Assert.Equal(!hiddenByGame, settings.SequenceEqual(File.ReadAllBytes(AppPaths.SettingsFile)));
        if (!hiddenByGame) return;
        panel.SetSuppressed(false);
        Refresh(panel);
        Assert.Equal(new Point(before.X + 20, before.Y + 15), panel.Location);
    });

    [Theory]
    [InlineData("loot")]
    [InlineData("boss")]
    [InlineData("leveling")]
    [InlineData("alerts")]
    [InlineData("notifications")]
    [InlineData("event-timeline")]
    [InlineData("map")]
    [InlineData("merchant")]
    public Task ForegroundGateHidesEverySurfaceAndRemainsIndependentOfPlacement(string name) => RunSta(() =>
    {
        using var host = new MainForm();
        var panel = host.Overlays.Get<Form>(name);
        if (panel is PetOverlayForm)
        {
            var progress = host.Services.GetRequiredService<ProgressService>();
            progress._recent.Insert(0,
                new(DateTimeOffset.Now, "synthetic-foreground-pet", 1, "network", "synthetic notification"));
            Refresh(panel);
        }
        _ = panel.Handle;
        panel.Show();
        Assert.True(panel.Visible);
        var before = File.ReadAllBytes(AppPaths.SettingsFile);
        var window = (IOverlayWindow)panel;
        var interactive = panel as IInteractiveOverlayWindow;
        interactive?.SetInteractionEnabled(true);
        window.SetForegroundSuppressed(true);
        panel.Show(); Refresh(panel);
        interactive?.SetInteractionEnabled(true);
        interactive?.ToggleManualInteractionFromHotkey();
        Assert.False(panel.Visible);
        Assert.False(panel.Capture);
        if (interactive is not null)
        {
            Assert.True(OverlayInput.ClickThrough(panel));
            Assert.False(((InteractiveOverlayForm)panel).ManualInteractionEnabled);
            Assert.False(((InteractiveOverlayForm)panel).LockButton.Visible);
        }
        window.SetPlacementHidden(true);
        window.SetForegroundSuppressed(false);
        panel.Show(); Refresh(panel);
        Assert.False(panel.Visible); // Foreground return cannot remove the independent placement gate.
        window.SetPlacementHidden(false);
        panel.Show();
        Assert.True(panel.Visible);
        Assert.Equal(before, File.ReadAllBytes(AppPaths.SettingsFile));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AVisibleLevelUpOutlivesPlacementButNotAGameMenu(bool hiddenByGame) => RunSta(() =>
    {
        using var host = new MainForm();
        var panel = host.Overlays.Get<PetOverlayForm>("loot");
        var progress = host.Services.GetRequiredService<ProgressService>();
        Assert.True(progress.BindPetSession(new(1, 0, DateTimeOffset.UtcNow)));
        _ = panel.Handle;
        Assert.True(progress.ApplyPetUpgrade(new(0, 1135, 2), new(1, 1, DateTimeOffset.UtcNow)));
        Refresh(panel);
        Assert.True(panel.Visible);
        if (hiddenByGame) { panel.SetSuppressed(true); panel.SetSuppressed(false); }
        else { panel.SetPlacementHidden(true); panel.SetPlacementHidden(false); }
        Assert.Equal(!hiddenByGame, panel.Visible);
    });

    [Fact]
    public Task NotificationSuppressionUsesItsOwnPolicyAndDoesNotMutateTheReminderService() => RunSta(() =>
    {
        using var host = new MainForm();
        var notifications = host.Overlays.Get<AlertNotificationsForm>("notifications");
        var alerts = host.Services.GetRequiredService<AlertsService>();
        var before = alerts.NotificationRows.ToArray();
        var settingsBefore = File.ReadAllBytes(AppPaths.SettingsFile);
        notifications.Show();
        Assert.True(notifications.Visible);
        notifications.SetSuppressed(true);
        notifications.Show();
        notifications.RefreshPanel();
        Assert.False(notifications.Visible);
        notifications.SetPlacementHidden(true);
        notifications.SetSuppressed(false);
        notifications.Show();
        Assert.False(notifications.Visible);
        Assert.Equal(before, alerts.NotificationRows.ToArray());
        Assert.Equal(settingsBefore, File.ReadAllBytes(AppPaths.SettingsFile));
    });

    // Without an active notification the pet overlay stays hidden.
    private static void SeedPetNotification(MainForm host)
    {
        var progress = host.Services.GetRequiredService<ProgressService>();
        progress._recent.Insert(0,
            new(DateTimeOffset.Now, "synthetic-placement-pet", 1, "network", "synthetic notification"));
        Refresh(host.Overlays.Get<PetOverlayForm>("loot"));
    }

    private static void SendMouse(Form panel, int message, Point point) =>
        SendMessage(panel.Handle, message, 1, (point.Y << 16) | (point.X & 0xffff));
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, int message, nint wParam, nint lParam);

    private static void Refresh(Form form)
    {
        if (form is InteractiveOverlayForm interactive) interactive.RefreshOverlay();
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
        return completed.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    public void Dispose()
    {
        foreach (var (path, bytes) in _backups)
        {
            if (bytes is null) File.Delete(path);
            else File.WriteAllBytes(path, bytes);
        }
        UiText.Language = _language;
    }
}
