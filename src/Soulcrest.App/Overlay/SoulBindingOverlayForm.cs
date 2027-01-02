using System.Diagnostics;
using Soulcrest.App.Combat;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Overlay;

/// <summary>User request 2026-12-23: which soulbinds of the shown item to replace, and the chance of each planned one.</summary>
internal sealed class SoulBindingOverlayForm : OverlayForm, IOverlayWindow
{
    private readonly NetworkLootService _network;
    private readonly ArcanaDraft _draft;
    private readonly SettingsService _settings;
    private readonly Func<OwnCharacterContext, string?> _profile;
    private readonly Func<string, string, CharacterEquipmentItem[]> _gear;
    private readonly MenuPictureWatch<SoulBindingPanel> _watch;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = MenuPictureWatch<SoulBindingPanel>.SearchMs };
    private readonly SoulBindingReader _reader = new();
    private readonly SoulBindingFreshness _freshness = new();
    private (SoulBindingAdvice Advice, float Pitch, string Language)? _shown;
    private (MenuSight<SoulBindingPanel> Sight, long At)? _settled;
    private bool _busy, _suppressed, _placing;

    internal SoulBindingOverlayForm(IGamePictures pictures, NetworkLootService network, ArcanaDraft draft, SettingsService settings,
        Func<OwnCharacterContext, string?> profile, Func<string, string, CharacterEquipmentItem[]> gear)
    {
        (_network, _draft, _settings, _profile, _gear) = (network, draft, settings, profile, gear);
        _watch = new(pictures, SoulBindingReader.Header, SoulBindingReader.HasTab);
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
        _settled = null;
        if (Visible) Hide();
    }

    private async Task<SoulBindingPanel?> ReadAsync(OpenCvSharp.Mat picture, float? pitch, string job)
    {
        var panel = await _reader.ReadAsync(picture, job, pitch);
        if (panel == null && _reader.Stage != "tab") _draft.ReportSoulbind(_reader.Stage, picture.Width, picture.Height, 0);
        return panel;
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

            var sight = await _watch.LookAsync((picture, pitch, _) => ReadAsync(picture, pitch, job));
            if (IsDisposed) return;
            if (!Allowed() || sight == null) { Clear(); return; }
            var (game, panel) = (sight.Game, sight.Content);
            // The game opens the description of a skill at the place of the column.
            if (panel.Details)
            {
                _watch.Observe(sight, (_, _) => false);
                ClearShown();
                _draft.ReportSoulbind("details", game.Width, game.Height, panel.Rows.Length);
                return;
            }
            // The column stays through the short animation of a roll and changes once the new binding is readable.
            bool rolling = Visible && _settled is { } settled && settled.Sight.Game == game &&
                Stopwatch.GetElapsedTime(settled.At) < TimeSpan.FromSeconds(2.5) && SoulBindingPanel.Rolling(settled.Sight.Content, panel);
            switch (_watch.Observe(sight, SoulBindingPanel.Same))
            {
                case MenuAgreement.New: if (!rolling) ClearShown(); return;
                case MenuAgreement.SamePicture: return;
            }
            var profile = owner is null ? null : _profile(owner);
            var plan = await _draft.SoulbindTargetsFor(profile, job);
            if (IsDisposed || !Allowed() || !ReferenceEquals(_watch.Last, sight)) return;
            CharacterEquipmentItem? Target(string piece, CharacterEquipmentItem worn) => plan!.GetValueOrDefault(piece)?.Gear is { } gear
                ? GearExchange.Target(job, piece, gear, worn) : GearExchange.Target(_draft.AccessoryGoal($"{profile}/{worn.Detail.EquipSlot}"), worn);
            var advice = plan == null ? null : SoulBindingAdvice.Create(panel, job,
                string.IsNullOrEmpty(profile) ? [] : _gear(profile, job), plan,
                item => _draft.AccessoryTargets($"{profile}/{item.Detail.EquipSlot}/{(Target("", item) ?? item).ItemId}"), _freshness, Target);
            _draft.ReportSoulbind(plan == null ? "plan" : advice == null ? "item" : advice.Planned == 0 ? "empty" : "shown",
                game.Width, game.Height, panel.Rows.Length, advice?.Target != null);
            if (advice == null)
            {
                if (rolling) return;
                _shown = null;
                if (Visible) Hide();
                return;
            }
            _settled = (sight, Stopwatch.GetTimestamp());
            VisibleInRecordings = _settings.Current.OverlaysInRecordings;
            if (Visible && _shown is { } shown && shown.Advice.Piece == advice.Piece && shown.Advice.Open == advice.Open && shown.Advice.Target == advice.Target && shown.Advice.Steps.SequenceEqual(advice.Steps) &&
                Math.Abs(shown.Pitch - panel.Pitch) <= .02f * shown.Pitch && shown.Language == UiText.Language) return;
            using var image = SoulBindingRenderer.Render(game.Size, panel.Pitch, advice, out var area);
            area.Offset(game.Location);
            Bounds = area;
            _ = Handle;
            LayeredOverlayPresenter.Configure(this, true, 1);
            if (!Allowed() || !_watch.StillShown(sight) ||
                !LayeredOverlayPresenter.Present(this, image)) { Clear(); return; }
            _shown = (advice, panel.Pitch, UiText.Language);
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
            if (!IsDisposed) _timer.Interval = _watch.IntervalMs;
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
