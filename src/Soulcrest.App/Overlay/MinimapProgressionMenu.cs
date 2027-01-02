using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>
/// The menu of the crest: the settings of the progression mode with the choices, order and texts of the Map tab, and below them the
/// button that starts or stops the mode (user decision 2027-01-01). Places are design units inside the menu. They never move, so the
/// choice under the mouse stays there while others switch on or off.
/// </summary>
internal static class MinimapProgressionMenu
{
    internal const int Width = 352, Height = 296;
    private const int Side = 8, Chip = 26, GenusLabel = 60, GoalLabel = 106, Label = 18, GoalRow = 24, DensityLine = 223;
    private static readonly float[] TargetWidths = [76, 140, 120], GenusWidths = [82, 90, 88, 76];
    private static readonly RectangleF[] Places = Arrange();

    internal static RectangleF Place(int choice) => Places[choice];
    internal static RectangleF Switch { get; } = new(Side, 257, Width - 2 * Side, 31);

    internal static MinimapButtonsHit Hit(float x, float y)
    {
        if (Switch.Contains(x, y)) return new(MinimapButtonsPart.Switch);
        for (var i = 0; i < Places.Length; i++) if (Places[i].Contains(x, y)) return new(MinimapButtonsPart.Choice, i);
        return new(MinimapButtonsPart.Menu);
    }

    private static RectangleF[] Arrange()
    {
        var places = new RectangleF[ProgressionMode.Choices.Count];
        var (target, genus, goal) = (0, 0, 0);
        var left = (float)Side;
        for (var i = 0; i < places.Length; i++)
            switch (ProgressionMode.Choices[i].Group)
            {
                case ProgressionGroup.Target:
                    places[i] = new(left, MinimapButtonsLayout.HeaderHeight + 2, TargetWidths[target], Chip);
                    left += TargetWidths[target++];
                    break;
                case ProgressionGroup.Genus:
                    if (genus == 0) left = Side;
                    places[i] = new(left, GenusLabel + Label, GenusWidths[genus], Chip);
                    left += GenusWidths[genus++];
                    break;
                case ProgressionGroup.Goal: places[i] = new(1, GoalLabel + Label + goal++ * GoalRow, Width - 2, GoalRow); break;
                default: places[i] = new(1, DensityLine + 3, Width - 2, Chip); break;
            }
        return places;
    }

    internal static void Draw(Graphics graphics, MinimapButtonsPicture picture, ProgressionOptions options, Func<string, Bitmap?> genusIcon)
    {
        string T(string text) => UiText.T(text, picture.Language);
        using var menu = new MinimapMenuPainter(graphics, picture.Layout, T("Progressionsmodus"));
        if (options.Count(ProgressionGroup.Target) == 0)
            menu.Text(T("Mindestens ein Ziel wählen."), menu.Regular, MinimapMenuPainter.Amber, new(140, 0, menu.Width - 152, MinimapButtonsLayout.HeaderHeight), right: true);
        var pets = options.Available(ProgressionMode.IndexOf(ProgressionGroup.Genus, "cogni"));
        var paused = pets && options.Count(ProgressionGroup.Genus) == 0;
        menu.Text(T(paused ? "Keine Pet-Gattung ausgewählt – Pet-Ziele pausieren." : "Pet-Gattungen"), menu.Regular,
            paused ? MinimapMenuPainter.Amber : Faded(MinimapMenuPainter.Quiet, pets), new(12, GenusLabel, menu.Width - 20, Label));
        menu.Text(T("Ziel je Pet"), menu.Regular, Faded(MinimapMenuPainter.Quiet, pets), new(12, GoalLabel, menu.Width - 24, Label));
        menu.Line(DensityLine);
        for (var i = 0; i < Places.Length; i++)
        {
            var (choice, place, chosen, available) = (ProgressionMode.Choices[i], Places[i], options.Has(i), options.Available(i));
            var hover = available && picture.Hover == new MinimapButtonsHit(MinimapButtonsPart.Choice, i);
            var row = choice.Group is ProgressionGroup.Goal or ProgressionGroup.Density;
            menu.Back(place, lit: false, hover);
            var middle = place.Y + place.Height / 2;
            Mark(graphics, place.X + (row ? 11 : 4), middle, chosen, available, round: choice.Group == ProgressionGroup.Goal);
            var text = place.X + (row ? 31 : 22);
            if (choice.Group == ProgressionGroup.Genus && genusIcon(choice.Id) is { } icon)
            {
                Icon(graphics, icon, new(text - 1, middle - 8.5f, 17, 17), !available ? .3f : chosen ? 1 : .55f);
                text += 19;
            }
            menu.Text(T(choice.Label), menu.Semibold, Faded(hover || chosen ? Color.White : MinimapMenuPainter.Ink, available), new(text, place.Y, place.Right - text, place.Height));
        }
        SwitchButton(menu, options.Enabled, T(options.Enabled ? "Stopp" : "Starten"),
            hover: picture.Hover.Part == MinimapButtonsPart.Switch, pressed: picture.Pressed.Part == MinimapButtonsPart.Switch);
    }

