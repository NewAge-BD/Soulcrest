using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Soulcrest.App.Services;

/// <summary>What the game shows over the normal view. Other windows are inventory, skills, pets, shops and the like.</summary>
/// <param name="HudHidden">No window is open, yet the minimap is gone, as while crafting.</param>
internal sealed record GameView(bool WorldMap, bool EscMenu, bool OtherWindow, bool HudHidden = false)
{
    /// <summary>As with player tracking, the open world map counts as a map and not as a missing minimap.</summary>
    internal bool MinimapMissing => EscMenu || OtherWindow || HudHidden;
}

/// <summary>
/// World map, ESC menu and covered minimap for the visibility rules of all overlays while player tracking is off (user order
/// 2027-01-01). It asks the shared <see cref="GameMenuWatch"/>, so the minimap buttons and these rules see the same answer. Nothing is
/// read while tracking runs, no rule needs it or the game is in the background.
/// </summary>
public sealed class GameViewService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);
    /// <summary>A single missing picture keeps the last answer; after about two seconds without one the view is unknown again.</summary>
    internal const int LostAfter = 4;
    private readonly Func<Rectangle, GameView?> _read;
    private readonly Action<Action> _run;
    private readonly Func<long> _clock;
    private readonly object _gate = new();
    private GameView? _current;
    private long _checkedAt, _generation, _checks;
    private bool _checking;
    private int _missed;

    public GameViewService(GameMenuWatch menus) : this(menus.View, work => _ = Task.Run(work), Stopwatch.GetTimestamp) { }

    internal GameViewService(Func<Rectangle, GameView?> read, Action<Action> run, Func<long> clock) => (_read, _run, _clock) = (read, run, clock);

    /// <summary>Raised on a worker thread when the view has changed.</summary>
    public event Action? Changed;

    /// <summary>Null while nobody asks or the game gives no picture.</summary>
    internal GameView? Current => Volatile.Read(ref _current);
    internal long Checks => Interlocked.Read(ref _checks);

    /// <summary>Called often by the host; reads at most twice a second and never two pictures at once.</summary>
    /// <param name="needed">Player tracking is off and a shown overlay has a rule for map, menu or minimap.</param>
    /// <param name="active">False in the background: the last answer stays, so a returning overlay does not flash over an open menu.</param>
    internal void Update(Rectangle? window, bool needed, bool active)
    {
        if (!needed || window is not { } bounds) { Forget(); return; }
        if (!active) { Volatile.Write(ref _checkedAt, 0); return; }
        long generation;
        lock (_gate)
        {
            if (_checking || _checkedAt != 0 && Stopwatch.GetElapsedTime(_checkedAt, _clock()) < Interval) return;
            (_checking, _checkedAt, generation) = (true, _clock(), _generation);
        }
        _run(() => Check(bounds, generation));
    }

    private void Check(Rectangle window, long generation)
    {
        GameView? view = null;
        try { view = _read(window); }
        catch (Exception error) when (error is ExternalException or InvalidOperationException or ArgumentException or OpenCvSharp.OpenCVException)
        { Trace.TraceWarning("Overlay view check: {0}", error.GetType().Name); }
        lock (_gate)
        {
            _checking = false;
            Interlocked.Increment(ref _checks);
            if (generation != _generation) return;
            _missed = view is null ? _missed + 1 : 0;
            if (view is null && _missed < LostAfter) return;
            if (!Set(view)) return;
        }
        SafeEvent.Raise(Changed, "Spielansicht");
    }

    internal void Publish(GameView? view)
    {
        lock (_gate)
            if (!Set(view)) return;
        SafeEvent.Raise(Changed, "Spielansicht");
    }

    private bool Set(GameView? view)
    {
        if (view == _current) return false;
        Volatile.Write(ref _current, view);
        return true;
    }

    private void Forget()
    {
        lock (_gate)
        {
            if (_current is null && _checkedAt == 0 && !_checking) return;
            (_checkedAt, _missed) = (0, 0);
            _generation++;
            if (!Set(null)) return;
        }
        SafeEvent.Raise(Changed, "Spielansicht");
    }
}
