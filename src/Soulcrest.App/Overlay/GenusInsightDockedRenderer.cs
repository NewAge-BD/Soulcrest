using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Soulcrest.App.Services;
using Soulcrest.Core.GenusInsight;

namespace Soulcrest.App.Overlay;

/// <summary>
/// Draws the roll meters into the free strip below each of the game's own nine stat rows. The game anchors that list
/// to the top right of its window, so all positions are 1440p units from there, multiplied by window height and UI scale.
/// Measured on 2026-12-25 at 93.75 % (five images) and 100 % (four images).
/// </summary>
internal static class GenusInsightDockedRenderer
{
    private const double RegionLeft = 960, RegionRight = 20, RegionTop = 340, RegionBottom = 986;
    private const float RowBottom = 445.6f, RowPitch = 65.65f, ListLeft = 555, BarLeft = 511, BarRight = 30, WishRight = 650, WishWidest = 300;

    /// <summary>Physical pixels per 1440p unit.</summary>
    internal static double PixelsPerUnit(GenusMenuPlacement placement) => placement.Window.Height / 1440d * placement.UiScale;

    internal static Rectangle Bounds(GenusMenuPlacement placement)
    {
        var unit = PixelsPerUnit(placement);
        var left = placement.Window.Right - (int)Math.Round(RegionLeft * unit);
        var top = placement.Window.Top + (int)Math.Round(RegionTop * unit);
        return Rectangle.FromLTRB(left, top, placement.Window.Right - (int)Math.Round(RegionRight * unit),
            placement.Window.Top + (int)Math.Round(RegionBottom * unit));
    }

