using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Soulcrest.App.Services;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Overlay;

// A second column beside the bindings of the game, with the same rows, bars, colours and text sizes.
internal static class SoulBindingRenderer
{
    private const float Start = 15.5f, Width = 8.4f;
    internal static readonly Color ReplaceColor = Color.FromArgb(255, 176, 84);
    private static readonly Color Teal = Color.FromArgb(50, 192, 185), Gold = Color.FromArgb(227, 204, 123),
        Cyan = Color.FromArgb(52, 226, 214), Pale = Color.FromArgb(190, 216, 238), Muted = Color.FromArgb(150, 160, 172),
        Violet = Color.FromArgb(213, 185, 250);

    /// <summary>Everything is measured in rows (40 units) from the upper left corner of the game.</summary>
    internal static Bitmap Render(Size game, float pitch, SoulBindingAdvice advice, out Rectangle area)
    {
        int rows = Math.Max(1, advice.Steps.Length);
        // The target item stands above the column, beside the shown one.
        float top = advice.Target == null ? SoulBindingReader.RateBar - 1.35f : 3.4f;
        var bounds = RectangleF.FromLTRB(1.7f * pitch, top * pitch, (Start + Width + 2.2f) * pitch,
            (SoulBindingReader.FirstRow + (rows - 1) * SoulBindingReader.RowStep + 1.4f) * pitch);
        area = Rectangle.Intersect(Rectangle.FromLTRB((int)bounds.Left, (int)bounds.Top, (int)Math.Ceiling(bounds.Right),
            (int)Math.Ceiling(bounds.Bottom)), new Rectangle(Point.Empty, game));
        var surface = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(surface);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.TranslateTransform(-area.X, -area.Y);
        g.ScaleTransform(pitch / 40, pitch / 40);

        if (advice.Target is { } target) Target(g, target);
        float left = Start * 40, right = (Start + Width) * 40, rate = SoulBindingReader.RateBar * 40;
        // The character stands behind the column. Darken it like the game does behind its own left side.
        Fade(g, left - 34, rate - 50, right + 84, (SoulBindingReader.FirstRow + (rows - 1) * SoulBindingReader.RowStep + 1.2f) * 40);

        string slot = advice.Piece switch { "ring1" => " · Ring I", "ring2" => " · Ring II",
            "earrings1" => " · " + UiText.T("Ohrring") + " I", "earrings2" => " · " + UiText.T("Ohrring") + " II", _ => "" };
        bool done = !advice.Open && advice.Reached == advice.Planned;
        Star(g, left + 5, rate - 27, advice.Planned > 0 ? Pale : Muted);
        if (advice.Planned == 0)
        {
            Text(g, UiText.T("Keine Soulbind-Ziele für dieses Teil"), 18, Muted, left + 15, right, rate - 27);
            return surface;
        }
        Text(g, $"{advice.Reached}/{advice.Planned}", 20, Color.White, left, right, rate - 27, far: true);
        Text(g, UiText.T("Soulbind-Ziele") + slot, 20, Pale, left + 15, right - 46, rate - 27);
        Bar(g, left, right, rate, 13.6f, advice.Reached / (float)advice.Planned, done ? Gold : Teal);
        if (!done) Text(g, UiText.T("Chance pro Versuch"), 14, Muted, left, right, rate + 21, far: true);

        for (int i = 0; i < advice.Steps.Length; i++)
        {
            var step = advice.Steps[i];
            if (step.State == SoulBindingState.Free) continue;
            float y = (SoulBindingReader.FirstRow + i * SoulBindingReader.RowStep) * 40;
            bool kept = step.State == SoulBindingState.Kept, later = step.State == SoulBindingState.Later;
            // A planned binding without a row in the game has nothing on the left to mark.
            if (!kept && i < advice.Rows) Strip(g, y, SoulBindingReader.Left * 40, (SoulBindingReader.Right + .4f) * 40, Color.FromArgb(64, 214, 120, 24));
            if (step.Philosopher)
            {
                Strip(g, y, left, right + 20, Color.FromArgb(150, 72, 16, 122));
                Text(g, "Philosopher", 12, Violet, left, right, y - 20);
            }
            else if (later) Text(g, UiText.F("Slot {0}", step.Slot), 12, ReplaceColor, left, right, y - 20);
            float x = left;
            if (step.Skill > 0 && Icon(step.Skill) is { } icon)
            {
                using (icon) g.DrawImage(icon, x, y - 12, 24, 24);
                using var rim = new Pen(Color.FromArgb(150, 220, 193, 139), 1);
                g.DrawRectangle(rim, x, y - 12, 24, 24);
                x += 30;
            }
            if (kept)
            {
                Tick(g, right - 12, y);
                Text(g, step.Name, 19, Color.FromArgb(215, step.Skill > 0 ? Cyan : Color.White), x, right - 24, y);
                Bar(g, left, right, y + 24.6f, 5.4f, 1, Gold);
                continue;
            }
            if (later)
            {
                Text(g, UiText.T("mit Ziel-Gear"), 14, Muted, left, right, y, far: true);
                Text(g, step.Name, 19, Color.FromArgb(200, step.Skill > 0 ? Cyan : Color.White), x, right - 116, y);
                Bar(g, left, right, y + 24.6f, 5.4f, 0, ReplaceColor);
                continue;
            }
            // The arrow leads from the current binding to the planned one.
            Arrow(g, left - 16, y);
            Text(g, Percent(step.Chance), 19, Pale, left, right, y, far: true);
            Text(g, step.Name, 19, step.Skill > 0 ? Cyan : Color.White, x, right - 74, y);
            Bar(g, left, right, y + 24.6f, 5.4f, (float)(step.Chance ?? 0) / 100, ReplaceColor);
        }
        return surface;
    }

