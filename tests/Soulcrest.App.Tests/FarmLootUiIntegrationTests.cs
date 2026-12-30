using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Soulcrest.App.Network;
using Soulcrest.App.Overlay;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class FarmLootUiIntegrationTests : IDisposable
{
    private readonly byte[]? _settingsBackup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
    private readonly string _language = UiText.Language;

    [Fact]
    public void RetiredWindowsAreNotOfferedAndTheirSavedValuesStayInTheFile()
    {
        File.WriteAllText(AppPaths.SettingsFile, """
            {"SettingsRevision":5,"MonsterLootAutoSessionRevision":1,"LootOverlayX":-1500,"AbyssRankOverlayScale":1.2,"FutureValue":{"Kept":[1,2]}}
            """);
        var settings = new SettingsService();
        Assert.Equal(new Soulcrest.App.Services.OverlayLayout(40, 200, 1), OverlayRegistry.ReadLayout(settings.Current, "loot"));
        foreach (var retired in new[] { "farm-loot", "abyss-rank" })
        {
            Assert.DoesNotContain(OverlayRegistry.All, overlay => overlay.Id == retired);
            Assert.Throws<ArgumentException>(() => OverlayRegistry.Get(retired));
        }
        settings.SetLootDropAlertsEnabled(false);
        // Another version of Soulcrest sharing the file still finds its own values.
        using var saved = JsonDocument.Parse(File.ReadAllText(AppPaths.SettingsFile));
        Assert.Equal(-1500, saved.RootElement.GetProperty("LootOverlayX").GetInt32());
        Assert.Equal(1.2, saved.RootElement.GetProperty("AbyssRankOverlayScale").GetDouble());
        Assert.Equal(2, saved.RootElement.GetProperty("FutureValue").GetProperty("Kept")[1].GetInt32());
        Assert.False(saved.RootElement.GetProperty("LootDropAlertsEnabled").GetBoolean());
    }

    [Theory]
    [InlineData("monster")]
    [InlineData("lifeskill")]
    public void SavedSwitchesRoundtripAndAWriteFailureRollsBackWithoutAnEvent(string preference)
    {
        JsonFile.Save(AppPaths.SettingsFile, new AppSettings { LootTrackingEnabled = false, OverlayEnabled = false,
            MonsterLootTrackingEnabled = false, MonsterLootAutoSessionRevision = 1 });
        var settings = new SettingsService();
        var events = 0;
        settings.Changed += () => events++;
        void Set(bool enabled)
        {
            if (preference == "monster") settings.SetMonsterLootTrackingEnabled(enabled);
            else settings.SetLifeskillTrackingEnabled(enabled);
        }
        Set(true);
        var restored = new SettingsService().Current;
        Assert.Equal(preference == "monster", restored.MonsterLootTrackingEnabled);
        Assert.Equal(preference == "lifeskill", restored.LifeskillTrackingEnabled);
        Assert.False(restored.OverlayEnabled);
        Assert.False(restored.LootTrackingEnabled);
        Assert.Equal(1, events);
        Set(true);
        Assert.Equal(1, events);
        var before = JsonSerializer.Serialize(settings.Current);
        File.Delete(AppPaths.SettingsFile);
        Directory.CreateDirectory(AppPaths.SettingsFile);
        try
        {
            var error = Record.Exception(() => Set(false));
            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Equal(before, JsonSerializer.Serialize(settings.Current));
            Assert.Equal(1, events);
        }
        finally { Directory.Delete(AppPaths.SettingsFile); }
    }

    [Fact]
    public Task HostSharesEditorPresentationAndOneNetworkSourceWithoutRetiredHudsOrStartingTheApp() => RunSta(() =>
    {
        JsonFile.Save(AppPaths.SettingsFile, new AppSettings
        {
            LootTrackingEnabled = false, MonsterLootTrackingEnabled = false,
            CheckUpdatesOnStart = false, MapTrackingActive = false
        });
        using var host = new MainForm(); // Never Show: no WebView startup, passive capture or game window.
        var network = host.Services.GetRequiredService<NetworkLootService>();
        Assert.Same(network, host.Services.GetRequiredService<INetworkFarmSource>());
        Assert.Same(network, host.Services.GetRequiredService<INetworkAbyssSource>());
        Assert.Same(network, host.Services.GetRequiredService<INetworkAbyssCombatSource>());
        Assert.Same(network, host.Services.GetRequiredService<INetworkGatheringSource>());
        Assert.Same(network, host.Services.GetRequiredService<INetworkKinaSource>());
        Assert.Same(host.Services.GetRequiredService<AbyssRankOverlaySource>(), host.Services.GetRequiredService<IAbyssRankOverlaySource>());
        Assert.NotNull(host.Services.GetRequiredService<UnifiedLootTrackerService>());
        Assert.NotNull(host.Services.GetRequiredService<AbyssProgressService>());
        Assert.NotNull(host.Services.GetRequiredService<RareDropAlertService>());
        var presentation = host.Services.GetRequiredService<IOverlayEditorPresentationSource>();
        Assert.IsType<OverlayEditorPresentationSource>(presentation);
        Assert.Same(presentation, host.Services.GetRequiredService<IOverlayEditorPresentationSource>());
        var layouts = host.Services.GetRequiredService<IOverlayService>();
        var windows = layouts.Overlays;
        var live = presentation.Capture(false);
        Assert.False(live.SessionActive);
        Assert.False(live.TrackingAvailable);
        Assert.Contains("clock", live.Metrics.Keys);
        Assert.True(presentation.Capture(true).SessionActive);
        Assert.False(presentation.Capture(false).SessionActive);
        Assert.Same(windows, layouts.Overlays);
        Assert.False(network.Running);
        Assert.False(host.Visible);
    });

    public void Dispose()
    {
        if (Directory.Exists(AppPaths.SettingsFile)) Directory.Delete(AppPaths.SettingsFile);
        if (_settingsBackup is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, _settingsBackup);
        UiText.Language = _language;
    }

    private static Task RunSta(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception error) { completion.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
