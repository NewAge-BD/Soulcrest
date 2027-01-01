using System.Drawing;
using System.Diagnostics;
using OpenCvSharp;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class GenusMenuDetectorTests
{
    private static readonly string[] Genera = ["cogni", "fera", "natura", "varian", "special"];
    private static readonly Point2d[] Symbols = [new(94, -343), new(31, -172), new(0, 0), new(31, 172), new(94, 344)];
    private static readonly Point2d[] Wheel = [new(823, -362), new(657, -268), new(560, -104), new(560, 88),
        new(657, 250), new(823, 348), new(1011, 348), new(1175, 250), new(1270, 88)];

    [Theory]
    [InlineData("cogni", .6)] [InlineData("fera", .8)] [InlineData("natura", 1)]
    [InlineData("varian", 1.2)] [InlineData("special", 1.4)]
    public void FiveGlyphGeometryAndUniqueSelectedRingIdentifyTheCategoryAcrossUiScales(string genus, double scale)
    {
        using var frame = Menu(genus, scale);
        var found = new GenusMenuDetector().Detect(frame);
        Assert.NotNull(found); Assert.Equal(genus, found.Genus);
    }

    [Theory]
    [InlineData((byte)1, 3)] [InlineData((byte)2, 3)] [InlineData((byte)3, 3)]
    [InlineData((byte)1, 5)] [InlineData((byte)2, 5)] [InlineData((byte)3, 5)]
    [InlineData((byte)4, 5)] [InlineData((byte)5, 5)]
    public void SelectedPresetIsReadFromItsSquareFrameWithoutAnyDigit(byte preset, int presetCount)
    {
        using var frame = Menu("natura", preset: preset, presetCount: presetCount);
        Assert.Equal(preset, new GenusMenuDetector().Detect(frame)?.ViewedPreset);
        using var ambiguous = Menu("natura", preset: preset, secondPreset: (byte)(preset % presetCount + 1), presetCount: presetCount);
        Assert.Null(new GenusMenuDetector().Detect(ambiguous)?.ViewedPreset);
    }

    [Fact]
    public void DimUnanalyzedWheelRequiresTheConfirmedPresetBorder()
    {
        using var selected = Menu("cogni", preset: 5, presetCount: 5, dimWheel: true);
        var found = new GenusMenuDetector().Detect(selected);
        Assert.NotNull(found);
        Assert.Equal("cogni", found.Genus);
        Assert.Equal((byte)5, found.ViewedPreset);

        using var noSelection = Menu("cogni", preset: null, presetCount: 5, dimWheel: true);
        Assert.Null(new GenusMenuDetector().Detect(noSelection));
    }

    [Theory]
    [InlineData(2560, 1080)] [InlineData(3440, 1440)] [InlineData(3840, 1600)] [InlineData(5120, 1440)]
    [InlineData(1920, 1200)] [InlineData(1920, 1080)] [InlineData(2560, 1440)]
    public void WheelAndPresetsAreFoundAtTheirScreenAnchorsForEveryAspectRatio(int width, int height)
    {
        for (byte preset = 1; preset <= 5; preset++) AssertAnchored(width, height, preset, 1);
    }

    [Theory]
    [InlineData(.8)] [InlineData(.85)] [InlineData(.9)] [InlineData(.9375)] [InlineData(.95)] [InlineData(1.05)]
    [InlineData(1.0625)] [InlineData(1.1)] [InlineData(1.125)] [InlineData(1.2)] [InlineData(1.25)]
    public void WheelAndPresetsFollowTheirAnchorsForEveryUiScale(double uiScale)
    {
        // User images from 2026-12-25 use about 94 %: the parts shrink towards their own anchors, not towards the glyphs.
        AssertAnchored(2560, 1440, 1, uiScale);
        AssertAnchored(1920, 1080, 5, uiScale);
        AssertAnchored(2560, 1080, 4, uiScale);
    }

    private static void AssertAnchored(int width, int height, byte preset, double uiScale)
    {
        using var frame = AnchoredMenu("special", width, height, preset, uiScale: uiScale);
        var detector = new GenusMenuDetector();
        var found = detector.Detect(frame);
        Assert.NotNull(found);
        Assert.Equal("special", found.Genus);
        Assert.Equal(preset, found.ViewedPreset);
        Assert.Equal("complete", detector.LastStage);
    }

    [Theory]
    [InlineData(.9375)] [InlineData(1)] [InlineData(1.0625)] [InlineData(1.125)] [InlineData(1.25)]
    public void AnyTwoCoveredGlyphsKeepAnOpenMenuButAClosedMenuEndsAtOnce(double uiScale)
    {
        foreach (var (width, height) in new[] { (2560, 1440), (3440, 1440) })
        {
            using var open = AnchoredMenu("cogni", width, height, 2, uiScale: uiScale);
            using var closed = new Mat(open.Size(), open.Type(), Scalar.All(4));
            for (var covered = 1; covered < 5; covered++)
            {
                var detector = new GenusMenuDetector();
                Assert.Equal("cogni", detector.Detect(open)?.Genus);
                using var frame = open.Clone();
                foreach (var index in new[] { covered, covered % 4 + 1 })
                {
                    var unit = height / 1440d * uiScale;
                    var center = new OpenCvSharp.Point((int)((335 + Symbols[index].X) * unit), (int)(height / 2d + (65 + Symbols[index].Y) * unit));
                    Cv2.Circle(frame, center, (int)(50 * unit), Scalar.All(200), -1);
                }
                for (var repeat = 0; repeat < 3; repeat++)
                {
                    var kept = detector.Detect(frame);
                    Assert.Equal(("cogni", (byte?)2, uiScale), (kept?.Genus, kept?.ViewedPreset, kept?.UiScale ?? 0));
                }
                Assert.Null(new GenusMenuDetector().Detect(frame));
                Assert.Null(detector.Detect(closed));
                Assert.Null(detector.Detect(frame));
            }
        }
    }

    [Theory] // A slow computer once kept the closed menu: the wide search was not due again and the old layout survived.
    [InlineData(.9375, .2)] [InlineData(1.0625, .2)] [InlineData(1.25, .2)]
    [InlineData(.9375, 1.5)] [InlineData(1, 1.5)] [InlineData(1.0625, 1.5)] [InlineData(1.125, 1.5)] [InlineData(1.25, 1.5)]
    [InlineData(.9375, 3)] [InlineData(1.0625, 3)] [InlineData(1.25, 3)]
    public void AClosedMenuEndsNoMatterHowMuchTimePassedSinceTheLastFrame(double uiScale, double seconds)
    {
        var now = Stopwatch.GetTimestamp();
        using var open = AnchoredMenu("cogni", 2560, 1440, 2, uiScale: uiScale);
        using var closed = new Mat(open.Size(), open.Type(), Scalar.All(4));
        using var covered = open.Clone();
        foreach (var index in new[] { 1, 2 })
            Cv2.Circle(covered, new OpenCvSharp.Point((int)((335 + Symbols[index].X) * uiScale), (int)(720 + (65 + Symbols[index].Y) * uiScale)), (int)(50 * uiScale), Scalar.All(200), -1);
        var detector = new GenusMenuDetector(() => now);
        Assert.Equal("cogni", detector.Detect(open)?.Genus);
        Assert.Equal("cogni", detector.Detect(covered)?.Genus); // still proven by the remembered layout
        now += (long)(Stopwatch.Frequency * seconds);
        Assert.Null(detector.Detect(closed));
        Assert.Null(detector.Detect(covered));
        now += Stopwatch.Frequency * 3;
        Assert.Equal("cogni", detector.Detect(open)?.Genus); // opening it again is found as before
    }

    [Theory]
    [InlineData(.9375, "very-small")] [InlineData(1, "small")] [InlineData(1.0625, "medium")] [InlineData(1.125, "large")] [InlineData(1.25, "very-large")]
    public void AKnownUiSizeIsReadWithoutAnySearch(double uiScale, string picture)
    {
        using var user = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "genus-menu", $"en-2026-12-25-uiscale-{picture}.png"));
        Assert.False(user.Empty());
        var searched = new GenusMenuDetector().Detect(user);
        var known = new GenusMenuDetector().Detect(user, uiScale);
        Assert.NotNull(known);
        Assert.Equal((searched!.Genus, searched.ViewedPreset, uiScale, searched.RollListShown), (known.Genus, known.ViewedPreset, known.UiScale, known.RollListShown));
        foreach (var (width, height) in new[] { (1920, 1080), (2560, 1440), (3440, 1440), (3840, 2160) })
        {
            using var open = AnchoredMenu("fera", width, height, 3, uiScale: uiScale);
            using var closed = new Mat(open.Size(), open.Type(), Scalar.All(4));
            var detector = new GenusMenuDetector();
            Assert.Equal(("fera", (byte?)3, uiScale), (detector.Detect(open, uiScale)?.Genus, detector.Detect(open, uiScale)?.ViewedPreset, detector.Detect(open, uiScale)?.UiScale ?? 0));
            Assert.Null(detector.Detect(closed, uiScale));
            Assert.Null(new GenusMenuDetector().Detect(open, uiScale == 1.25 ? .9375 : 1.25)); // no hidden search for other sizes
        }
    }

    [Fact]
    public void AnUltrawideGlyphRailWithoutTheWheelStaysUnrecognizedAndNamesTheMissingPart()
    {
        using var frame = AnchoredMenu("special", 2560, 1080, 1, wheel: false);
        var detector = new GenusMenuDetector();
        Assert.Null(detector.Detect(frame));
        Assert.Equal("wheel", detector.LastStage);
    }

    [Theory]
    [InlineData(false, true)] [InlineData(true, false)]
    public void AGenusRailOrWheelAloneDoesNotProveAnInsightMenu(bool symbols, bool wheel)
    {
        using var frame = Menu("fera", symbols: symbols, wheel: wheel);
        Assert.Null(new GenusMenuDetector().Detect(frame));
    }

    [Fact]
    public void AmbiguousSelectedRingsNeverChooseACategory()
    {
        using var frame = Menu("cogni", secondSelected: "varian");
        var found = new GenusMenuDetector().Detect(frame);
        Assert.NotNull(found); Assert.Null(found.Genus);
    }

    [Theory]
    [InlineData("map-tracking", "live-2026-10-03-screen.png")]
    [InlineData("esc-menu", "user-2026-10-10.png")]
    [InlineData("pet-window", "en-2026-10-03-uiscale-medium.png")]
    public void ExistingGameMapEscAndPetCollectionImagesDoNotActivateInsight(string folder, string file)
    {
        using var frame = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "fixtures", folder, file));
        Assert.False(frame.Empty()); Assert.Null(new GenusMenuDetector().Detect(frame));
    }

    [DiagnosticFact]
    [Trait("Category", "Diagnostic")]
    public void ProvidedFivePrivateScreenshotsSelectTheirActualCategoriesWithoutReadingText()
    {
        var paths = TestPrerequisites.RequiredValue("SOULCREST_GENUS_MENU_IMAGES").Split(';', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, paths.Length);
        for (var index = 0; index < paths.Length; index++)
        {
            using var frame = Cv2.ImRead(Path.GetFullPath(paths[index])); Assert.False(frame.Empty());
            Assert.Equal(Genera[index], new GenusMenuDetector().Detect(frame)?.Genus);
            Assert.Equal((byte)1, new GenusMenuDetector().Detect(frame)?.ViewedPreset);
            // Currencies, action labels and the entire stat sidebar are not recognition evidence.
            Cv2.Rectangle(frame, new Rect(0, 0, frame.Width, (int)(frame.Height * .15)), Scalar.All(0), -1);
            Cv2.Rectangle(frame, new Rect((int)(frame.Width * .77), 0, frame.Width - (int)(frame.Width * .77), frame.Height), Scalar.All(0), -1);
            Assert.Equal(Genera[index], new GenusMenuDetector().Detect(frame)?.Genus);
        }
    }

    internal static Mat AnchoredMenu(string selected, int width, int height, byte preset, bool wheel = true, double uiScale = 1)
    {
        // Drawn at 1440 lines, where one native unit is one pixel, then resized like a real window.
        var units = (int)Math.Round(width * 1440d / height);
        using var native = Menu(selected, uiScale, preset: preset, presetCount: 5, wheel: wheel, anchoredWidth: units);
        var frame = new Mat();
        Cv2.Resize(native, frame, new OpenCvSharp.Size(width, height), 0, 0, InterpolationFlags.Area);
        return frame;
    }

    private static Mat Menu(string selected, double scale = 1, bool symbols = true, bool wheel = true, string? secondSelected = null,
        byte? preset = 1, byte? secondPreset = null, int presetCount = 3, bool dimWheel = false, int? anchoredWidth = null)
    {
        var frame = new Mat(1440, anchoredWidth ?? Math.Max(2560, (int)Math.Ceiling(450 + 1910 * scale)), MatType.CV_8UC3, Scalar.All(4));
        var origin = anchoredWidth is null ? new Point2d(450, 720) : new Point2d(335 * scale, 720 + 65 * scale);
        // Rail left, preset row top right, wheel centered between two side areas of fixed width.
        var extra = anchoredWidth is { } units ? units - 2560 * scale : 0;
        var presetY = anchoredWidth is null ? origin.Y - 616 * scale : 169 * scale;
        if (symbols)
        {
            using var strip = GenusMenuDetector.ReadSymbols();
            for (var index = 0; index < 5; index++)
            {
                var center = new OpenCvSharp.Point((int)Math.Round(origin.X + Symbols[index].X * scale), (int)Math.Round(origin.Y + Symbols[index].Y * scale));
                Cv2.Circle(frame, center, (int)Math.Round(72 * scale), Genera[index] == selected || Genera[index] == secondSelected
                    ? new Scalar(240, 240, 220) : new Scalar(90, 90, 90), Math.Max(2, (int)Math.Round(5 * scale)));
                using var glyph = new Mat(strip, new Rect(index * 56, 0, 56, 56));
                using var resized = new Mat(); using var color = new Mat();
                Cv2.Resize(glyph, resized, new OpenCvSharp.Size(), scale, scale, InterpolationFlags.Area);
                Cv2.CvtColor(resized, color, ColorConversionCodes.GRAY2BGR);
                using var destination = new Mat(frame, new Rect(center.X - color.Width / 2, center.Y - color.Height / 2, color.Width, color.Height));
                color.CopyTo(destination);
            }
        }
        if (wheel)
            foreach (var offset in Wheel)
            {
                var center = new OpenCvSharp.Point((int)Math.Round(origin.X + extra / 2d + offset.X * scale), (int)Math.Round(origin.Y + offset.Y * scale));
                var radius = (int)Math.Round(38 * scale);
                var color = new Scalar(180, 210, 230);
                var thickness = Math.Max(3, (int)Math.Round(8 * scale));
                if (dimWheel) Cv2.Ellipse(frame, center, new OpenCvSharp.Size(radius, radius), 0, 0, 188, color, thickness);
                else Cv2.Circle(frame, center, radius, color, thickness);
            }
        for (byte index = 1; index <= presetCount; index++)
        {
            if (index != preset && index != secondPreset) continue;
            var x = (int)Math.Round(origin.X + extra + (1689 + (index - 1) * (presetCount == 3 ? 56 : 48)) * scale);
            var y = (int)Math.Round(presetY); var half = (int)Math.Round(20 * scale);
            if (x + half < frame.Width && y - half >= 0)
                Cv2.Rectangle(frame, new Rect(x - half, y - half, half * 2, half * 2), new Scalar(225, 235, 245), Math.Max(2, (int)Math.Round(3 * scale)));
        }
        return frame;
    }
}

