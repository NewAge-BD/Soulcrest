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
public sealed class DaevanionNodeVisibilitySettingsTests : IDisposable
{
    private readonly byte[]? _backup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
    private readonly string _language = UiText.Language;

    [Theory]
    [InlineData("{}", true)]
    [InlineData("{\"SettingsRevision\":5,\"DaevanionOverlayEnabled\":false}", true)]
    [InlineData("{\"SettingsRevision\":5,\"DaevanionNodeContentVisible\":false}", false)]
    public void MissingPreferenceDefaultsOnAndExplicitOffSurvivesReloadWithoutChangingTheMaster(string json, bool visible)
    {
        Assert.True(new AppSettings().DaevanionNodeContentVisible);
        Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.SettingsFile)!);
        File.WriteAllText(AppPaths.SettingsFile, json);
        var original = File.ReadAllBytes(AppPaths.SettingsFile);
        var settings = new SettingsService();
        var master = settings.Current.DaevanionOverlayEnabled;
        Assert.Equal(visible, settings.Current.DaevanionNodeContentVisible);
        Assert.Equal(original, File.ReadAllBytes(AppPaths.SettingsFile));
        settings.Update(s => s.DaevanionNodeContentVisible = false);
        var reloaded = new SettingsService().Current;
        Assert.False(reloaded.DaevanionNodeContentVisible);
        Assert.Equal(master, reloaded.DaevanionOverlayEnabled);
        using var saved = JsonDocument.Parse(File.ReadAllText(AppPaths.SettingsFile));
        Assert.False(saved.RootElement.GetProperty(nameof(AppSettings.DaevanionNodeContentVisible)).GetBoolean());
    }

    [Theory]
    [InlineData("de", "Node-Anzeige: an", "Node-Anzeige: aus")]
    [InlineData("en", "Node display: on", "Node display: off")]
    public async Task OptionsStatusFollowsTheSavedPreferenceWithoutAServicePublication(string language, string on, string off)
    {
        var settings = new SettingsService();
        settings.Current.UiLanguage = language;
        settings.Current.DaevanionNodeContentVisible = true;
        UiText.Language = language;
        var services = new ServiceCollection();
        services.AddLogging(); services.AddSingleton(settings);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new ViewRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var view = await renderer.RenderAsync<DaevanionOverlayOptions>();
        Assert.Contains(on, await view.Html());
        Assert.Contains("data-daevanion-node-content=\"on\"", await view.Html());
        var html = await view.Run(() => settings.Update(s => s.DaevanionNodeContentVisible = false));
        Assert.Contains(off, html);
        Assert.Contains("data-daevanion-node-content=\"off\"", html);
        Assert.False(new SettingsService().Current.DaevanionNodeContentVisible);
        Assert.Contains(on, await view.Run(() => settings.Update(s => s.DaevanionNodeContentVisible = true)));
        Assert.True(await ViewRenderer.ReleasesAsync<DaevanionOverlayOptions>(provider));
    }

    public void Dispose()
    {
        if (_backup is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, _backup);
        UiText.Language = _language;
    }
}
