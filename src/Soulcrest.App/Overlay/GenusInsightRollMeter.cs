using System.Drawing.Drawing2D;
using System.Globalization;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Soulcrest.Core.GenusInsight;

namespace Soulcrest.App.Overlay;

/// <summary>
/// User request 2026-12-25: a strong yellow roll can beat a weak orange one, so every meter uses one scale per slot
/// and stat: 0 to the best value any rarity can roll. Bar length is the value, the lit zone is the own rarity's range.
/// </summary>
internal static class GenusInsightRollMeter
{
    /// <summary>The roll as a share of the best possible value; null until the roll itself is confirmed.</summary>
    internal static double? Quality(GenusInsightSlotView slot) => GenusInsightOverlaySpectrum.Confirmed(slot) && slot.Maximum > 0
        ? (double)(slot.Value!.Value / slot.Maximum.Value) : null;

    /// <summary>Never rounds up to 100: only an exact best roll may read as perfect.</summary>
    internal static string QualityText(GenusInsightSlotView slot) => Quality(slot) is not { } quality ? "—"
        : GenusInsightOverlayRenderer.ShowMax(slot) ? "MAX"
        : Math.Min(99, (int)Math.Round(quality * 100)).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>Range of the rolled rarity on the same 0..best scale.</summary>
    internal static (double Start, double End)? RarityZone(GenusInsightSlotView slot)
    {
        if (Quality(slot) is null) return null;
        foreach (var option in slot.RarityOptions)
            if (option.Rank == slot.Rank && option.StatId == slot.StatId)
                return ((double)(option.Minimum / slot.Maximum!.Value), (double)(option.Maximum / slot.Maximum.Value));
        return null;
    }

    /// <summary>The same stat one rarity higher; null for a best rarity, which nothing can beat.</summary>
    internal static GenusInsightOption? NextRarity(GenusInsightSlotView slot) => Quality(slot) is null ? null
        : slot.RarityOptions.Where(option => option.StatId == slot.StatId && option.Rank > slot.Rank).MinBy(option => option.Rank);

    // Sampled from the game's own list, so the bar and the label next to it read as one element.
    internal static Color RankColor(byte? rank) => rank switch
    {
        1 => Color.FromArgb(196, 196, 196), 2 => Color.FromArgb(59, 200, 96), 3 => Color.FromArgb(76, 148, 223),
        4 => Color.FromArgb(242, 207, 86), 5 => Color.FromArgb(232, 118, 38), _ => Color.FromArgb(120, 124, 130)
    };

    internal static Color QualityColor(GenusInsightSlotView slot) => Quality(slot) switch
    {
        null => Color.FromArgb(120, 124, 130),
        >= .9 => Color.FromArgb(255, 214, 110),
        >= .7 => Color.FromArgb(240, 240, 236),
        >= .5 => Color.FromArgb(172, 176, 180),
        _ => Color.FromArgb(122, 126, 132)
    };

    /// <summary>Stands in for the percentage while a new roll is read; <paramref name="turn"/> is one rotation from 0 to 1.</summary>
    internal static void DrawSpinner(Graphics graphics, PointF center, float radius, float turn)
    {
        var circle = new RectangleF(center.X - radius, center.Y - radius, 2 * radius, 2 * radius);
        using var shadow = new Pen(Color.FromArgb(150, 0, 0, 0), radius * .5f);
        using var ring = new Pen(Color.FromArgb(170, 90, 98, 108), radius * .26f);
        using var arc = new Pen(Color.FromArgb(235, 205, 125), radius * .26f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawEllipse(shadow, circle);
        graphics.DrawEllipse(ring, circle);
        graphics.DrawArc(arc, circle, turn * 360 - 90, 110);
    }

    internal static void DrawBar(Graphics graphics, RectangleF track, GenusInsightSlotView slot)
    {
        using var brush = new SolidBrush(Color.FromArgb(150, 0, 0, 0));
        graphics.FillRectangle(brush, RectangleF.Inflate(track, 1, 1));
        brush.Color = Color.FromArgb(255, 38, 41, 47);
        graphics.FillRectangle(brush, track);
        if (Quality(slot) is not { } quality) return;
        var color = RankColor(slot.Rank);
        var value = track.Left + (float)quality * track.Width;
        if (RarityZone(slot) is { } zone)
        {
            var left = track.Left + (float)zone.Start * track.Width;
            var right = track.Left + (float)zone.End * track.Width;
            brush.Color = Color.FromArgb(105, color);
            graphics.FillRectangle(brush, left, track.Top, right - left, track.Height);
        }
        if (value > track.Left)
        {
            using var fill = new LinearGradientBrush(new RectangleF(track.Left - 1, track.Top, value - track.Left + 2, track.Height),
                Color.FromArgb(255, color.R / 3, color.G / 3, color.B / 3), color, LinearGradientMode.Horizontal);
            graphics.FillRectangle(fill, track.Left, track.Top, value - track.Left, track.Height);
        }
        // The next rarity runs below on the same scale: dim where this roll already wins, bright where it could still improve.
        var next = NextRarity(slot);
        if (next is not null)
        {
            var strip = new RectangleF(track.Left + (float)(next.Minimum / slot.Maximum!.Value) * track.Width, track.Bottom + track.Height * .3f,
                (float)((next.Maximum - next.Minimum) / slot.Maximum.Value) * track.Width, track.Height * .5f);
            var nextColor = RankColor(next.Rank);
            var beaten = Math.Clamp(value, strip.Left, strip.Right);
            brush.Color = Color.FromArgb(150, 0, 0, 0);
            graphics.FillRectangle(brush, RectangleF.Inflate(strip, 1, 1));
            brush.Color = Color.FromArgb(255, nextColor.R * 2 / 5, nextColor.G * 2 / 5, nextColor.B * 2 / 5);
            graphics.FillRectangle(brush, strip.Left, strip.Top, beaten - strip.Left, strip.Height);
            brush.Color = nextColor;
            graphics.FillRectangle(brush, beaten, strip.Top, strip.Right - beaten, strip.Height);
        }
        var reach = track.Height * (next is null ? 1.7f : 1.35f + .8f);
        var marker = Math.Max(2, track.Height * .5f);
        brush.Color = Color.FromArgb(200, 0, 0, 0);
        graphics.FillRectangle(brush, value - marker / 2 - 1, track.Top - track.Height * .45f, marker + 2, reach + track.Height * .2f);
        brush.Color = GenusInsightOverlayRenderer.ShowMax(slot) ? Color.FromArgb(255, 226, 140) : Color.White;
        graphics.FillRectangle(brush, value - marker / 2, track.Top - track.Height * .35f, marker, reach);
    }
}
