using System.Drawing.Imaging;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;
using MouseEventArgs = Microsoft.AspNetCore.Components.Web.MouseEventArgs;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class ExchangeMarketUiTests
{
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task AutomaticSelectionIsVisibleAndManualOverridePreservesFeesAndOtherProfiles(string language)
    {
        await using var fixture = new Fixture(language);
        fixture.Settings.SetExchangeMarketProfile(FirstProfile, new()
        {
            Region = "eu", Faction = "elyos", ServerId = 1, AutoDetectServer = true, SalesTaxPercent = 7.5m,
        });
        fixture.Settings.Update(value => value.LootTrackingEnabled = false);
        var loads = 0;
        var html = await fixture.Render<ExchangeMarketSettings>(new()
        {
            [nameof(ExchangeMarketSettings.Profiles)] = new (string Id, string Name)[] { (FirstProfile, "Synthetic profile A"), (SecondProfile, "Synthetic profile B") },
            [nameof(ExchangeMarketSettings.ActiveProfileId)] = FirstProfile,
            [nameof(ExchangeMarketSettings.DetectedProfileId)] = FirstProfile,
            [nameof(ExchangeMarketSettings.AutomaticStatus)] = "Marktserver automatisch zugeordnet.",
            [nameof(ExchangeMarketSettings.Servers)] = Servers,
            [nameof(ExchangeMarketSettings.LoadServers)] = EventCallback.Factory.Create(this, () => loads++),
        });
        Assert.Contains(UiText.T("Marktserver automatisch erkennen"), WebUtility.HtmlDecode(html));
        Assert.Contains("data-exchange-auto-status=\"true\"", html);
        Assert.Equal(0, loads);
        if (Environment.GetEnvironmentVariable("SOULCREST_AUTO_MARKET_PREVIEW") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            var css = ReadCss("app.css") + ReadCss("loot-tracker.css");
            await File.WriteAllTextAsync(Path.Combine(output, "auto-market-" + language + ".html"),
                "<!doctype html><html lang=\"" + language + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><style>" + css + "</style></head><body><main class=\"page\">" + html + "</main></body></html>");
        }
        await fixture.View.Change("#exchange-market-auto", false);
        var manual = fixture.Settings.GetExchangeMarketProfile(FirstProfile);
        Assert.False(manual.AutomaticServerSelection);
        Assert.Equal(1, manual.ServerId);
        Assert.Equal(7.5m, manual.SalesTaxPercent);
        await fixture.View.Change("#exchange-market-auto", true);
        var automatic = fixture.Settings.GetExchangeMarketProfile(FirstProfile);
        Assert.True(automatic.AutomaticServerSelection);
        Assert.Null(automatic.ServerId); Assert.Null(automatic.Region); Assert.Null(automatic.Faction);
        Assert.Equal(7.5m, automatic.SalesTaxPercent);
        Assert.Equal(new ExchangeMarketProfileSettings(), fixture.Settings.GetExchangeMarketProfile(SecondProfile));
        Assert.True(new SettingsService().GetExchangeMarketProfile(FirstProfile).AutomaticServerSelection);
        Assert.False(fixture.Settings.Current.LootTrackingEnabled);
        Assert.Equal(0, loads);
    }

    private const string FirstProfile = "b5037bf47d70426084c0e464b4c85621", SecondProfile = "75adb901b0ee4f56800db99e78cf3276";
    private static readonly DateTimeOffset At = new(2026, 11, 1, 14, 0, 0, TimeSpan.Zero);
    private static readonly ExchangeMarketServer[] Servers =
    [new(1, "Synthetic EU", "eu", "Europe", "elyos", true), new(2, "Synthetic NA", "nae", "North America", "asmodian", true)];

    [Fact]
    public async Task SettingsAreProfileScopedAtomicAndIndependentOfNetworkTracking()
    {
        await using var fixture = new Fixture("en");
        var settings = fixture.Settings;
        Assert.True(new AppSettings().OnlineMarketPricesEnabled);
        settings.Update(value => value.LootTrackingEnabled = false);
        var first = new ExchangeMarketProfileSettings { Region = "eu", Faction = "elyos", ServerId = 1 };
        settings.SetExchangeMarketProfile(FirstProfile, first);
        settings.SetExchangeMarketProfile(SecondProfile, first with { Region = "nae", Faction = "asmodian", ServerId = 2, SalesTaxPercent = 7.5m });
        settings.Update(value => value.OnlineMarketPricesEnabled = false);
        var restarted = new SettingsService();
        Assert.True(restarted.Current.OnlineMarketPricesEnabled);
        Assert.False(restarted.Current.LootTrackingEnabled);
        Assert.Equal(first, restarted.GetExchangeMarketProfile(FirstProfile));
        Assert.Equal(7.5m, restarted.GetExchangeMarketProfile(SecondProfile).SalesTaxPercent);
        Assert.Equal(2m, restarted.GetExchangeMarketProfile(SecondProfile).RegistrationFeePercent);
        Assert.Throws<ArgumentException>(() => settings.SetExchangeMarketProfile("not-a-local-profile", first));
        Assert.Throws<ArgumentOutOfRangeException>(() => settings.SetExchangeMarketProfile(FirstProfile, first with { SalesTaxPercent = 99m }));
        var before = JsonSerializer.Serialize(settings.Current);
        var changes = 0; settings.Changed += () => changes++;
        File.Delete(AppPaths.SettingsFile); Directory.CreateDirectory(AppPaths.SettingsFile);
        try
        {
            Assert.True(Record.Exception(() => settings.SetExchangeMarketProfile(FirstProfile, first with { ServerId = 3 })) is IOException or UnauthorizedAccessException);
            Assert.Equal(before, JsonSerializer.Serialize(settings.Current));
            Assert.Equal(0, changes);
        }
        finally { Directory.Delete(AppPaths.SettingsFile); }
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task SettingsRenderWithoutNetworkAndOnlyExplicitLoadInvokesCallback(string language)
    {
        await using var fixture = new Fixture(language);
        fixture.Settings.SetExchangeMarketProfile(FirstProfile, new() { Region = "eu", Faction = "elyos", ServerId = 1, AutoDetectServer = false });
        var calls = 0;
        var html = await fixture.Render<ExchangeMarketSettings>(new()
        {
            [nameof(ExchangeMarketSettings.Profiles)] = new (string Id, string Name)[] { (FirstProfile, "Synthetic profile A"), (SecondProfile, "Synthetic profile B") },
            [nameof(ExchangeMarketSettings.ActiveProfileId)] = FirstProfile,
            [nameof(ExchangeMarketSettings.Servers)] = Servers,
            [nameof(ExchangeMarketSettings.LoadServers)] = EventCallback.Factory.Create(this, () => calls++),
        });
        Assert.Equal(0, calls);
        Assert.DoesNotContain("exchange-market-enabled", html);
        Assert.Contains("data-exchange-market-always-on", html);
        Assert.Contains("Synthetic EU", html);
        Assert.DoesNotContain("<option value=\"2\">", html);
        Assert.Contains(UiText.T("Verkaufsgebühr (%)"), WebUtility.HtmlDecode(html));
        Assert.Contains(ExchangeMarketPresentation.TradeabilityHint, WebUtility.HtmlDecode(html));
        await fixture.View.Click("#exchange-market-load-servers");
        Assert.Equal(1, calls);
        await fixture.View.Change("#exchange-market-region", "nae");
        var selected = fixture.Settings.GetExchangeMarketProfile(FirstProfile);
        Assert.Equal("nae", selected.Region); Assert.Null(selected.ServerId); Assert.Null(selected.Faction);
        Assert.Equal(new ExchangeMarketProfileSettings(), fixture.Settings.GetExchangeMarketProfile(SecondProfile));
        Assert.True(fixture.Settings.Current.OnlineMarketPricesEnabled);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ServerLoadErrorsAndInternalRevocationDuringALoadRemainVisibleAndHandled()
    {
        await using var fixture = new Fixture("en");
        var parameters = new Dictionary<string, object?>
        {
            [nameof(ExchangeMarketSettings.LoadServers)] = EventCallback.Factory.Create(this,
                (Func<Task>)(() => Task.FromException(new HttpRequestException("synthetic public source failure")))),
        };
        await fixture.Render<ExchangeMarketSettings>(parameters);
        await fixture.View.Click("#exchange-market-load-servers");
        Assert.Contains(UiText.T("Serverliste konnte nicht geladen werden."), WebUtility.HtmlDecode(await fixture.View.Markup()));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var load = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Settings.Changed += () => { if (!fixture.Settings.Current.OnlineMarketPricesEnabled) load.TrySetCanceled(); };
        parameters[nameof(ExchangeMarketSettings.LoadServers)] = EventCallback.Factory.Create(this,
            (Func<Task>)(async () => { started.TrySetResult(); await load.Task; }));
        await fixture.Render<ExchangeMarketSettings>(parameters);
        var waiting = fixture.View.Click("#exchange-market-load-servers");
        await started.Task;
        fixture.Settings.Update(value => value.OnlineMarketPricesEnabled = false); // Simulated internal source revocation; no user-facing off switch.
        await waiting;
        Assert.False(fixture.Settings.Current.OnlineMarketPricesEnabled);
        Assert.Contains(UiText.T("Ausgeschaltet"), WebUtility.HtmlDecode(await fixture.View.Markup()));
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task TheTabOffersMarketSettingsWithAVisibleSource(string language)
    {
        await using var fixture = new Fixture(language);
        var html = await fixture.Render<LootTrackerSettingsPanel>(new()
        {
            [nameof(LootTrackerSettingsPanel.MarketContent)] = (RenderFragment)(builder =>
            {
                builder.OpenComponent<ExchangeMarketSettings>(0);
                builder.AddAttribute(1, nameof(ExchangeMarketSettings.Profiles), new (string Id, string Name)[] { (FirstProfile, "Synthetic profile A") });
                builder.AddAttribute(2, nameof(ExchangeMarketSettings.ActiveProfileId), FirstProfile);
                builder.AddAttribute(3, nameof(ExchangeMarketSettings.Servers), Servers);
                builder.CloseComponent();
            }),
        });
        Assert.Contains("exchange-market-load-servers", html);
        Assert.Contains("https://aion2.exchange", html);
        if (Environment.GetEnvironmentVariable("SOULCREST_EXCHANGE_PREVIEW") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            var css = ReadCss("app.css") + ReadCss("loot-tracker.css");
            await File.WriteAllTextAsync(Path.Combine(output, "loot-exchange-" + language + ".html"),
                "<!doctype html><html lang=\"" + language + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><style>" + css + "</style></head><body>" + html + "</body></html>");
        }
    }

    private static string ReadCss(string name) => File.ReadAllText(Path.Combine(FindRoot(), "src", "Soulcrest.App", "wwwroot", "css", name));
    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Soulcrest.slnx"))) return directory.FullName;
        throw new DirectoryNotFoundException("Source root required for optional preview.");
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly byte[]? _backup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        private readonly string _language = UiText.Language;
        private readonly ServiceProvider _services;
        private readonly ViewRenderer _renderer;
        public RenderedView View { get; private set; } = null!;
        public SettingsService Settings => _services.GetRequiredService<SettingsService>();
        public Fixture(string language)
        {
            File.Delete(AppPaths.SettingsFile);
            _services = new ServiceCollection().AddLogging().AddSingleton<SettingsService>().AddSingleton<UiState>().BuildServiceProvider();
            Settings.Current.UiLanguage = language; UiText.Language = language;
            _renderer = new(_services, _services.GetRequiredService<ILoggerFactory>());
        }
        public async Task<string> Render<T>(Dictionary<string, object?> parameters) where T : IComponent
        {
            View = await _renderer.RenderAsync<T>(parameters);
            return await View.Markup();
        }
        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync(); await _services.DisposeAsync();
            if (_backup is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, _backup);
            UiText.Language = _language;
        }
    }
}
