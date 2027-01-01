using System.Diagnostics;
using Soulcrest.Core.Network;
using System.Drawing;
using System.Runtime.InteropServices;
using OpenCvSharp;
using Soulcrest.App.Capture;
using Soulcrest.App.Overlay;

namespace Soulcrest.App.Services;

/// <summary>
/// Original frame time and a local source epoch; no character identity, text or pixels are retained. ReadGenus is the last category
/// seen in the open menu, also before it is confirmed; it proves no selection.
/// </summary>
public sealed record GenusMenuSnapshot(bool? MenuVisible, string? Genus, long FrameAt, long SourceGeneration, byte? ViewedPreset = null,
    GenusMenuPlacement? Placement = null, string? ReadGenus = null);

/// <summary>Where the game draws its roll list: window in physical pixels, in-game UI scale and whether the list is open.</summary>
public sealed record GenusMenuPlacement(Rectangle Window, double UiScale, bool RollListShown);

/// <summary>Anonymous counters since start. They stay readable after the menu closed, because a report is saved outside the game.</summary>
internal sealed record GenusMenuCheckHealth(long Checks, long Found, long GlyphsWithoutWheel, string? LastFoundStage, int Width, int Height,
    double? UiScale = null, long Bridged = 0, long Lost = 0, string? LastLostStage = null, long RollsAtOnce = 0, long RollsAfterPicture = 0);

internal sealed record GenusMenuCapturedFrame(Mat Image, Rectangle Bounds, long FrameAt, long SessionId, long FrameId);

/// <summary>Lease-driven observer of the existing singleton WGC session, independent of map tracking and its pause policy.</summary>
public sealed class GenusMenuObservationService : IDisposable
{
    /// <summary>A confirmed, unchanged menu is looked at twice a second: rolls bring their values over the network (user order 2027-01-01).</summary>
    internal static readonly TimeSpan SteadyLook = TimeSpan.FromMilliseconds(500);
    /// <summary>While something is changing or unconfirmed, and for the question whether a window is open at all.</summary>
    internal static readonly TimeSpan QuickLook = TimeSpan.FromMilliseconds(200);
    /// <summary>Covers one steady pause and several failed pictures after it.</summary>
    internal static readonly TimeSpan ObservationLifetime = TimeSpan.FromMilliseconds(1300);
    /// <summary>How long a confirmed selection survives frames in which only its ring or preset frame is unreadable.</summary>
    internal static readonly TimeSpan SelectionHold = TimeSpan.FromMilliseconds(1100);
    private readonly object _gate = new();
    private readonly SemaphoreSlim _runGate = new(1, 1);
    private readonly Func<GenusMenuCapturedFrame?> _capture;
    private readonly Func<Rectangle?> _bounds;
    private readonly Func<long> _clock;
    private readonly Func<System.Drawing.Size, double?> _uiScale = _ => null;
    private readonly bool _runWorker;
    private readonly GenusMenuDetector _detector = new();
    private readonly GameMenuWatch? _menus;
    private readonly GameMenuSearch? _search;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly Action? _detach;
    private CancellationTokenSource? _run;
    private GenusMenuSnapshot _snapshot = new(null, null, 0, 0);
    private Rectangle? _sourceBounds;
    private long _session, _frame, _lastFrameAt, _revision, _generation, _candidateAt;
    private string? _candidate, _readGenus;
    private byte? _candidatePreset;
    private int _confirmations, _consumers, _misses;
    private GenusMenuCheckHealth _health = new(0, 0, 0, null, 0, 0);
    private long _rollsAtOnce, _rollsAfterPicture;
    private bool _disposed;