public sealed class GenusMenuObservationTests
{
    [Fact]
    public void CheckCountersSurviveAClosedMenuWithoutBecomingEvidence()
    {
        using var source = new GenusMenuObservationService(() => null, () => null);
        source.RecordCheck(false, "wheel", new(2560, 1080));
        source.RecordCheck(true, "complete", new(2560, 1080));
        source.RecordCheck(false, "glyphs", new(2560, 1080));
        Assert.Equal(new GenusMenuCheckHealth(3, 1, 1, "complete", 2560, 1080), source.Health);
        Assert.Null(source.Snapshot.MenuVisible);
    }

    [Fact]
    public void ChangingViewedPresetRequiresFreshConfirmationAndNeverKeepsTheFormerBoardAuthority()
    {
        var now = Stopwatch.GetTimestamp(); var bounds = new Rectangle(0, 0, 1280, 720);
        using var source = new GenusMenuObservationService(() => null, () => bounds, () => now);
        using var lease = source.Acquire(); var revision = source.Revision;
        source.Observe(new("fera", .99, 1), bounds, now, 1, 1, revision);
        now += Stopwatch.Frequency / 5; source.Observe(new("fera", .99, 1), bounds, now, 1, 2, revision);
        Assert.Equal((byte)1, source.Snapshot.ViewedPreset);
        now += Stopwatch.Frequency / 5; source.Observe(new("fera", .99, 2), bounds, now, 1, 3, revision);
        Assert.Null(source.Snapshot.ViewedPreset); Assert.Null(source.Snapshot.Genus);
        now += Stopwatch.Frequency / 5; source.Observe(new("fera", .99, 2), bounds, now, 1, 4, revision);
        Assert.Equal((byte)2, source.Snapshot.ViewedPreset);
    }
    [Fact]
    public void StableSelectionRequiresTwoDistinctFreshFramesAndOnlyTheSecondMissedFrameHides()
    {
        var now = Stopwatch.GetTimestamp(); var bounds = new Rectangle(0, 0, 1280, 720);
        using var source = new GenusMenuObservationService(() => throw new InvalidOperationException("No capture in tests."), () => bounds, () => now);
        using var lease = source.Acquire(); var revision = source.Revision;
        Assert.True(source.Observe(new("cogni", .99, 1), bounds, now, 1, 1, revision));
        Assert.True(source.Snapshot.MenuVisible); Assert.Null(source.Snapshot.Genus);
        Assert.False(source.Observe(new("cogni", .99, 1), bounds, now, 1, 1, revision));
        now += Stopwatch.Frequency / 5;
        Assert.True(source.Observe(new("cogni", .99, 1), bounds, now, 1, 2, revision));
        Assert.Equal("cogni", source.Snapshot.Genus);
        now += Stopwatch.Frequency / 5;
        Assert.True(source.Observe(null, bounds, now, 1, 3, revision));
        Assert.Equal("cogni", source.Snapshot.Genus);
        now += Stopwatch.Frequency / 5;
        Assert.True(source.Observe(null, bounds, now, 1, 4, revision));
        Assert.False(source.Snapshot.MenuVisible); Assert.Null(source.Snapshot.Genus);
    }

