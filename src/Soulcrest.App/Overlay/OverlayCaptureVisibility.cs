namespace Soulcrest.App.Overlay;

/// <summary>
/// Keeps one window out of recordings and screenshots until <see cref="Visible"/> says otherwise. Windows forgets the choice with the
/// native window and may refuse it; both are handled here: every new native window gets the choice at once, and a refused one is tried
/// again with the next assignment and counted until then. Only on the UI thread of the window.
/// </summary>
internal sealed class OverlayCaptureVisibility
{
    /// <summary>All windows of the app.</summary>
    public static readonly CaptureRefusals Refusals = new();

    private readonly Form _window;
    private readonly Func<nint, bool, bool> _apply;
    private readonly CaptureRefusals _refusals;
    private bool _visible, _refused;
    private bool? _applied;

    public OverlayCaptureVisibility(Form window) : this(window, (handle, visible) => NativeMethods.SetWindowDisplayAffinity(handle,
        visible ? NativeMethods.WDA_NONE : NativeMethods.WDA_EXCLUDEFROMCAPTURE), Refusals) { }

    internal OverlayCaptureVisibility(Form window, Func<nint, bool, bool> apply, CaptureRefusals refusals)
    {
        (_window, _apply, _refusals) = (window, apply, refusals);
        window.HandleCreated += (_, _) => Apply();
        window.HandleDestroyed += (_, _) => { _applied = null; Refused(false); };
    }

    public bool Visible
    {
        get => _visible;
        set { _visible = value; Apply(); }
    }

    private void Apply()
    {
        if (!_window.IsHandleCreated || _applied == _visible) return;
        var accepted = _apply(_window.Handle, _visible);
        _applied = accepted ? _visible : null;
        Refused(!accepted);
    }

    private void Refused(bool refused)
    {
        if (_refused == refused) return;
        _refused = refused;
        _refusals.Add(refused ? 1 : -1);
    }
}

/// <summary>How many open windows do not follow the setting for recordings because Windows refused it (diagnosis).</summary>
internal sealed class CaptureRefusals
{
    private int _windows;
    public int Windows => Volatile.Read(ref _windows);
    internal void Add(int windows) => Interlocked.Add(ref _windows, windows);
}
