using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class LootDropAlertSettingsTests
{
    /// <summary>User request 2026-10-26: exactly these tiers have their own notice.</summary>
    private static readonly LootItemRarity[] Tiers = [LootItemRarity.Unique, LootItemRarity.Epic, LootItemRarity.Mythic, LootItemRarity.Special];

    [Theory]
    [InlineData("de", "Seltenheits-Alerts", "Fundhinweis", "Ton testen")]
    [InlineData("en", "Rarity alerts", "Drop notice", "Test sound")]
    public async Task FourExceptionalTiersRenderLocalizedWithoutChangingSettings(string language, string title, string notice, string preview)
    {
        await using var fixture = new LootAlertUiFixture(language);
        var before = JsonSerializer.Serialize(fixture.Settings.Current);
        var fileBefore = File.ReadAllBytes(AppPaths.SettingsFile);
        var html = await fixture.RenderSettings();
        Assert.Contains(title, html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(notice, html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(preview, html, StringComparison.OrdinalIgnoreCase);
        foreach (var tier in Tiers)
        {
            var key = tier.ToString().ToLowerInvariant();
            Assert.Contains($"data-rarity-alert=\"{key}\"", html);
            Assert.Contains($"id=\"loot-rarity-{key}-enabled\"", html);
        }
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(html, "data-rarity-alert=").Count);
        Assert.DoesNotContain("data-rarity-alert=\"common\"", html);
        Assert.Equal(before, JsonSerializer.Serialize(fixture.Settings.Current));
        Assert.Equal(fileBefore, File.ReadAllBytes(AppPaths.SettingsFile));
        Assert.Equal(0, fixture.SharedAudioCalls);
        Assert.Equal(0, fixture.DropAudioCalls);
    }

    [Theory]
    [InlineData(LootItemRarity.Unique)]
    [InlineData(LootItemRarity.Epic)]
    [InlineData(LootItemRarity.Mythic)]
    [InlineData(LootItemRarity.Special)]
    public async Task Mp3MuteAndNoticeChoicesPersistOnlyForTheSelectedTier(LootItemRarity tier)
    {
        await using var fixture = new LootAlertUiFixture();
        Assert.True(fixture.Alerts.AddSoundFile(fixture.SoundFile));
        await fixture.RenderSettings();
        var card = LootAlertUiFixture.Card(tier);
        var others = Tiers.Where(other => other != tier)
            .ToDictionary(other => other, fixture.Settings.GetLootDropRarityAlert);

        await fixture.View.Click($"{card} [data-sound='custom']");
        var saved = new SettingsService();
        Assert.Equal("custom", saved.GetLootDropRarityAlert(tier).Sound);
        Assert.Equal(fixture.SoundFile, saved.GetLootDropRarityAlert(tier).SoundFile);
        Assert.True(saved.GetLootDropRarityAlert(tier).SoundEnabled);
        await fixture.View.Click($"{card} [data-sound='off']");
        saved = new SettingsService();
        Assert.False(saved.GetLootDropRarityAlert(tier).SoundEnabled);
        Assert.True(saved.GetLootDropRarityAlert(tier).Enabled);
        Assert.Equal(fixture.SoundFile, saved.GetLootDropRarityAlert(tier).SoundFile);
        await fixture.View.Change(LootAlertUiFixture.EnabledBox(tier), false);
        saved = new SettingsService();
        Assert.False(saved.GetLootDropRarityAlert(tier).Enabled);
        foreach (var (other, expected) in others) Assert.Equal(expected, saved.GetLootDropRarityAlert(other));
        Assert.True(saved.Current.LootDropAlertsEnabled);
        Assert.True(saved.Current.LootDropSoundEnabled);
        Assert.Equal(0, fixture.SharedAudioCalls);
        Assert.Equal(0, fixture.DropAudioCalls);
    }

    [Fact]
    public async Task FailedSaveShowsErrorAndRetainsPriorChoicesWithoutPublishingAChange()
    {
        await using var fixture = new LootAlertUiFixture();
        fixture.Settings.SetLootDropRarityAlert(LootItemRarity.Unique, new(SoundEnabled: false));
        await fixture.RenderSettings();
        var before = JsonSerializer.Serialize(fixture.Settings.Current);
        var changes = 0;
        fixture.Settings.Changed += () => changes++;
        File.Delete(AppPaths.SettingsFile);
        Directory.CreateDirectory(AppPaths.SettingsFile);
        try
        {
            var html = await fixture.View.Change(LootAlertUiFixture.EnabledBox(LootItemRarity.Unique), false);
            Assert.Contains("role=\"alert\"", html);
            Assert.Contains("could not be saved", html, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(before, JsonSerializer.Serialize(fixture.Settings.Current));
            Assert.Equal(0, changes);
        }
        finally { Directory.Delete(AppPaths.SettingsFile); }
    }

    [Fact]
    public async Task DisabledSettingsIncludingExampleViewsRejectChangesAndPreview()
    {
        await using var fixture = new LootAlertUiFixture();
        var before = JsonSerializer.Serialize(fixture.Settings.Current);
        var html = await fixture.RenderSettings(disabled: true);
        Assert.Contains("disabled", html);
        foreach (var tier in Tiers)
        {
            Assert.True(await fixture.View.IsDisabled(LootAlertUiFixture.EnabledBox(tier)));
            foreach (var button in new[] { "[data-sound='off']", "[data-sound='standard']", ".event-reminder-custom", ".alert-sound-test button" })
                Assert.True(await fixture.View.IsDisabled(LootAlertUiFixture.Card(tier) + " " + button));
        }
        Assert.Equal(before, JsonSerializer.Serialize(fixture.Settings.Current));
        Assert.Equal(0, fixture.SharedAudioCalls);
        Assert.Equal(0, fixture.DropAudioCalls);
    }

    [Fact]
    public async Task TierPreviewUsesDedicatedDropChannelAndDoesNotCreateANotice()
    {
        await using var fixture = new LootAlertUiFixture();
        fixture.Settings.SetLootDropRarityAlert(LootItemRarity.Mythic, new(Sound: "custom", SoundFile: fixture.SoundFile));
        await fixture.RenderSettings();
        var before = JsonSerializer.Serialize(fixture.Settings.Current);
        await fixture.View.Click(LootAlertUiFixture.Card(LootItemRarity.Mythic) + " .alert-sound-test button");
        Assert.Equal(fixture.SoundFile, fixture.LastDropAudioFile);
        Assert.Equal(1, fixture.DropAudioCalls);
        Assert.Equal(0, fixture.SharedAudioCalls);
        Assert.Empty(fixture.DropAlerts.CurrentNotices);
        Assert.Equal(before, JsonSerializer.Serialize(fixture.Settings.Current));
    }
}

internal sealed class LootAlertUiFixture : IAsyncDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "soulcrest-loot-alert-ui-" + Guid.NewGuid().ToString("N"));
    private readonly byte[]? _settingsBackup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
    private readonly string _previousLanguage = UiText.Language;
    private readonly ServiceProvider _provider;
    private readonly ViewRenderer _renderer;
    private readonly AlertSoundPlayer _sounds;
    public RenderedView View { get; private set; } = null!;
    public SettingsService Settings { get; }
    public AlertsService Alerts { get; }
    public RareDropAlertService DropAlerts { get; }
    public string SoundFile => Path.Combine(_directory, "tier-tone.mp3");
    public string AlertsFile => Path.Combine(_directory, "alerts.json");
    public AlertSoundFileChoice Choice { get; set; } = new();
    public int SharedAudioCalls, DropAudioCalls, PickerCalls;
    public string? LastDropAudioFile;

    public LootAlertUiFixture(string language = "en")
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllBytes(SoundFile, [1, 2, 3]); // Decoder is always faked; no real sound is played.
        JsonFile.Save(AppPaths.SettingsFile, new AppSettings { UiLanguage = language, LootDropAlertsEnabled = true,
            LootDropSoundEnabled = true, LootDropRarityAlerts = [] });
        Settings = new SettingsService();
        UiText.Language = language;
        Alerts = new AlertsService(AlertsFile);
        DropAlerts = new RareDropAlertService(() => new(Settings.Current.LootDropAlertsEnabled,
            Settings.Current.LootDropSoundEnabled, Volume: Settings.Current.LootDropSoundVolume)
            { RarityAlerts = Settings.Current.LootDropRarityAlerts }, () => new DropAudio(this), TimeProvider.System);
        _sounds = new AlertSoundPlayer(() => new SharedAudio(this), _ => SharedAudioCalls++,
            () => { PickerCalls++; return Task.FromResult(Choice); }, () => new SharedAudio(this));
        var services = new ServiceCollection();
        services.AddLogging(); services.AddSingleton(Settings); services.AddSingleton(Alerts);
        services.AddSingleton(_sounds); services.AddSingleton(DropAlerts);
        _provider = services.BuildServiceProvider();
        _renderer = new ViewRenderer(_provider, _provider.GetRequiredService<ILoggerFactory>());
    }

    public async Task<string> RenderSettings(bool disabled = false) =>
        await (View = await _renderer.RenderAsync<LootDropAlertSettings>((nameof(LootDropAlertSettings.Disabled), disabled))).Html();
    public static string Card(LootItemRarity tier) => $"[data-rarity-alert='{tier.ToString().ToLowerInvariant()}']";
    public static string EnabledBox(LootItemRarity tier) => $"#loot-rarity-{tier.ToString().ToLowerInvariant()}-enabled";

    public async Task<string> RenderPicker(Action<AlertSoundPicker.Selection> changed, Func<Task<bool>>? preview = null,
        Func<string?>? status = null, bool disabled = false) =>
        await (View = await _renderer.RenderAsync<AlertSoundPicker>(
            (nameof(AlertSoundPicker.Changed), EventCallback.Factory.Create<AlertSoundPicker.Selection>(this, changed)),
            (nameof(AlertSoundPicker.PreviewSound), preview), (nameof(AlertSoundPicker.PreviewStatus), status),
            (nameof(AlertSoundPicker.Disabled), disabled))).Html();

    public async ValueTask DisposeAsync()
    {
        await _renderer.CloseAsync(); await _provider.DisposeAsync();
        DropAlerts.Dispose(); Alerts.Dispose(); _sounds.Dispose();
        if (_settingsBackup is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, _settingsBackup);
        UiText.Language = _previousLanguage;
        Directory.Delete(_directory, true);
    }

    private sealed class SharedAudio(LootAlertUiFixture fixture) : IAlertAudioSession
    {
        public event Action<Exception>? Failed { add { } remove { } }
        public Task StartAsync(string path, CancellationToken cancellation) { fixture.SharedAudioCalls++; return Task.CompletedTask; }
        public void Dispose() { }
    }
    private sealed class DropAudio(LootAlertUiFixture fixture) : IRareDropAudioSession
    {
        public Task PlayAsync(byte[] wave, double volume, CancellationToken cancellation) { fixture.DropAudioCalls++; return Task.CompletedTask; }
        public Task PlayFileAsync(string path, double volume, CancellationToken cancellation)
        { fixture.DropAudioCalls++; fixture.LastDropAudioFile = path; return Task.CompletedTask; }
        public void Dispose() { }
    }
}