    [Fact]
    public void ABrieflyUnreadableSelectionKeepsItsOriginalFrameTimeAndIsCountedForDiagnosis()
    {
        var start = Stopwatch.GetTimestamp(); var now = start; var bounds = new Rectangle(0, 0, 1280, 720);
        using var source = new GenusMenuObservationService(() => null, () => bounds, () => now);
        using var lease = source.Acquire(); var revision = source.Revision; var frame = 0L;
        bool Next(GenusMenuDetection? detection, double seconds = .2) { now += (long)(Stopwatch.Frequency * seconds); return source.Observe(detection, bounds, now, 1, ++frame, revision); }
        Next(new("cogni", .99, 2)); Next(new("cogni", .99, 2));
        var confirmed = source.Snapshot;
        var changes = 0; source.Changed += () => changes++;
        // A steady menu is looked at after half a second, a doubtful one after 0.2 s.
        Next(new(null, .99, 2), .5); Next(new("cogni", .99)); Next(null);
        Assert.Equal(confirmed, source.Snapshot); Assert.Equal(0, changes);
        Assert.Equal((3L, 0L, (string?)null), (source.Health.Bridged, source.Health.Lost, source.Health.LastLostStage));
        // Longer gaps are real: the menu stays open, but without a selection.
        Next(new(null, .99, 2), .4);
        Assert.True(source.Snapshot.MenuVisible); Assert.Null(source.Snapshot.Genus);
        Assert.Equal((1L, "category"), (source.Health.Lost, source.Health.LastLostStage));
        // Another readable category is never bridged.
        Next(new("cogni", .99, 2)); Next(new("cogni", .99, 2)); Next(new("fera", .99, 2));
        Assert.Null(source.Snapshot.Genus);
    }

