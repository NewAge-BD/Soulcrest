using OpenCvSharp;
using Soulcrest.Ocr.Shop;
using static Soulcrest.Testing.MerchantShopFixture;
using Xunit;
using Point = OpenCvSharp.Point;
using Size = OpenCvSharp.Size;

namespace Soulcrest.Ocr.Tests;

/// <summary>Procedurally drawn shop geometry; no game screenshots, item artwork or OCR fixtures.</summary>
public sealed class MerchantCardLocatorTests
{
    [Theory]
    [InlineData(.9375)]
    [InlineData(1)]
    [InlineData(1.0625)]
    [InlineData(1.125)]
    [InlineData(1.25)]
    public void FindsAllTenPriceButtonsAcrossTheFiveUiScales(double scale)
    {
        using var image = CreateShop(scale);
        var anchors = MerchantCardLocator.Find(image);
        Assert.Equal(10, anchors.Count);
        for (var index = 0; index < anchors.Count; index++)
        {
            var anchor = anchors[index];
            var price = PriceCenter(index, scale);
            Assert.Equal(index, anchor.SlotIndex);
            Assert.InRange(Math.Abs(anchor.PriceBounds.X + anchor.PriceBounds.Width / 2.0 - price.X), 0, 4);
            Assert.InRange(Math.Abs(anchor.PriceBounds.Y + anchor.PriceBounds.Height / 2.0 - price.Y), 0, 4);
            Assert.InRange(anchor.PriceBounds.Width, 142 * scale, 150 * scale);
            Assert.InRange(anchor.Scale, scale * .96, scale * 1.04);
            Assert.InRange(anchor.Confidence, .72, 1);
        }
    }

    [Theory]
    [InlineData(.9375)]
    [InlineData(1)]
    [InlineData(1.0625)]
    [InlineData(1.125)]
    [InlineData(1.25)]
    public void AKnownUiSizeFindsTheSameCardsAndOnlyThere(double scale)
    {
        using var image = CreateShop(scale);
        AssertSameGeometry(MerchantCardLocator.Find(image), MerchantCardLocator.Find(image, null, scale));
        foreach (var other in new[] { .9375, 1, 1.0625, 1.125, 1.25 }.Where(size => size != scale))
            Assert.Empty(MerchantCardLocator.Find(image, null, other));
        using var moved = CreateShop(scale, layoutOffsetX: 70);
        Assert.Empty(MerchantCardLocator.Find(moved, null, scale));
        using var priceless = CreateShop(scale, missingPrice: 4);
        Assert.Empty(MerchantCardLocator.Find(priceless, null, scale));
    }

    [Fact]
    public void AKnownUiSizeIgnoresSealsElsewhereInThePicture()
    {
        using var image = CreateShop(1);
        var expected = MerchantCardLocator.Find(image);
        AddSealClutter(image, right: true);
        Assert.Empty(MerchantCardLocator.Find(image));
        AssertSameGeometry(expected, MerchantCardLocator.Find(image, null, 1));
    }

    [Fact]
    public void AWindowWiderThanMeasuredKeepsTheFreeSearch()
    {
        using var shop = CreateShop(1);
        using var wide = new Mat(1440, 3440, MatType.CV_8UC3, Scalar.All(18));
        using (var target = new Mat(wide, new Rect(200, 0, 2560, 1440))) shop.CopyTo(target);
        AssertSameGeometry(MerchantCardLocator.Find(wide), MerchantCardLocator.Find(wide, null, 1));
        Assert.Equal(10, MerchantCardLocator.Find(wide, null, 1).Count);
    }

