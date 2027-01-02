using OpenCvSharp;

namespace Soulcrest.App.Services;

/// <summary>A fixed symbol of the game's interface, kept as a grey picture at 1440 lines and UI size 1, and how well a part of the game picture shows it.</summary>
internal sealed class GameSymbol(string resource)
{
    private readonly Lazy<Mat?> _template = new(() => Load(resource));

    /// <summary>Best match in all UI sizes, or in the known one (0 to 1).</summary>
    internal double Score(Mat area, int windowHeight, double? uiScale) => Best(area, windowHeight, uiScale).Score;

    /// <summary>The best match together with its UI size.</summary>
    internal (double Score, double Size) Best(Mat area, int windowHeight, double? uiScale)
    {
        if (_template.Value is not { } template || area.Empty()) return default;
        using var gray = new Mat();
        if (area.Channels() == 1) area.CopyTo(gray);
        else Cv2.CvtColor(area, gray, area.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
        return uiScale is { } known ? At(known) : GenusMenuDetector.UiScales.Select(At).MaxBy(match => match.Score);

        (double Score, double Size) At(double size) => (Score(gray, template, windowHeight / 1440.0 * size), size);
    }

    private static double Score(Mat gray, Mat template, double factor)
    {
        using var scaled = new Mat();
        Cv2.Resize(template, scaled, new OpenCvSharp.Size(), factor, factor, factor < 1 ? InterpolationFlags.Area : InterpolationFlags.Linear);
        if (scaled.Width > gray.Width || scaled.Height > gray.Height) return 0;
        using var result = new Mat();
        Cv2.MatchTemplate(gray, scaled, result, TemplateMatchModes.CCoeffNormed);
        Cv2.MinMaxLoc(result, out _, out double best);
        return double.IsFinite(best) ? best : 0;
    }

    private static Mat? Load(string resource)
    {
        using var stream = typeof(GameSymbol).Assembly.GetManifestResourceStream(resource);
        if (stream is null) return null;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var image = Cv2.ImDecode(memory.ToArray(), ImreadModes.Grayscale);
        return image.Empty() ? null : image;
    }
}
