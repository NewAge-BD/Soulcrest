using System.Diagnostics;
using Soulcrest.App.Capture;

namespace Soulcrest.App.Services;

/// <summary>
/// One look at the top left corner of the game window. Open is null when the game gave no picture. Without the UI size of the
/// game (SizeKnown) a missing symbol is no proof that every window is closed.
/// </summary>
internal sealed record GameMenuLook(bool? Open, bool SizeKnown, long FrameAt = 0, long SessionId = 0, long FrameId = 0)
{
    internal bool SurelyClosed => Open == false && SizeKnown;
}

/// <summary>Anonymous counters since the start.</summary>
internal sealed record GameMenuWatchHealth(long Looks, long Shared, long WithoutPicture, bool? Open, bool SizeKnown, double LastMilliseconds,
    double MaximumMilliseconds);

/// <summary>
/// The one check for open game windows that all overlays share (user order 2027-01-01). It reads only the symbol in the top left
/// corner, about one percent of the picture, at most about twice a second and only when an overlay asks. Everything larger is read
/// after this check has seen a window.
/// </summary>
public sealed class GameMenuWatch
{
    /// <summary>Overlays ask every 200 ms; an answer of this age is given again, so the corner is read about twice a second.</summary>
    internal static readonly TimeSpan Reuse = TimeSpan.FromMilliseconds(450);
    private readonly Func<Rectangle, double?, GameMenuLook> _read;
    private readonly Func<Rectangle, double?, bool?> _escMenu;
    private readonly Func<Rectangle, double?, bool?> _worldMap;
    private readonly Func<System.Drawing.Size, double?> _uiScale;
    private readonly Func<long> _clock;
    private readonly object _gate = new();
    private sealed record Answer(Rectangle Window, double? UiScale, long At, GameMenuLook Look);
    private Answer? _last;
    /// <summary>A second look that belongs to one answer, so that several askers read it only once.</summary>
    private sealed record Detail(GameMenuLook Look, bool Shown);
    private readonly object _detailGate = new();
    private Detail? _escDetail, _mapDetail, _hudDetail;
    private readonly MinimapPresence _minimap;
    private long _looks, _shared, _withoutPicture;
    private double _lastMilliseconds, _maximumMilliseconds;

    public GameMenuWatch(GameCaptureService capture, GameHudService hud)
    {
        (_uiScale, _clock) = (hud.UiScaleFor, Stopwatch.GetTimestamp);
        _read = (window, uiScale) =>
        {
            using var corner = capture.TryGrabGameWindowOnly(MapWindowEmblem.CornerOf(window));
            return corner is null ? new(null, uiScale is not null)
                : new(MapWindowEmblem.ShowsInCorner(corner.Image, window.Height, uiScale), uiScale is not null, corner.FrameAt,
                    corner.Timing.CaptureSessionId, corner.Timing.SourceFrameId);
        };
        var detector = new EscMenuDetector();
        _escMenu = (window, uiScale) =>
        {
            using var rows = capture.TryGrabGameWindowOnly(EscMenuDetector.AreaOf(window), .5);
            return rows is null ? null : detector.DetectInArea(rows.Image, window.Height, uiScale);
        };
        _worldMap = (window, uiScale) =>
        {
            using var controls = capture.TryGrabGameWindowOnly(WorldMapControls.AreaOf(window, uiScale));
            return controls is null ? null : WorldMapControls.ShowsInArea(controls.Image, window.Height, uiScale);
        };
        _minimap = new(() => hud.Minimap.Area, (area, height, uiScale) =>
        {
            using var picture = capture.TryGrabGameWindowOnly(area);
            return picture is null ? null : MinimapPresence.FindIn(picture.Image, height, uiScale);
        }, _clock);
    }

    internal GameMenuWatch(Func<Rectangle, double?, GameMenuLook> read, Func<System.Drawing.Size, double?> uiScale, Func<long> clock,
        Func<Rectangle, double?, bool?>? escMenu = null, Func<Rectangle, double?, bool?>? worldMap = null, MinimapPresence? minimap = null) =>
        (_read, _uiScale, _clock, _escMenu, _worldMap, _minimap) = (read, uiScale, clock, escMenu ?? ((_, _) => false), worldMap ?? ((_, _) => false),
            minimap ?? new(() => null, (_, _, _) => null, clock));

    internal GameMenuWatchHealth Health => new(Interlocked.Read(ref _looks), Interlocked.Read(ref _shared), Interlocked.Read(ref _withoutPicture),
        Volatile.Read(ref _last)?.Look.Open, Volatile.Read(ref _last)?.Look.SizeKnown == true, Volatile.Read(ref _lastMilliseconds),
        Volatile.Read(ref _maximumMilliseconds));

