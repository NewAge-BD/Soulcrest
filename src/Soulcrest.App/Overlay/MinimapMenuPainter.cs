using System.Drawing;
using System.Drawing.Drawing2D;

namespace Soulcrest.App.Overlay;

/// <summary>Frame, title, texts and row backgrounds shared by the menus of the minimap buttons, in design units of the menu.</summary>
internal sealed class MinimapMenuPainter : IDisposable
{
    internal static readonly Color Blue = Color.FromArgb(0x67, 0xD4, 0xEA), Amber = Color.FromArgb(0xF0, 0xC8, 0x70),
        Title = Color.FromArgb(0xF1, 0xE7, 0xD2), Ink = Color.FromArgb(0xDC, 0xD6, 0xCA), Quiet = Color.FromArgb(0x98, 0xA2, 0xAB);
    private readonly GraphicsState _saved;
    private readonly StringFormat _left = new(StringFormat.GenericTypographic)
    { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
    private readonly StringFormat _right;

    public MinimapMenuPainter(Graphics graphics, MinimapButtonsLayout layout, string title)
    {
        Graphics = graphics;
        _right = new(_left) { Alignment = StringAlignment.Far };
        _saved = graphics.Save();
        graphics.TranslateTransform(layout.Menu.X, layout.Menu.Y);
        graphics.ScaleTransform(layout.Scale, layout.Scale);
        (Width, Height) = (layout.Menu.Width / layout.Scale, layout.Menu.Height / layout.Scale);
        using (var fill = new SolidBrush(Color.FromArgb(237, 16, 21, 28))) graphics.FillRectangle(fill, 0, 0, Width, Height);
        using (var border = new Pen(Color.FromArgb(97, 150, 165, 180))) graphics.DrawRectangle(border, .5f, .5f, Width - 1, Height - 1);
        Line(MinimapButtonsLayout.HeaderHeight - .5f);
        Text(title, Bold, Title, new(12, 0, Width - 24, MinimapButtonsLayout.HeaderHeight));
    }

    public Graphics Graphics { get; }
    public float Width { get; }
    public float Height { get; }
    public Font Bold { get; } = new("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);
    public Font Semibold { get; } = new("Segoe UI Semibold", 14, FontStyle.Regular, GraphicsUnit.Pixel);
    public Font Regular { get; } = new("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);

    public void Text(string text, Font font, Color color, RectangleF area, bool right = false)
    {
        using var brush = new SolidBrush(color);
        Graphics.DrawString(text, font, brush, area, right ? _right : _left);
    }

    public float Measure(string text, Font font) => Graphics.MeasureString(text, font, PointF.Empty, _left).Width;

    public void Line(float y)
    {
        using var line = new Pen(Color.FromArgb(71, 150, 165, 180));
        Graphics.DrawLine(line, 1, y, Width - 1, y);
    }

    /// <summary>Lit like the button of a running function, or only under the mouse.</summary>
    public void Back(RectangleF area, bool lit, bool hover)
    {
        if (!lit && !hover) return;
        using (var back = new SolidBrush(lit ? Color.FromArgb(hover ? 82 : 51, 76, 201, 230) : Color.FromArgb(41, 150, 175, 200)))
            Graphics.FillRectangle(back, area);
        if (!lit) return;
        using var bar = new SolidBrush(Blue);
        Graphics.FillRectangle(bar, area.X, area.Y, 3, area.Height);
    }

    /// <summary>What a click does: a triangle starts, a square ends.</summary>
    public void Action(float x, float y, bool running, Color color)
    {
        using var ink = new SolidBrush(color);
        if (running) Graphics.FillRectangle(ink, x - 4.5f, y - 4.5f, 9, 9);
        else Graphics.FillPolygon(ink, new PointF[] { new(x - 5, y - 6), new(x + 5, y), new(x - 5, y + 6) });
    }

    public void Dispose()
    {
        Graphics.Restore(_saved);
        Bold.Dispose(); Semibold.Dispose(); Regular.Dispose();
        _left.Dispose(); _right.Dispose();
    }
}
