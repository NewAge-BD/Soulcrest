using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Soulcrest.App.Capture;
using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class CombatScoreMainNavigationTests
{
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task MainNavigationShowsOneCombinedCalculatorEntry(string language)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render();
        var start = html.IndexOf("<nav class=\"tabs\"", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var navigation = html[start..html.IndexOf("</nav>", start, StringComparison.Ordinal)];

        Assert.Equal(1, navigation.Split(">Combat Score Calculator</button>", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("Daevanion Board Calculator", navigation);
        Assert.DoesNotContain("data-combat-score-workspace", html);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task LegacyDaevanionLinkRendersItsBoardInsideTheWorkspaceAndRootClickRestoresOverview(string language)
    {
        await using var fixture = new Fixture(language);
        fixture.Ui.Navigate("daevanion-calculator");
        var html = await fixture.Render();
        Assert.Contains("data-combat-score-workspace", html);
        Assert.Contains("data-workspace-section=\"daevanion\"", html);
        Assert.Contains("data-daevanion-boards", html);
        Assert.DoesNotContain("data-daevanion-calculator", html);
        Assert.Contains("class=\"active\" aria-current=\"page\"", html);

        html = await fixture.ClickCalculator();

        Assert.Equal("combat-score", fixture.Ui.Tab);
        Assert.Equal("stat-overview", fixture.Ui.CombatScoreSection);
        Assert.Contains("data-workspace-section=\"stat-overview\"", html);
        Assert.Contains("data-stat-overview", html);
        Assert.DoesNotContain("data-daevanion-calculator", html);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "soulcrest-combat-navigation-" + Guid.NewGuid().ToString("N"));
        private readonly string _previousLanguage = UiText.Language;
        private readonly ServiceProvider _services;
        private readonly ViewRenderer _renderer;
        private readonly SettingsService _settings;
        private readonly bool _previousTutorialDone;
        private RenderedView? _view;
        public UiState Ui { get; }

        public Fixture(string language)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<SettingsService>();
            services.AddSingleton<GameCaptureService>();
            services.AddSingleton<ProgressService>();
            services.AddSingleton<ExplorationService>();
            services.AddSingleton<NetworkLootService>();
            services.AddSingleton<INetworkAchievementSource>(sp => sp.GetRequiredService<NetworkLootService>());
            services.AddSingleton(_ => new AchievementStateStore(Path.Combine(AppPaths.DataDirectory, "achievement-render-tests")));
            services.AddSingleton<AchievementStateService>();
            services.AddSingleton(sp => new AchievementFavoriteService(Path.Combine(AppPaths.DataDirectory, "achievement-favorite-render-tests"), sp.GetRequiredService<ExplorationService>()));
            services.AddSingleton<INetworkSkillSource>(provider => provider.GetRequiredService<NetworkLootService>());
            services.AddSingleton<INetworkCharacterCombatSource>(provider => provider.GetRequiredService<NetworkLootService>());
            services.AddSingleton<OwnSkillStateService>();
            services.AddSingleton<CharacterCombatStateService>();
            services.AddSingleton<TrackerService>();
            services.AddSingleton<MapTrackingService>();
            services.AddSingleton<MapTargetsService>();
            services.AddSingleton<BossRushService>();
            services.AddSingleton(_ => new AlertsService(Path.Combine(_directory, "alerts.json"), runTimer: false));
            services.AddSingleton<CharacterDetectionService>();
            services.AddSingleton<UiState>();
            services.AddSingleton<UpdateService>();
            services.AddSingleton<IJSRuntime, NoJs>();
            _services = services.BuildServiceProvider();
            _settings = _services.GetRequiredService<SettingsService>();
            _previousTutorialDone = _settings.Current.TutorialDone;
            _settings.Current.TutorialDone = true;
            UiText.Language = language;
            Ui = _services.GetRequiredService<UiState>();
            Ui.Navigate("navigation-test");
            _renderer = new(_services, _services.GetRequiredService<ILoggerFactory>());
        }

        public async Task<string> Render()
        {
            _view = await _renderer.RenderAsync<Main>();
            return await _view.Html();
        }

        public Task<string> ClickCalculator() => _view!.Click("nav button", "Combat Score Calculator");

        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync();
            _settings.Current.TutorialDone = _previousTutorialDone;
            await _services.DisposeAsync();
            UiText.Language = _previousLanguage;
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }
    }

    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => ValueTask.FromResult(default(TValue)!);
    }
}
