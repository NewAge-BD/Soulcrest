using System.Drawing;
using OpenCvSharp;
using Soulcrest.App.Overlay;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.GenusInsight;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class GenusInsightDockedOverlayTests
{
    private static GenusInsightSnapshot Example => GenusInsightOverlayExamples.Create(new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero), "anonymous-docked");

    private static GenusInsightSlotView Slot(string genus, byte slot, string stat, byte rank, decimal value)
    {
        var catalog = GenusInsightCatalog.Default;
        var range = catalog.Range(genus, slot, stat)!;
        return new() { Slot = slot, StatId = stat, Unit = catalog.FindStat(stat)!.Unit, Value = value, Rank = rank, Minimum = range.Minimum,
            Maximum = range.Maximum, RarityOptions = catalog.Options(genus, slot, stat), RollFraction = .5, IsMaxRoll = value == range.Maximum, IsCurrent = true };
    }

    [Fact]
    public void AStrongYellowRollRanksAboveAWeakOrangeRollOfTheSameStat()
    {
        var yellow = Slot("cogni", 1, "PvEAddDamage", 4, 16);
        var orange = Slot("cogni", 1, "PvEAddDamage", 5, 10);
        Assert.Equal(.8, GenusInsightRollMeter.Quality(yellow)!.Value, 6);
        Assert.Equal(.5, GenusInsightRollMeter.Quality(orange)!.Value, 6);
        Assert.Equal((.4, .8), GenusInsightRollMeter.RarityZone(yellow));
        Assert.Equal((.5, 1), GenusInsightRollMeter.RarityZone(orange));
    }

    [Fact]
    public void OnlyAnExactBestConfirmedRollReadsAsMaximum()
    {
        Assert.Equal("MAX", GenusInsightRollMeter.QualityText(Slot("cogni", 1, "PvEAddDamage", 5, 20)));
        Assert.Equal("99%", GenusInsightRollMeter.QualityText(Slot("cogni", 4, "PvEAmplifyDamage", 5, 3.99m)));
        var unconfirmed = Slot("cogni", 1, "PvEAddDamage", 5, 20) with { IsCurrent = false };
        Assert.Equal("—", GenusInsightRollMeter.QualityText(unconfirmed));
        Assert.Null(GenusInsightRollMeter.RarityZone(unconfirmed));
    }

    [Fact]
    public void TheNextRarityIsComparedOnlyWhereTheSameStatHasOne()
    {
        var next = GenusInsightRollMeter.NextRarity(Slot("cogni", 1, "PvEAddDamage", 4, 16))!;
        Assert.Equal(((byte)5, 10m, 20m), (next.Rank, next.Minimum, next.Maximum));
        Assert.Equal("▸ 10–20", GenusInsightOverlayRenderer.NextText(next, "Points"));
        Assert.Null(GenusInsightRollMeter.NextRarity(Slot("cogni", 1, "PvEAddDamage", 5, 10)));
        Assert.Null(GenusInsightRollMeter.NextRarity(Slot("cogni", 1, "PvEAddDamage", 4, 16) with { IsCurrent = false }));
        // Every rarity of every stat: the next one is always the closest higher rarity of exactly that stat.
        foreach (var pool in GenusInsightCatalog.Default.Slots)
            foreach (var option in pool.Options)
            {
                var higher = pool.Options.Where(other => other.StatId == option.StatId && other.Rank > option.Rank).Select(other => (byte?)other.Rank).Min();
                Assert.Equal(higher, GenusInsightRollMeter.NextRarity(Slot(pool.Genus, (byte)pool.Slot, option.StatId, option.Rank, option.Minimum))?.Rank);
            }
    }

    [Fact]
    public void WishesOfASlotKeepTheirOrderWhenOneIsRolledAndIgnoreOtherSlots()
    {
        var slot = Slot("cogni", 1, "PvEAddDamage", 4, 16);
        var other = GenusInsightCatalog.Default.Options("cogni", 1).First(option => option.StatId != slot.StatId).StatId;
        var snapshot = Example with { OverlayWishes = new HashSet<GenusInsightFavoriteKey> { new("cogni", 1, other), new("cogni", 1, "PvEAddDamage"), new("fera", 1, "PvEAddDamage") } };
        var checkedWishes = GenusInsightDockedRenderer.Wishes(snapshot, "cogni", slot, "en");
        Assert.Equal(2, checkedWishes.Count); Assert.Single(checkedWishes, wish => wish.Rolled);
        Assert.Equal(checkedWishes.Select(wish => wish.Label),
            GenusInsightDockedRenderer.Wishes(snapshot, "cogni", new() { Slot = 1 }, "en").Select(wish => wish.Label));
        Assert.All(GenusInsightDockedRenderer.Wishes(snapshot, "cogni", slot with { IsCurrent = false }, "en"), wish => Assert.False(wish.Rolled));
        Assert.Empty(GenusInsightDockedRenderer.Wishes(snapshot with { OverlayWishes = null }, "cogni", slot, "en"));
    }

    [Fact]
    public void WishNamesAlwaysStayInsideTheirRowAndMissingRoomIsCounted()
    {
        static float Measure(string text, float size) => text.Length * size * .55f;
        (string, bool)[] many = [.. Enumerable.Range(1, 7).Select(index => ("Weapon Damage Boost " + index, false))];
        // Only the check mark changes with a roll; neither the order nor the size of the alternatives does.
        var open = GenusInsightDockedRenderer.WishLines([("Max Attack", false), ("Critical Hit", false), ("PvE Accuracy", false)], 300, Measure);
        var hit = GenusInsightDockedRenderer.WishLines([("Max Attack", false), ("Critical Hit", true), ("PvE Accuracy", false)], 300, Measure);
        Assert.Equal(["Max Attack", "Critical Hit", "PvE Accuracy"], open.Lines);
        Assert.Equal(["Max Attack", "✓ Critical Hit", "PvE Accuracy"], hit.Lines); Assert.Equal(open.Size, hit.Size);
        // Four names share lines; a hit is checked inside its line and moves nothing.
        (string Label, bool)[] four = [("HP", false), ("MP", false), ("Max Attack", false), ("Critical Hit", false)];
        foreach (var width in new[] { 170f, 230f, 300f })
        {
            var before = GenusInsightDockedRenderer.WishLines(four, width, Measure);
            for (var rolled = 0; rolled < 4; rolled++)
            {
                var after = GenusInsightDockedRenderer.WishLines([.. four.Select((wish, index) => (wish.Label, index == rolled))], width, Measure);
                Assert.Equal(before.Size, after.Size); Assert.Equal(before.Lines, after.Lines.Select(line => line.Replace("✓ ", "")));
                Assert.Contains("✓ " + four[rolled].Label, string.Join("|", after.Lines));
            }
        }
        // Without room for all, a hidden wish that came true checks the count.
        (string, bool)[] wideMany = [.. Enumerable.Range(1, 7).Select(index => ("Weapon Damage Boost Number " + index, false))];
        var crowded = GenusInsightDockedRenderer.WishLines([.. wideMany, ("Critical Hit", true)], 300, Measure);
        Assert.Contains("✓ +", crowded.Lines[^1]); Assert.True(crowded.Lines.Count > 1);
        Assert.True(crowded.Lines.Count * crowded.Size * 1.22f <= 64);
        foreach (var width in new[] { 170f, 230f, 300f })
        {
            var (size, lines) = GenusInsightDockedRenderer.WishLines(many, width, Measure);
            Assert.True(lines.Count * size * 1.22f <= 64);
            Assert.All(lines, line => Assert.True(Measure(line, size) <= width));
            var shown = lines.SelectMany(line => line.Split("  ·  ")).ToArray();
            var hidden = shown.Where(word => word.StartsWith('+')).Sum(word => int.Parse(word));
            Assert.Equal(7, shown.Count(word => !word.StartsWith('+')) + hidden);
        }
    }

    [Fact]
    public void ANameWiderThanTheColumnIsShortenedAndHidesNoOtherWish()
    {
        static float Measure(string text, float size) => text.Length * size * .55f;
        const string wide = "Schadensresistenz (Waffenschaden)";
        var lines = GenusInsightDockedRenderer.WishLines([(wide, false), ("Angriff", false), ("Abwehr", false)], 170, Measure).Lines;
        Assert.All(lines, line => Assert.True(Measure(line, 13) <= 170));
        Assert.StartsWith("Schadensresistenz", lines[0]); Assert.Contains("…", lines[0]);
        Assert.Contains("Angriff", string.Join(" ", lines)); Assert.Contains("Abwehr", string.Join(" ", lines));
        var both = GenusInsightDockedRenderer.WishLines([(wide, true), ("Angriff", false)], 170, Measure).Lines;
        Assert.Equal("Angriff", both[1]);
        var rolled = both[0];
        Assert.StartsWith("✓ ", rolled); Assert.True(Measure(rolled, 13) <= 170);
        var many = GenusInsightDockedRenderer.WishLines([.. Enumerable.Range(1, 7).Select(index => (wide + index, false))], 170, Measure).Lines;
        Assert.Equal(7, many.Count(line => !line.StartsWith('+')) + many.Where(line => line.StartsWith('+')).Sum(int.Parse));
    }

    [Fact]
    public void EveryRollableStatHasANetworkBindingAndEveryBindingIsRollable()
    {
        var rollable = GenusInsightCatalog.Default.Slots.SelectMany(slot => slot.Options).Select(option => option.StatId).ToHashSet();
        Assert.Equal(rollable.Order(), NativeStatDisplayBindings.Stats.Values.Order());
    }

    [Theory]
    [InlineData(.9375)] [InlineData(1)] [InlineData(1.0625)] [InlineData(1.125)] [InlineData(1.25)]
    public void MetersFollowTheGameListAtEveryUiScaleAndWindow(double uiScale)
    {
        foreach (var window in new Rectangle[] { new(0, 0, 2560, 1440), new(100, 50, 1920, 1080), new(-2560, 0, 2560, 1080), new(0, 0, 5120, 1440) })
        {
            var placement = new GenusMenuPlacement(window, uiScale, true);
            var bounds = GenusInsightDockedRenderer.Bounds(placement);
            var unit = window.Height / 1440d * uiScale;
            Assert.True(window.Contains(bounds));
            for (var slot = 1; slot <= 9; slot++)
            {
                var bar = GenusInsightDockedRenderer.Bar(placement, slot);
                Assert.True(bounds.Contains(Rectangle.Round(bar)));
                // Below the game's text and above its separator line.
                var separator = window.Top + (445.6 + 65.65 * (slot - 1)) * unit;
                Assert.InRange((separator - bar.Bottom) / unit, 5, 12);
                Assert.InRange((separator - bar.Top) / unit, 10, 18);
            }
            using var image = GenusInsightDockedRenderer.Render(Example, placement);
            Assert.Equal(bounds.Size, image.Size);
        }
    }

    [Fact]
    public void APendingSelectionKeepsWishesAndCaptionsButShowsNoOldRoll()
    {
        var placement = new GenusMenuPlacement(new(0, 0, 1280, 720), 1, true);
        var pending = Example with { OverlaySelectionPending = true, ViewedBoard = null, SelectedGenus = null };
        using var live = GenusInsightDockedRenderer.Render(Example, placement);
        using var image = GenusInsightDockedRenderer.Render(pending, placement, shownGenus: "cogni", spinner: .25f);
        using var turned = GenusInsightDockedRenderer.Render(pending, placement, shownGenus: "cogni", spinner: .75f);
        using var stale = GenusInsightDockedRenderer.Render(pending with { ViewedBoard = Example.ViewedBoard }, placement, shownGenus: "cogni", spinner: .25f);
        // 1440p units from the right edge and top; the image begins at 960/340.
        Rectangle Part(double left, double right, double top, double bottom) => Rectangle.FromLTRB((int)((960 - left) / 2), (int)((top - 340) / 2),
            (int)((960 - right) / 2), (int)((bottom - 340) / 2));
        static int[] Pixels(Bitmap bitmap, Rectangle part) => [.. from y in Enumerable.Range(part.Top, part.Height)
            from x in Enumerable.Range(part.Left, part.Width) select bitmap.GetPixel(x, y).ToArgb()];
        var captions = Part(950, 560, 345, 372);
        Assert.Contains(Pixels(image, captions), pixel => pixel != 0);
        Assert.Equal(Pixels(live, captions), Pixels(image, captions));
        // Slot 1 of the example has no wish that came true, so its names do not change at all.
        var names = Part(950, 650, 382, 442);
        Assert.Contains(Pixels(image, names), pixel => pixel != 0);
        Assert.Equal(Pixels(live, names), Pixels(image, names));
        var values = Part(640, 30, 382, 980);
        Assert.NotEqual(Pixels(image, values), Pixels(turned, values));
        Assert.Equal(Pixels(image, new(System.Drawing.Point.Empty, image.Size)), Pixels(stale, new(System.Drawing.Point.Empty, stale.Size)));
    }

    [Fact]
    public void AnotherCategoryNeverShowsTheWishesOfTheFormerOne()
    {
        var placement = new GenusMenuPlacement(new(0, 0, 1280, 720), 1, true);
        var pending = Example with { OverlaySelectionPending = true, ViewedBoard = null, SelectedGenus = null };
        using var former = GenusInsightDockedRenderer.Render(pending, placement, shownGenus: "cogni");
        using var read = GenusInsightDockedRenderer.Render(pending with { ReadGenus = "fera" }, placement, shownGenus: "cogni");
        using var fera = GenusInsightDockedRenderer.Render(pending with { SelectedGenus = "fera" }, placement, shownGenus: "cogni");
        static int[] All(Bitmap image) => [.. from y in Enumerable.Range(0, image.Height) from x in Enumerable.Range(0, image.Width) select image.GetPixel(x, y).ToArgb()];
        Assert.Equal(All(fera), All(read)); Assert.NotEqual(All(former), All(read));
    }

    [Fact]
    public void ALockedSlotDimsAllItsWishesAndStaysDimmedWhileARollIsRead()
    {
        var placement = new GenusMenuPlacement(new(0, 0, 2560, 1440), 1, true);
        var slots = Example.ViewedBoard!.Slots;
        // One wish that came true and one that did not, in two neighbouring slots; only the first one is locked.
        var wishes = new HashSet<GenusInsightFavoriteKey>();
        foreach (var slot in slots.Where(slot => slot.Slot is 2 or 3))
        {
            wishes.Add(new("cogni", slot.Slot, slot.StatId!));
            wishes.Add(new("cogni", slot.Slot, GenusInsightCatalog.Default.Options("cogni", slot.Slot).First(option => option.StatId != slot.StatId).StatId));
        }
        var snapshot = Example with { OverlayWishes = wishes, ViewedBoard = Example.ViewedBoard with { Slots = [.. slots.Select(slot => slot with { IsLocked = slot.Slot == 2 })] } };
        using var live = GenusInsightDockedRenderer.Render(snapshot, placement);
        using var pending = GenusInsightDockedRenderer.Render(snapshot with { OverlaySelectionPending = true, ViewedBoard = null }, placement,
            shownGenus: "cogni", spinner: .25f, shownLocks: new HashSet<byte> { 2 });
        using var unknown = GenusInsightDockedRenderer.Render(snapshot with { OverlaySelectionPending = true, ViewedBoard = null }, placement,
            shownGenus: "cogni", spinner: .25f);
        // Brightest text pixel of one row in the wish column.
        static int Brightest(Bitmap image, int slot)
        {
            var bottom = (int)(445.6 + 65.65 * (slot - 1) - 340);
            return (from y in Enumerable.Range(bottom - 64, 60) from x in Enumerable.Range(0, 320)
                let pixel = image.GetPixel(x, y) where pixel.A == 255 select (int)pixel.R).DefaultIfEmpty().Max();
        }
        Assert.InRange(Brightest(live, 2), 60, 130); Assert.InRange(Brightest(live, 3), 200, 255);
        Assert.InRange(Brightest(pending, 2), 60, 100); Assert.InRange(Brightest(pending, 3), 190, 255);
        Assert.InRange(Brightest(unknown, 2), 190, 255);
    }

    [Fact]
    public void TheUserImageYieldsTheSmallestUiScaleAndTheOpenRollList()
    {
        using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "genus-menu", "en-2026-12-25-uiscale-very-small.png"));
        Assert.False(image.Empty());
        var found = new GenusMenuDetector().Detect(image);
        Assert.Equal(("fera", (byte?)1, .9375, (bool?)true), (found?.Genus, found?.ViewedPreset, found?.UiScale ?? 0, found?.RollListShown));

        // The other tab: swap the two labels, everything else stays.
        const double scale = .9375 * .5;
        Rect Label(double fromRight) => new((int)(1280 - (fromRight + 95) * scale), (int)(214 * scale), (int)(190 * scale), (int)(30 * scale));
        using var info = new Mat(image, Label(425)).Clone();
        using var effects = new Mat(image, Label(161)).Clone();
        using (var target = new Mat(image, Label(425))) effects.CopyTo(target);
        using (var target = new Mat(image, Label(161))) info.CopyTo(target);
        Assert.False(new GenusMenuDetector().Detect(image)?.RollListShown);
    }

    [Theory]
    [InlineData("very-small", "fera", .9375)] [InlineData("small", "cogni", 1)] [InlineData("medium", "cogni", 1.0625)]
    [InlineData("large", "cogni", 1.125)] [InlineData("very-large", "cogni", 1.25)]
    public void EveryUiSizeOfTheGameIsRecognizedOnUserImages(string size, string genus, double uiScale)
    {
        using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "genus-menu", $"en-2026-12-25-uiscale-{size}.png"));
        Assert.False(image.Empty());
        var detector = new GenusMenuDetector();
        var found = detector.Detect(image);
        Assert.Equal((genus, (byte?)1, uiScale, (bool?)true, "complete"),
            (found?.Genus, found?.ViewedPreset, found?.UiScale ?? 0, found?.RollListShown, detector.LastStage));
        // The next frame uses the remembered pattern and must read the same.
        Assert.Equal(found, detector.Detect(image));
    }

    [Theory]
    [InlineData(.93, .9375)] [InlineData(.96, .9375)] [InlineData(1.01, 1)] [InlineData(1.07, 1.0625)] [InlineData(1.12, 1.125)]
    [InlineData(1.24, 1.25)] [InlineData(.8, .8)] [InlineData(1.4, 1.4)]
    public void MeasuredScalesSnapOnlyToANearbySupportedStep(double measured, double expected) =>
        Assert.Equal(expected, GenusMenuDetector.UiScale(measured), 6);
}