    [Fact]
    public void ABridgedMenuExpiresByItsLastObservedFrameAndNamesTheCategoryItReadLast()
    {
        var now = Stopwatch.GetTimestamp(); var bounds = new Rectangle(0, 0, 1280, 720);
        using var source = new GenusMenuObservationService(() => null, () => bounds, () => now);
        using var lease = source.Acquire(); var revision = source.Revision; var frame = 0L;
        void Next(GenusMenuDetection? detection, double seconds = .2, long session = 1)
        { now += (long)(Stopwatch.Frequency * seconds); Assert.True(source.Observe(detection, bounds, now, session, ++frame, revision)); }
        Next(new("cogni", .99, 2)); Next(new("cogni", .99, 2));
        var confirmed = source.Snapshot;
        Next(new(null, .99, 2), .9);
        now += Stopwatch.Frequency / 2;
        // 1.4 s after the confirming frame, but only half a second after the last observed one.
        Assert.Equal(confirmed, source.Snapshot);
        now += Stopwatch.Frequency;
        Assert.Null(source.Snapshot.MenuVisible);
        Next(new("cogni", .99, 2)); Next(new("cogni", .99, 2)); Next(new("fera", .99, 2));
        Assert.Equal((null, "fera"), (source.Snapshot.Genus, source.Snapshot.ReadGenus));
        Next(new(null, .99, 2));
        Assert.Equal((null, "fera"), (source.Snapshot.Genus, source.Snapshot.ReadGenus));
        // A new capture session never keeps the selection of the former one.
        Next(new("fera", .99, 2)); Next(new("fera", .99, 2)); Next(null, session: 2);
        Assert.False(source.Snapshot.MenuVisible); Assert.Null(source.Snapshot.ReadGenus);
    }

