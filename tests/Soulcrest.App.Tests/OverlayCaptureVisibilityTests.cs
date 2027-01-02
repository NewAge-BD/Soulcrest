using Soulcrest.App.Overlay;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>What Windows is asked for when an overlay window may or may not appear in recordings.</summary>
public sealed class OverlayCaptureVisibilityTests
{
    [Fact]
    public Task AWindowStaysOutOfRecordingsUntilItIsAllowed() => RunSta((window, asked, refusals) =>
    {
        var capture = new OverlayCaptureVisibility(window, asked.Accept, refusals);
        Assert.Empty(asked.Values);
        window.Open();
        Assert.Equal(new[] { false }, asked.Values);
        capture.Visible = true;
        Assert.Equal(new[] { false, true }, asked.Values);
    });

    [Fact]
    public Task AChoiceBeforeTheWindowOpensIsUsedFromTheStart() => RunSta((window, asked, refusals) =>
    {
        _ = new OverlayCaptureVisibility(window, asked.Accept, refusals) { Visible = true };
        window.Open();
        Assert.Equal(new[] { true }, asked.Values);
    });

    [Fact]
    public Task RepeatedFramesDoNotAskWindowsAgain() => RunSta((window, asked, refusals) =>
    {
        var capture = new OverlayCaptureVisibility(window, asked.Accept, refusals);
        window.Open();
        for (var frame = 0; frame < 100; frame++) capture.Visible = true;
        Assert.Equal(new[] { false, true }, asked.Values);
    });

    [Fact]
    public Task ANewNativeWindowGetsTheChoiceAgain() => RunSta((window, asked, refusals) =>
    {
        _ = new OverlayCaptureVisibility(window, asked.Accept, refusals) { Visible = true };
        window.Open(); var first = window.Handle;
        window.Recreate();
        Assert.Equal(new[] { true, true }, asked.Values);
        Assert.Equal(new[] { first, window.Handle }, asked.Handles);
    });

    [Fact]
    public Task ARefusedChoiceIsCountedAndTriedAgain() => RunSta((window, asked, refusals) =>
    {
        var capture = new OverlayCaptureVisibility(window, asked.Refuse, refusals);
        window.Open();
        capture.Visible = false;
        Assert.Equal(new[] { false, false }, asked.Values); Assert.Equal(1, refusals.Windows);
        asked.Refusing = false;
        capture.Visible = false; capture.Visible = false;
        Assert.Equal(3, asked.Values.Count); Assert.Equal(0, refusals.Windows);
    });

    [Fact]
    public Task AClosedWindowNoLongerCountsAsRefused() => RunSta((window, asked, refusals) =>
    {
        _ = new OverlayCaptureVisibility(window, asked.Refuse, refusals);
        window.Open(); Assert.Equal(1, refusals.Windows);
        window.Dispose(); Assert.Equal(0, refusals.Windows);
    });

    private static async Task RunSta(Action<Window, Asked, CaptureRefusals> action)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { using var window = new Window(); action(window, new(), new()); completed.SetResult(); }
            catch (Exception error) { completed.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    /// <summary>What reached Windows.</summary>
    private sealed class Asked
    {
        internal List<bool> Values { get; } = [];
        internal List<nint> Handles { get; } = [];
        internal bool Refusing = true;
        internal bool Accept(nint handle, bool visible) { Handles.Add(handle); Values.Add(visible); return true; }
        internal bool Refuse(nint handle, bool visible) { Accept(handle, visible); return !Refusing; }
    }

    private sealed class Window : Form
    {
        internal void Open() => _ = Handle;
        internal void Recreate() => RecreateHandle();
    }
}
