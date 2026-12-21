using System.Diagnostics;
using Soulcrest.App.Capture;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Overlay;

internal sealed class ArcanaOverlayForm : Form
{
    private readonly GameCaptureService _capture;
    private readonly NetworkLootService _network;
    private readonly ArcanaDraft _draft;
    private readonly SettingsService _settings;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 160 };
    private readonly ArcanaPanelReader _reader = new();
    private sealed record Frame(Rectangle Game, ArcanaLayout Layout, ArcanaPanel? Panel, long At);
    private Frame? _previous;
    private ArcanaOpening? _current;
    private ArcanaPlan? _shown;
    private string? _language;
    private bool _busy, _finished, _suppressed, _placing, _recordings;

    internal ArcanaOverlayForm(GameCaptureService capture, NetworkLootService network, ArcanaDraft draft, SettingsService settings)
    {
        _capture = capture;
        _network = network;
        _draft = draft;
        _settings = settings;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        _timer.Tick += Tick;
    }

    internal void Start() => _timer.Start();
    internal void SetPlacementHidden(bool hidden) { _placing = hidden; if (hidden) Clear(); }
    internal void SetForegroundSuppressed(bool suppressed) { _suppressed = suppressed; if (suppressed) Clear(); }

    private void Clear()
    {
        _previous = null;
        _shown = null;
        if (Visible) Hide();
    }

    private async Task<Frame?> DetectAsync(ArcanaOpening? opening, string job, bool tracking)
    {
        if (MonitorCapture.ForegroundGameWindowBounds() is not { Width: >= 640, Height: >= 400 } bounds) return null;
        if (opening == null && !tracking)
        {
            var header = ArcanaPanelReader.Header(bounds.Size);
            header.Offset(bounds.Location);
            using var strip = _capture.TryGrabGameWindowOnly(header);
            if (strip == null || !GameCaptureService.GrabbedGameWindowOnly || !ArcanaPanelReader.HasEquipTab(strip))
                return null;
        }
        using var frame = _capture.TryGrabGameWindowOnly(bounds);
        long at = GameCaptureService.GrabbedFrameAt;
        if (frame == null || !GameCaptureService.GrabbedGameWindowOnly || !DaevanionLayoutStability.Fresh(at) ||
            frame.Width != bounds.Width || frame.Height != bounds.Height) return null;
        if (opening != null)
            return at > opening.Started && ArcanaLayout.Find(frame, opening.Card, opening.Skills) is { } layout
                ? new(bounds, layout, null, at) : null;
        var panel = await _reader.ReadAsync(frame, job);
        return panel == null ? null : new(bounds, default, panel, at);
    }

    private async void Tick(object? sender, EventArgs e)
    {
        if (_busy || IsDisposed) return;
        _busy = true;
        try
        {
            var latest = _network.LatestOpening;
            var owner = _network.OwnCharacterSnapshot;
            if (!ReferenceEquals(_current, latest))
            {
                Clear();
                _current = latest;
                _finished = false;
            }
            if (latest != null && Stopwatch.GetElapsedTime(latest.Started).TotalSeconds >
                (Visible && _previous?.Panel == null ? 120 : 6)) _finished = true;
            var opening = _finished || !_draft.OverlayEnabled ? null : latest;
            string job = owner?.Identity.ClassId ?? _draft.Selection;
            bool Allowed() => !_suppressed && !_placing && job.Length > 0 &&
                ReferenceEquals(owner, _network.OwnCharacterSnapshot) && ReferenceEquals(latest, _network.LatestOpening) &&
                (_draft.Selection == "" || _draft.Selection == job) &&
                (opening == null ? _draft.PanelOverlayEnabled : _draft.OverlayEnabled);
            if (!Allowed())
            {
                Clear();
                return;
            }

            var prior = _previous;
            var frame = await Task.Run(() => DetectAsync(opening, job, prior != null));
            if (IsDisposed) return;
            if (!Allowed() || frame == null || !DaevanionLayoutStability.Fresh(frame.At) ||
                _capture.TryGetCurrentGameWindowBounds(true) != frame.Game)
            {
                if (opening != null && Visible && prior?.Panel == null) _finished = true;
                Clear();
                return;
            }
            // A new selection must remain unchanged across two distinct game frames.
            if (prior == null || prior.Game != frame.Game || prior.Layout != frame.Layout ||
                !ArcanaPanel.SameSelection(prior.Panel, frame.Panel) || !ReferenceEquals(prior, _previous))
            {
                Clear();
                _previous = frame;
                return;
            }
            if (prior.At >= frame.At) return;
            _previous = frame;
            _draft.Select(_draft.Selection, job);
            if (_draft.ClassId != job) { Clear(); return; }
            bool recordings = _settings.Current.OverlaysInRecordings;
            if (Visible && ReferenceEquals(_shown, _draft.Plan) && _language == UiText.Language &&
                recordings == _recordings) return;
            using var image = frame.Panel is { } panel
                ? ArcanaRenderer.RenderPanel(frame.Game.Size, panel, _draft.Plan.Cards[panel.Card], _draft.Goals, out var area)
                : ArcanaRenderer.Render(frame.Game.Size, frame.Layout, opening!.Card, opening.Skills,
                    _draft.Plan.Cards[opening.Card], _draft.Goals, out area);
            area.Offset(frame.Game.Location);
            Bounds = area;
            NativeMethods.SetCaptureVisibility(Handle, recordings);
            LayeredOverlayPresenter.Configure(this, true, 1);
            if (!Allowed() || !DaevanionLayoutStability.Fresh(frame.At) ||
                _capture.TryGetCurrentGameWindowBounds(true) != frame.Game ||
                !LayeredOverlayPresenter.Present(this, image)) { Clear(); return; }
            _shown = _draft.Plan;
            _language = UiText.Language;
            _recordings = recordings;
            if (!Visible) Show();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.GetType().Name);
            if (!IsDisposed) Clear();
        }
        finally
        {
            _busy = false;
            if (!IsDisposed) _timer.Interval = _previous != null ||
                (_current != null && !_finished && _draft.OverlayEnabled) ? 160 : 600;
        }
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_NOACTIVATE
                | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TRANSPARENT;
            return parameters;
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) { e.Cancel = true; base.OnDpiChanged(e); }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
