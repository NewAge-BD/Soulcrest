using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Soulcrest.App.Components.OverlayKit;
using Soulcrest.App.OverlayEditorKit;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class OriginalKitOverlayPreviewTests
{
    [Fact]
    public async Task ClosedPreviewNeedsNoLivePresentationServiceAndReusesItsParentsSnapshots()
    {
        await using var fixture = await Fixture.Create();
        Assert.False(fixture.Service.State.Previewing);
        Assert.Empty(fixture.Js.Calls);
        for (var index = 0; index < 10; index++) await fixture.Show(Snapshot("LIVE-LATEST", "obsidian"));
        Assert.Contains("LIVE-LATEST", await fixture.View.Markup());
        Assert.Empty(fixture.Js.Calls);
    }

    [Fact]
    public async Task OpenCloseLanguageThemeAndDisposalUseOnlyTheSuppliedSnapshot()
    {
        await using var fixture = await Fixture.Create();
        await fixture.Service.SetPreviewAsync(true);
        await fixture.Redraw();
        Assert.Equal(["soulcrestOverlayDialogs.showDialog", "soulcrestOverlayEditor.mount"], fixture.Js.Calls);
        await fixture.Redraw();
        Assert.Equal(2, fixture.Js.Calls.Count);
        await fixture.Show(Snapshot("AP-LATEST", "obsidian") with { UiLanguage = "de" });
        var html = await fixture.View.Markup();
        Assert.Contains("AP-LATEST", html);
        Assert.Contains("data-theme=\"obsidian\"", html);
        await fixture.View.Click("button");
        Assert.False(fixture.Service.State.Previewing);
        await fixture.Redraw();
        Assert.Equal(["soulcrestOverlayDialogs.showDialog", "soulcrestOverlayEditor.mount", "soulcrestOverlayEditor.unmount", "soulcrestOverlayDialogs.closeDialog"], fixture.Js.Calls);
        await fixture.Service.SetPreviewAsync(true);
        await fixture.Redraw();
        await fixture.View.Remove();
        var calls = fixture.Js.Calls.Count;
        Assert.Equal(calls, fixture.Js.Calls.Count);
    }

    private static OverlaySnapshot Snapshot(string points, string theme) => new()
    {
        ThemeId = theme,
        Metrics = new Dictionary<string, OverlayMetric> { ["abyss-points"] = new("AP", points) },
    };

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "SoulcrestPreviewTests", Guid.NewGuid().ToString("N"));
        private readonly ServiceProvider _provider;
        private readonly ViewRenderer _renderer;
        internal RenderedView View { get; private set; } = null!;
        internal OverlayService Service { get; }
        internal JsRuntime Js { get; } = new();
        private Fixture()
        {
            Service = new(_directory, new OverlayCollectionSettings());
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IOverlayService>(Service);
            services.AddSingleton<IJSRuntime>(Js);
            // Deliberately no presentation/capture service: the dialog must be presentation-only.
            _provider = services.BuildServiceProvider();
            _renderer = new(_provider, _provider.GetRequiredService<ILoggerFactory>(), afterRender: true);
        }
        internal static async Task<Fixture> Create()
        {
            var fixture = new Fixture();
            await fixture.Service.SaveAsync(new() { Widgets = [OverlayCatalog.CreateWidget("abyss-points")] });
            fixture.View = await fixture._renderer.RenderAsync<OriginalKitOverlayPreview>();
            return fixture;
        }
        /// <summary>The surrounding editor draws the preview again when the overlay state changes.</summary>
        internal Task<string> Redraw() => View.Set();
        internal Task<string> Show(OverlaySnapshot snapshot) => View.Set((nameof(OriginalKitOverlayPreview.Snapshot), snapshot));
        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync();
            await _provider.DisposeAsync();
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }
    }
    private sealed class JsRuntime : IJSRuntime
    {
        internal List<string> Calls { get; } = [];
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, CancellationToken.None, args);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args)
        {
            Calls.Add(identifier);
            return ValueTask.FromResult(default(T)!);
        }
    }
}