    [Fact]
    public void TheLargestUiSizeIsReadFromAUserPicture()
    {
        using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "ui-size", "merchant-larger.png"));
        var anchors = MerchantCardLocator.Find(image, null, 1.25);
        Assert.Equal(10, anchors.Count);
        Assert.InRange(anchors[0].Scale, .93, .945);
        AssertSameGeometry(MerchantCardLocator.Find(image), anchors);
        Assert.Empty(MerchantCardLocator.Find(image, null, 1.125));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void SupportsGrayscaleBgrAndBgraWithoutMutatingTheInput(int channels)
    {
        using var color = CreateShop(1);
        using var image = new Mat();
        if (channels == 3) color.CopyTo(image);
        else Cv2.CvtColor(color, image, channels == 1 ? ColorConversionCodes.BGR2GRAY : ColorConversionCodes.BGR2BGRA);
        using var before = image.Clone();
        Assert.Equal(10, MerchantCardLocator.Find(image).Count);
        Assert.Equal(0, Cv2.Norm(before, image, NormTypes.INF));
    }

    [Theory]
    [InlineData(.5)]
    [InlineData(.75)]
    public void CoordinatesFollowTheActualImageResolution(double frameScale)
    {
        using var full = CreateShop(1);
        using var reduced = new Mat();
        Cv2.Resize(full, reduced, new Size(), frameScale, frameScale, InterpolationFlags.Area);
        var anchors = MerchantCardLocator.Find(reduced);
        Assert.Equal(10, anchors.Count);
        for (var slot = 0; slot < 10; slot++)
        {
            var price = PriceCenter(slot, 1);
            Assert.InRange(Math.Abs(anchors[slot].PriceBounds.X + anchors[slot].PriceBounds.Width / 2.0 - price.X * frameScale), 0, 4);
            Assert.InRange(Math.Abs(anchors[slot].PriceBounds.Y + anchors[slot].PriceBounds.Height / 2.0 - price.Y * frameScale), 0, 4);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CardArtworkAndWhiteHoverFramesDoNotChangeTheAnchors(bool whiteHover)
    {
        using var image = CreateShop(1, whiteHover: whiteHover);
        // Arbitrary different contents stand in for pets, non-pets, ownership labels and sold-out bands.
        for (var index = 0; index < 10; index++)
        {
            var seal = SealCenter(index, 1);
            Cv2.Circle(image, new Point(seal.X, seal.Y + 120), 36, new Scalar(index * 17, 30, 180 - index * 10), -1);
            if (index % 2 == 0)
                Cv2.Rectangle(image, new Rect(seal.X - 70, seal.Y + 170, 140, 22), new Scalar(35, 35, 35), -1);
        }
        var anchors = MerchantCardLocator.Find(image);
        Assert.Equal(10, anchors.Count);
        Assert.Equal(Enumerable.Range(0, 10), anchors.Select(anchor => anchor.SlotIndex));
    }

    [Fact]
    public void TwoFaintSealsAreAllowedOnlyWhileEveryCardAndPriceRemainVerified()
    {
        using var image = CreateShop(1, missingSeals: [6, 8]);
        Assert.Equal(10, MerchantCardLocator.Find(image).Count);
        var price = PriceCenter(8, 1);
        Cv2.Rectangle(image, new Rect(price.X - 80, price.Y - 20, 160, 40), Scalar.All(18), -1);
        Assert.Empty(MerchantCardLocator.Find(image));
    }

    [Fact]
    public void ThreeMissingSealsNeverProduceAnAssumedTenCardLayout()
    {
        using var image = CreateShop(1, missingSeals: [6, 7, 8]);
        Assert.Empty(MerchantCardLocator.Find(image));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void OneMissingPriceRejectsTheEntireLayout(int slot)
    {
        using var image = CreateShop(1, missingPrice: slot);
        Assert.Empty(MerchantCardLocator.Find(image));
    }

    [Fact]
    public void PriceButtonsAndSealsWithoutTheCardFramesAreInsufficient()
    {
        using var image = CreateShop(1, frames: false);
        Assert.Empty(MerchantCardLocator.Find(image));
    }

    [Fact]
    public void ClosingTheShopDoesNotRetainThePreviousResult()
    {
        using var image = CreateShop(1);
        Assert.Equal(10, MerchantCardLocator.Find(image).Count);
        image.SetTo(Scalar.All(18));
        Assert.Empty(MerchantCardLocator.Find(image));
    }

    [Fact]
    public void UnrelatedBoxesAndAClippedOrDistortedShopFailClosed()
    {
        using var boxes = new Mat(1440, 2560, MatType.CV_8UC3, Scalar.All(18));
        for (var index = 0; index < 10; index++)
            Cv2.Rectangle(boxes, new Rect(180 + index * 200, 350 + index % 2 * 320, 36, 36), Scalar.All(160), 2);
        Assert.Empty(MerchantCardLocator.Find(boxes));
        using var full = CreateShop(1);
        using var clipped = new Mat(full, new Rect(0, 0, 2560, 1000));
        Assert.Empty(MerchantCardLocator.Find(clipped));
        using var distorted = new Mat();
        Cv2.Resize(full, distorted, new Size(), 1.15, 1, InterpolationFlags.Linear);
        Assert.Empty(MerchantCardLocator.Find(distorted));
    }

    [Fact]
    public void EmptyAndUnsupportedPixelFormatsReturnNoAnchors()
    {
        using var empty = new Mat();
        using var floating = new Mat(1440, 2560, MatType.CV_32FC3, Scalar.All(0));
        using var twoChannels = new Mat(100, 160, MatType.CV_8UC2, Scalar.All(0));
        Assert.Empty(MerchantCardLocator.Find(empty));
        Assert.Empty(MerchantCardLocator.Find(floating));
        Assert.Empty(MerchantCardLocator.Find(twoChannels));
    }

    [Fact]
    public void ReducedSealQuantizationCanUseOneSharedPixelCorrection()
    {
        using var original = CreateShop(.9375, sealOffsetY: 4);
        using var reduced = new Mat();
        Cv2.Resize(original, reduced, new Size(), .75, .75, InterpolationFlags.Area);
        var anchors = MerchantCardLocator.Find(reduced);
        Assert.Equal(10, anchors.Count);
        for (var slot = 0; slot < anchors.Count; slot++)
        {
            var price = PriceCenter(slot, .9375);
            Assert.Equal(slot, anchors[slot].SlotIndex);
            Assert.InRange(Math.Abs(anchors[slot].PriceBounds.X + anchors[slot].PriceBounds.Width / 2d - price.X * .75), 0, 3);
            Assert.InRange(Math.Abs(anchors[slot].PriceBounds.Y + anchors[slot].PriceBounds.Height / 2d - price.Y * .75), 0, 3);
            Assert.InRange(anchors[slot].Scale, .9375 * .75 * .96, .9375 * .75 * 1.04);
        }
    }

    [Fact]
    public void ADisplacementBeyondTheSinglePixelCorrectionStillFailsClosed()
    {
        using var original = CreateShop(.9375, sealOffsetY: 5);
        using var reduced = new Mat();
        Cv2.Resize(original, reduced, new Size(), .75, .75, InterpolationFlags.Area);
        Assert.Empty(MerchantCardLocator.Find(reduced));
    }

    [Fact]
    public void TinyGapsInReducedSealsCanBeRepairedWithoutChangingPriceOrSideThresholds()
    {
        using var reduced = ReducedShopWithTinySealGaps();
        var anchors = MerchantCardLocator.Find(reduced);
        Assert.Equal(10, anchors.Count);
        Assert.All(anchors, anchor => Assert.InRange(anchor.Confidence, .72, 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void SealGapRepairAndTranslationCannotReplaceAMissingRawPrice(int slot)
    {
        using var reduced = ReducedShopWithTinySealGaps();
        var price = PriceCenter(slot, .9375);
        var center = new Point((int)Math.Round(price.X * .75), (int)Math.Round(price.Y * .75));
        Cv2.Rectangle(reduced, new Rect(center.X - 60, center.Y - 16, 120, 32), Scalar.All(18), -1);
        Assert.Empty(MerchantCardLocator.Find(reduced));
    }

    [Fact]
    public void ThreeMissingReducedSealsRemainInsufficientAfterGapRepair()
    {
        using var reduced = ReducedShopWithTinySealGaps(missingSeals: [6, 7, 8]);
        Assert.Empty(MerchantCardLocator.Find(reduced));
    }

    [Fact]
    public void SealGapRepairIsNotAppliedToAWideImage()
    {
        using var reduced = ReducedShopWithTinySealGaps();
        using var wide = new Mat(reduced.Height, 2560, MatType.CV_8UC3, Scalar.All(18));
        using var target = new Mat(wide, new Rect(0, 0, reduced.Width, reduced.Height));
        reduced.CopyTo(target);
        Assert.Empty(MerchantCardLocator.Find(wide));
    }
    [Fact]
    public void FineAntialiasedSealCornersAt720pAreNormalizedOnceWithoutChangingInput()
    {
        using var image = FineSealsAt720p();
        using var before = image.Clone();
        var anchors = MerchantCardLocator.Find(image);
        Assert.Equal(10, anchors.Count);
        for (var slot = 0; slot < anchors.Count; slot++)
        {
            var price = PriceCenter(slot, .9375);
            Assert.Equal(slot, anchors[slot].SlotIndex);
            Assert.InRange(Math.Abs(anchors[slot].PriceBounds.X + anchors[slot].PriceBounds.Width / 2d - price.X * .5), 0, 2);
            Assert.InRange(Math.Abs(anchors[slot].PriceBounds.Y + anchors[slot].PriceBounds.Height / 2d - price.Y * .5), 0, 2);
            Assert.InRange(anchors[slot].Scale, .9375 * .5 * .96, .9375 * .5 * 1.04);
            Assert.InRange(anchors[slot].Confidence, .72, 1);
        }
        Assert.Equal(0, Cv2.Norm(before, image, NormTypes.INF));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void LowResolutionNormalizationCannotReplaceAMissingRawPrice(int slot)
    {
        using var image = FineSealsAt720p();
        var price = PriceCenter(slot, .9375);
        var center = new Point((int)Math.Round(price.X * .5), (int)Math.Round(price.Y * .5));
        Cv2.Rectangle(image, new Rect(center.X - 40, center.Y - 12, 80, 24), Scalar.All(18), -1);
        Assert.Empty(MerchantCardLocator.Find(image));
    }

    [Fact]
    public void LowResolutionNormalizationCannotReplaceAMissingRawCardSide()
    {
        using var image = FineSealsAt720p();
        var seal = SealCenter(0, .9375);
        var left = (int)Math.Round((seal.X - (int)Math.Round(106 * .9375)) * .5);
        var top = (int)Math.Round(seal.Y * .5) + 5;
        var height = (int)Math.Round(250 * .9375 * .5) - 10;
        Cv2.Rectangle(image, new Rect(left - 6, top, 12, height), Scalar.All(18), -1);
        Assert.Empty(MerchantCardLocator.Find(image));
    }

    [Fact]
    public void LowResolutionNormalizationStillRequiresEightIndependentSeals()
    {
        using var image = FineSealsAt720p(missingSeals: [6, 7, 8]);
        Assert.Empty(MerchantCardLocator.Find(image));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    public void PreferredGeometryIsRevalidatedWithoutFollowingSealQuantizationOrHover(bool whiteHover, int sealOffset)
    {
        using var original = CreateShop(1);
        var previous = MerchantCardLocator.Find(original);
        Assert.Equal(10, previous.Count);
        using var current = CreateShop(1, whiteHover: whiteHover, sealOffsetY: sealOffset);
        using var before = current.Clone();

        var anchors = MerchantCardLocator.Find(current, Enumerable.Reverse(previous).ToArray());

        AssertSameGeometry(previous, anchors);
        Assert.All(anchors, anchor => Assert.InRange(anchor.Confidence, .72, 1));
        Assert.Equal(0, Cv2.Norm(before, current, NormTypes.INF));
    }

    [Fact]
    public void AFalseOrInconsistentPreferredLayoutFallsBackToTheCurrentImage()
    {
        using var image = CreateShop(1);
        var expected = MerchantCardLocator.Find(image);
        Assert.Equal(10, expected.Count);
        var moved = expected.Select(anchor => anchor with
        {
            PriceBounds = new Rect(anchor.PriceBounds.X + 40, anchor.PriceBounds.Y + 25,
                anchor.PriceBounds.Width, anchor.PriceBounds.Height)
        }).ToArray();
        var scaled = expected.Select(anchor => anchor with { Scale = anchor.Scale * 1.25 }).ToArray();
        var inconsistent = expected.ToArray();
        var price = inconsistent[7].PriceBounds;
        inconsistent[7] = inconsistent[7] with { PriceBounds = new Rect(price.X + 20, price.Y, price.Width, price.Height) };
        var duplicate = expected.ToArray();
        duplicate[9] = duplicate[0];
        foreach (var prior in new IReadOnlyList<MerchantCardAnchor>[] { moved, scaled, inconsistent, duplicate, expected.Take(9).ToArray() })
            AssertSameGeometry(expected, MerchantCardLocator.Find(image, prior));
    }

    [Theory]
    [InlineData(1, 20, 12)]
    [InlineData(1.125, 0, 0)]
    public void ARealCardMoveOrScaleChangeIsDetectedInsteadOfReusingThePreferredLayout(double scale, int x, int y)
    {
        using var original = CreateShop(1);
        var previous = MerchantCardLocator.Find(original);
        Assert.Equal(10, previous.Count);
        using var current = CreateShop(scale, layoutOffsetX: x, layoutOffsetY: y);
        var expected = MerchantCardLocator.Find(current);

        var anchors = MerchantCardLocator.Find(current, previous);

        AssertSameGeometry(expected, anchors);
        Assert.NotEqual(previous[0].PriceBounds, anchors[0].PriceBounds);
    }

    [Fact]
    public void PreferredGeometryStillRequiresEightIndependentCurrentSeals()
    {
        using var original = CreateShop(1);
        var previous = MerchantCardLocator.Find(original);
        Assert.Equal(10, previous.Count);
        using var eight = CreateShop(1, missingSeals: [6, 7]);
        AssertSameGeometry(previous, MerchantCardLocator.Find(eight, previous));
        using var seven = CreateShop(1, missingSeals: [6, 7, 8]);
        Assert.Empty(MerchantCardLocator.Find(seven, previous));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void PreferredGeometryCannotReplaceOneMissingRawPrice(int slot)
    {
        using var original = CreateShop(1);
        var previous = MerchantCardLocator.Find(original);
        Assert.Equal(10, previous.Count);
        using var current = CreateShop(1, missingPrice: slot);
        Assert.Empty(MerchantCardLocator.Find(current, previous));
    }

    [Fact]
    public void PreferredGeometryCannotReplaceOneMissingRawCardSide()
    {
        using var original = CreateShop(1);
        var previous = MerchantCardLocator.Find(original);
        Assert.Equal(10, previous.Count);
        using var current = CreateShop(1);
        var seal = SealCenter(0, 1);
        Cv2.Rectangle(current, new Rect(seal.X - 111, seal.Y + 40, 10, 220), Scalar.All(18), -1);
        Assert.Empty(MerchantCardLocator.Find(current, previous));
    }

    [Fact]
    public void PreferredGeometryCannotBridgeAPurchaseDialogAndCanBeRevalidatedAfterDismissal()
    {
        using var shop = CreateShop(1);
        var previous = MerchantCardLocator.Find(shop);
        Assert.Equal(10, previous.Count);
        using var dialog = shop.Clone();
        Cv2.Rectangle(dialog, new Rect(750, 300, 850, 760), Scalar.All(35), -1);
        Assert.Empty(MerchantCardLocator.Find(dialog, previous));
        AssertSameGeometry(previous, MerchantCardLocator.Find(shop, previous));
    }

    [Fact]
    public void APreferredSmallLayoutStillUsesTheUnchangedNormalizationAndMissingEdgeChecks()
    {
        using var image = FineSealsAt720p();
        var previous = MerchantCardLocator.Find(image);
        Assert.Equal(10, previous.Count);
        AssertSameGeometry(previous, MerchantCardLocator.Find(image, previous));
        var price = PriceCenter(0, .9375);
        var center = new Point((int)Math.Round(price.X * .5), (int)Math.Round(price.Y * .5));
        Cv2.Rectangle(image, new Rect(center.X - 40, center.Y - 12, 80, 24), Scalar.All(18), -1);
        Assert.Empty(MerchantCardLocator.Find(image, previous));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreferredGeometryRevalidatesItsOwnSealsDespiteMoreThanFortyEightUnrelatedCandidates(bool right)
    {
        using var original = CreateShop(1);
        var previous = MerchantCardLocator.Find(original);
        Assert.Equal(10, previous.Count);
        using var current = original.Clone();
        AddSealClutter(current, right);
        using var before = current.Clone();

        // User report 2026-10-20: clutter on either side changes contour enumeration order.
        // The unbounded free fit remains forbidden; a prior still needs all current shop evidence.
        Assert.Empty(MerchantCardLocator.Find(current));
        AssertSameGeometry(previous, MerchantCardLocator.Find(current, previous));
        Assert.Equal(0, Cv2.Norm(before, current, NormTypes.INF));
    }

    [Theory]
    [InlineData("price", false)]
    [InlineData("price", true)]
    [InlineData("side", false)]
    [InlineData("side", true)]
    [InlineData("seven-seals", false)]
    [InlineData("seven-seals", true)]
    [InlineData("closed", false)]
    [InlineData("closed", true)]
    [InlineData("dialog", false)]
    [InlineData("dialog", true)]
    [InlineData("false-prior", false)]
    [InlineData("false-prior", true)]
    public void PreferredClutterSearchCannotReplaceMissingCurrentEvidenceOrValidateAFalsePrior(string change, bool right)
    {
        using var original = CreateShop(1);
        var previous = MerchantCardLocator.Find(original);
        Assert.Equal(10, previous.Count);
        using var current = CreateShop(1, missingSeals: change == "seven-seals" ? [6, 7, 8] : null);
        if (change == "price")
        {
            var price = PriceCenter(4, 1);
            Cv2.Rectangle(current, new Rect(price.X - 80, price.Y - 20, 160, 40), Scalar.All(18), -1);
        }
        else if (change == "side")
        {
            var seal = SealCenter(0, 1);
            Cv2.Rectangle(current, new Rect(seal.X - 111, seal.Y + 40, 10, 220), Scalar.All(18), -1);
        }
        else if (change == "closed") current.SetTo(Scalar.All(18));
        else if (change == "dialog") Cv2.Rectangle(current, new Rect(750, 300, 850, 760), Scalar.All(35), -1);
        else if (change == "false-prior") previous = previous.Select(anchor => anchor with
        {
            PriceBounds = new Rect(anchor.PriceBounds.X + 35, anchor.PriceBounds.Y,
                anchor.PriceBounds.Width, anchor.PriceBounds.Height)
        }).ToArray();
        AddSealClutter(current, right);

        Assert.Empty(MerchantCardLocator.Find(current, previous));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedWholeLayoutRetriesSealRepairEvenWhenArtworkSuppliesEnoughUnrelatedCandidates(bool withPreferred)
    {
        using var original = CreateShop(.9375);
        using var reference = new Mat();
        Cv2.Resize(original, reference, new Size(), .75, .75, InterpolationFlags.Area);
        var previous = MerchantCardLocator.Find(reference);
        Assert.Equal(10, previous.Count);
        using var current = ReducedShopWithTinySealGaps();
        // Four broken seals leave six real candidates. Three unrelated boxes defeat a count-only retry.
        AddSealClutter(current, right: false, count: 3);

        var anchors = MerchantCardLocator.Find(current, withPreferred ? previous : null);

        Assert.Equal(10, anchors.Count);
        Assert.All(anchors, anchor => Assert.InRange(anchor.Confidence, .72, 1));
        if (withPreferred) AssertSameGeometry(previous, anchors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void RepairAfterMisleadingArtworkStillCannotReplaceAMissingRawPrice(int slot)
    {
        using var current = ReducedShopWithTinySealGaps();
        AddSealClutter(current, right: false, count: 3);
        var price = PriceCenter(slot, .9375);
        var center = new Point((int)Math.Round(price.X * .75), (int)Math.Round(price.Y * .75));
        Cv2.Rectangle(current, new Rect(center.X - 60, center.Y - 16, 120, 32), Scalar.All(18), -1);

        Assert.Empty(MerchantCardLocator.Find(current));
    }

    [Fact]
    public void RepairAfterMisleadingArtworkStillCannotSupplyAnEighthIndependentSeal()
    {
        using var current = ReducedShopWithTinySealGaps(missingSeals: [6, 7, 8]);
        AddSealClutter(current, right: false, count: 3);

        Assert.Empty(MerchantCardLocator.Find(current));
    }

    [Theory]
    [InlineData(.9375)]
    [InlineData(1)]
    [InlineData(1.0625)]
    [InlineData(1.125)]
    [InlineData(1.25)]
    public void SoldOutCardsWithDimSealsKeepTheLayoutAcrossTheFiveUiScales(double scale)
    {
        // User report 2026-12-28: the counters disappeared after several pets had been bought.
        foreach (var sold in new[] { new[] { 0, 4, 5, 6, 8 }, Enumerable.Range(0, 10).ToArray() })
        foreach (var frameScale in new[] { 1, .75 })
        for (var offset = 0; offset < 4; offset++) // Every sampling phase of the 1920-pixel analysis image.
        {
            using var full = CreateShop(scale, layoutOffsetX: offset, layoutOffsetY: offset);
            DimSoldOutSeals(full, scale, sold, offset, offset);
            using var image = new Mat();
            Cv2.Resize(full, image, new Size(), frameScale, frameScale, InterpolationFlags.Area);
            var anchors = MerchantCardLocator.Find(image);
            Assert.True(anchors.Count == 10, $"{sold.Length} sold out, frame scale {frameScale}, offset {offset}");
            for (var slot = 0; slot < 10; slot++)
            {
                var price = PriceCenter(slot, scale);
                var bounds = anchors[slot].PriceBounds;
                Assert.InRange(Math.Abs(bounds.X + bounds.Width / 2d - (price.X + offset) * frameScale), 0, 4);
                Assert.InRange(Math.Abs(bounds.Y + bounds.Height / 2d - (price.Y + offset) * frameScale), 0, 4);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void SoldOutSealsStillCannotReplaceAMissingRawPrice(int slot)
    {
        using var full = CreateShop(1, missingPrice: slot);
        DimSoldOutSeals(full, 1, Enumerable.Range(0, 10).ToArray());
        using var image = new Mat();
        Cv2.Resize(full, image, new Size(), .75, .75, InterpolationFlags.Area);
        Assert.Empty(MerchantCardLocator.Find(image));
    }

    [Fact]
    public void ABetterMatchingFalseAlignmentCannotHideTheVerifiedShop()
    {
        using var image = CreateShop(1, missingSeals: [6, 8]);
        var expected = MerchantCardLocator.Find(image);
        Assert.Equal(10, expected.Count);
        // Ten unrelated boxes repeat the shop's arrangement elsewhere, but without any price or card.
        for (var slot = 0; slot < 10; slot++)
        {
            var seal = SealCenter(slot, 1);
            Cv2.Rectangle(image, new Rect(seal.X + 32, seal.Y + 72, 36, 36), Scalar.All(145), 1);
        }
        AssertSameGeometry(expected, MerchantCardLocator.Find(image));
    }

    private static void AssertSameGeometry(IReadOnlyList<MerchantCardAnchor> expected,
        IReadOnlyList<MerchantCardAnchor> actual)
    {
        Assert.Equal(10, expected.Count);
        Assert.Equal(expected.Count, actual.Count);
        for (var index = 0; index < expected.Count; index++)
        {
            Assert.Equal(expected[index].SlotIndex, actual[index].SlotIndex);
            Assert.Equal(expected[index].PriceBounds, actual[index].PriceBounds);
            Assert.Equal(expected[index].Scale, actual[index].Scale);
        }
    }

    private static Mat FineSealsAt720p(int[]? missingSeals = null)
    {
        const double uiScale = .9375, frameScale = .5;
        using var original = CreateShop(uiScale);
        var reduced = new Mat();
        Cv2.Resize(original, reduced, new Size(), frameScale, frameScale, InterpolationFlags.Area);
        for (var slot = 0; slot < 10; slot++)
        {
            var seal = SealCenter(slot, uiScale);
            var center = new Point((int)Math.Round(seal.X * frameScale), (int)Math.Round(seal.Y * frameScale));
            Cv2.Rectangle(reduced, new Rect(center.X - 18, center.Y - 18, 36, 36), Scalar.All(18), -1);
            if (missingSeals?.Contains(slot) == true) continue;
            // Tiny antialiased clipped corners lose a closed, high-area contour at 720p.
            // A bounded linear normalization restores that contour without changing any shop edges.
            const int size = 17, corner = 4;
            var left = center.X - size / 2;
            var top = center.Y - size / 2;
            var right = left + size - 1;
            var bottom = top + size - 1;
            Point[] shape = [new(left + corner, top), new(right - corner, top), new(right, top + corner),
                new(right, bottom - corner), new(right - corner, bottom), new(left + corner, bottom),
                new(left, bottom - corner), new(left, top + corner)];
            Cv2.FillConvexPoly(reduced, shape, Scalar.All(28), LineTypes.AntiAlias);
            Cv2.Polylines(reduced, [shape], true, new Scalar(105, 135, 150), 1, LineTypes.AntiAlias);
        }
        return reduced;
    }
    private static Mat ReducedShopWithTinySealGaps(int[]? missingSeals = null)
    {
        const double uiScale = .9375, frameScale = .75;
        using var original = CreateShop(uiScale, missingSeals: missingSeals);
        var reduced = new Mat();
        Cv2.Resize(original, reduced, new Size(), frameScale, frameScale, InterpolationFlags.Area);
        for (var slot = 0; slot < 4; slot++)
        {
            var seal = SealCenter(slot, uiScale);
            var center = new Point((int)Math.Round(seal.X * frameScale), (int)Math.Round(seal.Y * frameScale));
            var top = center.Y - (int)Math.Round(36 * uiScale * frameScale) / 2;
            // Three analysis pixels interrupt the tiny seal's top contour. Repairing this gap
            // supplies only a candidate; the unchanged raw price and card-side edges remain mandatory.
            Cv2.Rectangle(reduced, new Rect(center.X - 1, top - 2, 3, 5), Scalar.All(18), -1);
        }
        return reduced;
    }

}
