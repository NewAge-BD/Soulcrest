using System.Runtime.InteropServices;
using Soulcrest.App.Capture;
using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>
/// The clickable buttons in the lower left corner of the in-game minimap and the menu of the pickaxe or the crest. The window never takes the
/// focus, its transparent parts let the mouse through, and a new picture is drawn only when something visible has changed.
/// </summary>
public sealed class MinimapButtonsForm : OverlayForm, IContextOverlayWindow
{
    // The shared menu check answers about twice a second; asking twice as often keeps the delay after its answer short.
    private const int WatchMilliseconds = 250, MenuMilliseconds = 100;
    private static readonly TimeSpan MenuIdle = TimeSpan.FromSeconds(4);
    private readonly MinimapButtonsService _buttons;
    private readonly SettingsService _settings;
    private readonly GameHudService _hud;
    private readonly Func<Rectangle?> _gameWindow;
    private readonly Func<Rectangle, double?, bool?>? _menuOpen;
    private readonly MinimapButtonsRenderer _renderer;
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = WatchMilliseconds };
    private readonly System.Windows.Forms.Timer _menuWatch = new() { Interval = MenuMilliseconds };
    private readonly ToolTip _tooltip = new() { InitialDelay = 450, ReshowDelay = 100, AutoPopDelay = 5000, ShowAlways = true };
    private bool _started, _suppressed, _placementHidden, _foregroundSuppressed, _gameMenuOpen, _disposing;
    private int _queued, _checking, _scroll;
    private Rectangle? _window;
    /// <summary>The button whose menu is open: the pickaxe, the crest or none. One field, so both can never be open.</summary>
    private MinimapButtonsPart _menu;
    private MinimapButtonsHit _hover, _pressed;
    private MinimapButtonsPicture? _shown;
    private long _menuUsedAt;
    private string _tooltipText = "";

    public MinimapButtonsForm(MinimapButtonsService buttons, SettingsService settings, GameHudService hud, GameMenuWatch menus, string? mapDataDirectory)
        : this(buttons, settings, hud, mapDataDirectory, MonitorCapture.GameWindowBounds, menus.MenuOpen) { }

    internal MinimapButtonsForm(MinimapButtonsService buttons, SettingsService settings, GameHudService hud, string? mapDataDirectory,
        Func<Rectangle?> gameWindow, Func<Rectangle, double?, bool?>? menuOpen)
    {
        (_buttons, _settings, _hud, _gameWindow, _menuOpen) = (buttons, settings, hud, gameWindow, menuOpen);
        _renderer = new(mapDataDirectory);
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.StandardDoubleClick, false);
        _watch.Tick += (_, _) => WatchGame();
        _menuWatch.Tick += (_, _) => WatchMenu(Cursor.Position, ButtonDown());
    }

    private protected override bool ClickThrough => false;
    internal MinimapButtonsPart MenuShown => _menu;
    internal MinimapButtonsPicture? Picture => _shown;
    /// <summary>Pictures drawn so far; the tests use it to rule out needless work.</summary>
    internal int Drawn { get; private set; }

    private bool Allowed => _started && !_disposing && !_suppressed && !_placementHidden && !_foregroundSuppressed && _settings.Current.MinimapButtonsEnabled;

    public void Start()
    {
        if (_started || _disposing) return;
        _started = true;
        _ = Handle;
        _buttons.Changed += Queue;
        _buttons.RoutesChanged += RoutesChanged;
        _settings.Changed += Queue;
        _hud.Changed += Queue;
        ApplyAllowed();
    }

    public void SetSuppressed(bool suppressed) { if (_suppressed != suppressed) { _suppressed = suppressed; ApplyAllowed(); } }
    public void SetPlacementHidden(bool hidden) { if (_placementHidden != hidden) { _placementHidden = hidden; ApplyAllowed(); } }
    public void SetForegroundSuppressed(bool suppressed) { if (_foregroundSuppressed != suppressed) { _foregroundSuppressed = suppressed; ApplyAllowed(); } }

    private void ApplyAllowed()
    {
        if (!Allowed) CloseMenu();
        RefreshButtons();
    }

    private void RoutesChanged() { if (_menu == MinimapButtonsPart.Routes) Queue(); }

    // Tracking, settings and routes report from several threads; waiting messages share one update.
    private void Queue()
    {
        if (_disposing || !IsHandleCreated || Interlocked.Exchange(ref _queued, 1) != 0) return;
        try { BeginInvoke(() => { Volatile.Write(ref _queued, 0); RefreshButtons(); }); }
        catch (InvalidOperationException) { Volatile.Write(ref _queued, 0); }
    }

    /// <summary>Only while the buttons may show: follows the game window and its open menus.</summary>
    internal void WatchGame()
    {
        if (!Allowed) return;
        FollowWindow();
        CheckGameMenu();
        RefreshButtons();
    }

    // Also while the tracking runs: standing still or paused it looks at the game only about every two seconds, and the buttons stayed
    // over menus and the world map that long (user report 2027-01-02). The answer is shared with the other overlays.
    private void CheckGameMenu()
    {
        if (_window is not { } window) { SetGameMenu(false); return; }
        if (_menuOpen is not { } check || Interlocked.Exchange(ref _checking, 1) != 0) return;
        var uiScale = _hud.UiScaleFor(window.Size); // null: the check searches every size
        _ = Task.Run(() =>
        {
            bool? open = null;
            try { open = check(window, uiScale); }
            catch (Exception error) when (error is ExternalException or InvalidOperationException or ArgumentException or OpenCvSharp.OpenCVException)
            { System.Diagnostics.Trace.TraceWarning("Minimap buttons, menu check: {0}", error.GetType().Name); }
            finally { Volatile.Write(ref _checking, 0); }
            if (open is { } known && SetGameMenu(known)) Queue();
        });
    }

    private bool SetGameMenu(bool open)
    {
        if (Volatile.Read(ref _gameMenuOpen) == open) return false;
        Volatile.Write(ref _gameMenuOpen, open);
        _buttons.GameMenuOpen = open;
        return true;
    }

    private void FollowWindow()
    {
        var window = _gameWindow();
        if (window == _window) return;
        _window = window;
        // Without tracking nobody else notices that the game moved to another resolution or monitor.
        if (window is not null) _hud.UpdateWindow();
    }

    internal void RefreshButtons()
    {
        if (_disposing || IsDisposed) return;
        if (!Allowed) { _watch.Stop(); Conceal(); return; }
        if (!_watch.Enabled) { _watch.Start(); FollowWindow(); CheckGameMenu(); }
        VisibleInRecordings = _settings.Current.OverlaysInRecordings;
        var routes = _menu == MinimapButtonsPart.Routes ? _buttons.Routes() : null;
        ProgressionOptions? progression = _menu == MinimapButtonsPart.Progression ? _buttons.Progression : null;
        if (_gameMenuOpen || _window is not { } window || _hud.Minimap.Area is not { } minimap
            || MinimapButtonsLayout.Create(minimap, window, _hud.ControlScale(window.Size), routes?.Count, progression is not null) is not { } layout)
        { CloseMenu(); Conceal(); return; }
        _scroll = Math.Clamp(_scroll, 0, layout.MaximumScroll(routes?.Count ?? 0));
        var picture = new MinimapButtonsPicture(layout, _buttons.State, routes, _scroll, _hover, _pressed,
            _settings.Current.LootNameLanguage == "de" ? "de" : "en", progression);
        if (Visible && picture.Same(_shown)) return;
        if (Bounds != layout.Bounds) Bounds = layout.Bounds;
        if (!Draw(picture)) { Conceal(); return; }
        _shown = picture;
        if (!Visible) Show();
        _buttons.Window = (true, _menu == MinimapButtonsPart.Routes, _menu == MinimapButtonsPart.Progression);
        UpdateTooltip();
    }

    private bool Draw(MinimapButtonsPicture picture)
    {
        try
        {
            using var image = _renderer.Render(picture);
            Drawn++;
            LayeredOverlayPresenter.Configure(this, true, 1);
            return LayeredOverlayPresenter.Present(this, image);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or ExternalException)
        {
            System.Diagnostics.Trace.TraceWarning("Minimap buttons: {0}", error.GetType().Name);
            return false;
        }
    }

    private void Conceal()
    {
        (_shown, _hover, _pressed) = (null, default, default);
        _buttons.Window = default;
        if (!Visible) return;
        _tooltip.Hide(this);
        Hide();
    }

    private void CloseMenu()
    {
        if (_menu == MinimapButtonsPart.None) return;
        _menu = MinimapButtonsPart.None;
        _menuWatch.Stop();
    }

    private void ToggleMenu(MinimapButtonsPart button)
    {
        if (_menu == button) { CloseMenu(); return; }
        (_menu, _scroll, _menuUsedAt) = (button, 0, Environment.TickCount64);
        _menuWatch.Start();
    }

    // The window has no focus that could be lost: a click beside the menu or a few seconds without the mouse close it.
    internal void WatchMenu(Point cursor, bool mouseDown)
    {
        if (_menu == MinimapButtonsPart.None || _shown is not { } shown) return;
        var inside = shown.Hit(new(cursor.X - Left, cursor.Y - Top), _scroll).Part != MinimapButtonsPart.None;
        var now = Environment.TickCount64;
        if (inside) { _menuUsedAt = now; return; }
        if (!mouseDown && now - _menuUsedAt < MenuIdle.TotalMilliseconds) return;
        CloseMenu();
        RefreshButtons();
    }

    private static bool ButtonDown() => NativeMethods.GetAsyncKeyState(1) < 0 || NativeMethods.GetAsyncKeyState(2) < 0;

    private MinimapButtonsHit HitAt(Point point) => _shown?.Hit(point, _scroll) ?? default;

    private void SetHover(MinimapButtonsHit hit)
    {
        if (_hover == hit) return;
        _hover = hit;
        Cursor = hit.Clickable ? Cursors.Hand : Cursors.Default;
        RefreshButtons();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); SetHover(HitAt(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(default); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !Visible) return;
        _hover = _pressed = HitAt(e.Location);
        if (_pressed.Part == MinimapButtonsPart.Scrollbar && _shown is { Routes.Count: var count } shown)
        {
            var (top, height) = (shown.Layout.Row(0).Top, shown.Layout.VisibleRows * shown.Layout.Row(0).Height);
            _scroll = (int)Math.Round((e.Y - top) / height * shown.Layout.MaximumScroll(count));
        }
        RefreshButtons();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        var (pressed, released) = (_pressed, HitAt(e.Location));
        _pressed = default;
        if (Visible && pressed == released) Use(released);
        RefreshButtons();
    }

    private void Use(MinimapButtonsHit hit)
    {
        switch (hit.Part)
        {
            case MinimapButtonsPart.Tracking: _buttons.ToggleTracking(); break;
            case MinimapButtonsPart.BossRush: _buttons.ToggleBossRush(); break;
            case MinimapButtonsPart.Routes or MinimapButtonsPart.Progression: ToggleMenu(hit.Part); break;
            case MinimapButtonsPart.Choice: _buttons.ChooseProgression(hit.Row); break;
            case MinimapButtonsPart.Switch: _buttons.ToggleProgression(); break;
            case MinimapButtonsPart.Row when _shown?.Routes is { } routes && hit.Row < routes.Count: _buttons.ToggleRoute(routes[hit.Row].Id); break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_shown is not { Routes.Count: var count } shown) return;
        _scroll = Math.Clamp(_scroll - Math.Sign(e.Delta), 0, shown.Layout.MaximumScroll(count));
        _hover = HitAt(e.Location);
        RefreshButtons();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _pressed != default && MouseButtons == MouseButtons.None) { _pressed = default; Queue(); }
    }

    private void UpdateTooltip()
    {
        var text = TooltipText(_hover.Part, _buttons.State, _shown?.Language ?? "en", _menu == _hover.Part);
        if (text == _tooltipText) return;
        _tooltipText = text;
        _tooltip.SetToolTip(this, text);
    }

    internal static string TooltipText(MinimapButtonsPart part, MinimapButtonsState state, string language, bool menu) => (part, language == "de") switch
    {
        (MinimapButtonsPart.Tracking, true) => state.Tracking switch
        {
            MinimapTrackingState.Off => "Player-Tracking einschalten",
            MinimapTrackingState.Searching => "Position wird gesucht. Klick schaltet das Player-Tracking aus.",
            _ => "Player-Tracking ausschalten (spart Leistung)",
        },
        (MinimapButtonsPart.Tracking, false) => state.Tracking switch
        {
            MinimapTrackingState.Off => "Turn on player tracking",
            MinimapTrackingState.Searching => "Looking for your position. Click to turn off player tracking.",
            _ => "Turn off player tracking (saves performance)",
        },
        (MinimapButtonsPart.BossRush, true) => state.BossRush ? "Boss Rush ausschalten" : "Boss Rush einschalten",
        (MinimapButtonsPart.BossRush, false) => state.BossRush ? "Turn off Boss Rush" : "Turn on Boss Rush",
        (MinimapButtonsPart.Routes, true) => menu ? "" : "Eigene Routen",
        (MinimapButtonsPart.Routes, false) => menu ? "" : "My Routes",
        (MinimapButtonsPart.Progression, _) => menu ? "" : UiText.T("Progressionsmodus", language),
        // The mode needs the player's position: say beforehand that it switches the tracking on, and afterwards why nothing is shown.
        (MinimapButtonsPart.Switch, true) when state.Tracking == MinimapTrackingState.Off =>
            state.Progression ? "Wartet: Das Player-Tracking ist aus." : "Schaltet auch das Player-Tracking ein.",
        (MinimapButtonsPart.Switch, false) when state.Tracking == MinimapTrackingState.Off =>
            state.Progression ? "Waiting: player tracking is off." : "Also turns on player tracking.",
        _ => "",
    };

    // The layout supplies physical pixels; WinForms must not apply a second scale.
    protected override void OnDpiChanged(DpiChangedEventArgs e) { e.Cancel = true; base.OnDpiChanged(e); }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposing)
        {
            _disposing = true;
            _buttons.Changed -= Queue;
            _buttons.RoutesChanged -= RoutesChanged;
            _settings.Changed -= Queue;
            _hud.Changed -= Queue;
            _watch.Dispose();
            _menuWatch.Dispose();
            _tooltip.Dispose();
            _renderer.Dispose();
        }
        base.Dispose(disposing);
    }
}