    // The frame of the shown item in the game, once more for the target: same height, on a ground in the colour of its grade.
    private static void Target(Graphics g, SoulBindingTarget target)
    {
        var (name, bright, dark) = target.Item.Grade switch
        {
            "Heroic" => (Color.FromArgb(255, 150, 74), Color.FromArgb(236, 112, 38), Color.FromArgb(96, 32, 12)),
            "Unique" => (Color.FromArgb(255, 210, 63), Color.FromArgb(214, 158, 28), Color.FromArgb(74, 50, 6)),
            "Legend" => (Color.FromArgb(107, 177, 245), Color.FromArgb(52, 124, 200), Color.FromArgb(14, 36, 74)),
            "Rare" => (Color.FromArgb(95, 220, 130), Color.FromArgb(46, 150, 84), Color.FromArgb(12, 50, 28)),
            "Special" => (Color.FromArgb(103, 232, 249), Color.FromArgb(40, 150, 170), Color.FromArgb(10, 46, 56)),
            _ => (Color.FromArgb(213, 219, 228), Color.FromArgb(112, 122, 138), Color.FromArgb(38, 43, 52))
        };
        const float cx = (Start + Width / 2) * 40, cy = 8.48f * 40, r = 2.52f * 40;
        Fade(g, cx - 250, 3.6f * 40, cx + 260, 14.1f * 40);
        // Double arrow from the shown item to the target.
        for (int i = 0; i < 3; i++)
        {
            using var pen = new Pen(Color.FromArgb(90 + i * 80, 120, 214, 244), 4) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            float ax = 13.55f * 40 + i * 17;
            g.DrawLines(pen, new PointF[] { new(ax, cy - 13), new(ax + 12, cy), new(ax, cy + 13) });
        }
        // The blue light around the frame.
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(cx - r - 48, cy - r - 48, 2 * r + 96, 2 * r + 96);
            using var glow = new PathGradientBrush(path) { CenterPoint = new PointF(cx, cy) };
            glow.InterpolationColors = new ColorBlend { Colors = [Color.Transparent, Color.FromArgb(150, 24, 128, 190), Color.FromArgb(150, 24, 128, 190)], Positions = [0, .3f, 1] };
            g.FillPath(glow, path);
        }
        using (var thin = new Pen(Color.FromArgb(150, 84, 196, 236), 1.4f)) { g.DrawEllipse(thin, cx - r - 19, cy - r - 19, 2 * r + 38, 2 * r + 38); }
        using (var dashes = new Pen(Color.FromArgb(120, 84, 196, 236), 4) { DashPattern = [.5f, 3.2f] }) g.DrawEllipse(dashes, cx - r - 25, cy - r - 25, 2 * r + 50, 2 * r + 50);
        // Gold frame.
        using (var gold = new LinearGradientBrush(new RectangleF(cx - r - 12, cy - r - 12, 2 * r + 24, 2 * r + 24), Color.FromArgb(243, 226, 176), Color.FromArgb(120, 92, 48), 60f))
            g.FillEllipse(gold, cx - r - 11, cy - r - 11, 2 * r + 22, 2 * r + 22);
        using (var line = new Pen(Color.FromArgb(150, 52, 36, 16), 1.6f)) { g.DrawEllipse(line, cx - r - 11, cy - r - 11, 2 * r + 22, 2 * r + 22); g.DrawEllipse(line, cx - r - 4, cy - r - 4, 2 * r + 8, 2 * r + 8); }
        // Ground in the colour of the grade, brighter at the bottom like in the game.
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(cx - r, cy - r, 2 * r, 2 * r);
            using var ground = new PathGradientBrush(path) { CenterPoint = new PointF(cx + r * .15f, cy + r * .55f), CenterColor = bright, SurroundColors = [dark] };
            using var back = new SolidBrush(dark);
            g.FillPath(back, path); g.FillPath(ground, path);
            var state = g.Save(); g.SetClip(path);
            var random = new Random(7);
            for (int i = 0; i < 34; i++)
            {
                float size = 1 + (float)random.NextDouble() * 2.6f;
                using var spark = new SolidBrush(Color.FromArgb(random.Next(70, 190), (255 + name.R) / 2, (255 + name.G) / 2, (255 + name.B) / 2));
                g.FillEllipse(spark, cx - r + (float)random.NextDouble() * 2 * r, cy - r * .1f + (float)random.NextDouble() * 1.1f * r, size, size);
            }
            if (OverlayAsset.Load(Path.Combine(AppContext.BaseDirectory, "wwwroot"), target.Item.Image) is { } item)
                using (item) g.DrawImage(item, cx - r * .93f, cy - r * .93f, 1.86f * r, 1.86f * r);
            g.Restore(state);
        }
        Middle(g, $"{target.Level} {target.Item.Name}", 27, name, cx, 4.65f * 40);
        Middle(g, UiText.T("Ziel-Gear"), 22, Color.White, cx, 13.4f * 40);
    }

    private static void Middle(Graphics g, string text, float size, Color color, float x, float y)
    {
        using var format = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces };
        using var font = new Font(TimerStripTypeface.Family, size * .94f, TimerStripTypeface.Style, GraphicsUnit.Pixel);
        // Long names get smaller instead of leaving the picture.
        float width = Math.Min((Width + 3) * 40, g.MeasureString(text, font, 1000, format).Width);
        Text(g, text, size, color, x - width / 2 - 1, x + width / 2 + 1, y);
    }

    internal static string Percent(decimal? chance) => chance is { } value ? value.ToString("0.00", UiText.Language == "de"
        ? System.Globalization.CultureInfo.GetCultureInfo("de-DE") : System.Globalization.CultureInfo.InvariantCulture) + "%" : "—";

    private static Bitmap? Icon(int id) => DaevanionCatalog.Default.GetSkill(id) is { } skill &&
        DaevanionCatalog.Default.GetAsset(skill.ImageAssetId) is { } asset
            ? OverlayAsset.Load(Path.Combine(AppContext.BaseDirectory, "wwwroot"), asset.Path) : null;

    private static void Fade(Graphics g, float left, float top, float right, float bottom)
    {
        // Soft on all sides: horizontal gradients in thin lines with a vertical falloff.
        const float edge = 34;
        for (float y = top; y < bottom; y += 2)
        {
            float strength = Math.Min(1, Math.Min(y - top + 2, bottom - y) / edge);
            var dark = Color.FromArgb((int)(165 * strength), 3, 6, 11);
            using var brush = new LinearGradientBrush(new PointF(left - 1, 0), new PointF(right + 1, 0), dark, dark)
            {
                InterpolationColors = new ColorBlend
                { Colors = [Color.Transparent, dark, dark, Color.Transparent], Positions = [0, .1f, .72f, 1] }
            };
            g.FillRectangle(brush, left, y, right - left, 2);
        }
    }

    // The game marks its additional binding, the Philosopher slot, with such a strip in violet.
    private static void Strip(Graphics g, float y, float left, float right, Color tone)
    {
        left -= 41;
        using var brush = new LinearGradientBrush(new PointF(left - 1, 0), new PointF(right + 1, 0), tone, tone)
        {
            InterpolationColors = new ColorBlend
            { Colors = [Color.Transparent, tone, Color.Transparent], Positions = [0, .3f, 1] }
        };
        g.FillRectangle(brush, left, y - 30, right - left, 65);
    }

    private static void Bar(Graphics g, float left, float right, float y, float height, float share, Color color)
    {
        using var track = new SolidBrush(Color.FromArgb(120, 38, 46, 54));
        g.FillRectangle(track, left, y - height / 2, right - left, height);
        share = Math.Clamp(share, 0, 1);
        if (share <= 0) return;
        float end = left + Math.Max(4, share * (right - left));
        using var fill = new SolidBrush(color);
        g.FillRectangle(fill, left, y - height / 2, end - left, height);
        if (share >= 1 || height > 8) return;
        // A small light at the end of an unfinished bar.
        using var glow = new SolidBrush(Color.FromArgb(90, Color.White));
        g.FillEllipse(glow, end - 5, y - 5, 10, 10);
        g.FillEllipse(Brushes.White, end - 2.4f, y - 2.4f, 4.8f, 4.8f);
    }

    private static void Star(Graphics g, float x, float y, Color color)
    {
        using var brush = new SolidBrush(color);
        g.FillPolygon(brush, Enumerable.Range(0, 8).Select(i =>
        {
            float radius = i % 2 == 0 ? 8 : 2.2f;
            return new PointF(x + radius * MathF.Sin(i * MathF.PI / 4), y - radius * MathF.Cos(i * MathF.PI / 4));
        }).ToArray());
    }

    private static void Arrow(Graphics g, float x, float y)
    {
        using var pen = new Pen(ReplaceColor, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, new PointF[] { new(x - 7, y - 6), new(x - 1, y), new(x - 7, y + 6) });
        g.DrawLines(pen, new PointF[] { new(x, y - 6), new(x + 6, y), new(x, y + 6) });
    }

    private static void Tick(Graphics g, float x, float y)
    {
        using var pen = new Pen(Gold, 2.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, new PointF[] { new(x - 6, y), new(x - 1.5f, y + 5), new(x + 8, y - 6) });
    }

    private static void Text(Graphics g, string text, float size, Color color, float left, float right, float y, bool far = false)
    {
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip,
            Alignment = far ? StringAlignment.Far : StringAlignment.Near
        };
        // The bundled face is closest to the one the game uses here.
        using var probe = new Font(TimerStripTypeface.Family, size * .94f, TimerStripTypeface.Style, GraphicsUnit.Pixel);
        // Long names get smaller instead of running into the chance.
        float width = g.MeasureString(text, probe, 1000, format).Width;
        using var font = new Font(TimerStripTypeface.Family, Math.Max(10, probe.Size * Math.Min(1, (right - left) / width)), TimerStripTypeface.Style, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var shadow = new SolidBrush(Color.FromArgb(190, 0, 0, 0));
        g.DrawString(text, font, shadow, new RectangleF(left + 1, y - 19, right - left, 40), format);
        g.DrawString(text, font, brush, new RectangleF(left, y - 20, right - left, 40), format);
    }
}
