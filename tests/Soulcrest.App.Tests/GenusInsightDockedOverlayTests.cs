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
    public void WishesOfASlotPutTheRolledOneFirstAndIgnoreOtherSlots()
    {
        var slot = Slot("cogni", 1, "PvEAddDamage", 4, 16);
        var other = GenusInsightCatalog.Default.Options("cogni", 1).First(option => option.StatId != slot.StatId).StatId;
        var snapshot = Example with { OverlayWishes = new HashSet<GenusInsightFavoriteKey> { new("cogni", 1, other), new("cogni", 1, "PvEAddDamage"), new("fera", 1, "PvEAddDamage") } };
        Assert.Equal([true, false], GenusInsightDockedRenderer.Wishes(snapshot, "cogni", slot, "en").Select(wish => wish.Rolled));
        Assert.All(GenusInsightDockedRenderer.Wishes(snapshot, "cogni", slot with { IsCurrent = false }, "en"), wish => Assert.False(wish.Rolled));
        Assert.Empty(GenusInsightDockedRenderer.Wishes(snapshot with { OverlayWishes = null }, "cogni", slot, "en"));
    }

    [Fact]
    public void WishNamesAlwaysStayInsideTheirRowAndMissingRoomIsCounted()
    {
        static float Measure(string text, float size) => text.Length * size * .55f;
        (string, bool)[] many = [.. Enumerable.Range(1, 7).Select(index => ("Weapon Damage Boost " + index, false))];
        Assert.Equal(["✓ Critical Hit"], GenusInsightDockedRenderer.WishLines([("Critical Hit", true), .. many], 300, Measure).Lines);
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
        var rolled = Assert.Single(GenusInsightDockedRenderer.WishLines([(wide, true), ("Angriff", false)], 170, Measure).Lines);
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
    public void APendingSelectionDrawsNothingNextToTheNewGameList()
    {
        var placement = new GenusMenuPlacement(new(0, 0, 1280, 720), 1, true);
        using var image = GenusInsightDockedRenderer.Render(Example with { OverlaySelectionPending = true }, placement);
        for (var y = 0; y < image.Height; y += 2) for (var x = 0; x < image.Width; x += 2) Assert.Equal(0, image.GetPixel(x, y).A);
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
