using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.Core.Pets;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>Drags and ends placement on a window that is never shown; no capture or live source.</summary>
[Collection("Settings file")]
public sealed class OverlayPlacementLifecycleTests : IDisposable
{
    private readonly byte[]? _backup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
    private readonly string _language = UiText.Language;
    private static readonly OverlayMonitor Monitor = new("fixture", "Fixture", new(-1920, 0, 1920, 1080), new(-1920, 0, 1920, 1040));

    [Fact]
    public Task EscapeDuringAGestureSavesTheLastValidLayoutExactlyOnceAndEndsPlacement() => RunSta(() =>
    {
        var settings = Fresh();
        using var placement = new OverlayPlacementService(settings, () => [Monitor], () => null);
        using var renderer = new OverlayPreviewRenderer(new PetCatalog([]));
        Assert.True(placement.Start());
        using var form = new OverlayPlacementForm(settings, placement, renderer);
        var layout = Drag(form, placement);
        var saves = 0;
        settings.Changed += () => saves++;

        var handled = form.Press(Keys.Escape);

        Assert.True(handled);
        Assert.False(placement.Active);
        Assert.Null(placement.Monitor);
        Assert.Equal(1, saves);
        Assert.Equal(layout, OverlayRegistry.ReadLayout(new SettingsService().Current, "loot"));
        Assert.False(settings.Current.OverlayEnabled);
        Assert.Equal(["fixture-boss"], settings.Current.BossAlertIds);
        Assert.False(form.Visible);
    });

    [Fact]
    public Task MonitorRemovalThenNativeCloseFlushesTheCachedGestureAfterTheServiceLostItsMonitor() => RunSta(() =>
    {
        var settings = Fresh();
        IReadOnlyList<OverlayMonitor> monitors = [Monitor];
        using var placement = new OverlayPlacementService(settings, () => monitors, () => null);
        using var renderer = new OverlayPreviewRenderer(new PetCatalog([]));
        Assert.True(placement.Start());
        using var form = new OverlayPlacementForm(settings, placement, renderer);
        var layout = Drag(form, placement);
        var saves = 0;
        settings.Changed += () => saves++;

        monitors = [];
        placement.RefreshMonitors();
        Assert.False(placement.Active);
        Assert.Null(placement.Monitor);
        Assert.NotNull(placement.Error);

        Assert.Equal(1, saves);
        Assert.Equal(layout, OverlayRegistry.ReadLayout(new SettingsService().Current, "loot"));
        Assert.True(form.PlacementClosing);
        Assert.False(form.Visible);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SizeButtonsAtTheirVisibleLimitDoNotPersistVirtualPositionOrScale(bool scale) => RunSta(() =>
    {
        var settings = Fresh();
        settings.Update(current =>
        {
            current.EventTimelineOverlayX = 8000;
            current.EventTimelineOverlayY = -9000;
            current.EventTimelineOverlayWidth = 1600;
            current.EventTimelineOverlayScale = 2;
        });
        using var placement = new OverlayPlacementService(settings, () => [Monitor], () => null);
        using var renderer = new OverlayPreviewRenderer(new PetCatalog([]));
        Assert.True(placement.Start());
        placement.SelectedOverlayId = "event-timeline";
        using var form = new OverlayPlacementForm(settings, placement, renderer);
        Open(form);
        var shown = form.Previews.Single(item => item.Id == "event-timeline").Layout;
        Assert.Equal((-1920, 1600), (shown.X, shown.Width)); // as wide as the monitor: nothing can grow
        var before = File.ReadAllBytes(AppPaths.SettingsFile);
        var saves = 0;
        settings.Changed += () => saves++;

        if (scale) form.ChangeScale(.05); else form.ChangeWidth(16);

        Assert.Equal(0, saves);
        Assert.Equal(before, File.ReadAllBytes(AppPaths.SettingsFile));
        Assert.Equal(new OverlayLayout(8000, -9000, 2, 1600), OverlayRegistry.ReadLayout(settings.Current, "event-timeline"));
    });

    [Theory]
    [InlineData("aion2-stylized", "aion2-neutral")]
    [InlineData("aion2-neutral", "obsidian")]
    [InlineData("obsidian", "aurora")]
    [InlineData("aurora", "runic")]
    [InlineData("runic", "soulcrest-legacy")]
    [InlineData("soulcrest-legacy", "aion2-stylized")]
    public Task ThemeChangeDuringANoOpGestureWaitsForItsEndWithoutSavingAnyLayout(string previous, string next) => RunSta(() =>
    {
        var settings = Fresh();
        settings.Current.OverlayTheme = previous;
        using var placement = new OverlayPlacementService(settings, () => [Monitor], () => null);
        using var renderer = new OverlayPreviewRenderer(new PetCatalog([]));
        Assert.True(placement.Start());
        using var form = new OverlayPlacementForm(settings, placement, renderer);
        Open(form);
        var layouts = OverlayRegistry.All.Where(item => item.CanPlace)
            .Select(item => OverlayRegistry.ReadLayout(settings.Current, item.Id)).ToArray();
        var at = Inside(form, "loot");
        form.PressMouse(at);
        var before = Picture(form, "loot");
        var changes = 0; settings.Changed += () => changes++;
        settings.Update(current => current.OverlayTheme = next);
        Assert.Equal(before, Picture(form, "loot"));
        form.ReleaseMouse(at);
        Assert.NotEqual(before, Picture(form, "loot"));
        Assert.Equal(layouts, OverlayRegistry.All.Where(item => item.CanPlace)
            .Select(item => OverlayRegistry.ReadLayout(settings.Current, item.Id)).ToArray());
        Assert.Equal(1, changes);
        Assert.True(placement.Active);
        Assert.False(form.Visible);
    });

    private static void Open(OverlayPlacementForm form)
    {
        _ = form.Handle;
        form.RefreshState();
    }

    private static Point Inside(OverlayPlacementForm form, string id)
    {
        var layout = form.Previews.Single(item => item.Id == id).Layout;
        return new(layout.X - Monitor.Bounds.X + 60, layout.Y - Monitor.Bounds.Y + 60);
    }

    /// <summary>Moves the pet overlay without letting go of it.</summary>
    /// <returns>Where it has to be saved.</returns>
    private static OverlayLayout Drag(OverlayPlacementForm form, OverlayPlacementService placement)
    {
        placement.SnapToGrid = false;
        placement.SelectedOverlayId = "loot";
        Open(form);
        var at = Inside(form, "loot");
        form.PressMouse(at);
        form.DragMouse(at + new Size(92, 104));
        return new(-1900 + 92, 40 + 104, 1);
    }

    private static byte[] Picture(OverlayPlacementForm form, string id)
    {
        using var stream = new MemoryStream();
        form.Previews.Single(item => item.Id == id).Image.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        return stream.ToArray();
    }

    private static SettingsService Fresh()
    {
        Assert.StartsWith(Path.GetTempPath(), AppPaths.DataDirectory, StringComparison.OrdinalIgnoreCase);
        JsonFile.Save(AppPaths.SettingsFile, new AppSettings
        {
            SettingsRevision = 5, OverlayEnabled = false, OverlayX = -1900, OverlayY = 40,
            BossAlertIds = ["fixture-boss"], TimerOverlayTimerIds = []
        });
        return new SettingsService();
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
        if (_backup is null) File.Delete(AppPaths.SettingsFile);
        else File.WriteAllBytes(AppPaths.SettingsFile, _backup);
        UiText.Language = _language;
    }
}
