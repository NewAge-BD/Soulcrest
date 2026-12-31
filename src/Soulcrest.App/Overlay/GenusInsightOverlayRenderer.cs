using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Soulcrest.Core.GenusInsight;

namespace Soulcrest.App.Overlay;

/// <summary>The freely placed nine-row sidebar, used when the overlay is not docked to the game's list, shared by the native HUD and offline placement previews.</summary>
internal static class GenusInsightOverlayRenderer
{
    internal const int BaseWidth = 340, BaseHeight = 510;
    internal static double NormalizeScale(double scale) => double.IsFinite(scale) ? Math.Clamp(scale, .6, 2) : 1;

    internal static Bitmap Render(GenusInsightSnapshot snapshot, OverlayThemeDefinition? theme = null,
        double scale = 1, string language = "en", LootOverlayIconCache? icons = null, float? spinner = null)
    {
        scale = NormalizeScale(scale);
        var image = new Bitmap((int)Math.Round(BaseWidth * scale), (int)Math.Round(BaseHeight * scale), PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            graphics.Clear(Color.Transparent);
            Paint(graphics, new(Point.Empty, image.Size), snapshot, theme, language, icons, spinner);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    internal static void Paint(Graphics graphics, Rectangle bounds, GenusInsightSnapshot snapshot,
        OverlayThemeDefinition? theme = null, string language = "en", LootOverlayIconCache? icons = null, float? spinner = null)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        theme ??= OverlayThemeDefinition.Aion2;
        using var localIcons = icons is null ? new LootOverlayIconCache() : null;
        icons ??= localIcons!;
        var state = graphics.Save();
        try
        {
            graphics.SetClip(bounds, CombineMode.Intersect);
            graphics.TranslateTransform(bounds.Left, bounds.Top);
            graphics.ScaleTransform(bounds.Width / (float)BaseWidth, bounds.Height / (float)BaseHeight);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var surface = new SolidBrush(Color.FromArgb(theme.IsLegacy ? 255 : 240, theme.Surface));
            using var border = new Pen(theme.Border);
            using var ornament = new Pen(Color.FromArgb(200, theme.Gold));
            graphics.FillRectangle(surface, 0, 0, BaseWidth, BaseHeight);
            graphics.DrawRectangle(border, .5f, .5f, BaseWidth - 1, BaseHeight - 1);
            graphics.DrawLines(ornament, new PointF[] { new(4, 17), new(4, 4), new(17, 4) });
            graphics.DrawLines(ornament, new PointF[] { new(BaseWidth - 17, BaseHeight - 4), new(BaseWidth - 4, BaseHeight - 4), new(BaseWidth - 4, BaseHeight - 17) });

            using var heading = theme.Heading(20);
            using var body = theme.Body(12);
            using var value = theme.Body(14, FontStyle.Bold);
            using var small = theme.Body(9);
            using var quality = theme.Body(17, FontStyle.Bold);
            using var separator = new Pen(Color.FromArgb(46, theme.Secondary));
            using var primary = new SolidBrush(theme.Primary);
            using var muted = new SolidBrush(theme.Secondary);
            using var gold = new SolidBrush(theme.Gold);
            using var rowBrush = new SolidBrush(theme.Secondary);
            var genus = snapshot.ViewedBoard?.Genus ?? snapshot.SelectedGenus;
            if (GenusInsightPresentation.KnownGenus(genus))
                icons.Draw(graphics, Path.Combine(AppContext.BaseDirectory, "wwwroot",
                    GenusInsightPresentation.IconPath(genus!).Replace('/', Path.DirectorySeparatorChar)), new(14, 19, 35, 38));
            Draw(graphics, "GENUS INSIGHT", small, gold, new(59, 14, 225, 13));
            Draw(graphics, GenusInsightPresentation.GenusLabel(genus ?? ""), heading, primary, new(59, 27, 225, 26));
            var level = snapshot.ViewedBoard?.Level?.ToString(Culture(language)) ?? "—";
            var preset = snapshot.ViewedPreset?.ToString(Culture(language)) ?? "—";
            Draw(graphics, Text(language, "Level ", "Level ") + level + " · Preset " + preset,
                small, muted, new(59, 56, 219, 14));
            using (var badge = new SolidBrush(Color.FromArgb(18, theme.Gold))) graphics.FillRectangle(badge, 297, 14, 28, 27);
            graphics.DrawRectangle(border, 297, 14, 28, 27);
            Draw(graphics, preset, body, gold, new(297, 18, 28, 19), StringAlignment.Center);

            // Same reading as in the docked overlay: share of the best roll on the left, one common 0..best scale below the stat.
            const float left = 72, right = 319, rowHeight = 408f / 9;
            for (var slotNumber = 1; slotNumber <= 9; slotNumber++)
            {
                var y = 72 + (slotNumber - 1) * rowHeight;
                var matches = snapshot.ViewedBoard?.Slots.Where(slot => slot.Slot == slotNumber).ToArray() ?? [];
                var slot = matches.Length == 1 ? matches[0] : new GenusInsightSlotView { Slot = (byte)slotNumber };
                var known = GenusInsightOverlaySpectrum.Confirmed(slot);
                graphics.DrawLine(separator, 14, y + rowHeight - 1, 326, y + rowHeight - 1);
                rowBrush.Color = GenusInsightRollMeter.QualityColor(slot);
                if (snapshot.OverlaySelectionPending && spinner is { } turn) GenusInsightRollMeter.DrawSpinner(graphics, new(47, y + 15), 8, turn);
                else Draw(graphics, GenusInsightRollMeter.QualityText(slot), quality, rowBrush, new(8, y + 3, 56, 24), StringAlignment.Far);
                if (slot.IsFavorite) Draw(graphics, "★", small, gold, new(40, y + 27, 22, 13), StringAlignment.Far);
                rowBrush.Color = known ? GenusInsightRollMeter.RankColor(slot.Rank) : theme.Secondary;
                var label = snapshot.OverlaySelectionPending ? "" : language == "de" ? slot.LabelDe : slot.LabelEn;
                Draw(graphics, label, body, rowBrush, new(left - 2, y + 3, 190, 19));
                Draw(graphics, ValueText(slot, language), value, primary, new(right - 60, y + 2, 62, 21), StringAlignment.Far);
                GenusInsightRollMeter.DrawBar(graphics, new(left, y + 24, right - left, 5), slot);
                if (known && slot.RarityOptions.FirstOrDefault(option => option.Rank == slot.Rank && option.StatId == slot.StatId) is { } own)
                {
                    Draw(graphics, RangeText(own.Minimum, slot.Unit, language) + " – " + RangeText(own.Maximum, slot.Unit, language),
                        small, muted, new(left - 2, y + 33, 120, 12));
                    if (GenusInsightRollMeter.NextRarity(slot) is { } next)
                    {
                        rowBrush.Color = GenusInsightRollMeter.RankColor(next.Rank);
                        Draw(graphics, NextText(next, slot.Unit, language), small, rowBrush, new(right - 125, y + 33, 127, 12), StringAlignment.Far);
                    }
                }
            }
            var observed = snapshot.ObservedAt?.ToLocalTime().ToString("HH:mm:ss", Culture(language)) ?? "—";
            var status = snapshot.OverlaySelectionPending ? Text(language, "Bestätigung ausstehend", "Awaiting confirmation")
                : Text(language, "Stand: ", "Updated: ") + observed;
            Draw(graphics, status, small, muted, new(14, 483, 185, 13));
            Draw(graphics, Text(language, "★ Wunschstat", "★ Favorite"), small, gold, new(205, 483, 121, 13), StringAlignment.Far);
        }
        finally { graphics.Restore(state); }
    }

    internal static bool ShowMax(GenusInsightSlotView slot) => GenusInsightOverlaySpectrum.Confirmed(slot) && slot.IsMaxRoll && slot.Value == slot.Maximum;
    internal static string ValueText(GenusInsightSlotView slot, string language = "en") => !GenusInsightOverlaySpectrum.Confirmed(slot) ? "—"
        : slot.Unit == "Percent" ? decimal.Round(slot.Value!.Value, 1, MidpointRounding.ToEven).ToString("0.#", Culture(language)) + " %"
        : slot.Value!.Value.ToString("0.##", Culture(language));
    internal static string RangeText(decimal? value, string? unit, string language = "en") => value is { } number && unit is "Points" or "Percent"
        ? GenusInsightOverlaySpectrum.BoundaryText(number, Culture(language)) + (unit == "Percent" ? " %" : "") : "—";
    internal static string NextText(GenusInsightOption next, string? unit, string language = "en") =>
        "▸ " + GenusInsightOverlaySpectrum.BoundaryText(next.Minimum, Culture(language)) + "–" + RangeText(next.Maximum, unit, language).Replace(" %", "%");
    private static CultureInfo Culture(string language) => CultureInfo.GetCultureInfo(language == "de" ? "de-DE" : "en-US");
    private static string Text(string language, string de, string en) => language == "de" ? de : en;
    private static void Draw(Graphics graphics, string text, Font font, Brush brush, RectangleF bounds,
        StringAlignment alignment = StringAlignment.Near)
    {
        using var format = new StringFormat { Alignment = alignment, Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap };
        graphics.DrawString(text, font, brush, bounds, format);
    }
}
