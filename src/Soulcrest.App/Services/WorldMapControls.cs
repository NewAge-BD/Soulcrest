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
    private static readonly Lazy<Mat?> Template = new(Load);

    /// <summary>About 0.2 percent of the picture (screen coordinates).</summary>
    internal static System.Drawing.Rectangle AreaOf(System.Drawing.Rectangle window, double uiScale)
    {
        var unit = window.Height / 1440.0 * uiScale;
        var size = (int)Math.Ceiling(2 * Reach * unit);
        return System.Drawing.Rectangle.Intersect(window,
            new(window.Right - (int)Math.Round((Right + Reach) * unit), window.Bottom - (int)Math.Round((Bottom + Reach) * unit), size, size));
    }

    /// <summary>Whether the symbol is shown in a picture of just <see cref="AreaOf"/>.</summary>
    internal static bool ShowsInArea(Mat area, int windowHeight, double uiScale) => Score(area, windowHeight, uiScale) >= Threshold;

    internal static double Score(Mat area, int windowHeight, double uiScale)
    {
        if (Template.Value is not { } template || area.Empty()) return 0;
        using var gray = new Mat();
        if (area.Channels() == 1) area.CopyTo(gray);
        else Cv2.CvtColor(area, gray, area.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
        var factor = windowHeight / 1440.0 * uiScale;
        using var scaled = new Mat();
        Cv2.Resize(template, scaled, new OpenCvSharp.Size(), factor, factor, factor < 1 ? InterpolationFlags.Area : InterpolationFlags.Linear);
        if (scaled.Width > gray.Width || scaled.Height > gray.Height) return 0;
        using var result = new Mat();
        Cv2.MatchTemplate(gray, scaled, result, TemplateMatchModes.CCoeffNormed);
        Cv2.MinMaxLoc(result, out _, out double best);
        return double.IsFinite(best) ? best : 0;
    }

    private static Mat? Load()
    {
        using var stream = typeof(WorldMapControls).Assembly.GetManifestResourceStream("Soulcrest.WorldMapControls.png");
        if (stream is null) return null;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var image = Cv2.ImDecode(memory.ToArray(), ImreadModes.Grayscale);
        return image.Empty() ? null : image;
    }
}
