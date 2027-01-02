using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Soulcrest.App.Services;
using Soulcrest.Core.Pets;

namespace Soulcrest.App.Overlay;

/// <summary>
/// Compact in-game overlay: focus pets with souls/next target, toasts for new soul pickups,
/// tracker status. Click-through unless Alt is held, excluded from map capture so the tracker never
/// reads it (display affinity, as Grindcrest's NativeOverlayForm).
/// </summary>
public sealed partial class PetOverlayForm : ResizableOverlayForm
{
    // A registered soul stays visible for a minute, with the pet's portrait (user request 2026-10-03).
    private static readonly TimeSpan ToastDuration = TimeSpan.FromMinutes(1);
    private const int RowHeight = 68;
    private static readonly Color PanelColor = Color.FromArgb(17, 24, 32);
    private static readonly Color CardColor = Color.FromArgb(25, 35, 46);
    private static readonly Color LineColor = Color.FromArgb(44, 59, 73);
    private static readonly Color AccentColor = Color.FromArgb(94, 234, 212);
    internal sealed record LootRow(string Name, string Genus, int Level, bool IsMax, int Current, int Needed,
        Image? Icon = null, int Quantity = 0, int Alpha = 255, string? SoulName = null, string? PetId = null, LevelUpRow? LevelUp = null);
    private IReadOnlyList<LootRow> _focusRows = [];
    private IReadOnlyList<LootRow> _lootRows = [];
    private readonly TimeProvider _time;
    private readonly Dictionary<string, Image?> _icons = [];
    private readonly ProgressService _progress;
    private readonly TrackerService _tracker;

    private readonly MapTargetsService _targets;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private bool _showRequested, _hidingEmptyContent;
    // Size (user request 2026-10-07): everything is laid out for 360 px and drawn scaled; while Alt is held, any
    // corner can be dragged and the opposite one stays put.
    private const int BaseWidth = 360;
    private const double MinScale = 0.6, MaxScale = 2.5;
    private OverlayThemeDefinition _theme = OverlayThemeDefinition.Legacy;
    private int _logicalHeight = LootLogicalHeight(0, 0);

