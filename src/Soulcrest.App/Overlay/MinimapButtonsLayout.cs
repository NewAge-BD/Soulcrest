using System.Drawing;

namespace Soulcrest.App.Overlay;

public enum MinimapButtonsPart { None, Tracking, BossRush, Routes, Progression, Menu, Row, Scrollbar, Choice, Switch }

/// <summary>What lies under the mouse; <paramref name="Row"/> counts in the whole route list or in <see cref="Services.ProgressionMode.Choices"/>.</summary>
public readonly record struct MinimapButtonsHit(MinimapButtonsPart Part, int Row = 0)
{
    public bool Clickable => Part is not (MinimapButtonsPart.None or MinimapButtonsPart.Menu);
}

/// <summary>
/// Places of the buttons and their open menu in physical pixels. Everything follows the UI size of the game: a button is as large as
/// the game's own on the minimap. Bounds are screen coordinates, the rest is relative to them. Without visible rows the menu shows
/// the progression mode (<see cref="MinimapProgressionMenu"/>).
/// </summary>
public sealed record MinimapButtonsLayout(Rectangle Bounds, float Scale, Rectangle Tracking, Rectangle BossRush, Rectangle Routes,
    Rectangle Progression, Rectangle Menu, int VisibleRows)
{
    // Measured beside the game's own buttons at UI size 0.9375 on 1440 lines.
    private const double DesignScale = .9375;
    internal const int Button = 32, Gap = 8, Margin = 8, BottomMargin = 2, MenuWidth = 226, HeaderHeight = 30, RowHeight = 30, MenuPadding = 4;
    internal const int MaximumRows = 8, Buttons = 4;

    /// <summary>Null when the minimap is too small or lies outside the game window.</summary>
    /// <param name="controlScale">Window height / 1440 × UI size.</param>
    /// <param name="rows">Number of routes while their menu is open, otherwise null.</param>
    /// <param name="progression">The menu of the progression mode is open.</param>
    public static MinimapButtonsLayout? Create(Rectangle minimap, Rectangle window, double controlScale, int? rows, bool progression = false)
    {
        if (!double.IsFinite(controlScale) || controlScale is < .3 or > 6) return null;
        var scale = controlScale / DesignScale;
        int Px(double value) => (int)Math.Round(value * scale);
        var (button, step) = (Px(Button), Px(Button + Gap));
        var strip = new Rectangle(minimap.Left + Px(Margin), minimap.Bottom - Px(BottomMargin) - button, (Buttons - 1) * step + button, button);
        if (button < 12 || minimap.Width < strip.Width + 2 * Px(Margin) || minimap.Height < 3 * button || !window.Contains(strip)) return null;
        var bounds = strip;
        var menu = Rectangle.Empty;
        var visible = 0;
        if (rows is { } count)
        {
            // An empty list still shows one line. The menu opens upwards, inside the game window.
            var bottom = strip.Top - Px(Gap);
            visible = Math.Clamp((int)((bottom - window.Top - Px(HeaderHeight + MenuPadding)) / (RowHeight * scale)), 1, Math.Clamp(count, 1, MaximumRows));
            Open(Px(MenuWidth), Px(HeaderHeight + MenuPadding + visible * RowHeight), up: true);
        }
        else if (progression)
        {
            // Nothing scrolls here: above a small minimap at the top of the window there is no room, below it there is.
            var height = Px(MinimapProgressionMenu.Height);
            Open(Px(MinimapProgressionMenu.Width), height, up: strip.Top - Px(Gap) - height >= window.Top);
        }
        void Open(int width, int height, bool up)
        {
            menu = new Rectangle(Math.Max(window.Left, Math.Min(strip.Left, window.Right - width)), up ? strip.Top - Px(Gap) - height : strip.Bottom + Px(Gap), width, height);
            bounds = Rectangle.Union(strip, menu);
            menu.Offset(-bounds.X, -bounds.Y);
        }
        Rectangle At(int index) => new(strip.X - bounds.X + index * step, strip.Y - bounds.Y, button, button);
        return new(bounds, (float)scale, At(0), At(1), At(2), At(3), menu, visible);
    }

    internal RectangleF Row(int line) => new(Menu.X, Menu.Y + (HeaderHeight + MenuPadding / 2f + line * RowHeight) * Scale, Menu.Width, RowHeight * Scale);
    internal int MaximumScroll(int count) => Math.Max(0, count - VisibleRows);

    public MinimapButtonsHit Hit(Point point, int count, int scroll)
    {
        if (Tracking.Contains(point)) return new(MinimapButtonsPart.Tracking);
        if (BossRush.Contains(point)) return new(MinimapButtonsPart.BossRush);
        if (Routes.Contains(point)) return new(MinimapButtonsPart.Routes);
        if (Progression.Contains(point)) return new(MinimapButtonsPart.Progression);
        if (!Menu.Contains(point)) return default;
        if (VisibleRows == 0)
            return MinimapProgressionMenu.Hit((point.X - Menu.X) / Scale, (point.Y - Menu.Y) / Scale);
        if (MaximumScroll(count) > 0 && point.X >= Menu.Right - 12 * Scale && point.Y >= Row(0).Top) return new(MinimapButtonsPart.Scrollbar);
        var line = (int)Math.Floor((point.Y - Row(0).Top) / (RowHeight * Scale));
        return line >= 0 && line < VisibleRows && line + scroll < count ? new(MinimapButtonsPart.Row, line + scroll) : new(MinimapButtonsPart.Menu);
    }
}
