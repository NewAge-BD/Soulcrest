using OpenCvSharp;

namespace Soulcrest.App.Services;

/// <summary>
/// The filter symbol in the bottom right corner of the open world map. No other game window has it, so together with
/// <see cref="MapWindowEmblem"/> it tells the world map from every other window, in any game language. Measured on user images at
/// three UI sizes: world map 0.95–1.00, all other windows and normal play at most 0.35 (2027-01-01).
/// </summary>
internal static class WorldMapControls
{
    private const double Threshold = 0.7;
    // Centre of the symbol from the right and bottom edge, and the searched half width, in pixels at 1440 lines and UI size 1.
    private const double Right = 70, Bottom = 75, Reach = 40;
    private static readonly GameSymbol Symbol = new("Soulcrest.WorldMapControls.png");

    /// <summary>About 0.2 percent of the picture (screen coordinates); without the UI size the areas of all sizes together, about 0.4 percent.</summary>
    internal static System.Drawing.Rectangle AreaOf(System.Drawing.Rectangle window, double? uiScale) => uiScale is { } size ? AreaOf(window, size)
        : GenusMenuDetector.UiScales.Select(scale => AreaOf(window, scale)).Aggregate(System.Drawing.Rectangle.Union);

    private static System.Drawing.Rectangle AreaOf(System.Drawing.Rectangle window, double uiScale)
    {
        var unit = window.Height / 1440.0 * uiScale;
        var size = (int)Math.Ceiling(2 * Reach * unit);
        return System.Drawing.Rectangle.Intersect(window,
            new(window.Right - (int)Math.Round((Right + Reach) * unit), window.Bottom - (int)Math.Round((Bottom + Reach) * unit), size, size));
    }

    /// <summary>Whether the symbol is shown in a picture of just <see cref="AreaOf"/>.</summary>
    internal static bool ShowsInArea(Mat area, int windowHeight, double? uiScale) => Score(area, windowHeight, uiScale) >= Threshold;

    internal static double Score(Mat area, int windowHeight, double? uiScale) => Symbol.Score(area, windowHeight, uiScale);
}
