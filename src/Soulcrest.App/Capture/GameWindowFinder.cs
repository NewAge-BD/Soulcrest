namespace Soulcrest.App.Capture;

/// <summary>
/// Remembers the game window between searches. A search lists every Windows process; several overlays asked for it many
/// times per second on the UI thread, which delayed every animation frame (measured 2026-12-22). Each answer still
/// proves that the remembered window exists, is visible and belongs to the same process.
/// </summary>
internal sealed class GameWindowFinder(Func<GameWindowFinder.Match> search, Func<GameWindowFinder.Match, bool> isCurrent,
    Func<long>? clock = null, Action<Action>? background = null)
{
    internal readonly record struct Match(nint Window, int ProcessId);

    /// <summary>A larger window of the game (launcher, then game) replaces the remembered one after this time.</summary>
    internal const int RefreshMs = 2000;
    /// <summary>Without a game window, searches repeat no faster than this.</summary>
    internal const int MissingMs = 500;

    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private readonly Action<Action> _background = background ?? (work => _ = Task.Run(work));
    private readonly object _gate = new();
    private Match _match;
    private long _searchedAt;
    private bool _searched, _searching;
    private long _searches;

    /// <summary>Process searches so far (diagnosis).</summary>
    internal long Searches => Interlocked.Read(ref _searches);

    internal nint Find()
    {
        Match match;
        bool first, start;
        lock (_gate)
        {
            match = _match;
            first = !_searched;
        }
        if (first)
        {
            Search();
            lock (_gate) match = _match;
        }
        var current = match.Window != 0 && isCurrent(match);
        lock (_gate)
        {
            start = !_searching && _clock() - _searchedAt >= (current ? RefreshMs : MissingMs);
            if (start) _searching = true;
        }
        if (start) _background(Search);
        return current ? match.Window : 0;
    }

    private void Search()
    {
        Match found = default;
        try
        {
            Interlocked.Increment(ref _searches);
            found = search();
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // A process can end while it is listed. The next search decides.
        }
        finally
        {
            lock (_gate)
            {
                _match = found;
                _searchedAt = _clock();
                _searched = true;
                _searching = false;
            }
        }
    }
}
