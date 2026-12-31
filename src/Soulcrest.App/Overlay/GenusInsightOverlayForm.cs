using System.Diagnostics;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>Passive, freely placed Genus sidebar. Saved rolls never grant authority to this live window.</summary>
public sealed class GenusInsightOverlayForm : ResizableOverlayForm
{
    private readonly Func<GenusInsightSnapshot> _read;
    private readonly Func<IDisposable> _observe;
    private readonly GenusInsightStateService? _state;
    private readonly LootOverlayIconCache _icons = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    /// <summary>Loading rings turn at 20 frames per second and only for a short time; a longer wait shows a still dash.</summary>
    private readonly System.Windows.Forms.Timer _spinner = new() { Interval = 50 };
    internal static readonly TimeSpan SpinnerLimit = TimeSpan.FromSeconds(5);
    private readonly Func<long> _clock;
    private long _pendingSince;
    private string? _shownGenus;
    private byte? _shownPreset;
    private IReadOnlySet<byte> _shownLocks = new HashSet<byte>();
    private GenusInsightSnapshot _snapshot = GenusInsightSnapshot.Empty;
    private OverlayThemeDefinition _theme;
    private IDisposable? _lease;
    private bool _started, _presentationAllowed;
    private bool _refreshing, _rendering, _disposed;
    private int _refreshQueued;
    private long _sourceRevision, _presentedRevision;
    private GenusMenuPlacement? _docked;
    private bool Eligible => _started && !_disposed && _settings.Current.GenusInsightOverlayEnabled && !Hidden;

    public GenusInsightOverlayForm(GenusInsightStateService state, SettingsService settings)
        : this(() => state.NativeOverlaySnapshot, state.ObserveMenu, settings)
    {
        _state = state;
        state.Changed += QueueRefresh;
    }

    internal GenusInsightOverlayForm(Func<GenusInsightSnapshot> read, Func<IDisposable> observe, SettingsService settings,
        Func<long>? clock = null) : base(settings)
    {
        _read = read; _observe = observe; _clock = clock ?? Stopwatch.GetTimestamp;
        _theme = OverlayThemeDefinition.Resolve(settings.Current.OverlayTheme);
        _scale = GenusInsightOverlayRenderer.NormalizeScale(settings.Current.GenusInsightOverlayScale);
        AutoScaleMode = AutoScaleMode.None;
        Text = "Soulcrest Genus Insight";
        LayeredOverlayPresenter.Configure(this, true, .94);
        _settings.Changed += QueueRefresh;
        _timer.Tick += RefreshTick;
        _spinner.Tick += SpinnerTick;
        ApplyGeometry();
    }

    internal bool RuntimeAvailable => Eligible && GenusInsightOverlayContent.Available(_read());
    public void Start()
    {
        if (_started || _disposed || IsDisposed) return;
        _started = true;
        _ = Handle;
        _timer.Start();
        ApplySettings();
    }
    protected override void SetVisibleCore(bool value)
    {
        if (!value || !Eligible || !_presentationAllowed) { base.SetVisibleCore(false); return; }
        var current = _read();
        base.SetVisibleCore(Visible ? CanKeepVisible(current)
            : GenusInsightOverlayContent.Available(current)
                && _presentedRevision == Volatile.Read(ref _sourceRevision) && SameFrame(_snapshot, current));
    }
    protected override void OnHandleDestroyed(EventArgs e)
    {
        _presentationAllowed = false;
        ReleaseLease();
        base.OnHandleDestroyed(e);
    }
    private void QueueRefresh()
    {
        Interlocked.Increment(ref _sourceRevision);
        if (!_started || !IsHandleCreated || _disposed || IsDisposed || Disposing
            || Interlocked.Exchange(ref _refreshQueued, 1) != 0) return;
        try
        {
            BeginInvoke(() => { Interlocked.Exchange(ref _refreshQueued, 0); if (!_disposed && !IsDisposed) ApplySettings(); });
        }
        catch (InvalidOperationException) { Interlocked.Exchange(ref _refreshQueued, 0); }
    }
    private void RefreshTick(object? sender, EventArgs e) => ApplySettings();
    private void SpinnerTick(object? sender, EventArgs e) => RenderPanel();
    internal bool SpinnerRunning => _spinner.Enabled;