    public GenusMenuObservationService(GameCaptureService capture, SettingsService settings, GameHudService? hud = null, GameMenuWatch? menus = null)
    {
        (_menus, _search) = (menus, menus is null ? null : new(menus));
        _uiScale = window => hud?.UiScaleFor(window);
        _bounds = () => settings.Current.OverlayShowMode == "always" ? MonitorCapture.GameWindowBounds() : MonitorCapture.ForegroundGameWindowBounds();
        _capture = () =>
        {
            if (_bounds() is not { } bounds) return null;
            var scale = Math.Min(1d, 720d / bounds.Height);
            var image = capture.TryGrabGameWindowOnly(bounds, scale);
            var at = GameCaptureService.GrabbedFrameAt;
            var timing = GameCaptureService.GrabbedTiming;
            if (image is null) return null;
            if (!GameCaptureService.GrabbedGameWindowOnly || !timing.Valid || timing.CaptureSessionId <= 0
                || !MerchantLayoutStability.MatchesCaptureSize(bounds.Size, scale, new(image.Width, image.Height)))
            { image.Dispose(); return null; }
            return new(image, bounds, at, timing.CaptureSessionId, timing.SourceFrameId);
        };
        _clock = Stopwatch.GetTimestamp;
        _runWorker = true;
        settings.Changed += SettingsChanged;
        _detach = () => settings.Changed -= SettingsChanged;
    }

    internal GenusMenuObservationService(Func<GenusMenuCapturedFrame?> capture, Func<Rectangle?> bounds,
        Func<long>? clock = null, bool runWorker = false, GameMenuWatch? menus = null)
    {
        _capture = capture; _bounds = bounds; _clock = clock ?? Stopwatch.GetTimestamp; _runWorker = runWorker;
        (_menus, _search) = (menus, menus is null ? null : new(menus, _clock));
    }

    public event Action? Changed;
    internal event Action? FrameObserved;
    public GenusMenuSnapshot Snapshot
    {
        get
        {
            lock (_gate) if (_disposed || _consumers == 0) return Unknown();
            var bounds = _bounds();
            lock (_gate) return !_disposed && _consumers > 0 && bounds == _sourceBounds && Fresh(_lastFrameAt)
                ? _snapshot : Unknown();
        }
    }
    internal GenusMenuCheckHealth Health => Volatile.Read(ref _health) with
        { RollsAtOnce = Interlocked.Read(ref _rollsAtOnce), RollsAfterPicture = Interlocked.Read(ref _rollsAfterPicture) };

    /// <summary>A roll for another category or preset than the one seen last is followed by the next picture at once.</summary>
    internal void ObserveRoll(bool confirmed)
    {
        Interlocked.Increment(ref confirmed ? ref _rollsAtOnce : ref _rollsAfterPicture);
        if (confirmed) return;
        try { _wake.Release(); }
        catch (SemaphoreFullException) { } // the next look is already due
    }

    /// <summary>The selection is confirmed by the newest picture.</summary>
    private bool Steady { get { lock (_gate) return Confirmed(_snapshot) && _snapshot.FrameAt == _lastFrameAt; } }
    internal TimeSpan NextLook => Steady ? SteadyLook : QuickLook;
    internal long Revision { get { lock (_gate) return _revision; } }
    private GenusMenuSnapshot Unknown() => new(null, null, 0, _generation);
    private bool Fresh(long at) => at > 0 && at <= _clock() && Stopwatch.GetElapsedTime(at, _clock()) <= ObservationLifetime;

    public IDisposable Acquire()
    {
        lock (_gate)
        {
            if (_disposed) return EmptyLease.Instance;
            if (_consumers++ == 0)
            {
                _revision++; _generation++; ResetSource(); _snapshot = Unknown();
                var run = new CancellationTokenSource();
                _run = run;
                var token = run.Token;
                if (_runWorker) _ = Task.Run(() => Loop(token));
            }
        }
        return new Lease(this);
    }

