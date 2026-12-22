using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Overlay;

internal static class ArcanaRenderer
{
    internal static int MarkerGoal(ArcanaCard card, ArcanaLine[] plan, IReadOnlyDictionary<int, int> goals, int id)
    {
        int goal = goals.GetValueOrDefault(id, -1);
        // A target assigned only to another slot is neutral on either unrestricted card.
        if (goal > 0 && card is ArcanaCard.Scale or ArcanaCard.Chalice && !plan.Any(line => line.SkillId == id))
            return -1;
        return goal;
    }

    internal static int[] Missing(ArcanaLine[] plan, IReadOnlyDictionary<int, int> goals, int[] rolled) =>
        plan.Where(line => goals.GetValueOrDefault(line.SkillId) > 0 && !rolled.Contains(line.SkillId))
            .OrderByDescending(line => goals[line.SkillId]).ThenByDescending(line => line.Level)
            .Select(line => line.SkillId).ToArray();

    internal static Bitmap Render(Size size, ArcanaLayout layout, ArcanaCard card, int[][] cards, ArcanaLine[] plan,
        IReadOnlyDictionary<int, int> goals, out Rectangle area)
    {
        float p = layout.Pitch;
        int left = (int)(layout.Column(size.Width, 0) - 3.8f * p);
        int top = (int)(layout.Row(0) - .5f * p);
        int bottom = (int)Math.Min(size.Height - 5.75f * p, layout.Row(cards.Max(c => c.Length)) + 5 * p);
        // A single card leaves room for the full target label, several cards only for the short one.
        bool single = cards.Length == 1;
        area = Rectangle.FromLTRB(left, top, size.Width - left + (single ? (int)(2.2f * p) : 0), bottom);
        var surface = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(surface);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        bool hasTargets = plan.Any(line => goals.GetValueOrDefault(line.SkillId) > 0);
        for (int i = 0; i < cards.Length; i++)
        {
            g.ResetTransform();
            g.TranslateTransform(layout.Column(size.Width, i) - left, layout.Row(0) - top);
            g.ScaleTransform(p / 40, p / 40);
            DrawRows(g, card, cards[i], plan, goals);
            // Every skill of a newly opened card starts at level 1.
            for (int j = 0; j < cards[i].Length; j++)
                Target(g, TargetLevel(plan, goals, cards[i][j]), 1, 115, single ? 236 : 149, j * 40, right: false);
            if (!hasTargets) continue;
            var missing = Missing(plan, goals, cards[i]);
            float y = cards[i].Length * 40 - 6;
            float available = (bottom - layout.Row(0)) * 40 / p - y;
            g.TranslateTransform(0, y);
            Footer(g, missing, available);
        }
        return surface;
    }

    internal static Bitmap RenderPanels(Size size, ArcanaPanel[] panels,
        IReadOnlyDictionary<ArcanaCard, ArcanaLine[]> plans, IReadOnlyDictionary<int, int> goals, out Rectangle area)
    {
        bool tooltip = panels.Any(panel => panel.Inventory);
        var parts = new List<(Bitmap Image, Rectangle Area)>();
        try
        {
            foreach (var panel in panels)
                parts.Add((RenderPanel(size, panel, plans[panel.Card], goals, out var part, tooltip), part));
            area = parts.Select(part => part.Area).Aggregate(Rectangle.Union);
            var surface = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(surface);
            foreach (var (image, part) in parts)
                g.DrawImage(image, new Rectangle(part.X - area.X, part.Y - area.Y, part.Width, part.Height));
            return surface;
        }
        finally
        {
            foreach (var (image, _) in parts) image.Dispose();
        }
    }

