using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>Everything a picture of the buttons depends on.</summary>
public sealed record MinimapButtonsPicture(MinimapButtonsLayout Layout, MinimapButtonsState State, IReadOnlyList<MinimapRoute>? Routes,
    int Scroll, MinimapButtonsHit Hover, MinimapButtonsHit Pressed, string Language)
{
    internal bool Same(MinimapButtonsPicture? other) => other is not null && this with { Routes = null } == other with { Routes = null }
        && (Routes is null ? other.Routes is null : other.Routes is not null && Routes.SequenceEqual(other.Routes));
}

/// <summary>Draws the minimap buttons in the style of the game's own ones (design approved by the user on 2027-01-01).</summary>
public sealed class MinimapButtonsRenderer : IDisposable
{
    internal const string BossIcon = "icons/gamingtools/ui/resource/texture/icon/ut_marker_monster_boss.png";
    private static readonly Color Dark = Color.FromArgb(0x14, 0x10, 0x0C), Off = Color.FromArgb(0xA9, 0xA5, 0x9C),
        On = Color.FromArgb(0xF6, 0xEE, 0xDD), Search = Color.FromArgb(0xF6, 0xDF, 0xAE),
        Blue = Color.FromArgb(0x67, 0xD4, 0xEA), Amber = Color.FromArgb(0xF0, 0xC8, 0x70);
    private readonly Bitmap? _boss;

    public MinimapButtonsRenderer(string? mapDataDirectory) => _boss = LoadBoss(mapDataDirectory);

    private enum Look { Off, Search, On }

