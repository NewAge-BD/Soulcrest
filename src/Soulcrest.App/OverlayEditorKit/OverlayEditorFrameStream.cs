using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Soulcrest.App.OverlayEditorKit;

/// <summary>
/// UI-thread owner of Chromium's push stream for one live editor surface. Chromium sends a frame only when
/// pixels change, so animations need no polling and a static window costs nothing.
/// </summary>
internal sealed class OverlayEditorFrameStream : IDisposable
{
    private readonly CoreWebView2 _core;
    private readonly CoreWebView2DevToolsProtocolEventReceiver _receiver;
    private readonly Action<Bitmap> _present;
    private readonly OverlayEditorFrameGate _gate = new();
    private readonly OverlayEditorFramePacer _pacer = new();
    private TaskCompletionSource<Bitmap>? _next;
    private Size _expected;

    /// <summary>Physical window size; scaling happens off the UI thread before the frame is delivered.</summary>
    internal Size? OutputSize { get; set; }
    private bool _disposed;

    internal OverlayEditorFrameStream(CoreWebView2 core, Action<Bitmap> present)
    {
        _core = core;
        _present = present;
        _receiver = core.GetDevToolsProtocolEventReceiver("Page.screencastFrame");
        _receiver.DevToolsProtocolEventReceived += FrameReceived;
    }

    internal Task StartAsync() => _disposed ? Task.CompletedTask
        : _core.CallDevToolsProtocolMethodAsync("Page.startScreencast", "{\"format\":\"png\",\"everyNthFrame\":1}");

    /// <summary>Withholds frames while the document changes to another revision.</summary>
    internal void Suspend() => _gate.Close();

    /// <summary>Accepts only frames rasterized after the surface reported this revision as complete.</summary>
    internal void Resume(Size expected, double readyAt)
    {
        _expected = expected;
        _gate.Open(readyAt);
    }

    /// <summary>The next accepted frame, or null when nothing on the surface moved within the wait.</summary>
    internal async Task<Bitmap?> NextAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        var next = _next = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try { return await next.Task.WaitAsync(wait, cancellationToken); }
        catch (TimeoutException) { return next.TrySetCanceled() ? null : await next.Task; }
        finally
        {
            if (ReferenceEquals(_next, next)) _next = null;
            // A frame can complete the source just as the wait ends; nobody else would release it.
            if (!next.TrySetCanceled() && next.Task.IsCompletedSuccessfully && cancellationToken.IsCancellationRequested) next.Task.Result.Dispose();
        }
    }

    private async void FrameReceived(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        int? session = null;
        try
        {
            var response = args.ParameterObjectAsJson;
            var ticket = _gate.Ticket;
            var expected = _expected;
            var output = OutputSize;
            var arrival = _pacer.Arrive();
            // A regular update never waits. An animation frame waits for its turn, undecoded; only the newest one is shown.
            if (_next is null && _pacer.Wait(Now()) is > 0 and var wait) await Task.Delay(TimeSpan.FromSeconds(wait));
            if (_disposed) return;
            if (_pacer.IsNewest(arrival)) _pacer.Show(Now());
            else ticket = null;
            var frame = await Task.Run(() => Read(response, expected, ticket, _next is null ? output : null));
            session = frame.Session;
            if (frame.Image is null) return;
            if (_disposed || !_gate.Accept(ticket, frame.Timestamp)) { frame.Image.Dispose(); return; }
            // A regular update needs the logical size; a frame already scaled for the window does not qualify.
            if (_next is { } next && frame.Image.Size == expected)
            {
                _next = null;
                if (next.TrySetResult(frame.Image)) return;
            }
            using (frame.Image) _present(frame.Image);
        }
        catch (Exception)
        {
            // Nothing may escape an async void callback. A damaged or late animation frame is skipped. Regular updates still report renderer failures.
        }
        finally
        {
            // Acknowledging after presentation is the back pressure: Chromium keeps at most a few frames in flight.
            if (session is { } id && !_disposed) await AcknowledgeAsync(id);
        }
    }

    private static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private static (int? Session, double Timestamp, Bitmap? Image) Read(string response, Size expected, long? ticket, Size? output)
    {
        using var document = JsonDocument.Parse(response);
        var root = document.RootElement;
        int? session = root.TryGetProperty("sessionId", out var id) && id.TryGetInt32(out var value) ? value : null;
        if (ticket is null || !root.TryGetProperty("metadata", out var metadata)
            || !metadata.TryGetProperty("timestamp", out var stamp) || !stamp.TryGetDouble(out var timestamp)) return (session, 0, null);
        try
        {
            var image = OverlayEditorFrameDecoder.Decode(response, expected, premultiplied: true);
            return (session, timestamp, output is { } size && size != image.Size ? Scale(image, size) : image);
        }
        catch (InvalidOperationException) { return (session, timestamp, null); }
    }

    private static Bitmap Scale(Bitmap image, Size size)
    {
        using (image)
        {
            var scaled = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(scaled);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(image, new Rectangle(Point.Empty, size));
            return scaled;
        }
    }

    private async Task AcknowledgeAsync(int session)
    {
        try { await _core.CallDevToolsProtocolMethodAsync("Page.screencastFrameAck", $"{{\"sessionId\":{session}}}"); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _gate.Close();
        _next?.TrySetCanceled();
        try { _receiver.DevToolsProtocolEventReceived -= FrameReceived; }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
        _ = StopAsync();
    }

    // Chromium rejects a second start while the previous screencast of this page is still active.
    private async Task StopAsync()
    {
        try { await _core.CallDevToolsProtocolMethodAsync("Page.stopScreencast", "{}"); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
    }
}

/// <summary>
/// Limits animations to 30 images per second (user decision 2026-12-29). A frame that comes too early waits
/// and is dropped when a newer one arrives, so the last image of an animation still reaches the window.
/// </summary>
internal sealed class OverlayEditorFramePacer
{
    internal const double PeriodSeconds = 1d / 30;
    // Windows timers are too coarse for shorter waits; the fixed period keeps the average rate.
    private const double ToleranceSeconds = .012;
    private double _due;
    private long _arrivals;

    internal long Arrive() => ++_arrivals;
    internal bool IsNewest(long arrival) => arrival == _arrivals;
    internal double Wait(double now) => _due - now <= ToleranceSeconds ? 0 : _due - now;
    // A late frame keeps the beat; only a real pause starts a new one.
    // Frames with new values do not wait, so many of them must not push the next animation frame further and further away.
    internal void Show(double now) => _due = (now - _due > PeriodSeconds ? now : Math.Min(_due, now + ToleranceSeconds)) + PeriodSeconds;
}

/// <summary>Binds streamed frames to one finished document revision and keeps their order.</summary>
internal sealed class OverlayEditorFrameGate
{
    // Rejects repeated or nearly simultaneous images; OverlayEditorFramePacer sets the rate.
    internal const double MinimumSpacingSeconds = .012;
    private long _generation;
    private bool _open;
    private double _readyAt, _last;

    /// <summary>Null while the document is changing.</summary>
    internal long? Ticket => _open ? _generation : null;
    internal void Close() { _open = false; _generation++; }
    internal void Open(double readyAt) { _open = true; _generation++; _readyAt = readyAt; _last = 0; }

    internal bool Accept(long? ticket, double timestamp)
    {
        if (!_open || ticket != _generation || timestamp < _readyAt || timestamp - _last < MinimumSpacingSeconds) return false;
        _last = timestamp;
        return true;
    }
}
