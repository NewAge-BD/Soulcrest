using System.Diagnostics;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Overlay;

internal sealed class ArcanaOverlayForm : OverlayForm, IOverlayWindow
{
    private readonly NetworkLootService _network;
    private readonly ArcanaDraft _draft;
    private readonly SettingsService _settings;
    private readonly Func<OwnCharacterContext, string?> _profile;
    /// <summary>The new card the game has just announced, or the cards of the menu.</summary>
    private sealed record Seen(ArcanaLayout Layout, ArcanaPanel[]? Panels);
    private readonly MenuPictureWatch<Seen> _watch;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = MenuPictureWatch<Seen>.FollowMs };
    private readonly ArcanaPanelReader _reader = new();
    private ArcanaOpening? _current;
    private ArcanaPlan? _shown;
    private ArcanaPanel[] _shownPanels = [];
    private string? _language;
    private bool _busy, _finished, _suppressed, _placing;

    internal ArcanaOverlayForm(IGamePictures pictures, NetworkLootService network, ArcanaDraft draft, SettingsService settings,
        Func<OwnCharacterContext, string?> profile)
    {
        _watch = new(pictures, ArcanaPanelReader.Header, (strip, pitch) => ArcanaPanelReader.ActiveTab(strip, pitch) != ArcanaTab.None);
        _network = network;
        _draft = draft;
        _settings = settings;
        _profile = profile;
        AutoScaleMode = AutoScaleMode.None;
        _timer.Tick += Tick;
    }

    public void Start() => _timer.Start();
    public void SetPlacementHidden(bool hidden) { _placing = hidden; if (hidden) Clear(); }
    public void SetForegroundSuppressed(bool suppressed) { _suppressed = suppressed; if (suppressed) Clear(); }

    private void Clear()
    {
        _watch.Forget();
        ClearShown();
    }

    private void ClearShown()
    {
        _shown = null;
        _shownPanels = [];
        if (Visible) Hide();
    }

    private async Task<Seen?> ReadAsync(OpenCvSharp.Mat picture, float? pitch, long at, ArcanaOpening? opening, string job)
    {
        if (opening != null)
            return at > opening.Started && ArcanaLayout.Find(picture, opening.Card, opening.Skills) is { } layout ? new(layout, null) : null;
        var panels = await _reader.ReadAsync(picture, job, pitch);
        if (_reader.Stage != "tab") _draft.ReportPanel(_reader.Stage, picture.Width, picture.Height,
            panels.Sum(panel => panel.Skills.Length), panels.Sum(panel => panel.Levels.Count(level => level > 0)));
        return panels.Length == 0 ? null : new(default, panels);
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
                (Visible && _watch.Last?.Content.Panels == null ? 120 : 6)) _finished = true;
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

            var prior = _watch.Last?.Content;
            var sight = await _watch.LookAsync((picture, pitch, at) => ReadAsync(picture, pitch, at, opening, job), expected: opening != null);
            if (IsDisposed) return;
            if (!Allowed() || sight == null)
            {
                if (opening != null && Visible && prior?.Panels == null) _finished = true;
                Clear();
                return;
            }
            // A new selection must remain unchanged across two distinct game frames. Each card is
            // confirmed on its own, so browsing the inventory keeps the enhanced card marked.
            var seen = sight.Content;
            var stable = seen.Panels?.Select(panel =>
                    prior?.Panels?.FirstOrDefault(other => ArcanaPanel.SameSelection(other, panel)) is { } same ? panel.Confirm(same) : null)
                .OfType<ArcanaPanel>().ToArray() ?? [];
            switch (_watch.Observe(sight, (last, next) => last.Layout == next.Layout && (last.Panels == null) == (next.Panels == null) &&
                (next.Panels == null || stable.Length > 0)))
            {
                case MenuAgreement.New: ClearShown(); return;
                case MenuAgreement.SamePicture: return;
            }
            var profile = owner is null ? null : _profile(owner);
            if (_draft.ClassId.Length == 0)
            {
                if (profile is null) _draft.Select(_draft.Selection, job);
                else _draft.FollowCharacter(profile, owner!.Generation, job);
            }
            var (plan, goals) = await _draft.PlanFor(profile, job);
            if (IsDisposed) return;
            VisibleInRecordings = _settings.Current.OverlaysInRecordings;
            if (Visible && ReferenceEquals(_shown, plan) && _language == UiText.Language &&
                stable.Length == _shownPanels.Length &&
                stable.All(panel => _shownPanels.Any(other =>
                    ArcanaPanel.SameSelection(other, panel) && other.Levels.SequenceEqual(panel.Levels)))) return;
            using var image = seen.Panels != null
                ? ArcanaRenderer.RenderPanels(sight.Game.Size, stable, plan.Cards, goals, out var area)
                : ArcanaRenderer.Render(sight.Game.Size, seen.Layout, opening!.Card, opening.Skills,
                    plan.Cards[opening.Card], goals, out area);
            area.Offset(sight.Game.Location);
            Bounds = area;
            _ = Handle;
            LayeredOverlayPresenter.Configure(this, true, 1);
            if (!Allowed() || !_watch.StillShown(sight) || !LayeredOverlayPresenter.Present(this, image)) { Clear(); return; }
            _shown = plan;
            _shownPanels = stable;
            _language = UiText.Language;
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
            if (!IsDisposed) _timer.Interval = _current != null && !_finished && _draft.OverlayEnabled
                ? MenuPictureWatch<Seen>.FollowMs : _watch.IntervalMs;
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
