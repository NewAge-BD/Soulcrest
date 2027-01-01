using OpenCvSharp;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>
/// The world-map check runs only when the header symbol shows top left (user idea 2026-10-05). It must
/// fire on the open world map, at every UI scale, and stay quiet in normal play.
/// </summary>
public sealed class MapWindowEmblemTests
{
    private static string Fixture(string folder, string name) =>
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "fixtures", folder, name);

    [Theory]
    [InlineData("map-tracking", "live-2026-10-03-worldmap-drift-screen.png", true)]
    [InlineData("map-tracking", "live-2026-10-03-lost-screen.png", true)]
    [InlineData("map-tracking", "live-2026-10-03-screen.png", false)]
    [InlineData("pet-window", "en-2026-10-03-uiscale-large.png", true)]
    [InlineData("pet-window", "en-2026-10-03-uiscale-medium.png", true)]
    [InlineData("pet-window", "en-2026-10-03-uiscale-small.png", true)]
    public void HeaderSymbolOfFullScreenWindows(string folder, string name, bool expected)
    {
        using var screen = Cv2.ImRead(Fixture(folder, name));
        Assert.False(screen.Empty(), name);
        Assert.Equal(expected, MapWindowEmblem.Shows(screen));
    }

    [Theory] // All five sizes on the user's own pictures (names and sizes: docs/UI_SCALE.md).
    [InlineData("pet-window", "en-2026-10-03-uiscale-small.png", .9375)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-very-small.png", .9375)]
    [InlineData("map-tracking", "live-2026-10-03-lost-screen.png", 1)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-small.png", 1)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-medium.png", 1.0625)]
    [InlineData("pet-window", "en-2026-10-03-uiscale-medium.png", 1.125)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-large.png", 1.125)]
    [InlineData("pet-window", "en-2026-10-03-uiscale-large.png", 1.25)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-very-large.png", 1.25)]
    public void TheKnownUiSizeNeedsOneComparison(string folder, string name, double uiScale)
    {
        using var screen = Cv2.ImRead(Fixture(folder, name));
        Assert.False(screen.Empty(), name);
        Assert.InRange(MapWindowEmblem.Score(screen, uiScale), .88, 1);
        var corner = MapWindowEmblem.CornerOf(new System.Drawing.Rectangle(0, 0, screen.Width, screen.Height));
        using var picture = new Mat(screen, new Rect(corner.X, corner.Y, corner.Width, corner.Height));
        Assert.True(MapWindowEmblem.ShowsInCorner(picture, screen.Height, uiScale));
    }

    [Fact]
    public void NormalPlayShowsNoHeaderAtAnyKnownUiSize()
    {
        using var screen = Cv2.ImRead(Fixture("map-tracking", "live-2026-10-03-screen.png"));
        foreach (var size in GenusMenuDetector.UiScales) Assert.InRange(MapWindowEmblem.Score(screen, size), 0, .65);
    }

    [Theory]
    [InlineData("map-tracking", "live-2026-10-03-worldmap-drift-screen.png", true)]
    [InlineData("map-tracking", "live-2026-10-03-lost-screen.png", true)]
    [InlineData("map-tracking", "live-2026-10-03-screen.png", false)]
    [InlineData("pet-window", "en-2026-10-03-uiscale-large.png", true)]
    [InlineData("pet-window", "en-2026-10-03-uiscale-small.png", true)]
    public void CornerAloneDecidesTheSame(string folder, string name, bool expected)
    {
        // The open world map is checked ten times a second on a capture of just this corner.
        using var screen = Cv2.ImRead(Fixture(folder, name));
        var corner = MapWindowEmblem.CornerOf(new System.Drawing.Rectangle(0, 0, screen.Width, screen.Height));
        using var picture = new Mat(screen, new Rect(corner.X, corner.Y, corner.Width, corner.Height));
        Assert.Equal(expected, MapWindowEmblem.ShowsInCorner(picture, screen.Height));
    }
}
