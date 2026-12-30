using System.Diagnostics;
using System.Runtime.InteropServices;
using Soulcrest.App.Services;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Overlay;

/// <summary>Passive layer that marks the steps of "Im Spiel verteilen" on the recognised board.</summary>
internal sealed class DaevanionRouteForm : OverlayForm
{
    private sealed record Selection(string Key, DaevanionDistribution Steps);
    private readonly Func<DaevanionSnapshot?> _currentSource;
    private readonly Func<DaevanionSnapshot, DaevanionDistributionView?> _distribution;
    private readonly DaevanionRouteRenderer _renderer = new();
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 16 };
    private DaevanionSnapshot? _shown;
    private string _selection = "";
    private bool _recordings, _disposing;
    private bool? _appliedRecordings;

    internal DaevanionSnapshot? ShownSource => _shown;

    internal DaevanionRouteForm(Func<DaevanionSnapshot?> currentSource,
        Func<DaevanionSnapshot, DaevanionDistributionView?> distribution)
    {
        _currentSource = currentSource; _distribution = distribution;
        AutoScaleMode = AutoScaleMode.None;
        _refresh.Tick += (_, _) => RefreshRoute(_recordings);
    }

    internal void RefreshRoute(bool visibleInRecordings)
    {
        if (_disposing || IsDisposed) return;
        _recordings = visibleInRecordings;
        var snapshot = _currentSource();
        var selection = snapshot is null ? null : Select(snapshot);
        if (snapshot is null || selection is null) { Suppress(); return; }
        _refresh.Start();
        try
        {
            // The capture publishes a new frame several times a second, often while this one is being drawn. Only a
            // change of the artwork needs a new drawing, and it is redrawn at once instead of leaving an empty interval.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (TryPresent(snapshot, selection, visibleInRecordings)) return;
                snapshot = _currentSource();
                selection = snapshot is null ? null : Select(snapshot);
                if (snapshot is null || selection is null) { Suppress(); return; }
            }
            HideArtwork();
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or ExternalException)
        {
            Suppress();
            Trace.TraceWarning("Daevanion route presentation: {0}", error.GetType().Name);
        }
    }

    /// <summary>False when source or steps changed meanwhile; nothing outdated has been shown then.</summary>
    private bool TryPresent(DaevanionSnapshot snapshot, Selection selection, bool visibleInRecordings)
    {
        var area = DaevanionOverlayForm.SurfaceBounds(snapshot);
        if (area.IsEmpty) { Suppress(); return true; }
        // The newest source while it still shows exactly this artwork.
        DaevanionSnapshot? Unchanged() => _currentSource() is { } current && Select(current) is { } next && next.Key == selection.Key
            && SameArtwork(snapshot, current) ? current : null;

        if (Visible && _shown is { } shown && _selection == selection.Key && SameArtwork(shown, snapshot))
        {
            ApplyRecordingVisibility(visibleInRecordings);
            if (Unchanged() is not { } current) return false;
            _shown = current;
            BringForward();
            return true;
        }

        using var image = _renderer.RenderSteps(area.Size, snapshot.Board, snapshot.Detection, selection.Steps, area.Location);
        if (Unchanged() is not { } latest) return false;
        var target = new Rectangle(latest.GameBounds.X + area.X, latest.GameBounds.Y + area.Y, area.Width, area.Height);
        if (Bounds != target) Bounds = target;
        _ = Handle;
        ApplyRecordingVisibility(visibleInRecordings);
        LayeredOverlayPresenter.Configure(this, true, 1);

        // Recheck source and steps after all handle/placement callbacks as well.
        if (Unchanged() is not { } final) return false;
        if (!LayeredOverlayPresenter.Present(this, image)) { HideArtwork(); return true; }
        _shown = final; _selection = selection.Key;
        if (!Visible) Show();
        BringForward();
        return true;
    }

    private Selection? Select(DaevanionSnapshot snapshot) => _distribution(snapshot) is { On: true, Steps: { } steps } view
        && snapshot.Board.Nodes.Any(n => steps.Purchases.Contains(n.Id) || steps.Refunds.Contains(n.Id) || steps.NextRefund == n.Id)
            ? new($"{snapshot.Board.Id}\n{view.Revision}", steps) : null;

    /// <summary>The frame time is no part of the picture: an unchanged board keeps its drawing.</summary>
    internal static bool SameArtwork(DaevanionSnapshot previous, DaevanionSnapshot current) =>
        previous.Detection.StartVisible == current.Detection.StartVisible
        && DaevanionOverlayForm.HasSameContent(previous, current);

    internal void Suppress()
    {
        if (_disposing || IsDisposed) return;
        _refresh.Stop(); HideArtwork();
    }

    private void HideArtwork() { _shown = null; _selection = ""; Hide(); }
    private void ApplyRecordingVisibility(bool value)
    {
        if (!IsHandleCreated || _appliedRecordings == value) return;
        NativeMethods.SetCaptureVisibility(Handle, value); _appliedRecordings = value;
    }
    private void BringForward()
    {
        if (Visible && IsHandleCreated) SetWindowPos(Handle, new nint(-1), 0, 0, 0, 0, 0x0010 | 0x0001 | 0x0002);
    }

    protected override void OnHandleCreated(EventArgs e)
    { base.OnHandleCreated(e); NativeMethods.SetCaptureVisibility(Handle, _recordings); _appliedRecordings = _recordings; }
    protected override void OnHandleDestroyed(EventArgs e)
    { _shown = null; _appliedRecordings = null; base.OnHandleDestroyed(e); }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { e.Cancel = true; base.OnDpiChanged(e); }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposing)
        { _disposing = true; _refresh.Stop(); _refresh.Dispose(); _shown = null; }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}