    /// <summary>Settings image with synthetic rolls: a plain imitation of the game's rows below the real meters.</summary>
    internal static Bitmap Preview(GenusInsightSnapshot snapshot, string language = "en", bool wishes = true)
    {
        var placement = new GenusMenuPlacement(new(0, 0, 2560, 1440), .9375, true);
        using var overlay = Render(snapshot, placement, language, wishes);
        var image = new Bitmap(overlay.Width, overlay.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            graphics.Clear(Color.FromArgb(10, 11, 14));
            graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            var state = graphics.Save();
            var unit = (float)PixelsPerUnit(placement);
            graphics.ScaleTransform(unit, unit);
            graphics.TranslateTransform((float)RegionLeft, -(float)RegionTop);
            using var font = new Font("Segoe UI Semibold", 20, FontStyle.Regular, GraphicsUnit.Pixel);
            using var line = new Pen(Color.FromArgb(38, 40, 44), 1.5f);
            using var near = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            using var far = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
            graphics.DrawLine(line, -ListLeft, Separator(0), -BarRight + 4, Separator(0));
            foreach (var slot in snapshot.ViewedBoard?.Slots ?? [])
            {
                var bottom = Separator(slot.Slot);
                graphics.DrawLine(line, -ListLeft, bottom, -BarRight + 4, bottom);
                using var brush = new SolidBrush(GenusInsightRollMeter.RankColor(slot.Rank));
                graphics.DrawString(language == "de" ? slot.LabelDe : slot.LabelEn, font, brush, new RectangleF(-BarLeft - 4, bottom - 46, 380, 30), near);
                graphics.DrawString(GenusInsightOverlayRenderer.ValueText(slot, language), font, Brushes.White, new RectangleF(-140, bottom - 46, 140 - BarRight + 4, 30), far);
            }
            graphics.Restore(state);
            graphics.DrawImage(overlay, 0, 0, overlay.Width, overlay.Height);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    /// <summary>Bar of one slot in window pixels, for tests and previews.</summary>
    internal static RectangleF Bar(GenusMenuPlacement placement, int slot)
    {
        var unit = (float)PixelsPerUnit(placement);
        return new(placement.Window.Right - BarLeft * unit, placement.Window.Top + (Separator(slot) - 14.5f) * unit,
            (BarLeft - BarRight) * unit, 6 * unit);
    }

    internal static Bitmap Render(GenusInsightSnapshot snapshot, GenusMenuPlacement placement, string language = "en", bool wishes = true)
    {
        var bounds = Bounds(placement);
        var image = new Bitmap(Math.Max(1, bounds.Width), Math.Max(1, bounds.Height), PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            graphics.Clear(Color.Transparent);
            // An unconfirmed selection keeps the window, but never old rolls next to the game's new ones.
            if (snapshot.OverlaySelectionPending || snapshot.ViewedBoard is not { } board) return image;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            var unit = (float)PixelsPerUnit(placement);
            graphics.ScaleTransform(unit, unit);
            // Unit space: x counts from the window's right edge towards the left, y from its top.
            graphics.TranslateTransform((float)RegionLeft, -(float)RegionTop);
            using var number = new Font("Segoe UI Semibold", 23, FontStyle.Regular, GraphicsUnit.Pixel);
            using var maximum = new Font("Segoe UI", 21, FontStyle.Bold, GraphicsUnit.Pixel);
            using var caption = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
            using var star = new Font("Segoe UI Symbol", 17, FontStyle.Regular, GraphicsUnit.Pixel);
            Text(graphics, language == "de" ? "vom Max." : "of max", caption, Color.FromArgb(150, 156, 164), new(-ListLeft - 95, 349, 85, 20));
            using var range = new Font("Segoe UI Semibold", 14, FontStyle.Regular, GraphicsUnit.Pixel);
            var wishWidth = WishWidth(placement);
            if (wishes && board.Slots.Any(slot => Wishes(snapshot, board.Genus, slot, language).Count > 0))
                Text(graphics, language == "de" ? "★ Wunschstats" : "★ Favorite stats", caption, Color.FromArgb(214, 184, 110), new(-WishRight - wishWidth, 349, wishWidth, 20));
            for (var number1 = 1; number1 <= 9; number1++)
            {
                var matches = board.Slots.Where(slot => slot.Slot == number1).ToArray();
                if (wishes && matches.Length == 1)
                    DrawWishes(graphics, Wishes(snapshot, board.Genus, matches[0], language), wishWidth, Separator(number1) - 34);
                if (matches.Length != 1 || GenusInsightRollMeter.Quality(matches[0]) is null) continue;
                var slot = matches[0];
                var bottom = Separator(number1);
                var max = GenusInsightOverlayRenderer.ShowMax(slot);
                Text(graphics, GenusInsightRollMeter.QualityText(slot), max ? maximum : number,
                    GenusInsightRollMeter.QualityColor(slot), new(-ListLeft - 75, bottom - 47, 65, 32));
                if (!wishes && slot.IsFavorite) Text(graphics, "★", star, Color.FromArgb(237, 201, 111), new(-ListLeft - 101, bottom - 46, 27, 32));
                GenusInsightRollMeter.DrawBar(graphics, new(-BarLeft, bottom - 14.5f, BarLeft - BarRight, 6), slot);
                if (GenusInsightRollMeter.NextRarity(slot) is { } next)
                    Text(graphics, GenusInsightOverlayRenderer.NextText(next, slot.Unit, language), range, GenusInsightRollMeter.RankColor(next.Rank), new(-215, bottom - 45, 125, 30));
            }
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    /// <summary>The wheel stays centred, so a larger game UI leaves less room beside the list.</summary>
    internal static float WishWidth(GenusMenuPlacement placement) =>
        (float)Math.Clamp(placement.Window.Width / 2d / PixelsPerUnit(placement) - WishRight - 415, 170, WishWidest);

    /// <summary>Desired stats of a slot, the rolled one first.</summary>
    internal static IReadOnlyList<(string Label, bool Rolled)> Wishes(GenusInsightSnapshot snapshot, string genus, GenusInsightSlotView slot, string language) =>
        snapshot.OverlayWishes is not { Count: > 0 } wishes ? [] : GenusInsightCatalog.Default.Options(genus, slot.Slot).Select(option => option.StatId).Distinct()
            .Where(stat => wishes.Contains(new(genus, slot.Slot, stat)))
            .Select(stat => (Stat: GenusInsightCatalog.Default.FindStat(stat)!, Rolled: slot.IsCurrent && stat == slot.StatId))
            .OrderByDescending(wish => wish.Rolled)
            .Select(wish => (language == "de" ? wish.Stat.LabelDe : wish.Stat.LabelEn, wish.Rolled)).ToArray();

    /// <summary>
    /// Lines of one row in the largest size that fits. A wish that came true stands alone, like a kept binding in the
    /// soulbind overlay; names without room are counted instead of running into the next row.
    /// </summary>
    internal static (float Size, IReadOnlyList<string> Lines) WishLines(IReadOnlyList<(string Label, bool Rolled)> wishes, float width, Func<string, float, float> measure)
    {
        if (wishes.Count == 0) return (WishLargest, []);
        var names = wishes[0].Rolled ? ["✓ " + wishes[0].Label] : wishes.Select(wish => wish.Label).ToArray();
        for (var size = WishLargest; size >= WishSmallest; size--)
            if (Flow(names, names.Length, size) is { } lines) return (size, lines);
        // A single name wider than the column is shortened, so it never hides the others or their count.
        names = [.. names.Select(Shorten)];
        for (var count = names.Length; count > 1; count--)
        {
            string[] words = count == names.Length ? names : [.. names.Take(count), "+" + (names.Length - count)];
            if (Flow(words, words.Length, WishSmallest) is { } lines) return (WishSmallest, lines);
        }
        return (WishSmallest, names.Length == 1 ? names : [names[0], "+" + (names.Length - 1)]);

        string Shorten(string name)
        {
            if (measure(name, WishSmallest) <= width) return name;
            var length = name.Length - 1;
            while (length > 1 && measure(name[..length].TrimEnd() + "…", WishSmallest) > width) length--;
            return name[..length].TrimEnd() + "…";
        }

        IReadOnlyList<string>? Flow(IReadOnlyList<string> words, int count, float size)
        {
            var lines = new List<string>();
            for (var index = 0; index < count; index++)
            {
                if (measure(words[index], size) > width) return null;
                if (lines.Count > 0 && lines[^1] + "  ·  " + words[index] is var joined && measure(joined, size) <= width) lines[^1] = joined;
                else lines.Add(words[index]);
            }
            return lines.Count * size * WishPitch <= WishHeight ? lines : null;
        }
    }

    private const float WishLargest = 18, WishSmallest = 13, WishPitch = 1.22f, WishHeight = 64;

    private static void DrawWishes(Graphics graphics, IReadOnlyList<(string Label, bool Rolled)> wishes, float width, float middle)
    {
        if (wishes.Count == 0) return;
        using var format = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
        float Measure(string text, float size)
        {
            using var probe = new Font("Segoe UI Semibold", size, FontStyle.Regular, GraphicsUnit.Pixel);
            return graphics.MeasureString(text, probe, PointF.Empty, format).Width;
        }
        var (size, lines) = WishLines(wishes, width, Measure);
        var pitch = size * WishPitch;
        var top = middle - lines.Count * pitch / 2;
        // Only a large game UI leaves so little room that the names reach the wheel; darken it softly there.
        if (width < WishWidest)
        {
            var area = new RectangleF(-WishRight - lines.Max(line => Measure(line, size)) - 26, top - 2, 0, lines.Count * pitch + 4);
            area.Width = -WishRight + 26 - area.X;
            var dark = Color.FromArgb(190, 4, 6, 10);
            using var fade = new LinearGradientBrush(RectangleF.Inflate(area, 1, 0), dark, dark, LinearGradientMode.Horizontal)
            { InterpolationColors = new ColorBlend { Colors = [Color.Transparent, dark, dark, Color.Transparent], Positions = [0, .15f, .85f, 1] } };
            graphics.FillRectangle(fade, area);
        }
        using var font = new Font("Segoe UI Semibold", size, FontStyle.Regular, GraphicsUnit.Pixel);
        var color = wishes[0].Rolled ? Color.FromArgb(237, 201, 111) : Color.FromArgb(206, 216, 226);
        for (var index = 0; index < lines.Count; index++)
            Text(graphics, lines[index], font, color, new(-WishRight - width - 20, top + index * pitch, width + 20, pitch));
    }

    private static float Separator(int slot) => RowBottom + (slot - 1) * RowPitch;

    private static void Text(Graphics graphics, string text, Font font, Color color, RectangleF bounds)
    {
        using var format = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
        using var brush = new SolidBrush(Color.FromArgb(190, 0, 0, 0));
        // The game background changes with the genus; a soft shadow replaces a panel.
        foreach (var (x, y) in new[] { (-1f, 0f), (1f, 0f), (0f, -1f), (0f, 1.5f) })
            graphics.DrawString(text, font, brush, new RectangleF(bounds.X + x, bounds.Y + y, bounds.Width, bounds.Height), format);
        brush.Color = color;
        graphics.DrawString(text, font, brush, bounds, format);
    }
}
