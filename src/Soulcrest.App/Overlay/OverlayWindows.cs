using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>What every in-game overlay window accepts from its host.</summary>
internal interface IOverlayWindow
{
    void SetPlacementHidden(bool hidden);
    void SetForegroundSuppressed(bool suppressed);
}

/// <summary>An overlay that can be hidden by the game context (world map, menu, instance).</summary>
internal interface IContextOverlayWindow : IOverlayWindow
{
    void SetSuppressed(bool suppressed);
}

/// <summary>A freely placed overlay with a lock.</summary>
internal interface IInteractiveOverlayWindow : IContextOverlayWindow
{
    void SetInteractionEnabled(bool enabled);
    void ToggleManualInteractionFromHotkey();
}

/// <summary>One overlay with its registry ID and what starts it once the main window is shown.</summary>
internal sealed record OverlayWindow
{
    private OverlayWindow(string id, Form form, IOverlayWindow window, Action start) => (Id, Form, Window, Start) = (id, form, window, start);

    public string Id { get; }
    public Form Form { get; }
    public IOverlayWindow Window { get; }
    public Action Start { get; }

    /// <summary>Without <paramref name="start"/> only the native window is created; the overlay then shows itself.</summary>
    public static OverlayWindow Of<T>(string id, T form, Action? start = null) where T : Form, IOverlayWindow =>
        new(id, form, form, start ?? (() => _ = form.Handle));
}

/// <summary>
/// All overlay windows of the main window. A new overlay needs one entry here instead of a line in every host method.
/// The given order is also the order in which windows reappear, so later overlays end up on top.
/// </summary>
internal sealed class OverlayWindows : IDisposable
{
    private readonly OverlayWindow[] _windows;

    public OverlayWindows(params OverlayWindow[] windows)
    {
        if (windows.GroupBy(window => window.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } duplicate)
            throw new ArgumentException($"Overlay '{duplicate.Key}' is listed twice.", nameof(windows));
        _windows = windows;
    }

    public IEnumerable<string> Ids => _windows.Select(window => window.Id);

    public T Get<T>(string id) where T : Form => (T)_windows.Single(window => window.Id == id).Form;

    public void Start()
    {
        foreach (var window in _windows) window.Start();
    }

    public void SetInteractionEnabled(bool enabled)
    {
        foreach (var window in Windows<IInteractiveOverlayWindow>()) window.SetInteractionEnabled(enabled);
    }

    public void ApplyContext(AppSettings settings, OverlayContext context)
    {
        foreach (var entry in _windows)
            if (entry.Window is IContextOverlayWindow window)
                window.SetSuppressed(IsSuppressed(entry.Id, settings, context));
    }

    // The map overlay follows the map itself and therefore has no context rules of its own. The buttons belong to the
    // minimap: they go when it is covered, but stay while the tracking still searches, or nobody could switch it off.
    private static bool IsSuppressed(string id, AppSettings settings, OverlayContext context) => id switch
    {
        "map" => context.VisualObservationSuspended || context.TrackingRunning && context.EscMenuOpen,
        "minimap-buttons" => context.VisualObservationSuspended || context.NetworkInInstance == true
            || context.TrackingRunning && (context.EscMenuOpen || context.WorldMapOpen || context.FullWindowOpen),
        _ => OverlayVisibilityPolicy.IsSuppressed(settings, id, context),
    };

    public void SetForegroundSuppressed(bool suppressed)
    {
        foreach (var window in _windows) window.Window.SetForegroundSuppressed(suppressed);
    }

    public void SetPlacementHidden(bool hidden)
    {
        foreach (var window in _windows) window.Window.SetPlacementHidden(hidden);
    }

    /// <summary>Opens or closes the lock of a visible overlay.</summary>
    public void ToggleManualInteraction(string id)
    {
        if (_windows.FirstOrDefault(window => window.Id == id) is { Form.Visible: true, Window: IInteractiveOverlayWindow window })
            window.ToggleManualInteractionFromHotkey();
    }

    /// <summary>Only on the UI thread: diagnosis reads the stored facts and never the windows.</summary>
    public void Observe(DiagnosticOverlayRuntime runtime)
    {
        foreach (var (id, form) in _windows.Select(window => (window.Id, window.Form)))
            runtime.Observe(id, !form.IsDisposed && form.Visible, form.IsHandleCreated, form.IsDisposed);
    }

    public void Close()
    {
        foreach (var window in _windows) window.Form.Close();
    }

    public void Dispose()
    {
        foreach (var window in _windows) window.Form.Dispose();
    }

    private IEnumerable<T> Windows<T>() where T : IOverlayWindow => _windows.Select(window => window.Window).OfType<T>();
}