    // Filled while it invites to start; once the mode runs, lit like the button on the minimap.
    private static void SwitchButton(MinimapMenuPainter menu, bool running, string label, bool hover, bool pressed)
    {
        pressed &= hover;
        var color = running ? Color.FromArgb(pressed ? 30 : hover ? 92 : 56, 76, 201, 230)
            : pressed ? Color.FromArgb(0x4B, 0xAE, 0xC4) : hover ? Color.FromArgb(0x8F, 0xE3, 0xF5) : MinimapMenuPainter.Blue;
        using (var fill = new SolidBrush(color)) menu.Graphics.FillRectangle(fill, Switch);
        using (var edge = new Pen(MinimapMenuPainter.Blue)) menu.Graphics.DrawRectangle(edge, Switch.X + .5f, Switch.Y + .5f, Switch.Width - 1, Switch.Height - 1);
        var ink = running ? Color.White : Color.FromArgb(0x10, 0x15, 0x1C);
        var width = menu.Measure(label, menu.Bold);
        var left = Switch.X + (Switch.Width - width - 18) / 2;
        menu.Action(left + 5, Switch.Y + Switch.Height / 2, running, ink);
        menu.Text(label, menu.Bold, ink, new(left + 18, Switch.Y, width + 4, Switch.Height));
    }

    private static Color Faded(Color color, bool available) => available ? color : Color.FromArgb(90, color);

    // A tick for any number of choices, a dot for one of several.
    private static void Mark(Graphics graphics, float x, float y, bool chosen, bool available, bool round)
    {
        var box = new RectangleF(x, y - 6.5f, 13, 13);
        using var shape = new GraphicsPath();
        if (round) shape.AddEllipse(box); else shape.AddRectangle(box);
        using var fill = new SolidBrush(Faded(chosen && !round ? MinimapMenuPainter.Blue : Color.FromArgb(24, 31, 40), available));
        using var edge = new Pen(Faded(chosen ? MinimapMenuPainter.Blue : Color.FromArgb(150, 165, 180), available), 1.3f);
        graphics.FillPath(fill, shape); graphics.DrawPath(edge, shape);
        if (!chosen) return;
        if (round)
        {
            using var dot = new SolidBrush(Faded(MinimapMenuPainter.Blue, available));
            graphics.FillEllipse(dot, x + 3.5f, y - 3, 6, 6);
            return;
        }
        using var tick = new Pen(Faded(Color.FromArgb(0x10, 0x15, 0x1C), available), 2.1f) { LineJoin = LineJoin.Round };
        graphics.DrawLines(tick, new PointF[] { new(x + 3, y + .2f), new(x + 5.7f, y + 3), new(x + 10.2f, y - 3) });
    }

    private static void Icon(Graphics graphics, Bitmap icon, RectangleF box, float opacity)
    {
        var factor = Math.Min(box.Width / icon.Width, box.Height / icon.Height);
        var (width, height) = (icon.Width * factor, icon.Height * factor);
        var (left, top) = (box.X + (box.Width - width) / 2, box.Y + (box.Height - height) / 2);
        using var fade = new ImageAttributes();
        fade.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
        PointF[] corners = [new(left, top), new(left + width, top), new(left, top + height)];
        graphics.DrawImage(icon, corners, new RectangleF(0, 0, icon.Width, icon.Height), GraphicsUnit.Pixel, fade);
    }
}