    internal static Bitmap RenderPanel(Size size, ArcanaPanel panel, ArcanaLine[] plan,
        IReadOnlyDictionary<int, int> goals, out Rectangle area, bool tooltip = false)
    {
        float p = panel.Pitch;
        bool popup = panel.Redistribution;
        bool targets = panel.Enhancement || popup;
        float step = popup ? 72 : 40;
        float last = panel.Y + p * (panel.Skills.Length - 1) * step / 40;
        var rows = new RectangleF(panel.X - 1.2f * p, panel.Y - .5f * p,
            (targets ? 16 : panel.Inventory ? 9.95f : 9.5f) * p, last - panel.Y + p);
        var missing = Missing(plan, goals, panel.Skills);
        // Equip follows the two set bonus lines. Keep clear of the modal and material buttons.
        float center = targets ? size.Width / 2f - (popup ? 0 : .6f * p) : panel.X + (panel.Inventory ? 3.85f : 4.8f) * p;
        float top = popup ? size.Height / 2f + 9.3f * p : last + (panel.Enhancement ? 1.2f : 6.45f) * p;
        // The place beside the enhanced card belongs to the inventory tooltip while it is open.
        bool room = true;
        float bottom = size.Height - (targets ? .4f : 2.8f) * p;
        float spacing = Math.Min(p, (bottom - top - p) / Math.Max(1, missing.Length));
        if (targets && spacing < .75f * p)
        {
            room = !tooltip;
            center = panel.X - 7.4f * p;
            top = Math.Min(panel.Y, bottom - (1 + missing.Length) * p);
            spacing = p;
        }
        // At the largest UI proportion a two-stat card can leave only three rows of space.
        float unit = p;
        if (!targets && spacing < .75f * p)
        {
            unit = Math.Clamp((bottom - top) / (1 + .75f * missing.Length), .5f * p, p);
            spacing = .75f * unit;
        }
        var footer = new RectangleF(center - 5.4f * unit, top - .5f * unit, 10.8f * unit,
            1.5f * unit + spacing * missing.Length);
        bool show = room && plan.Any(line => goals.GetValueOrDefault(line.SkillId) > 0) &&
            footer.Left >= 0 && footer.Bottom <= bottom + .01f;
        var bounds = show ? RectangleF.Union(rows, footer) : rows;
        area = Rectangle.FromLTRB((int)bounds.Left, (int)bounds.Top, (int)Math.Ceiling(bounds.Right), (int)Math.Ceiling(bounds.Bottom));
        var surface = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(surface);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.TranslateTransform(panel.X - area.X, panel.Y - area.Y);
        g.ScaleTransform(p / 40, p / 40);
        g.TranslateTransform(105, 0);
        DrawRows(g, panel.Card, panel.Skills, plan, goals, step);
        g.TranslateTransform(-105, 0);
        for (int i = 0; i < panel.Skills.Length; i++)
        {
            int level = TargetLevel(plan, goals, panel.Skills[i]);
            // The game aligns its level to the right. In the redistribution window the arrow with the
            // difference pushes "Lv." to the left, so the target ends before the widest variant.
            var (from, to) = popup ? (NameEnd(panel.Skills[i], 10.8f), LevelStart)
                : panel.Enhancement ? (395f, 575f)
                : panel.Inventory ? (310.5f, 347f)
                : (NameEnd(panel.Skills[i], 8.7f), 332f);
            Target(g, level, panel.Level(i), from, to, i * step, right: !panel.Inventory);
        }
        if (show)
        {
            g.ResetTransform();
            g.TranslateTransform(center - area.X, top - area.Y);
            g.ScaleTransform(unit / 40, unit / 40);
            PanelFooter(g, missing, plan, spacing * 40 / unit);
        }
        return surface;
    }

    // Left edge of "Lv. +4" followed by an arrow and a difference in the redistribution window, in row units.
    internal const float LevelStart = 478;

    // The game draws the names itself. Estimate their end from the longer of both languages.
    private static float NameEnd(int id, float letter) =>
        DaevanionCatalog.Default.GetSkill(id) is { } skill
            ? 26 + letter * Math.Max(skill.Name.En.Length, skill.Name.De.Length) : 26;

    internal static readonly Color MatchColor = Color.FromArgb(112, 224, 92);
    internal static readonly Color SurplusColor = Color.FromArgb(255, 232, 64);
    internal static readonly Color BelowColor = Color.FromArgb(255, 140, 40);
    private static readonly Color ExcludedColor = Color.FromArgb(255, 82, 82);