    public PetOverlayForm(ProgressService progress, TrackerService tracker, SettingsService settings, MapTargetsService targets,
        TimeProvider? time = null) : base(settings)
    {
        _time = time ?? TimeProvider.System;
        _progress = progress;
        _tracker = tracker;
        _targets = targets;
        Location = new Point(settings.Current.OverlayX, settings.Current.OverlayY);
        _scale = Math.Clamp(settings.Current.OverlayScale, MinScale, MaxScale);
        _theme = OverlayThemeDefinition.Resolve(settings.Current.OverlayTheme);
        _logicalHeight = LootLogicalHeight(0, 0, theme: _theme);
        ApplySize();
        BackColor = PanelColor;
        LayeredOverlayPresenter.Configure(this, !_theme.IsLegacy, .94);
        _progress.PetLeveled += OnPetLeveled;
        _animationTimer.Tick += AnimateLevelUp;
        _timer.Tick += (_, _) => RefreshLayout();
        _timer.Start();
        RefreshLayout();
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!value)
        {
            // Hide may be called before the first visible frame, so OnVisibleChanged need not run.
            // Empty-content auto-hide deliberately calls base below and keeps accepting new events.
            if (!HiddenByHost && _settings is not null && _levelUps is not null && _animationTimer is not null && !Disposing && !IsDisposed) ClearLevelUp();
            base.SetVisibleCore(false);
            return;
        }
        // Remember an initial Show even when no handle/content exists yet. The normal refresh can
        // reveal the first real pickup later without displaying a permanent empty status/focus panel.
        _showRequested = true;
        var enabled = _settings?.Current.OverlayEnabled == true;
        var content = HasActiveNotification(_focusRows, _lootRows, _levelUpRow);
        var previous = _hidingEmptyContent;
        _hidingEmptyContent = enabled && !Hidden && !content;
        try { base.SetVisibleCore(enabled && !Hidden && content); }
        finally { _hidingEmptyContent = previous; }
    }

    /// <summary>The rows and the level-up card of the present picture.</summary>
    internal (IReadOnlyList<LootRow> Focus, IReadOnlyList<LootRow> Loot, LevelUpRow? LevelUp) ShownContent => (_focusRows, _lootRows, _levelUpRow);

    /// <summary>Focus/status alone never opens the panel; confirmed level-up feedback retains its full duration.</summary>
    internal static bool HasActiveNotification(IReadOnlyList<LootRow> focus, IReadOnlyList<LootRow> drops, LevelUpRow? levelUp) =>
        levelUp is not null || focus.Any(row => row.Quantity > 0) || drops.Any(row => row.Quantity > 0);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RenderPanel();
        _settings.Changed += SettingsChanged;
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _settings.Changed -= SettingsChanged;
        base.OnHandleDestroyed(e);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            _levelUps.SetEnabled(_settings.Current.OverlayEnabled && !Suppressed);
            return;
        }
        // Hiding an empty panel must keep accepting later live upgrades. A worker may enqueue one
        // between this UI snapshot and Hide; explicit Hide/suppression still clear it as before.
        if (!_hidingEmptyContent && !HiddenByHost) ClearLevelUp();
    }

    private int LogicalWidth => BaseWidth;

    /// <summary>Window size from the layout size (360 × content height) and the scale.</summary>
    private void ApplySize()
    {
        var size = MeasureWindow();
        if (Size != size)
            Size = size;
        UpdateWindowShape();
    }

    private void UpdateWindowShape()
    {
        if (!_theme.IsLegacy)
        {
            var old = Region; Region = null; old?.Dispose();
            return;
        }
        using var path = RoundedRectangle(new RectangleF(0, 0, Width, Height), (float)(12 * _scale));
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    private void SetLogicalHeight(int height)
    {
        if (_logicalHeight == height)
            return;
        _logicalHeight = height;
        ApplySize();
    }

    internal void RefreshLayout()
    {
        if (Suppressed) return;
        _levelUps.SetEnabled(_settings.Current.OverlayEnabled);
        ApplyTheme();
        if (!GestureActive)
        {
            // Place mode writes the same persisted physical layout fields as native gestures.
            var scale = Math.Clamp(_settings.Current.OverlayScale, MinScale, MaxScale);
            if (_scale != scale) { _scale = scale; ApplySize(); }
            Location = new Point(_settings.Current.OverlayX, _settings.Current.OverlayY);
        }
        var levelUp = CurrentLevelUp();
        var focus = SelectFocusTarget(_settings.Current, _targets.Targets, _targets.Progression);
        var loot = LootToasts(_progress.Recent(), _progress.Catalog, focus?.PetId, _time.GetLocalNow(),
            includePet: id => !_progress.IsMax(id), priorityPetId: levelUp is { IsMax: false } ? levelUp.PetId : null);
        _baseFocusRows = focus?.PetId is { } petId ? [BuildRow(petId, loot.FocusQuantity, target: focus)] : [];
        _baseLootRows = loot.Drops.Select(toast =>
        {
            var left = ToastDuration - (_time.GetLocalNow() - toast.Last);
            var alpha = (int)Math.Clamp(left.TotalSeconds / 10 * 255, 60, 255);
            return BuildRow(toast.PetId, toast.Quantity, alpha);
        }).ToList();
        _baseLevelUpFallback = levelUp is { IsMax: false, PetId: { } leveledId }
            && !_baseFocusRows.Concat(_baseLootRows).Any(row => row.PetId == leveledId) ? BuildRow(leveledId) : null;
        ApplyLevelUpFrame(levelUp);
        if (!SmokeTest.Enabled && (IsHandleCreated || _showRequested))
            SetVisibleCore(_settings.Current.OverlayEnabled);
        RenderPanel();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!_theme.IsLegacy) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.ScaleTransform((float)_scale, (float)_scale); // laid out at 360 px, everything scales along
        PaintLootPanel(g, _focusRows, _lootRows, _tracker.Running, Locked, _levelUpRow, _theme);
    }

    /// <summary>
    /// Manual, currently active pet stops precede progression. A chained future stop waits until its
    /// predecessor is gone; independent targets keep their marking order, with the current map first.
    /// A shared display name alone is never enough to turn a non-pet mark into a focus pet.
    /// </summary>
    internal static MapTarget? SelectFocusTarget(AppSettings settings, IReadOnlyList<MapTarget> targets, MapTarget? progression)
    {
        var marked = targets.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var active = targets.Where(t => !string.IsNullOrWhiteSpace(t.PetId) && (t.After is null || !marked.Contains(t.After))).ToList();
        return active.FirstOrDefault(t => t.MapId == settings.LastMap) ?? active.FirstOrDefault()
            ?? (settings.ProgressionEnabled && !string.IsNullOrWhiteSpace(progression?.PetId) ? progression : null);
    }

    internal static int LootLogicalHeight(int focus, int drops, bool celebrating = false, OverlayThemeDefinition? theme = null) =>
        Measure(focus, drops, celebrating, theme).Size.Height;

    internal static string HotkeyHint(bool locked) => UiText.T(locked
        ? "Schloss klicken zum Entsperren" : "Schloss: sperren · Kopf ziehen");

    /// <summary>One layout for the live panel and offline previews; rows are a consistent progress snapshot.</summary>
    internal static void PaintLootPanel(Graphics g, IReadOnlyList<LootRow> focus, IReadOnlyList<LootRow> drops, bool running, bool locked, LevelUpRow? levelUp = null, OverlayThemeDefinition? theme = null)
    {
        if (theme is { IsLegacy: false }) { PaintAionLootPanel(g, focus, drops, running, locked, levelUp, theme); return; }
        var banner = levelUp is { IsMax: true } ? levelUp : null;
        var height = LootLogicalHeight(focus.Count, drops.Count, banner is not null);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var background = new SolidBrush(PanelColor);
        using var frame = RoundedRectangle(new RectangleF(.5f, .5f, BaseWidth - 1, height - 1), 12);
        using var border = new Pen(locked ? LineColor : Color.FromArgb(250, 204, 21));
        g.FillPath(background, frame);
        g.DrawPath(border, frame);
        using var title = new Font("Segoe UI Semibold", 14, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 11, GraphicsUnit.Pixel);
        using var white = new SolidBrush(Color.FromArgb(235, 240, 245));
        using var dim = new SolidBrush(Color.FromArgb(161, 176, 190));
        using var accent = new SolidBrush(AccentColor);
        using var line = new Pen(LineColor);
        g.DrawString("Soulcrest", title, white, 14, 10);
        g.DrawString(UiText.T("Pet-Fortschritt"), small, dim, 14, 30);
        var state = UiText.T(running ? "Netzwerk" : "Erfassung aus");
        var stateWidth = g.MeasureString(state, small).Width + 28;
        var stateRect = new RectangleF(BaseWidth - 52 - stateWidth, 13, stateWidth, 24);
        using (var statePlate = new SolidBrush(running ? Color.FromArgb(24, 57, 58) : CardColor))
        using (var statePath = RoundedRectangle(stateRect, 12))
            g.FillPath(statePlate, statePath);
        g.FillEllipse(running ? accent : dim, stateRect.X + 9, stateRect.Y + 9, 5, 5);
        g.DrawString(state, small, running ? accent : dim, stateRect.X + 19, stateRect.Y + 5);
        if (focus.Count == 0 && drops.Count == 0 && banner is null)
        {
            if (!locked) DrawCornerGrips(g, BaseWidth, height);
            return;
        }
        g.DrawLine(line, 14, 53, BaseWidth - 14, 53);

        var y = 54;
        if (banner is not null)
        {
            DrawLevelUp(g, banner, y);
            y += LevelUpHeight;
        }
        if (focus.Count > 0)
        {
            DrawSection(UiText.T("Fokus"), null);
            foreach (var row in focus)
            {
                DrawPetRow(g, row, y);
                y += RowHeight;
            }
            y += 8;
        }
        if (drops.Count > 0)
        {
            DrawSection(UiText.T("Letzte Beute"), $"+{drops.Sum(row => row.Quantity)}", highlight: true);
            foreach (var row in drops)
            {
                DrawPetRow(g, row, y);
                y += RowHeight;
            }
            y += 8;
        }
        g.DrawLine(line, 14, y, BaseWidth - 14, y);
        g.DrawString(HotkeyHint(locked),
            small, dim, new RectangleF(14, y + 7, BaseWidth - 28, 18));
        if (!locked) DrawCornerGrips(g, BaseWidth, height);

        void DrawSection(string heading, string? metric, bool highlight = false)
        {
            g.DrawString(heading, small, dim, 14, y + 5);
            if (metric is not null)
            {
                var width = g.MeasureString(metric, small).Width;
                g.DrawString(metric, small, highlight ? accent : dim, BaseWidth - 14 - width, y + 5);
            }
            y += 24;
        }
    }

    /// <summary>Unlocked: yellow angles in the corners show where the overlay can be resized.</summary>
    private static void DrawCornerGrips(Graphics g, int width, int height)
    {
        using var pen = new Pen(Color.FromArgb(250, 204, 21), 3);
        const int length = 12;
        const int inset = 6;
        int right = width - 7, bottom = height - 7;
        g.DrawLines(pen, [new Point(inset, inset + length), new Point(inset, inset), new Point(inset + length, inset)]);
        g.DrawLines(pen, [new Point(right - length, inset), new Point(right, inset), new Point(right, inset + length)]);
        g.DrawLines(pen, [new Point(inset, bottom - length), new Point(inset, bottom), new Point(inset + length, bottom)]);
        g.DrawLines(pen, [new Point(right - length, bottom), new Point(right, bottom), new Point(right, bottom - length)]);
    }

    private LootRow BuildRow(string petId, int quantity = 0, int alpha = 255, MapTarget? target = null)
    {
        var pet = _progress.Catalog.Find(petId);
        var monster = target is not null && _progress.MapDataDirectory is { } data
            ? MapPetMarkers.MonsterAt(data, target.MapId, petId, target.X, target.Y) : null;
        return new LootRow(RowName(_settings.Current, monster ?? MonsterName(petId, target?.MapId), pet, target?.Name ?? petId), pet?.Genus ?? "",
            _progress.Level(petId), _progress.IsMax(petId), _progress.SoulsInLevel(petId),
            _progress.NeededForNextLevel(petId), PetIcon(petId), quantity, alpha,
            pet?.DisplayName(_settings.Current.LootNameLanguage), pet?.Id ?? petId);
    }

    private static void DrawPetRow(Graphics g, LootRow row, int y)
    {
        Color A(Color color) => Color.FromArgb(row.Alpha * color.A / 255, color);
        var genus = GenusColor(row.Genus);
        using var card = new SolidBrush(A(CardColor));
        using var cardShape = RoundedRectangle(new RectangleF(10, y, BaseWidth - 20, RowHeight - 4), 8);
        g.FillPath(card, cardShape);
        using var edge = new Pen(A(row.Quantity > 0 ? Color.FromArgb(41, 89, 88) : LineColor));
        g.DrawPath(edge, cardShape);
        if (row.LevelUp is { IsMax: false } celebration)
            DrawInlineLevelUp(g, celebration, y, cardShape);

        var icon = new Rectangle(18, y + 14, 36, 36);
        using (var back = new SolidBrush(A(PanelColor))) g.FillEllipse(back, icon);
        if (row.Icon is { } image)
        {
            var state = g.Save();
            using var clip = new GraphicsPath();
            clip.AddEllipse(icon);
            g.SetClip(clip);
            using var attributes = new System.Drawing.Imaging.ImageAttributes();
            attributes.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = row.Alpha / 255f });
            g.DrawImage(image, icon, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
            g.Restore(state);
        }
        else
        {
            using var fallbackFont = new Font("Segoe UI", 16, GraphicsUnit.Pixel);
            using var fallbackBrush = new SolidBrush(A(genus));
            using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("◆", fallbackFont, fallbackBrush, icon, center);
        }
        using (var ring = new Pen(A(genus), 1.5f)) g.DrawEllipse(ring, icon);

        const int x = 64, right = BaseWidth - 20;
        using var nameFont = new Font("Segoe UI Semibold", 13, GraphicsUnit.Pixel);
        using var smallFont = new Font("Segoe UI", 10.5f, GraphicsUnit.Pixel);
        using var countFont = new Font("Segoe UI Semibold", 11, GraphicsUnit.Pixel);
        using var white = new SolidBrush(A(Color.FromArgb(235, 240, 245)));
        using var dim = new SolidBrush(A(Color.FromArgb(161, 176, 190)));
        using var accent = new SolidBrush(A(AccentColor));
        var nameRight = (float)right;
        if (row.Quantity > 0)
        {
            var quantity = $"+{row.Quantity}";
            var width = g.MeasureString(quantity, countFont).Width + 12;
            var badge = new RectangleF(right - width, y + 5, width, 19);
            using var badgeBack = new SolidBrush(A(Color.FromArgb(24, 66, 64)));
            using var badgeShape = RoundedRectangle(badge, 6);
            g.FillPath(badgeBack, badgeShape);
            g.DrawString(quantity, countFont, accent, badge.X + 6, badge.Y + 2);
            nameRight = badge.X - 6;
        }
        using (var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
        {
            g.DrawString(row.Name, nameFont, white, new RectangleF(x, y + 5, Math.Max(10, nameRight - x), 18), format);
            // User request 2026-10-11: the pet's Soul name is separate and visually secondary.
            if (!string.IsNullOrWhiteSpace(row.SoulName))
                g.DrawString(UiText.F("Soul: {0}", row.SoulName), smallFont, dim,
                    new RectangleF(x, y + 24, right - x, 15), format);
        }
        var levelText = row.LevelUp is { IsMax: false } up ? "↑ " + UiText.F("Stufe {0} erreicht", up.Level)
            : row.IsMax ? "MAX" : row.Level == 0 ? UiText.T("gesperrt") : UiText.F("Stufe {0}", row.Level);
        using var levelUpBrush = new SolidBrush(A(Color.FromArgb(250, 215, 130)));
        g.DrawString(levelText, smallFont, row.LevelUp is { IsMax: false } ? levelUpBrush : row.IsMax ? accent : dim, x, y + 41);
        if (!row.IsMax)
        {
            var count = $"{row.Current} / {row.Needed}";
            var countWidth = g.MeasureString(count, countFont).Width;
            g.DrawString(count, countFont, white, right - countWidth, y + 40);
        }
        var bar = new RectangleF(x, y + 56, right - x, 4);
        using (var trough = new SolidBrush(A(Color.FromArgb(43, 55, 69))))
        using (var barShape = RoundedRectangle(bar, 2)) g.FillPath(trough, barShape);
        var fill = row.IsMax || row.Needed == 0 ? 1 : Math.Clamp((double)row.Current / row.Needed, 0, 1);
        if (fill > 0)
        {
            using var fillBrush = new SolidBrush(A(row.IsMax ? AccentColor : genus));
            using var fillShape = RoundedRectangle(new RectangleF(bar.X, bar.Y, Math.Max(1, (float)(bar.Width * fill)), bar.Height), 2);
            g.FillPath(fillBrush, fillShape);
        }
    }

    private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// The monsters to hunt for a pet instead of its soul name (user request 2026-10-07: "Soft Breeze
    /// Spirit", not "Lesser Wind Spirit"): on the map shown last, else the faction's own map, else any map
    /// with the pet. The one with the most spawns there (Superior Wind Spirit: Whirlwind Spirit, 87, not the
    /// 6 Immortal Wind Spirit Guardians).
    /// </summary>
    internal static string RowName(AppSettings settings, MonsterName? monster, PetDefinition? pet, string petId) =>
        monster?.In(settings.LootNameLanguage) ?? pet?.DisplayName(settings.LootNameLanguage) ?? petId;

    private MonsterName? MonsterName(string petId, string? preferredMap = null)
    {
        if (_progress.MapDataDirectory is not { } mapdata)
            return null;
        var maps = new[] { preferredMap, _settings.Current.LastMap, Factions.HomeMap(_settings.Current.Faction) }.OfType<string>()
            .Concat(_progress.Maps.Select(m => m.Id)).Distinct(StringComparer.Ordinal);
        foreach (var map in maps)
        {
            var monsters = MapPetMarkers.MonstersOf(mapdata, map, petId);
            if (monsters.Count > 0)
                return monsters[0];
        }
        return null;
    }

    internal sealed record Toast(string PetId, int Quantity, DateTimeOffset Last);

    /// <summary>One presentation per pet; focus pickups stay on the focus row (user request 2026-10-11).</summary>
    internal static (int FocusQuantity, IReadOnlyList<Toast> Drops) LootToasts(
        IEnumerable<LoggedSoul> recent, PetCatalog catalog, string? focusPetId, DateTimeOffset now,
        Func<string, bool>? includePet = null, string? priorityPetId = null)
    {
        string CanonicalId(string id) => catalog.Find(id)?.Id ?? id;
        var focusId = focusPetId is null ? null : CanonicalId(focusPetId);
        var priorityId = priorityPetId is null ? null : CanonicalId(priorityPetId);
        var toasts = recent.Where(r => now - r.At < ToastDuration)
            .GroupBy(r => CanonicalId(r.PetId))
            .Select(g => new Toast(g.Key, g.Sum(r => r.Quantity), g.Max(r => r.At)))
            .OrderByDescending(t => t.Last).ToArray();
        return (toasts.FirstOrDefault(t => t.PetId == focusId)?.Quantity ?? 0,
            toasts.Where(t => t.PetId != focusId && (includePet?.Invoke(t.PetId) ?? true))
                .OrderByDescending(t => t.PetId == priorityId).ThenByDescending(t => t.Last).Take(5).ToArray());
    }

    /// <summary>Portrait of a pet: map-data icon, else the portrait learned from the pet window.</summary>
    private Image? PetIcon(string petId)
    {
        if (_icons.TryGetValue(petId, out var cached))
            return cached;
        string? path = null;
        if (_progress.Catalog.Find(petId)?.Icon is { } icon && _progress.MapDataDirectory is { } mapdata)
            path = Path.Combine(mapdata, icon);
        var learned = Path.Combine(AppPaths.LearnedPortraitsDirectory, $"{petId}.png");
        if ((path is null || !File.Exists(path)) && File.Exists(learned))
            path = learned;
        Image? image = null;
        if (path is not null && File.Exists(path))
        {
            using var stream = File.OpenRead(path);
            using var loaded = Image.FromStream(stream);
            image = new Bitmap(loaded); // detached from the file
        }
        _icons[petId] = image;
        return image;
    }

    internal static Color GenusColor(string genus) => genus switch
    {
        "cogni" => Color.FromArgb(59, 130, 246),
        "fera" => Color.FromArgb(239, 68, 68),
        "natura" => Color.FromArgb(34, 197, 94),
        "varian" => Color.FromArgb(234, 179, 8),
        _ => Color.FromArgb(103, 232, 249),
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _progress.PetLeveled -= OnPetLeveled;
            _levelUps.Close();
            ClearLevelUp(updateSize: false);
            _animationTimer.Tick -= AnimateLevelUp;
            _animationTimer.Dispose();
            _timer.Stop();
            _timer.Dispose();
            foreach (var image in _icons.Values) image?.Dispose();
        }
        base.Dispose(disposing);
    }

    private protected override Size MeasureWindow() => new((int)Math.Round(LogicalWidth * _scale), (int)Math.Round(_logicalHeight * _scale));
    private protected override double NormalizeScale(double scale) => Math.Clamp(scale, MinScale, MaxScale);
    private protected override void SavePlacement(AppSettings settings, Point location, double scale) =>
        (settings.OverlayX, settings.OverlayY, settings.OverlayScale) = (location.X, location.Y, scale);
    private protected override void RedrawOverlay() => RenderPanel();
    private protected override void OnScaled() { UpdateWindowShape(); RenderPanel(); }
    internal override void RefreshOverlay()
    {
        RefreshLayout();
        if (!Hidden && _settings.Current.OverlayEnabled) Show();
    }

    private void SettingsChanged()
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(() => { ApplyRecordingVisibility(); RenderPanel(); });
    }
}