    private async Task Loop(CancellationToken token)
    {
        var entered = false;
        try
        {
            await _runGate.WaitAsync(token).ConfigureAwait(false); entered = true;
            while (!token.IsCancellationRequested)
            {
                long revision;
                lock (_gate) { if (_disposed || _consumers == 0) return; revision = _revision; }
                _wake.Wait(0, CancellationToken.None);
                try { Look(revision); }
                catch (Exception error) when (error is InvalidOperationException or ExternalException or ArgumentException
                    or OpenCVException or IOException)
                { Trace.TraceWarning("Genus menu observation: {0}", error.GetType().Name); }
                Expire();
                await Task.Delay(QuickLook, token).ConfigureAwait(false);
                if (Steady) await _wake.WaitAsync(SteadyLook - QuickLook, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        finally { if (entered) _runGate.Release(); }
    }

    /// <summary>One pass. The whole picture is read only for an open menu or while a game window is open that could be it.</summary>
    internal void Look(long revision)
    {
        bool seen;
        lock (_gate) seen = _snapshot.MenuVisible == true;
        if (!seen && _search is { } search && _bounds() is { } window && !search.Allowed(window, out var menu))
        {
            if (menu.Open == false) Observe(null, window, menu.FrameAt, menu.SessionId, menu.FrameId, revision);
            return;
        }
        if (_capture() is not { } frame) return;
        using (frame.Image)
        {
            if (!Fresh(frame.FrameAt)) return;
            var detection = _detector.Detect(frame.Image, _uiScale(frame.Bounds.Size));
            RecordCheck(detection is not null, _detector.LastStage, frame.Bounds.Size, detection?.UiScale);
            if (detection is not null) _search?.Found();
            // A missed picture is tolerated once, unless the corner shows that the window itself is gone.
            var closed = detection is null && seen && _menus?.Look(frame.Bounds, again: true).SurelyClosed == true;
            Observe(detection, frame.Bounds, frame.FrameAt, frame.SessionId, frame.FrameId, revision, closed);
        }
    }

    internal void RecordCheck(bool found, string? stage, System.Drawing.Size window, double? uiScale = null)
    {
        var last = Health;
        Volatile.Write(ref _health, last with
        {
            Checks = last.Checks + 1, Found = last.Found + (found ? 1 : 0), GlyphsWithoutWheel = last.GlyphsWithoutWheel + (stage == "wheel" ? 1 : 0),
            LastFoundStage = found ? stage : last.LastFoundStage, Width = window.Width, Height = window.Height, UiScale = uiScale ?? last.UiScale
        });
    }

    internal bool Observe(GenusMenuDetection? detection, Rectangle bounds, long at, long session, long frame, long expectedRevision,
        bool closed = false)
    {
        if (!Fresh(at) || _bounds() != bounds || session <= 0) return false;
        var changed = false;
        lock (_gate)
        {
            if (_disposed || _consumers == 0 || expectedRevision != _revision) return false;
            if (_sourceBounds != bounds || _session != session)
            {
                _generation++; ResetSource(); _sourceBounds = bounds; _session = session;
            }
            if (at <= _lastFrameAt || frame > 0 && frame == _frame) return false;
            _lastFrameAt = at; _frame = frame;
            if (detection is not null) _misses = 0;
            if (!closed && Bridge(detection, at)) { Volatile.Write(ref _health, _health with { Bridged = _health.Bridged + 1 }); return true; }
            _readGenus = detection is null ? null : detection.Genus ?? _readGenus;
            string? genus = null;
            byte? preset = null;
            if (detection?.Genus is { } selected)
            {
                if (_candidate == selected && _candidatePreset == detection.ViewedPreset && _candidateAt > 0 && at > _candidateAt
                    && Stopwatch.GetElapsedTime(_candidateAt, at) <= ObservationLifetime) _confirmations++;
                else { _candidate = selected; _candidatePreset = detection.ViewedPreset; _confirmations = 1; }
                _candidateAt = at;
                if (_confirmations >= 2) { genus = selected; preset = detection.ViewedPreset is >= 1 and <= CharacterGenusMessage.MaximumPreset ? detection.ViewedPreset : null; }
            }
            else { _candidate = null; _confirmations = 0; _candidateAt = 0; }
            var next = new GenusMenuSnapshot(detection is not null, genus, at, _generation, preset,
                detection is { UiScale: > 0 } ? new(bounds, detection.UiScale, detection.RollListShown != false) : null, _readGenus);
            changed = _snapshot.MenuVisible != next.MenuVisible || _snapshot.Genus != next.Genus || _snapshot.ViewedPreset != next.ViewedPreset || _snapshot.SourceGeneration != next.SourceGeneration
                || _snapshot.Placement != next.Placement || _snapshot.ReadGenus != next.ReadGenus;
            if (Confirmed(_snapshot) && (detection?.Genus is null || detection.ViewedPreset is null))
                Volatile.Write(ref _health, _health with { Lost = _health.Lost + 1,
                    LastLostStage = detection is null ? "menu" : detection.Genus is null ? "category" : "preset" });
            _snapshot = next;
        }
        if (changed) SafeEvent.Raise(Changed, "Genus-Menü");
        SafeEvent.Raise(FrameObserved, "Frisches Genus-Menübild");
        return true;
    }

    private static bool Confirmed(GenusMenuSnapshot snapshot) => snapshot is { MenuVisible: true, Genus: not null, ViewedPreset: not null };

    /// <summary>
    /// One missed frame, or a briefly unreadable selection, keeps the confirmed state with its original frame time, so it never
    /// gains new authority after a roll. Expiry follows the last observed frame instead, so a bridged menu stays open. A different readable category or preset always replaces it.
    /// </summary>
    private bool Bridge(GenusMenuDetection? detection, long at)
    {
        if (!Confirmed(_snapshot) || _snapshot.SourceGeneration != _generation || Stopwatch.GetElapsedTime(_snapshot.FrameAt, at) > SelectionHold) return false;
        if (detection is null) return ++_misses <= 1;
        return (detection.Genus is null || detection.ViewedPreset is null)
            && (detection.Genus is null || detection.Genus == _snapshot.Genus)
            && (detection.ViewedPreset is null || detection.ViewedPreset == _snapshot.ViewedPreset);
    }

    private void Expire()
    {
        var bounds = _bounds();
        var changed = false;
        lock (_gate)
        {
            if (_disposed || _snapshot.MenuVisible is null || bounds == _sourceBounds && Fresh(_lastFrameAt)) return;
            _generation++; ResetSource(); _snapshot = Unknown(); changed = true;
        }
        if (changed) SafeEvent.Raise(Changed, "Genus-Menü");
    }
    private void SettingsChanged()
    {
        // Foreground/background policy changes cannot reuse a frame from the former window binding.
        Expire();
    }
    private void ResetSource()
    { _sourceBounds = null; _session = 0; _frame = 0; _lastFrameAt = 0; _candidate = null; _readGenus = null; _candidatePreset = null; _confirmations = 0; _candidateAt = 0; _misses = 0; }
    private void Release()
    {
        CancellationTokenSource? run = null;
        lock (_gate)
        {
            if (_consumers == 0 || --_consumers > 0) return;
            _revision++; _generation++; ResetSource(); _snapshot = Unknown(); run = _run; _run = null;
        }
        run?.Cancel(); run?.Dispose(); SafeEvent.Raise(Changed, "Genus-Menü");
    }
    public void Dispose()
    {
        CancellationTokenSource? run;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true; _consumers = 0; _revision++; _generation++; ResetSource(); _snapshot = Unknown(); run = _run; _run = null;
        }
        run?.Cancel(); run?.Dispose(); _detach?.Invoke();
    }
    private sealed class Lease(GenusMenuObservationService owner) : IDisposable
    {
        private GenusMenuObservationService? _owner = owner;
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release();
    }
    private sealed class EmptyLease : IDisposable
    { internal static readonly EmptyLease Instance = new(); public void Dispose() { } }
}