    // The full label where it fits, otherwise an arrow with the level. A tick means that the target is reached:
    // green for exactly the planned level, yellow for a higher one, whose surplus is missing on another skill.
    // A lower level is orange, an unread one (0) stays neutral.
    private static void Target(Graphics g, int level, int current, float from, float to, float y, bool right)
    {
        using var font = new Font("Segoe UI", 18, FontStyle.Bold, GraphicsUnit.Pixel);
        using var align = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center };
        string value = level switch { > 0 => $"+{level}", 0 => "0", _ => "—" };
        var state = EquippedArcana.State(level, current);
        bool reached = level > 0 && state != ArcanaTargetState.Below;
        using var brush = new SolidBrush(level switch
        {
            > 0 => current == 0 ? Color.Wheat : state switch
            {
                ArcanaTargetState.Exact => MatchColor, ArcanaTargetState.Above => SurplusColor, _ => BelowColor
            },
            0 => ExcludedColor,
            _ => Color.Silver
        });
        string text = $"{UiText.T("Ziellevel")} {value}";
        float mark = reached ? 16 : 0;
        float width = g.MeasureString(text, font, 1000, align).Width + mark;
        bool compact = width > to - from;
        if (compact)
        {
            text = value;
            mark = reached ? 12.5f : 11;
            width = g.MeasureString(text, font, 1000, align).Width + mark;
        }
        float x = right ? to - width : from;
        if (reached)
        {
            using var shadow = new Pen(Color.Black, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var tick = new Pen(brush, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            PointF[] Tick(float shift) => [new(x + 1.5f + shift, y + shift), new(x + 4.5f + shift, y + 4 + shift), new(x + 10.5f + shift, y - 5 + shift)];
            g.DrawLines(shadow, Tick(1));
            g.DrawLines(tick, Tick(0));
        }
        else if (compact)
        {
            g.FillPolygon(Brushes.Black, new PointF[] { new(x + 1, y - 4), new(x + 8, y + 1), new(x + 1, y + 6) });
            g.FillPolygon(brush, new PointF[] { new(x, y - 5), new(x + 7, y), new(x, y + 5) });
        }
        x += mark;
        g.DrawString(text, font, Brushes.Black, x + 1, y + 1, align);
        g.DrawString(text, font, brush, x, y, align);
    }

    internal static int TargetLevel(ArcanaLine[] plan, IReadOnlyDictionary<int, int> goals, int id)
    {
        if (!goals.TryGetValue(id, out int goal)) return -1;
        if (goal == 0) return 0;
        int level = plan.FirstOrDefault(line => line.SkillId == id).Level;
        return level > 0 ? level : -1;
    }

    private static void PanelFooter(Graphics g, int[] missing, ArcanaLine[] plan, float spacing)
    {
        using var title = new Font("Segoe UI", 22, FontStyle.Bold, GraphicsUnit.Pixel);
        using var body = new Font("Segoe UI Semibold", 18, FontStyle.Regular, GraphicsUnit.Pixel);
        using var line = new Pen(Color.FromArgb(95, 92, 99, 102));
        using var align = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(UiText.T(missing.Length == 0 ? "Alle Wunschskills vorhanden" : "Fehlende Wunschskills"),
            title, Brushes.White, 0, 0, align);
        g.DrawLine(line, -212, 27, 212, 27);
        for (int i = 0; i < missing.Length; i++)
        {
            int id = missing[i];
            float y = 40 + (i + .5f) * spacing;
            using var icon = SkillIcon(id);
            if (icon != null) DrawIcon(g, icon, -192, y, Math.Min(26, spacing - 2));
            align.Alignment = StringAlignment.Near;
            g.DrawString(CombatScoreCalculatorPresentation.SkillName(id), body, Brushes.Cyan,
                new RectangleF(-176, y - 15, 308, 30), align);
            align.Alignment = StringAlignment.Far;
            int level = plan.First(l => l.SkillId == id).Level;
            g.DrawString($"Lv. +{level}", body, Brushes.White, 200, y, align);
        }
    }

    private static void DrawRows(Graphics g, ArcanaCard card, int[] skills, ArcanaLine[] plan,
        IReadOnlyDictionary<int, int> goals, float step = 40)
    {
        for (int j = 0; j < skills.Length; j++)
        {
            int id = skills[j];
            Badge(g, (int)(j * step), MarkerGoal(card, plan, goals, id));
            using var icon = SkillIcon(id);
            if (icon != null) DrawIcon(g, icon, -105, (int)(j * step), 26);
        }
    }

    private static Bitmap? SkillIcon(int id)
    {
        var catalog = DaevanionCatalog.Default;
        if (catalog.GetSkill(id) is not { } skill || catalog.GetAsset(skill.ImageAssetId) is not { } asset)
            return null;
        return OverlayAsset.Load(Path.Combine(AppContext.BaseDirectory, "wwwroot"), asset.Path);
    }

    private static void DrawIcon(Graphics g, Bitmap icon, float x, float y, float side)
    {
        var bounds = new RectangleF(x - side / 2, y - side / 2, side, side);
        g.FillRectangle(Brushes.Black, bounds);
        g.DrawImage(icon, bounds);
        using var rim = new Pen(Color.FromArgb(195, 220, 193, 139), 1);
        g.DrawRectangle(rim, bounds.X, bounds.Y, side, side);
    }

    private static void Badge(Graphics g, int y, int goal)
    {
        var state = g.Save();
        g.TranslateTransform(-135, y);
        var rim = goal switch { > 0 => Color.Wheat, 0 => Color.Salmon, _ => Color.Silver };
        using var disk = new SolidBrush(Color.FromArgb(230, 9, 13, 17));
        using var ring = new Pen(Color.FromArgb(135, rim), 1);
        g.FillEllipse(disk, -13, -13, 26, 26);
        g.DrawEllipse(ring, -13, -13, 26, 26);
        if (goal > 0)
        {
            var points = Enumerable.Range(0, 10).Select(i =>
            {
                float radius = i % 2 == 0 ? 11 : 4.7f;
                return new PointF(radius * MathF.Sin(i * MathF.PI / 5), -radius * MathF.Cos(i * MathF.PI / 5));
            }).ToArray();
            using var gold = new LinearGradientBrush(new Point(0, -11), new Point(0, 10),
                Color.LemonChiffon, Color.Orange);
            using var edge = new Pen(Color.FromArgb(255, 227, 140), .85f);
            g.FillPolygon(gold, points);
            g.DrawPolygon(edge, points);
        }
        else
        {
            using var pen = new Pen(goal == 0 ? Color.FromArgb(255, 75, 66) : Color.Silver, 3.2f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (goal == 0)
            {
                g.DrawLine(pen, -6, -6, 6, 6);
                g.DrawLine(pen, -6, 6, 6, -6);
            }
            else g.DrawLine(pen, -7, 0, 7, 0);
        }
        g.Restore(state);
    }

    private static void Footer(Graphics g, int[] missing, float available)
    {
        if (available < 36) return;
        float step = Math.Min(31, (available - 36) / Math.Max(1, missing.Length));
        var gold = Color.FromArgb(248, 213, 147);
        var jade = Color.FromArgb(120, 236, 206);
        var accent = missing.Length > 0 ? gold : jade;
        using var shade = new LinearGradientBrush(new Point(-144, 0), new Point(144, 0),
            Color.Transparent, Color.Transparent);
        var dark = Color.FromArgb(218, 5, 12, 16);
        shade.InterpolationColors = new ColorBlend
        {
            Colors = [Color.Transparent, dark, dark, Color.Transparent], Positions = [0, .19f, .81f, 1]
        };
        g.FillRectangle(shade, -144, 0, 288, 36 + step * missing.Length);
        using var accentBrush = new SolidBrush(accent);
        using var light = new LinearGradientBrush(new Point(-138, 0), new Point(138, 0),
            Color.Transparent, Color.Transparent);
        light.InterpolationColors = new ColorBlend { Colors = [Color.Transparent, accent, Color.Transparent],
            Positions = [0, .5f, 1] };
        g.FillRectangle(light, -138, 0, 276, 1);
        g.FillPolygon(accentBrush, new Point[] { new(-5, 0), new(0, -5), new(5, 0), new(0, 5) });
        using var title = new Font("Georgia", 18, FontStyle.Regular, GraphicsUnit.Pixel);
        using var body = new Font("Segoe UI", 17, FontStyle.Bold, GraphicsUnit.Pixel);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap };
        Label(UiText.T(missing.Length == 0 ? "Alle Wunschskills vorhanden" : "Fehlende Wunschskills"),
            title, accentBrush, 21);
        for (int i = 0; i < missing.Length; i++)
            Label(CombatScoreCalculatorPresentation.SkillName(missing[i]), body, Brushes.WhiteSmoke, 35 + (i + .5f) * step, missing[i]);

        void Label(string text, Font font, Brush brush, float y, int? skillId = null)
        {
            var state = g.Save();
            using var icon = skillId.HasValue ? SkillIcon(skillId.Value) : null;
            float width = g.MeasureString(text, font).Width;
            float space = icon == null ? 0 : 29;
            float scale = Math.Min(1, (274 - space) / width);
            if (icon != null) DrawIcon(g, icon, -width * scale / 2 - 3, y, 23);
            g.TranslateTransform(space / 2, y);
            g.ScaleTransform(scale, scale);
            g.DrawString(text, font, Brushes.Black, 1, 2, center);
            g.DrawString(text, font, brush, 0, 0, center);
            g.Restore(state);
        }
    }
}