    /// <param name="again">Reads the corner now, also when a recent answer exists.</param>
    internal GameMenuLook Look(Rectangle window, bool again = false)
    {
        var uiScale = _uiScale(window.Size);
        if (!again && Recent(window, uiScale) is { } recent) return recent;
        lock (_gate)
        {
            // Another overlay may have looked while this one waited.
            if (!again && Recent(window, uiScale) is { } waited) return waited;
            var started = Stopwatch.GetTimestamp();
            var look = _read(window, uiScale);
            Interlocked.Increment(ref _looks);
            if (look.Open is null) Interlocked.Increment(ref _withoutPicture); // never kept: the next question tries again
            else
            {
                Volatile.Write(ref _last, new(window, uiScale, _clock(), look));
                var spent = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Volatile.Write(ref _lastMilliseconds, spent);
                Volatile.Write(ref _maximumMilliseconds, Math.Max(_maximumMilliseconds, spent));
            }
            return look;
        }
    }

    private GameMenuLook? Recent(Rectangle window, double? uiScale)
    {
        if (Volatile.Read(ref _last) is not { } last || last.Window != window || last.UiScale != uiScale
            || Stopwatch.GetElapsedTime(last.At, _clock()) >= Reuse) return null;
        Interlocked.Increment(ref _shared);
        return last.Look;
    }

    /// <summary>
    /// Whether anything takes the place of the minimap. Also covers the ESC menu, which has no symbol in the corner: its rows are read only
    /// while no other window is open. Last comes the minimap itself, which the game also hides without a window.
    /// Null when the game gives no picture. Without the UI size both are searched in every size: a stream picture of 2027-01-02 showed the
    /// minimap buttons over a menu for good, because nothing was read at all then.
    /// </summary>
    internal bool? MenuOpen(Rectangle window, double? uiScale)
    {
        var look = Look(window);
        return look.Open switch { null => null, true => true, false => EscMenu(window, uiScale, look) is not false and var menu ? menu : HudHidden(window, uiScale, look) };
    }

    /// <summary>
    /// Which kind of window is open: the world map, the ESC menu or any other. One further small area is read for it, the map symbol in an
    /// open window and the menu rows otherwise. Null when the game gives no picture; without its UI size every size is searched.
    /// </summary>
    internal GameView? View(Rectangle window)
    {
        var uiScale = _uiScale(window.Size);
        var look = Look(window);
        return look.Open switch
        {
            null => null,
            true => Once(ref _mapDetail, look, () => _worldMap(window, uiScale)) is { } map ? new(map, false, !map) : null,
            false => EscMenu(window, uiScale, look) switch
            {
                null => null,
                true => new(false, true, false),
                false => HudHidden(window, uiScale, look) is { } hidden ? new(false, false, false, hidden) : null,
            },
        };
    }

    private bool? EscMenu(Rectangle window, double? uiScale, GameMenuLook look) => Once(ref _escDetail, look, () => _escMenu(window, uiScale));
    private bool? HudHidden(Rectangle window, double? uiScale, GameMenuLook look) => Once(ref _hudDetail, look, () => _minimap.Missing(window, uiScale));

    private bool? Once(ref Detail? kept, GameMenuLook look, Func<bool?> read)
    {
        lock (_detailGate)
        {
            if (kept is { } known && ReferenceEquals(known.Look, look)) return known.Shown;
            if (read() is not { } shown) return null;
            kept = new(look, shown);
            return shown;
        }
    }
}

/// <summary>Decides for one overlay whether its own, larger search is worth it now. Used by one worker at a time.</summary>
internal sealed class GameMenuSearch(GameMenuWatch watch, Func<long>? clock = null)
{
    /// <summary>A window that has just opened is searched at the pace of the overlay.</summary>
    internal static readonly TimeSpan Opening = TimeSpan.FromSeconds(1);
    /// <summary>After that a window that belongs to something else is searched about twice a second.</summary>
    internal static readonly TimeSpan OtherWindow = TimeSpan.FromMilliseconds(450);
    /// <summary>The overlay's own window keeps the full pace this long after the last hit, so that a tooltip over it costs no time.</summary>
    internal static readonly TimeSpan OwnWindow = TimeSpan.FromSeconds(10);
    /// <summary>Without the UI size a missing symbol proves nothing, so the search still runs now and then.</summary>
    internal static readonly TimeSpan SizeUnknown = TimeSpan.FromSeconds(2);
    private readonly Func<long> _clock = clock ?? Stopwatch.GetTimestamp;
    private long _openSince, _searchedAt, _foundAt;

    internal bool Allowed(Rectangle window) => Allowed(window, out _);

    internal bool Allowed(Rectangle window, out GameMenuLook look)
    {
        look = watch.Look(window);
        // The caller notices a missing picture itself and knows what to keep.
        if (look.Open is not { } open) return true;
        var now = _clock();
        if (!open) _openSince = _foundAt = 0;
        else if (_openSince == 0) _openSince = now;
        if (look.SurelyClosed) return false;
        var pause = !open ? SizeUnknown
            : Stopwatch.GetElapsedTime(_openSince, now) < Opening || _foundAt != 0 && Stopwatch.GetElapsedTime(_foundAt, now) < OwnWindow ? TimeSpan.Zero : OtherWindow;
        if (_searchedAt != 0 && Stopwatch.GetElapsedTime(_searchedAt, now) < pause) return false;
        _searchedAt = now;
        return true;
    }

    /// <summary>The open window is the one this overlay looks for.</summary>
    internal void Found() => _foundAt = _clock();
}