    [Fact]
    public void ExpiredFutureOrReboundFramesCannotSupplyASelectedCategory()
    {
        var now = Stopwatch.GetTimestamp(); Rectangle? bounds = new(0, 0, 1280, 720);
        using var source = new GenusMenuObservationService(() => null, () => bounds, () => now);
        using var lease = source.Acquire(); var revision = source.Revision;
        Assert.False(source.Observe(new("fera", .99), bounds.Value, now + Stopwatch.Frequency, 1, 1, revision));
        Assert.True(source.Observe(new("fera", .99), bounds.Value, now, 1, 1, revision));
        now += Stopwatch.Frequency / 5; source.Observe(new("fera", .99), bounds.Value, now, 1, 2, revision);
        Assert.Equal("fera", source.Snapshot.Genus);
        var generation = source.Snapshot.SourceGeneration;
        now += Stopwatch.Frequency / 5; source.Observe(new("fera", .99), bounds.Value, now, 2, 3, revision);
        Assert.Null(source.Snapshot.Genus); Assert.True(source.Snapshot.SourceGeneration > generation);
        now += Stopwatch.Frequency / 5; source.Observe(new("fera", .99), bounds.Value, now, 2, 4, revision);
        Assert.Equal("fera", source.Snapshot.Genus);
        now += Stopwatch.Frequency * 2;
        Assert.Null(source.Snapshot.MenuVisible); Assert.Null(source.Snapshot.Genus);
        bounds = null;
        Assert.Null(source.Snapshot.MenuVisible);
    }

    [Fact]
    public void LastLeaseRevokesPendingWorkAndAdditionalConsumersShareTheObservation()
    {
        var now = Stopwatch.GetTimestamp(); var bounds = new Rectangle(0, 0, 1280, 720);
        using var source = new GenusMenuObservationService(() => throw new InvalidOperationException("No capture in tests."), () => bounds, () => now);
        var first = source.Acquire(); var second = source.Acquire(); var revision = source.Revision;
        source.Observe(new("varian", .99), bounds, now, 1, 1, revision);
        now += Stopwatch.Frequency / 5; source.Observe(new("varian", .99), bounds, now, 1, 2, revision);
        first.Dispose(); Assert.Equal("varian", source.Snapshot.Genus);
        second.Dispose(); Assert.Null(source.Snapshot.MenuVisible);
        now += Stopwatch.Frequency / 5;
        Assert.False(source.Observe(new("varian", .99), bounds, now, 1, 3, revision));
        using var third = source.Acquire();
        Assert.True(source.Revision > revision); Assert.Null(source.Snapshot.Genus);
    }
}