    /// <summary>Rotation of the loading rings, or null while values are confirmed or have been missing for too long.</summary>
    private float? Spinner(bool pending)
    {
        if (!pending) { _pendingSince = 0; _spinner.Stop(); return null; }
        var now = _clock();
        if (_pendingSince == 0) _pendingSince = now;
        var waited = Stopwatch.GetElapsedTime(_pendingSince, now);
        if (waited >= SpinnerLimit) { _spinner.Stop(); return null; }
        _spinner.Start();
        return (float)(waited.TotalSeconds % 1);
    }

    public void ApplySettings()
    {
        if (_disposed || IsDisposed || Disposing) return;
        if (InvokeRequired) { QueueRefresh(); return; }
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            if (Eligible && IsHandleCreated) _lease ??= _observe();
            else ReleaseLease();
            var theme = OverlayThemeDefinition.Resolve(_settings.Current.OverlayTheme);
            if (theme != _theme) { _theme = theme; LockButton.SetTheme(theme); }
            if (!GestureActive) ApplyGeometry();
            ApplyRecordingVisibility();
            if (!Eligible || !IsHandleCreated) { HideFrame(); return; }
            RenderPanel();
        }
        finally { _refreshing = false; }
    }
    private void SetDocked(GenusMenuPlacement? placement)
    {
        if (_docked == placement) return;
        var wasDocked = _docked is not null;
        _docked = placement;
        if (placement is not null) { CancelGesture(); Relock(); }
        if (wasDocked != placement is not null) LockButton.RefreshTarget();
        ApplyGeometry();
    }
    private void ApplyGeometry()
    {
        if (_docked is { } placement) { Bounds = GenusInsightDockedRenderer.Bounds(placement); return; }
        var layout = OverlayRegistry.ReadLayout(_settings.Current, "genus-insight");
        _scale = GenusInsightOverlayRenderer.NormalizeScale(layout.Scale);
        Size = MeasureWindow();
        Location = new(layout.X, layout.Y);
    }
    private protected override Size MeasureWindow() => new((int)Math.Round(GenusInsightOverlayRenderer.BaseWidth * _scale),
        (int)Math.Round(GenusInsightOverlayRenderer.BaseHeight * _scale));
    private protected override Rectangle LockBounds() => _docked is not null ? Rectangle.Empty : Rectangle.Round(new RectangleF((float)(305 * _scale), (float)(47 * _scale),
        (float)(18 * _scale), (float)(18 * _scale)));
    private void ReleaseLease()
    {
        var lease = _lease; _lease = null;
        lease?.Dispose();
    }
    private void HideFrame()
    {
        _presentationAllowed = false;
        Spinner(pending: false);
        CancelGesture();
        Relock();
        if (Visible) base.SetVisibleCore(false);
        LockButton.RefreshTarget();
    }
    internal void RenderPanel()
    {
        if (_rendering || _disposed || !IsHandleCreated || IsDisposed || Disposing) return;
        _rendering = true;
        try
        {
            if (!Eligible) { HideFrame(); return; }
            var revision = Volatile.Read(ref _sourceRevision);
            var snapshot = _read();
            if (!GenusInsightOverlayContent.Available(snapshot)
                && !(snapshot.OverlaySelectionPending && CanKeepVisible(snapshot))) { HideFrame(); return; }
            var placement = _settings.Current.GenusInsightOverlayDocked ? snapshot.MenuPlacement : null;
            // The other tab of the game shows a different list in the same place.
            if (placement is { RollListShown: false }) { HideFrame(); return; }
            SetDocked(placement);
            var spinner = Spinner(snapshot.OverlaySelectionPending);
            if (snapshot.ViewedBoard is { } board)
            {
                _shownGenus = board.Genus; _shownPreset = snapshot.ViewedPreset;
                _shownLocks = board.Slots.Where(slot => slot.IsLocked == true).Select(slot => slot.Slot).ToHashSet();
            }
            // Another category or preset has locks of its own.
            var locks = (snapshot.SelectedGenus ?? snapshot.ReadGenus ?? _shownGenus) == _shownGenus && (snapshot.ViewedPreset ?? _shownPreset) == _shownPreset ? _shownLocks : null;
            using var image = placement is not null
                ? GenusInsightDockedRenderer.Render(snapshot, placement, _settings.Current.LootNameLanguage, _settings.Current.GenusInsightOverlayWishes, _shownGenus, spinner, locks)
                : GenusInsightOverlayRenderer.Render(snapshot, _theme, _scale, _settings.Current.LootNameLanguage, _icons, spinner);
            if (!CheckFrame(snapshot, revision)) return;
            if (!LayeredOverlayPresenter.Present(this, image)) { HideFrame(); return; }
            if (!CheckFrame(snapshot, revision)) return;
            _snapshot = snapshot; _presentedRevision = revision; _presentationAllowed = true;
            if (!Visible) Show();
            if (!CheckFrame(snapshot, revision)) return;
            LockButton.RefreshTarget();
        }
        finally { _rendering = false; }
    }
    private bool CheckFrame(GenusInsightSnapshot snapshot, long revision)
    {
        var current = _read();
        if (Eligible && revision == Volatile.Read(ref _sourceRevision) && SameFrame(snapshot, current)) return true;
        // A newer value may supersede this bitmap without revoking the visible window.
        if (!Eligible || !CanKeepVisible(current)) HideFrame();
        return false;
    }

    private bool CanKeepVisible(GenusInsightSnapshot current) => Visible && SameBinding(_snapshot, current)
        && (current.OverlaySelectionPending || GenusInsightOverlayContent.Available(current));

    private static bool SameBinding(GenusInsightSnapshot first, GenusInsightSnapshot second) =>
        first.ProfileId == second.ProfileId && first.Generation == second.Generation
        && first.MenuSourceGeneration == second.MenuSourceGeneration && first.OverlaySourceGeneration == second.OverlaySourceGeneration;

    private static bool SameFrame(GenusInsightSnapshot expected, GenusInsightSnapshot current) =>
        SameBinding(expected, current) && expected.Sequence == current.Sequence && expected.SelectedGenus == current.SelectedGenus && expected.ReadGenus == current.ReadGenus
        && expected.ViewedPreset == current.ViewedPreset && expected.ObservedAt == current.ObservedAt
        && expected.MenuPlacement == current.MenuPlacement && ReferenceEquals(expected.OverlayWishes, current.OverlayWishes)
        && (expected.OverlaySelectionPending ? current.OverlaySelectionPending
            : GenusInsightOverlayContent.Available(current) && expected.ViewedBoard is { } first && current.ViewedBoard is { } second
                && first.Genus == second.Genus && first.Level == second.Level && first.Slots.SequenceEqual(second.Slots));
    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true; _started = false;
            if (_state is not null) _state.Changed -= QueueRefresh;
            _settings.Changed -= QueueRefresh;
            CancelGesture();
            _timer.Stop(); _timer.Dispose();
            _spinner.Stop(); _spinner.Dispose();
            ReleaseLease();
            _icons.Dispose();
        }
        base.Dispose(disposing);
    }

    private protected override bool CanInteract => Eligible && _docked is null && _presentationAllowed;
    private protected override double NormalizeScale(double scale) => GenusInsightOverlayRenderer.NormalizeScale(scale);
    private protected override void SavePlacement(AppSettings settings, Point location, double scale) =>
        (settings.GenusInsightOverlayX, settings.GenusInsightOverlayY, settings.GenusInsightOverlayScale) = (location.X, location.Y, scale);
    // A frame from before the window was hidden must not return.
    internal override void RefreshOverlay() { HideFrame(); ApplySettings(); }
    // The picture does not show the lock.
    private protected override void RedrawOverlay() { }
    private protected override void OnScaled() => RenderPanel();

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible && !_disposed) CancelGesture();
        base.OnVisibleChanged(e);
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        LayeredOverlayPresenter.Configure(this, true, .94);
        ApplySettings();
    }
}
