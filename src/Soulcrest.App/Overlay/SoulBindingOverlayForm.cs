using System.Diagnostics;
using Soulcrest.App.Capture;
using Soulcrest.App.Combat;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Overlay;

/// <summary>User request 2026-12-23: which soulbinds of the shown item to replace, and the chance of each planned one.</summary>
internal sealed class SoulBindingOverlayForm : OverlayForm, IOverlayWindow
{
    private readonly GameCaptureService _capture;
    private readonly NetworkLootService _network;
    private readonly ArcanaDraft _draft;
    private readonly SettingsService _settings;
    private readonly Func<OwnCharacterContext, string?> _profile;
    private readonly Func<string, string, CharacterEquipmentItem[]> _gear;
    private readonly Func<Size, double?> _uiScale;
    private readonly GameMenuWatch _menus;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 600 };
    private readonly SoulBindingReader _reader = new();
    private sealed record Frame(Rectangle Game, SoulBindingPanel Panel, long At);
    private readonly SoulBindingFreshness _freshness = new();
    private Frame? _previous;
    private (SoulBindingAdvice Advice, float Pitch, string Language, bool Recordings)? _shown;
    private (Frame Frame, long At)? _settled;
    private bool _busy, _suppressed, _placing;

    internal SoulBindingOverlayForm(GameCaptureService capture, NetworkLootService network, ArcanaDraft draft, SettingsService settings,
        Func<OwnCharacterContext, string?> profile, Func<string, string, CharacterEquipmentItem[]> gear, Func<Size, double?> uiScale,
        GameMenuWatch menus)
    {
        (_capture, _network, _draft, _settings, _profile, _gear, _uiScale, _menus) = (capture, network, draft, settings, profile, gear, uiScale, menus);
        AutoScaleMode = AutoScaleMode.None;
        _timer.Tick += Tick;
    }

    public void Start() => _timer.Start();
    public void SetPlacementHidden(bool hidden) { _placing = hidden; if (hidden) Clear(); }
    public void SetForegroundSuppressed(bool suppressed) { _suppressed = suppressed; if (suppressed) Clear(); }

    private void Clear()
    {
        _previous = null;
        _shown = null;
        _settled = null;
        if (Visible) Hide();
    }

    private async Task<Frame?> DetectAsync(string job, bool tracking)
    {
        if (MonitorCapture.ForegroundGameWindowBounds() is not { Width: >= 640, Height: >= 400 } bounds) return null;
        var pitch = ArcanaPanelReader.PitchFor(bounds.Height, _uiScale(bounds.Size));
        if (!tracking)
        {
            if (_menus.Look(bounds).SurelyClosed) return null;
            var header = SoulBindingReader.Header(bounds.Size, pitch);
            header.Offset(bounds.Location);
            using var strip = _capture.TryGrabGameWindowOnly(header);
            if (strip == null || !GameCaptureService.GrabbedGameWindowOnly || !SoulBindingReader.HasTab(strip, pitch)) return null;
        }
        using var frame = _capture.TryGrabGameWindowOnly(bounds);
        long at = GameCaptureService.GrabbedFrameAt;
        if (frame == null || !GameCaptureService.GrabbedGameWindowOnly || !DaevanionLayoutStability.Fresh(at) ||
            frame.Width != bounds.Width || frame.Height != bounds.Height) return null;
        var panel = await _reader.ReadAsync(frame, job, pitch);
        if (panel == null && _reader.Stage != "tab") _draft.ReportSoulbind(_reader.Stage, frame.Width, frame.Height, 0);
        return panel == null ? null : new(bounds, panel, at);
    }

    private async void Tick(object? sender, EventArgs e)
    {
        if (_busy || IsDisposed) return;
        _busy = true;
        try
        {
            var owner = _network.OwnCharacterSnapshot;
            string job = owner?.Identity.ClassId ?? _draft.Selection;
            bool Allowed() => !_suppressed && !_placing && job.Length > 0 && _draft.SoulbindOverlayEnabled &&
                ReferenceEquals(owner, _network.OwnCharacterSnapshot);
            if (!Allowed()) { Clear(); return; }

            var prior = _previous;
            var frame = await Task.Run(() => DetectAsync(job, prior != null));
            if (IsDisposed) return;
            if (!Allowed() || frame == null || !DaevanionLayoutStability.Fresh(frame.At) ||
                _capture.TryGetCurrentGameWindowBounds(true) != frame.Game) { Clear(); return; }
            // The game opens the description of a skill at the place of the column.
            if (frame.Panel.Details)
            {
                Clear();
                _previous = frame;
                _draft.ReportSoulbind("details", frame.Game.Width, frame.Game.Height, frame.Panel.Rows.Length);
                return;
            }
            // The column stays through the short animation of a roll and changes once the new binding is readable.
            bool rolling = Visible && _settled is { } settled && settled.Frame.Game == frame.Game &&
                Stopwatch.GetElapsedTime(settled.At) < TimeSpan.FromSeconds(2.5) && SoulBindingPanel.Rolling(settled.Frame.Panel, frame.Panel);
            // Two distinct frames have to agree, so neither an animation nor a half drawn item is judged.
            if (prior == null || prior.Game != frame.Game || !SoulBindingPanel.Same(prior.Panel, frame.Panel) || !ReferenceEquals(prior, _previous))
            {
                if (!rolling) Clear();
                _previous = frame;
                return;
            }
            if (prior.At >= frame.At) return;
            _previous = frame;
            var profile = owner is null ? null : _profile(owner);
            var plan = await _draft.SoulbindTargetsFor(profile, job);
            if (IsDisposed || !Allowed() || !ReferenceEquals(_previous, frame)) return;
            CharacterEquipmentItem? Target(string piece, CharacterEquipmentItem worn) => plan!.GetValueOrDefault(piece)?.Gear is { } gear
                ? GearExchange.Target(job, piece, gear, worn) : GearExchange.Target(_draft.AccessoryGoal($"{profile}/{worn.Detail.EquipSlot}"), worn);
            var advice = plan == null ? null : SoulBindingAdvice.Create(frame.Panel, job,
                string.IsNullOrEmpty(profile) ? [] : _gear(profile, job), plan,
                item => _draft.AccessoryTargets($"{profile}/{item.Detail.EquipSlot}/{(Target("", item) ?? item).ItemId}"), _freshness, Target);
            _draft.ReportSoulbind(plan == null ? "plan" : advice == null ? "item" : advice.Planned == 0 ? "empty" : "shown",
                frame.Game.Width, frame.Game.Height, frame.Panel.Rows.Length, advice?.Target != null);
            if (advice == null)
            {
                if (rolling) return;
                _shown = null;
                if (Visible) Hide();
                return;
            }
            _settled = (frame, Stopwatch.GetTimestamp());
            bool recordings = _settings.Current.OverlaysInRecordings;
            if (Visible && _shown is { } shown && shown.Advice.Piece == advice.Piece && shown.Advice.Open == advice.Open && shown.Advice.Target == advice.Target && shown.Advice.Steps.SequenceEqual(advice.Steps) &&
                Math.Abs(shown.Pitch - frame.Panel.Pitch) <= .02f * shown.Pitch && shown.Language == UiText.Language && shown.Recordings == recordings) return;
            using var image = SoulBindingRenderer.Render(frame.Game.Size, frame.Panel.Pitch, advice, out var area);
            area.Offset(frame.Game.Location);
            Bounds = area;
            NativeMethods.SetCaptureVisibility(Handle, recordings);
            LayeredOverlayPresenter.Configure(this, true, 1);
            if (!Allowed() || !DaevanionLayoutStability.Fresh(frame.At) || _capture.TryGetCurrentGameWindowBounds(true) != frame.Game ||
                !LayeredOverlayPresenter.Present(this, image)) { Clear(); return; }
            _shown = (advice, frame.Panel.Pitch, UiText.Language, recordings);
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
            if (!IsDisposed) _timer.Interval = _previous != null ? 160 : 600;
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
