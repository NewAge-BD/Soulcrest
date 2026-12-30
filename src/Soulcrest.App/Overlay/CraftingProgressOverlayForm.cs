using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>Independent passive crafting HUD. Hiding never changes confirmed progress or event deadlines.</summary>
public sealed class CraftingProgressOverlayForm : ResizableOverlayForm
{
    private readonly Func<CraftingProgressSnapshot> _read;
    private readonly Action _tick;
    private readonly CraftingProgressService? _tracker;
    private readonly LootOverlayIconCache _icons = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _animationTimer = new() { Interval = 33 };
    private CraftingProgressSnapshot _snapshot = CraftingProgressSnapshot.Empty;
    private OverlayThemeDefinition _theme;
    private bool _showRequested;
    private bool _refreshing, _rendering, _ticking;
    private int _refreshQueued;

    public CraftingProgressOverlayForm(CraftingProgressService tracker, SettingsService settings)
        : this(() => tracker.Snapshot, tracker.Tick, settings)
    {
        _tracker = tracker;
        tracker.Changed += QueueRefresh;
    }

    internal CraftingProgressOverlayForm(Func<CraftingProgressSnapshot> read, Action tick, SettingsService settings) : base(settings)
    {
        _read = read; _tick = tick;
        _theme = OverlayThemeDefinition.Resolve(settings.Current.OverlayTheme);
        _scale = CraftingProgressOverlayRenderer.NormalizeScale(settings.Current.CraftingProgressOverlayScale);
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

    private void QueueRefresh()
    {
        if (_ticking || !IsHandleCreated || IsDisposed || Disposing || Interlocked.Exchange(ref _refreshQueued, 1) != 0) return;
        try
        {
            BeginInvoke(() => { Interlocked.Exchange(ref _refreshQueued, 0); if (!IsDisposed && !Disposing) ApplySettings(); });
        }
        catch (InvalidOperationException) { Interlocked.Exchange(ref _refreshQueued, 0); }
    }
    private void RefreshTick(object? sender, EventArgs e)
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
            _snapshot = next;
            var theme = OverlayThemeDefinition.Resolve(_settings.Current.OverlayTheme);
            if (theme != _theme) { _theme = theme; LockButton.SetTheme(theme); }
            if (!GestureActive)
            {
                _scale = CraftingProgressOverlayRenderer.NormalizeScale(_settings.Current.CraftingProgressOverlayScale);
                Size = MeasureWindow();
                var working = WorkingArea();
                Location = new(_settings.Current.CraftingProgressOverlayX ?? working.Right - Width - 24,
                    _settings.Current.CraftingProgressOverlayY ?? working.Top + 220);
            }
            ApplyRecordingVisibility();
            if (IsHandleCreated || _showRequested) SetVisibleCore(_settings.Current.CraftingProgressOverlayEnabled);
            _animationTimer.Enabled = Visible && !Hidden && AnimationsEnabled
                && (_snapshot.Rows.Any(row => row.EventAgeSeconds < 1) || _snapshot.IsCompletionVisible && _snapshot.CompletionAgeSeconds < 1);
            RenderPanel();
        }
        finally { _refreshing = false; }
    }
    private Rectangle WorkingArea() => _settings.Current.CraftingProgressOverlayX is { } x && _settings.Current.CraftingProgressOverlayY is { } y
        ? Screen.FromPoint(new(x, y)).WorkingArea : (Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
    private protected override Size MeasureWindow() => new((int)Math.Round(CraftingProgressOverlayRenderer.BaseWidth * _scale),
        (int)Math.Round(CraftingProgressOverlayRenderer.HeightFor(_snapshot.Rows.Length) * _scale));
    private protected override Rectangle LockBounds() => Rectangle.Round(new RectangleF((float)(328 * _scale), (float)(8 * _scale), (float)(18 * _scale), (float)(18 * _scale)));
    internal void RenderPanel()
    {
        if (_rendering || !IsHandleCreated || IsDisposed || Disposing || Hidden || !_snapshot.HasContent) return;
        _rendering = true;
        try
        {
            using var image = CraftingProgressOverlayRenderer.Render(_snapshot, _theme, _scale,
                _settings.Current.LootNameLanguage, AnimationsEnabled, _icons);
            LayeredOverlayPresenter.Present(this, image);
            LockButton.RefreshTarget();
        }
        finally { _rendering = false; }
    }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    private bool AnimationsEnabled => !_settings.Current.CraftingProgressOverlayReducedMotion
        && _settings.Current.LootDropAnimationsEnabled && ReadSystemAnimationsEnabled();
    private static bool ReadSystemAnimationsEnabled() => QuerySystemAnimations(0x1042, 0, out var enabled, 0) && enabled;
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool QuerySystemAnimations(uint action, uint parameter,
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] out bool enabled, uint flags);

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

    private protected override double NormalizeScale(double scale) => CraftingProgressOverlayRenderer.NormalizeScale(scale);
    private protected override void SavePlacement(AppSettings settings, Point location, double scale) =>
        (settings.CraftingProgressOverlayX, settings.CraftingProgressOverlayY, settings.CraftingProgressOverlayScale) = (location.X, location.Y, scale);
    internal override void RefreshOverlay() => ApplySettings();
    private protected override void RedrawOverlay() => RenderPanel();

    protected override void SetVisibleCore(bool value)
    {
        if (value) _showRequested = true;
        base.SetVisibleCore(value && _settings?.Current.CraftingProgressOverlayEnabled == true && _snapshot.HasContent);
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible && !IsDisposed && !Disposing) _animationTimer.Stop();
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        LayeredOverlayPresenter.Configure(this, true, .94);
        RenderPanel();
    }
}