    public Bitmap Render(MinimapButtonsPicture picture)
    {
        var (layout, state) = (picture.Layout, picture.State);
        var image = new Bitmap(layout.Bounds.Width, layout.Bounds.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            Button(graphics, layout.Tracking, MinimapButtonsPart.Tracking, state.Tracking switch
            { MinimapTrackingState.Found => Look.On, MinimapTrackingState.Searching => Look.Search, _ => Look.Off }, picture);
            Button(graphics, layout.BossRush, MinimapButtonsPart.BossRush, state.BossRush ? Look.On : Look.Off, picture);
            Button(graphics, layout.Routes, MinimapButtonsPart.Routes, state.RouteRunning ? Look.On : Look.Off, picture);
            if (picture.Routes is { } routes) Menu(graphics, layout, routes, picture);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    private void Button(Graphics graphics, Rectangle bounds, MinimapButtonsPart part, Look look, MinimapButtonsPicture picture)
    {
        var hover = picture.Hover.Part == part;
        var pressed = hover && picture.Pressed.Part == part;
        var saved = graphics.Save();
        graphics.SetClip(bounds);
        graphics.TranslateTransform(bounds.X, bounds.Y);
        graphics.ScaleTransform(bounds.Width / 32f, bounds.Height / 32f);
        using (var fill = new SolidBrush(pressed ? Color.FromArgb(225, 14, 20, 27) : hover ? Color.FromArgb(209, 38, 50, 64) : Color.FromArgb(158, 24, 31, 40)))
            graphics.FillRectangle(fill, 0, 0, 32, 32);
        if (look != Look.Off) Glow(graphics, look == Look.On ? Color.FromArgb(140, 0x4C, 0xC9, 0xE6) : Color.FromArgb(115, 0xEE, 0xB5, 0x4A));
        using (var frame = new Pen(Color.FromArgb(71, 150, 165, 180))) graphics.DrawRectangle(frame, .5f, .5f, 31, 31);
        // Shape and outline fade together, so they are drawn apart from the background.
        using (var glyph = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb))
        {
            using (var drawing = Graphics.FromImage(glyph))
            {
                drawing.SmoothingMode = SmoothingMode.AntiAlias;
                drawing.InterpolationMode = InterpolationMode.HighQualityBicubic;
                drawing.PixelOffsetMode = PixelOffsetMode.HighQuality;
                drawing.ScaleTransform(bounds.Width / 32f, bounds.Height / 32f);
                if (part == MinimapButtonsPart.Tracking) Crosshair(drawing, look);
                else if (part == MinimapButtonsPart.BossRush) Boss(drawing, look);
                else Pickaxe(drawing, look);
            }
            using var fade = new ImageAttributes();
            fade.SetColorMatrix(new ColorMatrix { Matrix33 = look == Look.Off ? hover ? .85f : .62f : 1 });
            graphics.ResetTransform();
            graphics.DrawImage(glyph, bounds, 0, 0, bounds.Width, bounds.Height, GraphicsUnit.Pixel, fade);
        }
        graphics.Restore(saved);
        if (look == Look.Off) return;
        using var edge = new SolidBrush(look == Look.On ? Blue : Amber);
        var line = Math.Max(1, (int)Math.Round(bounds.Height / 16.0));
        graphics.FillRectangle(edge, bounds.X, bounds.Bottom - line, bounds.Width, line);
    }

    private static void Glow(Graphics graphics, Color color)
    {
        using var circle = new GraphicsPath();
        circle.AddEllipse(16 - 27.2f, 32 - 27.2f, 54.4f, 54.4f);
        using var brush = new PathGradientBrush(circle) { CenterPoint = new(16, 32), CenterColor = color, SurroundColors = [Color.FromArgb(0, color)] };
        graphics.FillPath(brush, circle);
    }

    private static void Crosshair(Graphics graphics, Look look)
    {
        var ink = look switch { Look.On => On, Look.Search => Search, _ => Off };
        foreach (var (color, width) in new[] { (Dark, 4.2f), (ink, 2.1f) })
        {
            using var pen = new Pen(color, width);
            graphics.DrawLine(pen, 16, 5.2f, 16, 11.6f); graphics.DrawLine(pen, 16, 20.4f, 16, 26.8f);
            graphics.DrawLine(pen, 5.2f, 16, 11.6f, 16); graphics.DrawLine(pen, 20.4f, 16, 26.8f, 16);
            if (look == Look.Search) { pen.DashPattern = [9 / width, 4.2f / width]; pen.DashOffset = 2 / width; }
            graphics.DrawEllipse(pen, 9.6f, 9.6f, 12.8f, 12.8f);
        }
        using var dot = new SolidBrush(ink); using var rim = new Pen(Dark, .8f);
        graphics.FillEllipse(dot, 14.3f, 14.3f, 3.4f, 3.4f); graphics.DrawEllipse(rim, 14.3f, 14.3f, 3.4f, 3.4f);
    }

    private void Boss(Graphics graphics, Look look)
    {
        if (_boss is not { } boss) return;
        var factor = Math.Min(24f / boss.Width, 22f / boss.Height);
        var (width, height) = (boss.Width * factor, boss.Height * factor);
        using var tint = new ImageAttributes();
        tint.SetColorMatrix(look == Look.Off ? new ColorMatrix { Matrix00 = .68f, Matrix11 = .66f, Matrix22 = .63f }
            : new ColorMatrix { Matrix00 = .98f, Matrix11 = .95f, Matrix22 = .87f });
        PointF[] corners = [new(16 - width / 2, 15.5f - height / 2), new(16 + width / 2, 15.5f - height / 2), new(16 - width / 2, 15.5f + height / 2)];
        graphics.DrawImage(boss, corners, new RectangleF(0, 0, boss.Width, boss.Height), GraphicsUnit.Pixel, tint);
    }

    private static void Pickaxe(Graphics graphics, Look look)
    {
        graphics.TranslateTransform(16, 16); graphics.RotateTransform(38); graphics.ScaleTransform(.92f, .92f); graphics.TranslateTransform(-16, -15.6f);
        using var head = new GraphicsPath();
        Curve(head, new(4.6f, 13.6f), new(9, 5.6f), new(16, 5.6f)); Curve(head, new(16, 5.6f), new(23, 5.6f), new(27.4f, 13.6f));
        Curve(head, new(27.4f, 13.6f), new(21.6f, 10.1f), new(16, 10.1f)); Curve(head, new(16, 10.1f), new(10.4f, 10.1f), new(4.6f, 13.6f));
        head.CloseFigure();
        using var handle = new GraphicsPath();
        handle.AddLine(14.5f, 9.4f, 17.5f, 9.4f); handle.AddLine(17.5f, 9.4f, 17.5f, 27.2f);
        Curve(handle, new(17.5f, 27.2f), new(16, 28.3f), new(14.5f, 27.2f)); handle.CloseFigure();
        using (var outline = new Pen(Dark, 2.4f) { LineJoin = LineJoin.Round })
        using (var dark = new SolidBrush(Dark))
            foreach (var shape in new[] { handle, head }) { graphics.FillPath(dark, shape); graphics.DrawPath(outline, shape); }
        using var wood = new SolidBrush(look == Look.Off ? Color.FromArgb(0x8F, 0x8A, 0x80) : Color.FromArgb(0xCD, 0xB9, 0x94));
        graphics.FillPath(wood, handle);
        using Brush metal = look == Look.Off ? new SolidBrush(Off)
            : new LinearGradientBrush(new PointF(4, 5), new PointF(28, 14), Color.FromArgb(0xFF, 0xFA, 0xF0), Color.FromArgb(0xD9, 0xC8, 0xA6));
        graphics.FillPath(metal, head);
    }

    // GDI+ only knows cubic curves.
    private static void Curve(GraphicsPath path, PointF from, PointF control, PointF to) => path.AddBezier(from,
        new(from.X + (control.X - from.X) * 2 / 3, from.Y + (control.Y - from.Y) * 2 / 3),
        new(to.X + (control.X - to.X) * 2 / 3, to.Y + (control.Y - to.Y) * 2 / 3), to);

    private static void Menu(Graphics graphics, MinimapButtonsLayout layout, IReadOnlyList<MinimapRoute> routes, MinimapButtonsPicture picture)
    {
        var german = picture.Language == "de";
        var saved = graphics.Save();
        graphics.TranslateTransform(layout.Menu.X, layout.Menu.Y);
        graphics.ScaleTransform(layout.Scale, layout.Scale);
        var (width, height) = (layout.Menu.Width / layout.Scale, layout.Menu.Height / layout.Scale);
        using (var fill = new SolidBrush(Color.FromArgb(237, 16, 21, 28))) graphics.FillRectangle(fill, 0, 0, width, height);
        using (var border = new Pen(Color.FromArgb(97, 150, 165, 180))) graphics.DrawRectangle(border, .5f, .5f, width - 1, height - 1);
        using (var line = new Pen(Color.FromArgb(71, 150, 165, 180)))
            graphics.DrawLine(line, 1, MinimapButtonsLayout.HeaderHeight - .5f, width - 1, MinimapButtonsLayout.HeaderHeight - .5f);
        using var bold = new Font("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);
        using var semibold = new Font("Segoe UI Semibold", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        using var regular = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        using var left = new StringFormat(StringFormat.GenericTypographic)
        { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var right = new StringFormat(left) { Alignment = StringAlignment.Far };
        void Text(string text, Font font, Color color, RectangleF area, StringFormat format)
        {
            using var brush = new SolidBrush(color);
            graphics.DrawString(text, font, brush, area, format);
        }
        Text(german ? "Eigene Routen" : "My Routes", bold, Color.FromArgb(0xF1, 0xE7, 0xD2), new(12, 0, width - 24, MinimapButtonsLayout.HeaderHeight), left);
        var scrolls = layout.MaximumScroll(routes.Count) > 0;
        var rowWidth = scrolls ? width - 8 : width - 2;
        if (routes.Count == 0)
            Text(german ? "Noch keine Route gespeichert" : "No saved route yet", regular, Color.FromArgb(0x98, 0xA2, 0xAB),
                new(12, MinimapButtonsLayout.HeaderHeight + 2, width - 20, MinimapButtonsLayout.RowHeight), left);
        for (var line = 0; line < layout.VisibleRows && picture.Scroll + line < routes.Count; line++)
        {
            var (index, top) = (picture.Scroll + line, MinimapButtonsLayout.HeaderHeight + 2 + line * MinimapButtonsLayout.RowHeight);
            var route = routes[index];
            var (middle, hover) = (top + MinimapButtonsLayout.RowHeight / 2f, picture.Hover == new MinimapButtonsHit(MinimapButtonsPart.Row, index));
            if (route.Running)
            {
                using var active = new SolidBrush(Color.FromArgb(hover ? 82 : 51, 76, 201, 230)); using var bar = new SolidBrush(Blue);
                graphics.FillRectangle(active, 1, top, rowWidth, MinimapButtonsLayout.RowHeight);
                graphics.FillRectangle(bar, 1, top, 3, MinimapButtonsLayout.RowHeight);
            }
            else if (hover)
            {
                using var under = new SolidBrush(Color.FromArgb(41, 150, 175, 200));
                graphics.FillRectangle(under, 1, top, rowWidth, MinimapButtonsLayout.RowHeight);
            }
            using (var dot = new SolidBrush(ColorTranslator.FromHtml(route.Color))) graphics.FillEllipse(dot, 12.5f, middle - 4.5f, 9, 9);
            Text(route.Name, semibold, route.Running || hover ? Color.White : Color.FromArgb(0xDC, 0xD6, 0xCA),
                new(30, top, width - 30 - 44, MinimapButtonsLayout.RowHeight), left);
            if (hover) Action(graphics, width - 23, middle, route.Running);
            else if (route is { Running: true, Repeat: true }) Repeat(graphics, width - 24, middle);
            else Text(route.Stops.ToString(System.Globalization.CultureInfo.InvariantCulture), regular, Color.FromArgb(0x98, 0xA2, 0xAB),
                new(width - 56, top, 40, MinimapButtonsLayout.RowHeight), right);
        }
        if (scrolls)
        {
            var track = layout.VisibleRows * MinimapButtonsLayout.RowHeight - 2f;
            var thumb = Math.Max(16, track * layout.VisibleRows / routes.Count);
            var offset = (track - thumb) * picture.Scroll / layout.MaximumScroll(routes.Count);
            using var grip = new SolidBrush(Color.FromArgb(picture.Hover.Part == MinimapButtonsPart.Scrollbar ? 190 : 102, 200, 210, 220));
            graphics.FillRectangle(grip, width - 5, MinimapButtonsLayout.HeaderHeight + 3 + offset, 2.5f, thumb);
        }
        graphics.Restore(saved);
    }

    // What a click on this row does: start or end.
    private static void Action(Graphics graphics, float x, float y, bool running)
    {
        using var ink = new SolidBrush(On);
        if (running) graphics.FillRectangle(ink, x - 4.5f, y - 4.5f, 9, 9);
        else graphics.FillPolygon(ink, new PointF[] { new(x - 5, y - 6), new(x + 5, y), new(x - 5, y + 6) });
    }

    private static void Repeat(Graphics graphics, float x, float y)
    {
        using var pen = new Pen(Color.FromArgb(0x8F, 0xE3, 0xF5), 1.9f);
        graphics.DrawArc(pen, x - 5.4f, y - 5.4f, 10.8f, 10.8f, 193, 130);
        graphics.DrawArc(pen, x - 5.4f, y - 5.4f, 10.8f, 10.8f, 13, 130);
        graphics.DrawLines(pen, new PointF[] { new(x + 5.6f, y - 6.4f), new(x + 5.6f, y - 2.2f), new(x + 1.4f, y - 2.2f) });
        graphics.DrawLines(pen, new PointF[] { new(x - 5.6f, y + 6.4f), new(x - 5.6f, y + 2.2f), new(x - 1.4f, y + 2.2f) });
    }

    /// <summary>The game's own boss symbol from the map package, otherwise Soulcrest's boss timer symbol.</summary>
    private static Bitmap? LoadBoss(string? mapDataDirectory)
    {
        foreach (var path in new[] { TimerOverlayIcons.LocalPath(TimerOverlayIcons.MapPrefix + BossIcon, mapDataDirectory), TimerOverlayIcons.LocalPath("boss", null) })
        {
            if (path is null || !File.Exists(path)) continue;
            try
            {
                using var stream = File.OpenRead(path);
                using var source = new Bitmap(stream);
                return source.Clone(Visible(source), PixelFormat.Format32bppArgb);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or ExternalException or OutOfMemoryException) { }
        }
        return null;
    }

    private static Rectangle Visible(Bitmap image)
    {
        var (left, top, right, bottom) = (image.Width, image.Height, 0, 0);
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
                if (image.GetPixel(x, y).A > 8)
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), Math.Max(bottom, y + 1));
        return right > left ? Rectangle.FromLTRB(left, top, right, bottom) : new(0, 0, image.Width, image.Height);
    }

    public void Dispose() => _boss?.Dispose();
}
