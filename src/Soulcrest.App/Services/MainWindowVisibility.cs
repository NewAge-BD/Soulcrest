namespace Soulcrest.App.Services;

/// <summary>
/// Whether the main window can be seen. Its pages share the UI thread with the overlays, so a minimized window must not
/// rebuild pages on every game event. Pages catch up once with the current state when the window returns.
/// </summary>
public sealed class MainWindowVisibility
{
    private readonly object _gate = new();
    private readonly HashSet<Action> _pending = [];
    private bool _visible = true;
    private long _deferred;

    public bool IsVisible { get { lock (_gate) return _visible; } }

    /// <summary>Page updates skipped while minimized (diagnosis).</summary>
    public long Deferred { get { lock (_gate) return _deferred; } }

    /// <summary>False while visible. Otherwise the refresh runs once when the window returns.</summary>
    internal bool Defer(Action refresh)
    {
        lock (_gate)
        {
            if (_visible) return false;
            _deferred++;
            _pending.Add(refresh);
            return true;
        }
    }

    internal void Update(bool visible)
    {
        Action[] refreshes;
        lock (_gate)
        {
            if (_visible == visible) return;
            _visible = visible;
            if (!visible) return;
            refreshes = [.. _pending];
            _pending.Clear();
        }
        foreach (var refresh in refreshes) refresh();
    }
}
