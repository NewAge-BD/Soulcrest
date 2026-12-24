using System.Diagnostics;
using Soulcrest.App.Capture;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Overlay;

internal sealed class ArcanaOverlayForm : Form
{
    private readonly GameCaptureService _capture;
    private readonly NetworkLootService _network;
    private readonly ArcanaDraft _draft;
    private readonly SettingsService _settings;
    private readonly Func<OwnCharacterContext, string?> _profile;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 160 };
    private readonly ArcanaPanelReader _reader = new();
    private sealed record Frame(Rectangle Game, ArcanaLayout Layout, ArcanaPanel[]? Panels, long At);
    private Frame? _previous;
    private ArcanaOpening? _current;
    private ArcanaPlan? _shown;
    private ArcanaPanel[] _shownPanels = [];
    private string? _language;
    private bool _busy, _finished, _suppressed, _placing, _recordings;

    internal ArcanaOverlayForm(GameCaptureService capture, NetworkLootService network, ArcanaDraft draft, SettingsService settings,
        Func<OwnCharacterContext, string?> profile)
    {
        _capture = capture;
        _network = network;
        _draft = draft;
        _settings = settings;
        _profile = profile;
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
        _shownPanels = [];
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
            if (strip == null || !GameCaptureService.GrabbedGameWindowOnly || ArcanaPanelReader.ActiveTab(strip) == ArcanaTab.None)
                return null;
        }
        using var frame = _capture.TryGrabGameWindowOnly(bounds);
        long at = GameCaptureService.GrabbedFrameAt;
        if (frame == null || !GameCaptureService.GrabbedGameWindowOnly || !DaevanionLayoutStability.Fresh(at) ||
            frame.Width != bounds.Width || frame.Height != bounds.Height) return null;
        if (opening != null)
            return at > opening.Started && ArcanaLayout.Find(frame, opening.Card, opening.Skills) is { } layout
                ? new(bounds, layout, null, at) : null;
        var panels = await _reader.ReadAsync(frame, job);
        if (_reader.Stage != "tab") _draft.ReportPanel(_reader.Stage, frame.Width, frame.Height,
            panels.Sum(panel => panel.Skills.Length), panels.Sum(panel => panel.Levels.Count(level => level > 0)));
        return panels.Length == 0 ? null : new(bounds, default, panels, at);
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
                (Visible && _previous?.Panels == null ? 120 : 6)) _finished = true;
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
                if (opening != null && Visible && prior?.Panels == null) _finished = true;
                Clear();
                return;
            }
            // A new selection must remain unchanged across two distinct game frames. Each card is
            // confirmed on its own, so browsing the inventory keeps the enhanced card marked.
            var stable = frame.Panels?.Select(panel =>
                    prior?.Panels?.FirstOrDefault(other => ArcanaPanel.SameSelection(other, panel)) is { } same ? panel.Confirm(same) : null)
                .OfType<ArcanaPanel>().ToArray() ?? [];
            if (prior == null || prior.Game != frame.Game || prior.Layout != frame.Layout ||
                (prior.Panels == null) != (frame.Panels == null) ||
                frame.Panels != null && stable.Length == 0 || !ReferenceEquals(prior, _previous))
            {
                Clear();
                _previous = frame;
                return;
            }
            if (prior.At >= frame.At) return;
            _previous = frame;
            var profile = owner is null ? null : _profile(owner);
            if (_draft.ClassId.Length == 0)
            {
                if (profile is null) _draft.Select(_draft.Selection, job);
                else _draft.FollowCharacter(profile, owner!.Generation, job);
            }
            var (plan, goals) = await _draft.PlanFor(profile, job);
            if (IsDisposed) return;
            bool recordings = _settings.Current.OverlaysInRecordings;
            if (Visible && ReferenceEquals(_shown, plan) && _language == UiText.Language &&
                recordings == _recordings && stable.Length == _shownPanels.Length &&
                stable.All(panel => _shownPanels.Any(other =>
                    ArcanaPanel.SameSelection(other, panel) && other.Levels.SequenceEqual(panel.Levels)))) return;
            using var image = frame.Panels != null
                ? ArcanaRenderer.RenderPanels(frame.Game.Size, stable, plan.Cards, goals, out var area)
                : ArcanaRenderer.Render(frame.Game.Size, frame.Layout, opening!.Card, opening.Skills,
                    plan.Cards[opening.Card], goals, out area);
            area.Offset(frame.Game.Location);
            Bounds = area;
            NativeMethods.SetCaptureVisibility(Handle, recordings);
            LayeredOverlayPresenter.Configure(this, true, 1);
            if (!Allowed() || !DaevanionLayoutStability.Fresh(frame.At) ||
                _capture.TryGetCurrentGameWindowBounds(true) != frame.Game ||
                !LayeredOverlayPresenter.Present(this, image)) { Clear(); return; }
            _shown = plan;
            _shownPanels = stable;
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
