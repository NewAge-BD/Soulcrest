using OpenCvSharp;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class ArcanaPanelTests
{
    [Fact]
    public void NamesResolveInBothLanguagesAndRespectTheClassAndSlot()
    {
        foreach (var skill in DaevanionCatalog.Default.Skills)
        {
            var slot = ArcanaPools.ForClass(skill.ClassId)[skill.Id];
            Assert.Equal(skill.Id, ArcanaPanelReader.Resolve(skill.ClassId, slot, skill.Name.En));
            Assert.Equal(skill.Id, ArcanaPanelReader.Resolve(skill.ClassId, ArcanaCard.Scale, skill.Name.De));
        }
        Assert.Equal(17730000, ArcanaPanelReader.Resolve("Cleric", ArcanaCard.Bell, "Empyrean Lords Grace"));
        Assert.Equal(0, ArcanaPanelReader.Resolve("Cleric", ArcanaCard.Bell, "Divine Aura"));
        Assert.Equal(0, ArcanaPanelReader.Resolve("Cleric", ArcanaCard.Chalice, "Empyrean Lord"));
        Assert.Equal(0, ArcanaPanelReader.Resolve("Ranger", ArcanaCard.Scale, "Divine Aura"));
    }

    [Fact]
    public void EveryCardSetMatchesItsOwnFamily()
    {
        using var frame = new Mat(1080, 1920, MatType.CV_8UC3, Scalar.Black);
        var reader = new ArcanaPanelReader();
        Assert.Null(reader.CardAt(frame, 30));
        using var crop = new Mat(frame, new Rect(942 - 141, 360 - 141, 282, 282));
        foreach (var card in Enum.GetValues<ArcanaCard>())
        foreach (var set in ArcanaSet.For(card))
        {
            using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "wwwroot", set.Image(card)));
            Cv2.Resize(image, crop, crop.Size());
            Assert.Equal(card, reader.CardAt(frame, 30));
        }
    }

    [Fact]
    public void ChangingOrderCardOrTabInvalidatesPreviousOverlay()
    {
        var panel = new ArcanaPanel(false, 1050, 913, 37.5f, ArcanaCard.Chalice, [1, 2, 3]);
        Assert.True(ArcanaPanel.SameSelection(panel, panel with { Skills = [1, 2, 3] }));
        Assert.False(ArcanaPanel.SameSelection(panel, panel with { Skills = [2, 1, 3] }));
        Assert.False(ArcanaPanel.SameSelection(panel, panel with { Enhancement = true }));
        Assert.False(ArcanaPanel.SameSelection(panel, panel with { Card = ArcanaCard.Scale }));
        Assert.False(ArcanaPanel.SameSelection(panel, panel with { Redistribution = true }));
        Assert.False(ArcanaPanel.SameSelection(panel, panel with { Inventory = true }));
        Assert.True(ArcanaPanel.SameSelection(panel, panel with { X = 1051, Y = 912, Pitch = 37.7f }));
        Assert.False(ArcanaPanel.SameSelection(panel, panel with { Y = 950 }));
        Assert.False(ArcanaPanel.SameSelection(panel, null));
    }

    [Fact]
    public void TargetUsesOnlyExplicitGoalsAndTheCurrentCardAllocation()
    {
        ArcanaLine[] plan = [new(1, 3), new(2, 1)];
        Dictionary<int, int> goals = new() { [1] = 7, [3] = 0, [4] = 2 };
        Assert.Equal(3, ArcanaRenderer.TargetLevel(plan, goals, 1));
        Assert.Equal(-1, ArcanaRenderer.TargetLevel(plan, goals, 2));
        Assert.Equal(0, ArcanaRenderer.TargetLevel(plan, goals, 3));
        Assert.Equal(-1, ArcanaRenderer.TargetLevel(plan, goals, 4));
    }

    [Fact]
    public void MisreadNamesResolveOnlyWithAClearLead()
    {
        Assert.Equal(18010000, ArcanaPanelReader.Resolve("Chanter", ArcanaCard.Chalice, "Cnslauqht"));
        Assert.Equal(18120000, ArcanaPanelReader.Resolve("Chanter", ArcanaCard.Compass, "Recupecotion"));
        // Impact Hit and Impact Blow only differ in the last word.
        Assert.Equal(0, ArcanaPanelReader.Resolve("Fighter", ArcanaCard.Scale, "Impact"));
        foreach (var skill in DaevanionCatalog.Default.Skills)
        {
            var pool = ArcanaPools.ForClass(skill.ClassId);
            foreach (var card in new[] { ArcanaCard.Parchment, ArcanaCard.Compass, ArcanaCard.Bell, ArcanaCard.Mirror })
                if (pool[skill.Id] != card)
                    Assert.Equal(0, ArcanaPanelReader.Resolve(skill.ClassId, card, skill.Name.En));
        }
    }

    // Bright stroke centres contain red. Video streams and HDR raise it further.
    [Theory]
    [InlineData(1920, 1080, 32, 80)]
    [InlineData(2560, 1440, 37.5f, 80)]
    [InlineData(2560, 1440, 42.5f, 120)]
    public async Task ReadsTheEnhancedCardAndTheInventoryTooltipTogether(int width, int height, float p, int red)
    {
        int[] card = [14010000, 14780000, 14080000, 14090000], tooltip = [14750000, 14790000, 14730000, 14710000];
        using var frame = Screen(width, height, p);
        Art(frame, ArcanaCard.Chalice, width / 2f - .6f * p, 12 * p, p);
        Rows(frame, width / 2f - 6.13f * p, 24.36f * p, p, card, red);
        var reader = new ArcanaPanelReader();
        var single = Assert.Single(await reader.ReadAsync(frame, "Ranger"));
        Assert.True(single.Enhancement);
        Assert.Equal(card, single.Skills);

        Art(frame, ArcanaCard.Bell, 24.01f * p, 7.05f * p, .366f * p);
        Rows(frame, 17.05f * p, 12.48f * p, p, tooltip, red);
        var panels = await reader.ReadAsync(frame, "Ranger");
        Assert.Equal(2, panels.Length);
        Assert.Equal(card, panels[0].Skills);
        Assert.True(panels[1].Inventory);
        Assert.Equal(ArcanaCard.Bell, panels[1].Card);
        Assert.Equal(tooltip, panels[1].Skills);
        Assert.Equal("read", reader.Stage);
        Assert.Empty(await reader.ReadAsync(frame, "Cleric"));
        Assert.Equal("text", reader.Stage);
    }

    [Theory]
    [InlineData(.9375)]
    [InlineData(1)]
    [InlineData(1.0625)]
    [InlineData(1.125)]
    [InlineData(1.25)]
    public async Task AKnownUiSizeReadsEveryViewWithoutMeasuringIt(double uiScale)
    {
        int[] card = [14010000, 14780000, 14080000, 14090000], tooltip = [14750000, 14790000, 14730000, 14710000];
        float p = ArcanaPanelReader.PitchFor(1440, uiScale)!.Value;
        using var frame = Screen(2560, 1440, p);
        Art(frame, ArcanaCard.Chalice, 1280 - .6f * p, 12 * p, p);
        Rows(frame, 1280 - 6.13f * p, 24.36f * p, p, card, 80);
        Art(frame, ArcanaCard.Bell, 24.01f * p, 7.05f * p, .366f * p);
        Rows(frame, 17.05f * p, 12.48f * p, p, tooltip, 80);
        var panels = await new ArcanaPanelReader().ReadAsync(frame, "Ranger", p);
        Assert.Equal(2, panels.Length);
        Assert.Equal(card, panels[0].Skills);
        Assert.Equal(tooltip, panels[1].Skills);
        Assert.All(panels, panel => Assert.Equal(p, panel.Pitch));
        // Another size does not fit this picture and reports nothing instead of guessing.
        foreach (var other in new[] { .9375, 1, 1.0625, 1.125, 1.25 }.Where(size => size != uiScale))
            Assert.Empty(await new ArcanaPanelReader().ReadAsync(frame, "Ranger", ArcanaPanelReader.PitchFor(1440, other)));

        using var equip = Screen(2560, 1440, p);
        Art(equip, ArcanaCard.Chalice, 1280 - .6f * p, 12 * p, p);
        Rows(equip, 2560 - 11.88f * p, 12.69f * p, p, card, 80);
        Assert.Equal(card, Assert.Single(await new ArcanaPanelReader().ReadAsync(equip, "Ranger", p)).Skills);
    }

    [Fact]
    public async Task TheLargestUiSizeIsReadFromAUserPicture()
    {
        using var frame = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "ui-size", "arcana-equip-larger.png"));
        Assert.True(MapWindowEmblem.Shows(frame, 1.25));
        float? p = ArcanaPanelReader.PitchFor(frame.Height, 1.25);
        Assert.Equal(50, p);
        var measured = Assert.Single(await new ArcanaPanelReader().ReadAsync(frame, "Cleric"));
        var known = Assert.Single(await new ArcanaPanelReader().ReadAsync(frame, "Cleric", p));
        Assert.Equal((ArcanaCard.Chalice, 50f), (known.Card, known.Pitch));
        Assert.Equal(measured.Skills, known.Skills);
        Assert.Equal([2, 4, 1, 2], known.Levels);
    }

    [Theory]
    [InlineData(1600, 900, 23.44f)]
    [InlineData(1920, 1080, 28.125f)]
    [InlineData(2000, 1125, 29.3f)]
    [InlineData(2560, 1440, 37.5f)]
    [InlineData(3440, 1440, 37.5f)]
    [InlineData(2560, 1440, 42.5f)]
    public async Task TheExtractTabShowsTheSelectedInventoryCard(int width, int height, float p)
    {
        int[] skills = [14750000, 14790000, 14730000, 14710000];
        using var frame = Screen(width, height, p, 2.36f);
        Art(frame, ArcanaCard.Bell, 24.01f * p, 7.05f * p, .366f * p);
        Rows(frame, 17.05f * p, 12.48f * p, p, skills, 80);
        var panel = Assert.Single(await new ArcanaPanelReader().ReadAsync(frame, "Ranger"));
        Assert.True(panel.Inventory);
        Assert.False(panel.Enhancement);
        Assert.Equal(ArcanaCard.Bell, panel.Card);
        Assert.Equal(skills, panel.Skills);
    }

    [Theory]
    [InlineData(-9.6f, "None")]
    [InlineData(-3.6f, "Equip")]
    [InlineData(2.36f, "Extract")]
    [InlineData(8.36f, "None")]
    public void OnlyTheEquipAndExtractTabsAreRecognised(float tab, string expected)
    {
        foreach (var (width, height) in new[] { (1280, 720), (1920, 1080), (2560, 1440), (3440, 1440), (3840, 2160) })
        foreach (float scale in new[] { 34f, 38.4f, 45f })
        {
            using var frame = Screen(width, height, height / scale, tab);
            var header = ArcanaPanelReader.Header(new(width, height));
            using (var strip = new Mat(frame, new Rect(header.X, header.Y, header.Width, header.Height)))
                Assert.Equal(expected, ArcanaPanelReader.ActiveTab(strip).ToString());
            // The known size needs a lower strip and finds the same tab.
            var low = ArcanaPanelReader.Header(new(width, height), height / scale);
            Assert.True(low.Height < header.Height);
            using var known = new Mat(frame, new Rect(low.X, low.Y, low.Width, low.Height));
            Assert.Equal(expected, ArcanaPanelReader.ActiveTab(known, height / scale).ToString());
        }
    }

    [Fact]
    public async Task AMissedIconDoesNotShortenTheCard()
    {
        const float p = 42.5f;
        int[] skills = [18040000, 18200000, 18210000, 18120000];
        using var frame = Screen(2560, 1440, p);
        Art(frame, ArcanaCard.Compass, 1280 - .6f * p, 12 * p, p);
        Rows(frame, 2560 - 11.88f * p, 12.69f * p, p, skills, 100);
        // Merge the last icon with a neighbouring highlight, its outline no longer looks like a book.
        Cv2.Rectangle(frame, new Rect((int)(2560 - 12.5f * p), (int)(15.65f * p), (int)(.6f * p), 4), new Scalar(200, 215, 60), -1);
        var panel = Assert.Single(await new ArcanaPanelReader().ReadAsync(frame, "Chanter"));
        Assert.False(panel.Enhancement);
        Assert.Equal(skills, panel.Skills);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task RowsWithoutARecognisedIconAreNeverLeftOut(int missing)
    {
        const float p = 42.5f;
        int[] skills = [18040000, 18200000, 18210000, 18120000];
        using var frame = Screen(2560, 1440, p);
        Art(frame, ArcanaCard.Compass, 1280 - .6f * p, 12 * p, p);
        Rows(frame, 2560 - 11.88f * p, 12.69f * p, p, skills, 100);
        void Erase(int row, float from, float to) => Cv2.Rectangle(frame, new Rect((int)(2560 - 11.88f * p + from * p),
            (int)((12.69f + row - .3f) * p), (int)((to - from) * p), (int)(.6f * p)), new Scalar(14, 10, 8), -1);
        for (int row = 4 - missing; row < 4; row++) Erase(row, -.3f, .25f);
        Assert.Equal(skills, Assert.Single(await new ArcanaPanelReader().ReadAsync(frame, "Chanter")).Skills);
        // An unreadable name rejects the card instead of reporting its skill as missing.
        Cv2.Rectangle(frame, new Rect((int)(2560 - 11.4f * p), (int)(15.45f * p), (int)(7 * p), (int)(.5f * p)), new Scalar(200, 215, 60), -1);
        Assert.Empty(await new ArcanaPanelReader().ReadAsync(frame, "Chanter"));
    }

    private static Mat Screen(int width, int height, float p, float tab = -3.5f)
    {
        var frame = new Mat(height, width, MatType.CV_8UC3, new Scalar(14, 10, 8));
        // Glow below the active tab, Equip unless stated otherwise.
        Cv2.Rectangle(frame, new Rect((int)(width / 2f + (tab - 2.5f) * p), (int)(3.27f * p) - 2, (int)(5 * p), 5), new Scalar(230, 170, 150), -1);
        return frame;
    }

    private static void Art(Mat frame, ArcanaCard card, float x, float y, float p)
    {
        using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "wwwroot", ArcanaSet.For(card)[0].Image(card)));
        int half = (int)(4.7f * p), high = half * image.Height / image.Width;
        var box = new Rect((int)x - half, (int)y - high, 2 * half, 2 * high) & new Rect(0, 0, frame.Width, frame.Height);
        using var scaled = new Mat();
        Cv2.Resize(image, scaled, new OpenCvSharp.Size(2 * half, 2 * high), 0, 0, InterpolationFlags.Area);
        // Only the centre is compared. Keep the surrounding rows free.
        int core = (int)(2.45f * p);
        var inner = new Rect((int)x - core, (int)y - core, 2 * core, 2 * core);
        using var source = new Mat(scaled, new Rect(half - core, high - core, 2 * core, 2 * core));
        using var target = new Mat(frame, inner);
        source.CopyTo(target);
    }

    private static void Rows(Mat frame, float x, float y, float p, int[] skills, int red)
    {
        using var bitmap = new Bitmap(frame.Width, frame.Height);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Black);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var font = new Font("Segoe UI Semibold", .47f * p, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.FromArgb(red, 228, 215));
            using var align = new StringFormat { LineAlignment = StringAlignment.Center };
            for (int i = 0; i < skills.Length; i++)
            {
                g.FillRectangle(Brushes.Turquoise, x - .19f * p, y + i * p - .23f * p, .38f * p, .46f * p);
                g.DrawString(DaevanionCatalog.Default.GetSkill(skills[i])!.Name.En, font, brush, x + .34f * p, y + i * p, align);
            }
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        using var layer = Cv2.ImDecode(stream.ToArray(), ImreadModes.Color);
        Cv2.Max(frame, layer, frame);
    }

    [Fact]
    public void TooltipAndEnhancedCardAreDrawnWithoutOverlap()
    {
        var card = new ArcanaPanel(true, 1050, 913, 37.5f, ArcanaCard.Chalice, [14010000, 14780000, 14080000, 14090000]);
        var tooltip = new ArcanaPanel(false, 640, 468, 37.5f, ArcanaCard.Bell, [14750000, 14790000, 14730000, 14710000], Inventory: true);
        Dictionary<ArcanaCard, ArcanaLine[]> plans = new()
        {
            [ArcanaCard.Chalice] = [new(14050000, 2), new(14110000, 2)], [ArcanaCard.Bell] = [new(14770000, 4), new(14730000, 3)]
        };
        var goals = plans.Values.SelectMany(lines => lines).ToDictionary(line => line.SkillId, line => line.Level);
        using var first = ArcanaRenderer.RenderPanel(new(2560, 1440), card, plans[card.Card], goals, out var right, true);
        using var second = ArcanaRenderer.RenderPanel(new(2560, 1440), tooltip, plans[tooltip.Card], goals, out var left, true);
        Assert.True(left.Right <= right.Left);
        Assert.True(left.Bottom < 1340);
        using var both = ArcanaRenderer.RenderPanels(new(2560, 1440), [card, tooltip], plans, goals, out var area);
        Assert.Equal(Rectangle.Union(left, right), area);
        Assert.Equal(area.Size, both.Size);
    }

    private static Rectangle Ink(Bitmap image, int left, int right, int top, int bottom)
    {
        var points = from y in Enumerable.Range(top, bottom - top)
                     from x in Enumerable.Range(left, right - left)
                     where image.GetPixel(x, y).A > 40
                     select new System.Drawing.Point(x, y);
        var ink = points.ToArray();
        return ink.Length == 0 ? Rectangle.Empty
            : Rectangle.FromLTRB(ink.Min(q => q.X), ink.Min(q => q.Y), ink.Max(q => q.X) + 1, ink.Max(q => q.Y) + 1);
    }

    // Measured in the game: "Lv. +4" with an arrow starts 492 units (40 per row) right of the icon,
    // the plain level in the equip view at 337, in the inventory tooltip it ends at 308 of 348.
    [Theory]
    [InlineData("en", "Redistribute", 492)]
    [InlineData("de", "Redistribute", 492)]
    [InlineData("en", "Equip", 337)]
    [InlineData("de", "Equip", 337)]
    [InlineData("en", "Inventory", 348)]
    [InlineData("de", "Inventory", 348)]
    [InlineData("en", "Enhance", 592)]
    [InlineData("de", "Enhance", 592)]
    [InlineData("en", "Redistribute", 492, 4)]
    [InlineData("de", "Redistribute", 492, 4)]
    [InlineData("en", "Equip", 337, 4)]
    [InlineData("de", "Equip", 337, 4)]
    [InlineData("en", "Inventory", 348, 4)]
    [InlineData("de", "Enhance", 592, 4)]
    public void EveryRowShowsItsTargetClearOfTheGameText(string language, string view, int end, int level = 0)
    {
        const float p = 40;
        bool popup = view == "Redistribute";
        // A level, an exclusion, no goal and the longest name.
        int longest = DaevanionCatalog.Default.Skills.MaxBy(s => Math.Max(s.Name.En.Length, s.Name.De.Length))!.Id;
        int[] skills = [17150000, 17010000, 17100000, longest];
        ArcanaLine[] plan = [new(17150000, 4), new(longest, 2)];
        var goals = new Dictionary<int, int> { [17150000] = 7, [17010000] = 0, [longest] = 2 };
        var panel = new ArcanaPanel(view == "Enhance", 1200, 400, p, ArcanaCard.Chalice, skills, popup, view == "Inventory")
            { Levels = [level, level, level, level] };
        var before = UiText.Language;
        UiText.Language = language;
        try
        {
            using var image = ArcanaRenderer.RenderPanel(new(2560, 1440), panel, plan, goals, out var area);
            int origin = panel.X - area.X, step = popup ? 72 : 40;
            for (int row = 0; row < skills.Length; row++)
            {
                int y = panel.Y - area.Y + row * step;
                var ink = Ink(image, origin + 20, Math.Min(image.Width, origin + 620), y - 14, y + 14);
                Assert.NotEqual(Rectangle.Empty, ink);
                Assert.True(ink.Right <= origin + end, $"row {row} ends at {ink.Right - origin}");
                if (view == "Inventory") Assert.True(ink.Left >= origin + 310, $"row {row} starts at {ink.Left - origin}");
                else if (view == "Enhance") Assert.True(ink.Left >= origin + 390);
                else
                {
                    var name = DaevanionCatalog.Default.GetSkill(skills[row])!.Name;
                    float letter = popup ? 10.8f : 8.7f;
                    Assert.True(ink.Left >= origin + 16 + letter * Math.Max(name.En.Length, name.De.Length));
                }
            }
        }
        finally { UiText.Language = before; }
    }

    // Colour of the target text itself, without its shadow and anti-aliased rim.
    private static bool HasColor(Bitmap image, Rectangle area, Color color) =>
        Enumerable.Range(area.Top, area.Height).Any(y => Enumerable.Range(area.Left, area.Width).Any(x =>
            image.GetPixel(x, y) is { A: 255 } c && Math.Abs(c.R - color.R) + Math.Abs(c.G - color.G) + Math.Abs(c.B - color.B) < 12));

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void ExactHigherAndMissingLevelsLookDifferent(bool enhance, bool popup, bool inventory)
    {
        int[] skills = [17150000, 17090000, 17100000, 17040000];
        ArcanaLine[] plan = [new(17150000, 3), new(17090000, 3), new(17100000, 3), new(17040000, 3)];
        var goals = skills.ToDictionary(id => id, _ => 5);
        // Below, equal, above and unread.
        var panel = new ArcanaPanel(enhance, 1200, 400, 40, ArcanaCard.Compass, skills, popup, inventory) { Levels = [2, 3, 4, 0] };
        using var image = ArcanaRenderer.RenderPanel(new(2560, 1440), panel, plan, goals, out var area);
        for (int row = 0; row < 4; row++)
        {
            int left = panel.X - area.X + 20, y = panel.Y - area.Y + row * (popup ? 72 : 40);
            var part = new Rectangle(left, y - 14, Math.Min(620, image.Width - left), 28);
            Assert.Equal(row == 1, HasColor(image, part, ArcanaRenderer.MatchColor));
            Assert.Equal(row == 2, HasColor(image, part, ArcanaRenderer.SurplusColor));
            Assert.Equal(row == 0, HasColor(image, part, ArcanaRenderer.BelowColor));
            Assert.Equal(row == 3, HasColor(image, part, Color.Wheat));
        }
    }

    [Fact]
    public void OpenedCardsMatchATargetOfOne()
    {
        var layout = new ArcanaLayout(40, 1, 1);
        using var image = ArcanaRenderer.Render(new(2560, 1440), layout, ArcanaCard.Compass, [[17150000, 17100000]],
            [new(17150000, 1), new(17100000, 3)], new Dictionary<int, int> { [17150000] = 1, [17100000] = 3 }, out var area);
        Rectangle Row(int row) => new(1280 - area.Left + 113, (int)layout.Row(row) - area.Top - 12, 110, 24);
        Assert.True(HasColor(image, Row(0), ArcanaRenderer.MatchColor));
        Assert.False(HasColor(image, Row(1), ArcanaRenderer.MatchColor));
        Assert.True(HasColor(image, Row(1), ArcanaRenderer.BelowColor));
    }

    [Fact]
    public void ALevelNeedsTwoAgreeingFrames()
    {
        var panel = new ArcanaPanel(false, 1, 1, 30, ArcanaCard.Bell, [1, 2, 3]) { Levels = [1, 2, 3] };
        Assert.Equal(new[] { 1, 0, 3 }, panel.Confirm(panel with { Levels = [1, 4, 3] }).Levels);
        Assert.Equal(new[] { 0, 0, 0 }, panel.Confirm(panel with { Levels = [] }).Levels);
        // A changed level redraws the card but does not hide it.
        Assert.True(ArcanaPanel.SameSelection(panel, panel with { Levels = [2, 1, 3] }));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(43)]
    public void ReadsOnlyAClearLevelDigit(int p)
    {
        for (int level = 1; level <= 4; level++)
        {
            Assert.Equal(level, Read($"Lv. +{level}"));
            Assert.Equal(level, Read($"St. +{level}"));
            Assert.Equal(level, Read($"Lv. +{level}", " \u2013"));
        }
        foreach (var other in new[] { "", "Lv.", "Lv. +", "30", "4", "+4", "MAX" }) Assert.Equal(0, Read(other));

        int Read(string text, string tail = "")
        {
            using var bitmap = new Bitmap(4 * p, (int)(.72f * p));
            using (var g = Graphics.FromImage(bitmap))
            using (var font = new Font("Segoe UI Semibold", .47f * p, GraphicsUnit.Pixel))
            using (var align = new StringFormat { LineAlignment = StringAlignment.Center })
            {
                g.Clear(Color.FromArgb(30, 32, 40));
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(text + tail, font, Brushes.White, 2, .36f * p, align);
                // The arrow colours of the redistribution window are ignored.
                g.FillRectangle(Brushes.Red, 3.4f * p, .2f * p, .2f * p, .3f * p);
                g.FillRectangle(Brushes.LimeGreen, 3.7f * p, .2f * p, .2f * p, .3f * p);
            }
            using var stream = new MemoryStream();
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            using var label = Cv2.ImDecode(stream.ToArray(), ImreadModes.Color);
            return ArcanaPanelReader.ReadLevel(label);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void OpenedCardsShowTheTargetBesideTheLevel(int columns)
    {
        var layout = new ArcanaLayout(40, columns, 1);
        int[] skills = [17150000, 17100000, 17010000];
        using var image = ArcanaRenderer.Render(new(2560, 1440), layout, ArcanaCard.Compass,
            Enumerable.Repeat(skills, columns).ToArray(), [new(17150000, 3)],
            new Dictionary<int, int> { [17150000] = 3, [17010000] = 0 }, out var area);
        for (int column = 0; column < columns; column++)
        for (int row = 0; row < skills.Length; row++)
        {
            int x = (int)layout.Column(2560, column) - area.Left, y = (int)layout.Row(row) - area.Top;
            // The rolled level ends at 110, the marker of the next card starts at 163.
            Assert.Equal(Rectangle.Empty, Ink(image, x - 88, x + 113, y - 12, y + 12));
            Assert.NotEqual(Rectangle.Empty, Ink(image, x + 113, x + 152, y - 12, y + 12));
        }
    }

    [Fact]
    public void ModalRequiresAnIdentifiableSlot()
    {
        Assert.Equal(ArcanaCard.Chalice, ArcanaPanelReader.Slot("Chalice Item Level 80(+5)"));
        Assert.Equal(ArcanaCard.Scale, ArcanaPanelReader.Slot("Scales Item Level 90"));
        Assert.Equal(ArcanaCard.Scale, ArcanaPanelReader.Slot("Waage"));
        Assert.Null(ArcanaPanelReader.Slot("Item Level 80"));
    }

    [Fact]
    public void LargeScaleCardFitsFourMissingSkillsAboveTheButtons()
    {
        var panel = new ArcanaPanel(false, 1966, 685, 50, ArcanaCard.Scale, [1, 2, 3, 4]);
        ArcanaLine[] plan = [new(17060000, 3), new(17080000, 1), new(17350000, 3), new(17120000, 2)];
        using var bitmap = ArcanaRenderer.RenderPanel(new(2560, 1440), panel, plan,
            plan.ToDictionary(line => line.SkillId, line => line.Level), out var area);
        Assert.InRange(area.Bottom, 1250, 1300);
    }

    [Fact]
    public void EquipKeepsTheCenterAndSetEffectsClear()
    {
        var panel = new ArcanaPanel(false, 2113, 476, 37.5f, ArcanaCard.Parchment,
            [17060000, 17080000, 17350000, 17120000]);
        using var bitmap = ArcanaRenderer.RenderPanel(new(2560, 1440), panel, [new(17040000, 3)],
            new Dictionary<int, int> { [17040000] = 7 }, out var area);
        Assert.True(area.Left > 2000);
        Assert.InRange(area.Bottom, 895, 1345);
        for (int y = 615; y <= 795; y++)
            for (int x = 0; x < bitmap.Width; x++)
                Assert.Equal(0, bitmap.GetPixel(x, y - area.Top).A);
    }
}
