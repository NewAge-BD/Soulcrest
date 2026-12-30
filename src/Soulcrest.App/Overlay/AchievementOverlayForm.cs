using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>Independent passive achievement HUD. Hiding changes presentation, never completion deadlines.</summary>
public sealed class AchievementOverlayForm : ResizableOverlayForm
{
    private readonly Func<AchievementTrackerSnapshot> _read;
    private readonly Action _tick;
    private readonly AchievementTrackerService? _tracker;
    private readonly LootOverlayIconCache _icons = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _animationTimer = new() { Interval = 33 };
    private AchievementTrackerSnapshot _snapshot = AchievementTrackerSnapshot.Empty;
    private OverlayThemeDefinition _theme;
    private bool _showRequested;
    private bool _refreshing, _rendering, _ticking;
    private int _refreshQueued, _scrollOffset;

    public AchievementOverlayForm(AchievementTrackerService tracker, SettingsService settings)
        : this(() => tracker.Snapshot, tracker.Tick, settings)
    {
        _tracker = tracker;
        tracker.Changed += QueueRefresh;
    }

    internal AchievementOverlayForm(Func<AchievementTrackerSnapshot> read, Action tick, SettingsService settings) : base(settings)
    {
        _read = read; _tick = tick;
        _theme = OverlayThemeDefinition.Resolve(settings.Current.OverlayTheme);
        _scale = AchievementOverlayRenderer.NormalizeScale(settings.Current.AchievementOverlayScale);
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(_theme.Surface.R, _theme.Surface.G, _theme.Surface.B);
        LayeredOverlayPresenter.Configure(this, true, .94);
        _settings.Changed += QueueRefresh;
        _timer.Tick += RefreshTick;
        _animationTimer.Tick += RefreshTick;
        _timer.Start();
        _tick();
        ApplySettings();
    }

    internal int ScrollOffset => _scrollOffset;
    internal bool AnimationRunning => _animationTimer.Enabled;
    private void QueueRefresh()
    {
        if (_ticking || !IsHandleCreated || IsDisposed || Disposing || Interlocked.Exchange(ref _refreshQueued, 1) != 0) return;
        try
        {
            BeginInvoke(() => { Interlocked.Exchange(ref _refreshQueued, 0); if (!IsDisposed && !Disposing) ApplySettings(); });
        }
        catch (InvalidOperationException) { Interlocked.Exchange(ref _refreshQueued, 0); }
    }
    internal void RefreshTick(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing || _ticking) return;
        _ticking = true;
        try { _tick(); }
        finally { _ticking = false; }
        ApplySettings();
    }

    public void ApplySettings()
    {
        if (_refreshing || IsDisposed || Disposing) return;
        _refreshing = true;
        try
        {
            var next = _read();
            if (_snapshot.Binding != next.Binding) _scrollOffset = 0;
            _snapshot = next;
            var theme = OverlayThemeDefinition.Resolve(_settings.Current.OverlayTheme);
            if (theme != _theme) { _theme = theme; LockButton.SetTheme(theme); }
            if (!GestureActive)
            {
                _scale = AchievementOverlayRenderer.NormalizeScale(_settings.Current.AchievementOverlayScale);
                Size = MeasureWindow();
                var working = WorkingArea();
                Location = new(_settings.Current.AchievementOverlayX ?? working.Right - Width - 24,
                    _settings.Current.AchievementOverlayY ?? working.Top + 24);
            }
            ClampScroll();
            ApplyRecordingVisibility();
            if (IsHandleCreated || _showRequested) SetVisibleCore(_settings.Current.AchievementOverlayEnabled);
            _animationTimer.Enabled = Visible && !Hidden && _snapshot.Rows.Any(row => row.IsAnimating);
            RenderPanel();
        }
        finally { _refreshing = false; }
    }
    private Rectangle WorkingArea() => _settings.Current.AchievementOverlayX is { } x && _settings.Current.AchievementOverlayY is { } y
        ? Screen.FromPoint(new(x, y)).WorkingArea : (Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
    private protected override Size MeasureWindow() => new((int)Math.Round(AchievementOverlayRenderer.BaseWidth * _scale),
        AchievementOverlayRenderer.ViewportHeight(_snapshot.Rows.Length, _scale, WorkingArea().Height));
    private protected override Rectangle LockBounds() => Rectangle.Round(new RectangleF((float)(328 * _scale), (float)(8 * _scale), (float)(18 * _scale), (float)(18 * _scale)));
    private void ClampScroll()
    {
        var viewport = Math.Max(0, Height / _scale - AchievementOverlayRenderer.HeaderHeight - AchievementOverlayRenderer.FooterHeight);
        _scrollOffset = Math.Clamp(_scrollOffset, 0, Math.Max(0, _snapshot.Rows.Length * AchievementOverlayRenderer.RowHeight - (int)Math.Floor(viewport)));
    }
    internal void ScrollRows(int delta)
    {
        _scrollOffset = Math.Max(0, _scrollOffset + delta * AchievementOverlayRenderer.RowHeight / 2);
        ClampScroll();
        RenderPanel();
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (InteractionAllowed && !Locked) ScrollRows(-Math.Sign(e.Delta));
    }
    private (nint Handle, Rectangle Bounds, System.Collections.Immutable.ImmutableArray<AchievementTrackerRow> Rows, OverlayThemeDefinition Theme, double Scale, int Scroll, string Language)? _presented;
    /// <summary>How often the panel was really drawn; the timer asks four times a second, mostly without any change.</summary>
    internal int PresentationCount { get; private set; }
    internal void RenderPanel()
    {
        if (_rendering || !IsHandleCreated || IsDisposed || Disposing || Hidden || !_snapshot.HasContent) return;
        _rendering = true;
        try
        {
            // The tracker keeps its rows until one changes, an animation included; the layered window keeps its pixels.
            var next = (Handle, Bounds, _snapshot.Rows, _theme, _scale, _scrollOffset, _settings.Current.LootNameLanguage + "/" + UiText.Language);
            if (_presented != next)
            {
                _presented = null;
                using var image = AchievementOverlayRenderer.Render(_snapshot.Rows, _theme, _scale, Height, _scrollOffset,
                    _settings.Current.LootNameLanguage, _icons);
                if (LayeredOverlayPresenter.Present(this, image)) { _presented = next; PresentationCount++; }
            }
            LockButton.RefreshTarget();
        }
        finally { _rendering = false; }
    }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            if (_tracker is not null) _tracker.Changed -= QueueRefresh;
            _settings.Changed -= QueueRefresh;
            _timer.Stop(); _timer.Dispose(); _animationTimer.Stop(); _animationTimer.Dispose();
            _icons.Dispose();
        }
        base.Dispose(disposing);
    }

    private protected override double NormalizeScale(double scale) => AchievementOverlayRenderer.NormalizeScale(scale);
    private protected override void SavePlacement(AppSettings settings, Point location, double scale) =>
        (settings.AchievementOverlayX, settings.AchievementOverlayY, settings.AchievementOverlayScale) = (location.X, location.Y, scale);
    internal override void RefreshOverlay() => ApplySettings();
    private protected override void RedrawOverlay() => RenderPanel();
    private protected override void OnScaled() { ClampScroll(); RenderPanel(); }

    protected override void SetVisibleCore(bool value)
    {
        if (value) _showRequested = true;
        base.SetVisibleCore(value && _settings?.Current.AchievementOverlayEnabled == true && _snapshot.HasContent);
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible && !IsDisposed && !Disposing) _animationTimer.Stop();
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _presented = null;
        LayeredOverlayPresenter.Configure(this, true, .94);
        RenderPanel();
    }
}
