using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Components.OverlayKit;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class MainWindowVisibilityTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PagesPauseWhileMinimizedAndCatchUpOnce(bool insideMainWindow)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var window = new MainWindowVisibility();
        Page page = null!;
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            RenderFragment content = builder =>
            {
                builder.OpenComponent<Page>(0);
                builder.AddComponentParameter(1, nameof(Page.Created), (Action<Page>)(created => page = created));
                builder.CloseComponent();
            };
            await renderer.RenderComponentAsync<CascadingValue<MainWindowVisibility>>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Name"] = insideMainWindow ? MainRoot.VisibilityName : "other", ["Value"] = window, ["IsFixed"] = true, ["ChildContent"] = content,
            }));
            Assert.Equal(1, page.Renders);
            page.Refresh();
            Assert.Equal(2, page.Renders);
            window.Update(false);
            for (var i = 0; i < 50; i++) page.Refresh();
            Assert.Equal(insideMainWindow ? 2 : 52, page.Renders);
            window.Update(true);
        });
        await renderer.Dispatcher.InvokeAsync(() => { });
        Assert.Equal(insideMainWindow ? 3 : 52, page.Renders);
        Assert.Equal(insideMainWindow ? 50 : 0, window.Deferred);
        await renderer.Dispatcher.InvokeAsync(page.Refresh);
        Assert.Equal(insideMainWindow ? 4 : 53, page.Renders);
    }

    [Fact]
    public void MainPagesPauseButOverlaySurfacesAndDebugDataDoNot()
    {
        foreach (var page in new[] { typeof(Main), typeof(MapView), typeof(CombatScoreWorkspaceView), typeof(SkillGearView), typeof(LootTrackerLiveView) })
            Assert.True(page.IsAssignableTo(typeof(MainWindowComponentBase)), page.Name);
        foreach (var live in new[] { typeof(OverlayPlacementRenderSurface), typeof(OverlayWidgetPreview), typeof(OverlayLiveDiagnosticsData), typeof(AchievementTrackerObservationData) })
            Assert.False(live.IsAssignableTo(typeof(MainWindowComponentBase)), live.Name);
    }

    private sealed class Page : MainWindowComponentBase
    {
        [Parameter] public Action<Page> Created { get; set; } = default!;
        internal int Renders { get; private set; }
        protected override void OnInitialized() => Created(this);
        internal void Refresh() => StateHasChanged();
        protected override void BuildRenderTree(RenderTreeBuilder builder) => Renders++;
    }
}
