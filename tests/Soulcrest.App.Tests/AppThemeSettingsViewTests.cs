using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class AppThemeSettingsViewTests
{
    [Theory]
    [InlineData("de", "Wähle dein bevorzugtes Design.", "Ausgewählt")]
    [InlineData("en", "Choose your preferred appearance.", "Selected")]
    public async Task PreviewChoicesRenderLocalizedWithNativeRadiosWithoutSaving(string language, string description, string selected)
    {
        await using var fixture = new AppThemeUiFixture(language);
        var before = File.ReadAllBytes(AppPaths.SettingsFile);
        var html = await fixture.Render();
        Assert.Contains("Themes", html);
        Assert.Contains(description, html);
        Assert.Contains(selected, html);
        Assert.Contains("role=\"radiogroup\"", html);
        Assert.Contains("aria-labelledby=\"app-theme-heading\"", html);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "type=\"radio\"").Count);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "is-selected"));
        foreach (var theme in AppThemeDefinition.All)
        {
            Assert.Contains($"id=\"app-theme-{theme.Id}\"", html);
            Assert.Contains($"for=\"app-theme-{theme.Id}\"", html);
            Assert.Contains($"data-preview-theme=\"{theme.Id}\"", html);
        }
        Assert.Equal(before, File.ReadAllBytes(AppPaths.SettingsFile));
    }

    [Fact]
    public async Task SelectingDarkSavesImmediatelyShowsFeedbackAndLeavesOverlayThemeUnchanged()
    {
        await using var fixture = new AppThemeUiFixture();
        await fixture.Render();
        var html = await fixture.Select(AppThemeDefinition.DarkId);
        Assert.Equal(AppThemeDefinition.DarkId, fixture.Settings.Current.AppTheme);
        Assert.Equal(AppThemeDefinition.DarkId, new SettingsService().Current.AppTheme);
        Assert.Equal("runic", fixture.Settings.Current.OverlayTheme);
        Assert.Contains("Theme saved.", html);
        Assert.Contains("role=\"status\"", html);
        Assert.Contains("app-theme-choice is-selected\" for=\"app-theme-graphite-dark\"", html);
    }

    [Fact]
    public async Task FailedSaveKeepsThePreviousSelectionAndShowsVisibleError()
    {
        await using var fixture = new AppThemeUiFixture();
        await fixture.Render();
        var before = JsonSerializer.Serialize(fixture.Settings.Current);
        File.Delete(AppPaths.SettingsFile);
        Directory.CreateDirectory(AppPaths.SettingsFile);
        try
        {
            var html = await fixture.Select(AppThemeDefinition.DarkId);
            Assert.Equal(before, JsonSerializer.Serialize(fixture.Settings.Current));
            Assert.Contains("The theme could not be saved.", html);
            Assert.Contains("role=\"alert\"", html);
            Assert.Contains("app-theme-choice is-selected\" for=\"app-theme-soulcrest-classic\"", html);
        }
        finally { Directory.Delete(AppPaths.SettingsFile); }
    }

    [Fact]
    public async Task ExistingViewTracksExternalThemeChanges()
    {
        await using var fixture = new AppThemeUiFixture();
        await fixture.Render();
        Assert.Contains("app-theme-choice is-selected\" for=\"app-theme-graphite-dark\"",
            await fixture.View.Run(() => fixture.Settings.SetAppTheme(AppThemeDefinition.DarkId)));
    }
}

internal sealed class AppThemeUiFixture : IAsyncDisposable
{
    private readonly byte[]? _backup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
    private readonly string _language = UiText.Language;
    private readonly ServiceProvider _provider;
    private readonly ViewRenderer _renderer;
    public RenderedView View { get; private set; } = null!;
    public SettingsService Settings { get; }

    public AppThemeUiFixture(string language = "en")
    {
        Assert.False(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SOULCREST_DATA")));
        JsonFile.Save(AppPaths.SettingsFile, new AppSettings
        {
            SettingsRevision = 5, MonsterLootAutoSessionRevision = 1, UiLanguage = language,
            OverlayTheme = "runic", AppTheme = AppThemeDefinition.DefaultId
        });
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<SettingsService>();
        _provider = services.BuildServiceProvider();
        Settings = _provider.GetRequiredService<SettingsService>();
        _renderer = new ViewRenderer(_provider, _provider.GetRequiredService<ILoggerFactory>());
    }

    public async Task<string> Render() => await (View = await _renderer.RenderAsync<AppThemeSettings>()).Html();

    public Task<string> Select(string theme) => View.Change("#app-theme-" + theme, "on");

    public async ValueTask DisposeAsync()
    {
        await _renderer.CloseAsync();
        await _provider.DisposeAsync();
        if (_backup is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, _backup);
        UiText.Language = _language;
    }
}

