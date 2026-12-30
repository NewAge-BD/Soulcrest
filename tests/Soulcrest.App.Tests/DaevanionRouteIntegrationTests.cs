using System.Diagnostics;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>The layer of "Im Spiel verteilen" in a real window.</summary>
public sealed class DaevanionRouteIntegrationTests
{
    [RequiresTheory(TestRequirement.InteractiveDesktop)]
    [InlineData("source")] [InlineData("off")] [InlineData("unclear")] [InlineData("finished")]
    public Task WithoutACurrentBoardOrOpenStepsTheLayerDisappears(string reason) => OnSta(() =>
    {
        DaevanionSnapshot? source = DaevanionRouteRendererTests.Picture(); var view = Steps(1);
        using var form = new DaevanionRouteForm(() => source, _ => view);
        form.RefreshRoute(false);
        Assert.True(form.Visible);
        switch (reason)
        {
            case "source": source = null; break;
            case "off": view = view with { On = false }; break;
            case "unclear": view = view with { Steps = null }; break;
            case "finished": view = Steps(2, finished: true); break;
        }
        form.RefreshRoute(false);
        Assert.False(form.Visible); Assert.Null(form.ShownSource);
    });

    [RequiresFact(TestRequirement.InteractiveDesktop)]
    public Task ABoardThatChangesWhileDrawingIsDrawnAgainAtOnce() => OnSta(() =>
    {
        var original = DaevanionRouteRendererTests.Picture(); var reads = 0;
        var masked = original with { FrameAt = original.FrameAt + 1, Detection = original.Detection with { StartVisible = false } };
        using var form = new DaevanionRouteForm(() => ++reads == 1 ? original : masked, _ => Steps(1));
        form.RefreshRoute(false);
        Assert.True(form.Visible); Assert.Same(masked, form.ShownSource);
    });

    [RequiresTheory(TestRequirement.InteractiveDesktop)]
    [InlineData(2)] [InlineData(3)]
    public Task StepsThatChangeWhileDrawingAreDrawnAgainAtOnce(int changeOnRead) => OnSta(() =>
    {
        var source = DaevanionRouteRendererTests.Picture(); var reads = 0;
        using var form = new DaevanionRouteForm(() => source, _ => Steps(++reads < changeOnRead ? 1 : 2));
        form.RefreshRoute(false);
        Assert.True(form.Visible); Assert.True(reads >= changeOnRead + 1);
    });

    [RequiresFact(TestRequirement.InteractiveDesktop)]
    public Task ASourceThatNeverSettlesIsHiddenInsteadOfShowingOutdatedArtwork() => OnSta(() =>
    {
        var source = DaevanionRouteRendererTests.Picture(); var reads = 0;
        using var form = new DaevanionRouteForm(() => source, _ => Steps(++reads));
        form.RefreshRoute(false);
        Assert.False(form.Visible); Assert.Null(form.ShownSource);
    });

    [RequiresFact(TestRequirement.InteractiveDesktop)]
    public Task NewFramesOfAnUnchangedBoardNeverHideTheLayer() => OnSta(() =>
    {
        // User report 2026-12-24: every frame that arrived during drawing hid the layer until the next tick.
        var source = DaevanionRouteRendererTests.Picture();
        using var form = new DaevanionRouteForm(() => source = source with { FrameAt = source.FrameAt + 1 }, _ => Steps(1));
        form.RefreshRoute(false);
        Assert.True(form.Visible);
        var hidden = 0; form.VisibleChanged += (_, _) => { if (!form.Visible) hidden++; };
        for (var i = 0; i < 20; i++) form.RefreshRoute(false);
        Assert.True(form.Visible); Assert.Equal(0, hidden);
        Assert.Equal(source.FrameAt, form.ShownSource!.FrameAt);
    });

    [RequiresFact(TestRequirement.InteractiveDesktop)]
    public Task TheLayerLetsClicksThroughAndStaysOutOfTheTaskbar() => OnSta(() =>
    {
        var source = DaevanionRouteRendererTests.Picture();
        using var form = new DaevanionRouteForm(() => source, _ => Steps(1));
        form.RefreshRoute(false);
        var styles = NativeMethods.GetWindowLongPtr(form.Handle, NativeMethods.GWL_EXSTYLE);
        Assert.NotEqual(0, styles & NativeMethods.WS_EX_TRANSPARENT);
        Assert.NotEqual(0, styles & NativeMethods.WS_EX_NOACTIVATE);
        Assert.NotEqual(0, styles & NativeMethods.WS_EX_TOOLWINDOW);
        Assert.False(form.ShowInTaskbar);
    });

    /// <summary>Two nodes of the example board are still missing, or none.</summary>
    private static DaevanionDistributionView Steps(long revision, bool finished = false)
    {
        var board = DaevanionRouteRendererTests.Picture().Board;
        var target = new HashSet<int> { 2, 3 };
        return new("normal", true, revision, DaevanionDistribution.Calculate([board], target, finished ? target : new HashSet<int>(), 10), []);
    }

    private static Task OnSta(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception error) { completion.SetException(error); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        return completion.Task;
    }
}
