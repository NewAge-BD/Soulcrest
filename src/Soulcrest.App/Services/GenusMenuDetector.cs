using System.Diagnostics;
using OpenCvSharp;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

public sealed record GenusMenuDetection(string? Genus, double MatchScore, byte? ViewedPreset = null,
    double UiScale = 0, bool? RollListShown = null);

/// <summary>Five native glyphs, their menu geometry, nine wheel gems and one selected outer ring. No text or game input.</summary>
public sealed class GenusMenuDetector(Func<long>? timestamp = null)
{
    private readonly Func<long> _timestamp = timestamp ?? Stopwatch.GetTimestamp;
    private sealed record Pattern(double Scale, Mat[] Symbols);
    // The game's five UI sizes at 720 lines first, then steps between them for smaller windows.
    private static readonly double[] Scales = [.5, .46875, .53125, .5625, .625, .48, .46, .52, .44, .54, .42, .56, .4, .58, .6, .38, .36, .33, .65, .3, .7, .25, .8, 1];
    private static readonly Point2d[] Symbols = [new(94, -343), new(31, -172), new(0, 0), new(31, 172), new(94, 344)];
    private static readonly Point2d[] Wheel = [new(823, -362), new(657, -268), new(560, -104), new(560, 88),
        new(657, 250), new(823, 348), new(1011, 348), new(1175, 250), new(1270, 88)];
    private static readonly string[] Genera = ["cogni", "fera", "natura", "varian", "special"];
    private static readonly Lazy<Pattern[]> Patterns = new(LoadPatterns);
    // The game anchors the glyph rail left, the preset row top right and centers the wheel between them. The offsets
    // above only hold for a 16:9 window at 100 % UI scale; every other window needs the distances to the anchors.
    private const double FirstPreset = 1689, PresetsAbove = 616, PresetsFromRight = 536, PresetsFromTop = 169;
    // The game offers five UI sizes. Measured on the user's merchant, pet and genus images.
    internal static IReadOnlyList<double> UiScales { get; } = [.9375, 1, 1.0625, 1.125, 1.25];
    private double _lastScale = .5;
    private long _lastBroadSearch, _lastFound;
    private Tracked? _tracked;

    /// <summary>Layout of the last fully proven menu, so that a covered or animated part does not end the recognition.</summary>
    private sealed record Tracked(Pattern Pattern, Point2d[] Centers, Point2d Wheel, Point2d FirstPreset, double Scale, OpenCvSharp.Size Image);

    /// <summary>Anonymous result of the last frame for diagnosis: "image", "glyphs", "wheel", "category", "preset" or "complete".</summary>
    internal string? LastStage { get; private set; }

    /// <param name="uiScale">Known UI size of the game: then exactly one glyph size is compared and nothing is searched.</param>
    public GenusMenuDetection? Detect(Mat frame, double? uiScale = null)
    {
        LastStage = "image";
        if (frame.Empty() || frame.Width < 320 || frame.Height < 200 || frame.Channels() is not (1 or 3 or 4)) return null;
        LastStage = "glyphs";
        using var image = Prepare(frame);
        using var gray = new Mat();
        Cv2.CvtColor(image, gray, ColorConversionCodes.BGR2GRAY);
        // Match broad glyph structure across subpixel UI resampling; the colored ring/wheel proof stays unblurred.
        Cv2.GaussianBlur(gray, gray, new OpenCvSharp.Size(3, 3), .6);
        using var search = new Mat(gray, new Rect(0, 0, Math.Max(1, (int)(gray.Width * .4)), gray.Height));
        if (uiScale is { } size) _lastScale = Scales.MinBy(scale => Math.Abs(scale - size * image.Height / 1440));
        var preferred = Patterns.Value.FirstOrDefault(pattern => pattern.Scale == _lastScale);
        if (preferred is not null && Find(image, gray, search, preferred) is { } current) return current;
        var stage = LastStage;
        if (ReadTracked(image, gray) is { } kept) return kept;
        LastStage = stage;
        // The remembered menu is gone. Forget it before any early return, or a later covered picture would count as open again.
        _tracked = null;
        if (uiScale is not null) return null;
        // A menu that was open a moment ago is searched again at once; otherwise the wide search stays rare.
        var recent = _lastFound != 0 && Stopwatch.GetElapsedTime(_lastFound, _timestamp()) < TimeSpan.FromSeconds(1);
        if (!recent && _lastBroadSearch != 0 && Stopwatch.GetElapsedTime(_lastBroadSearch, _timestamp()) < TimeSpan.FromSeconds(2)) return null;
        _lastBroadSearch = _timestamp();
        // The first pattern above the limit can be a neighbour that fails again on the next frame; take the best one.
        (GenusMenuDetection Detection, Pattern Pattern, Tracked? Layout, string? Stage)? best = null;
        foreach (var pattern in Patterns.Value)
        {
            if (pattern == preferred || Find(image, gray, search, pattern) is not { } found) continue;
            if (best is null || found.MatchScore > best.Value.Detection.MatchScore) best = (found, pattern, _tracked, LastStage);
            if (found.MatchScore >= .93) break;
        }
        if (best is not { } chosen) return null;
        _lastScale = chosen.Pattern.Scale; _tracked = chosen.Layout; LastStage = chosen.Stage;
        return chosen.Detection;
    }

    /// <summary>
    /// Three of the five glyphs at their proven places, together with the preset frame or half of the wheel, still prove the
    /// open menu. A tooltip or highlight over one glyph therefore keeps it, while a closed menu loses all of them at once.
    /// </summary>
    private GenusMenuDetection? ReadTracked(Mat image, Mat gray)
    {
        if (_tracked is not { } last || last.Image != image.Size()) return null;
        var matches = Enumerable.Range(0, 5).Select(index =>
        {
            var symbol = last.Pattern.Symbols[index];
            return Match(gray, symbol, last.Centers[index], 3)?.Score ?? 0;
        }).Where(score => score >= .70).ToArray();
        if (matches.Length < 3) return null;
        var preset = SelectedPreset(image, last.FirstPreset, last.Scale);
        if (preset is null && WheelScores(image, last.Wheel, last.Scale).Count(value => value >= .50) < 5) return null;
        return Describe(image, gray, last, matches.Min(), preset);
    }

    private static (double Score, Point2d Center)? Match(Mat gray, Mat symbol, Point2d center, int tolerance)
    {
        var x = (int)Math.Round(center.X - symbol.Width / 2d);
        var y = (int)Math.Round(center.Y - symbol.Height / 2d);
        var left = Math.Max(0, x - tolerance); var top = Math.Max(0, y - tolerance);
        var right = Math.Min(gray.Width, x + symbol.Width + tolerance);
        var bottom = Math.Min(gray.Height, y + symbol.Height + tolerance);
        if (right - left < symbol.Width || bottom - top < symbol.Height) return null;
        using var area = new Mat(gray, new Rect(left, top, right - left, bottom - top));
        using var confirmation = new Mat();
        Cv2.MatchTemplate(area, symbol, confirmation, TemplateMatchModes.CCoeffNormed);
        Cv2.MinMaxLoc(confirmation, out _, out var value, out _, out OpenCvSharp.Point position);
        return double.IsFinite(value) ? (value, new(left + position.X + symbol.Width / 2d, top + position.Y + symbol.Height / 2d)) : null;
    }

    private GenusMenuDetection Describe(Mat image, Mat gray, Tracked layout, double match, byte? preset)
    {
        var rings = layout.Centers.Select(center => CircleScore(image, center, layout.Pattern.Scale, selected: true)).ToArray();
        var ranking = Enumerable.Range(0, 5).OrderByDescending(index => rings[index]).ToArray();
        var selected = rings[ranking[0]] >= .55 && rings[ranking[0]] - rings[ranking[1]] >= .30 ? Genera[ranking[0]] : null;
        LastStage = selected is null ? "category" : preset is null ? "preset" : "complete";
        _tracked = layout;
        _lastFound = _timestamp();
        return new(selected, match, preset, UiScale(layout.Scale * 1440 / image.Height), RollListShown(gray, layout.Scale));
    }

    private static Mat Prepare(Mat frame)
    {
        using var color = new Mat();
        if (frame.Channels() == 1) Cv2.CvtColor(frame, color, ColorConversionCodes.GRAY2BGR);
        else if (frame.Channels() == 4) Cv2.CvtColor(frame, color, ColorConversionCodes.BGRA2BGR);
        else frame.CopyTo(color);
        var image = new Mat();
        var scale = Math.Min(1d, 720d / color.Height);
        Cv2.Resize(color, image, new OpenCvSharp.Size(), scale, scale, InterpolationFlags.Area);
        return image;
    }

    private GenusMenuDetection? Find(Mat image, Mat gray, Mat search, Pattern pattern)
    {
        var anchor = pattern.Symbols[2];
        if (anchor.Width >= search.Width || anchor.Height >= search.Height) return null;
        using var scores = new Mat();
        Cv2.MatchTemplate(search, anchor, scores, TemplateMatchModes.CCoeffNormed);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            Cv2.MinMaxLoc(scores, out _, out var score, out _, out OpenCvSharp.Point at);
            if (!double.IsFinite(score) || score < .80) return null;
            var origin = new Point2d(at.X + anchor.Width / 2d, at.Y + anchor.Height / 2d);
            var centers = new Point2d[5];
            var minimumMatch = 1d;
            var matched = true;
            for (var index = 0; index < 5; index++)
            {
                // Wide enough for a UI scale between two patterns: 3 % of the rail's half height.
                var tolerance = Math.Max(2, (int)Math.Round(12 * pattern.Scale));
                var expected = new Point2d(origin.X + Symbols[index].X * pattern.Scale, origin.Y + Symbols[index].Y * pattern.Scale);
                if (Match(gray, pattern.Symbols[index], expected, tolerance) is not { Score: >= .78 } match) { matched = false; break; }
                minimumMatch = Math.Min(minimumMatch, match.Score);
                centers[index] = match.Center;
            }
            if (matched)
            {
                var nearPreset = new Point2d(origin.X + FirstPreset * pattern.Scale, origin.Y - PresetsAbove * pattern.Scale);
                var layout = ReadLayout(image, origin, nearPreset, pattern.Scale, minimumMatch);
                var place = new Tracked(pattern, centers, origin, nearPreset, pattern.Scale, image.Size());
                // The far anchors need the real UI scale, not that of the nearest glyph pattern.
                var scale = (centers[4].Y - centers[0].Y) / (Symbols[4].Y - Symbols[0].Y);
                var firstPreset = new Point2d(image.Width - PresetsFromRight * scale, PresetsFromTop * scale);
                var wheel = new Point2d(centers[2].X + (firstPreset.X - centers[2].X - FirstPreset * scale) / 2, centers[2].Y);
                if (ReadLayout(image, wheel, firstPreset, scale, minimumMatch) is { } anchored
                    && (layout is null || anchored.Wheel > layout.Value.Wheel))
                {
                    layout = anchored;
                    place = place with { Wheel = wheel, FirstPreset = firstPreset };
                }
                if (layout is { } read) return Describe(image, gray, place with { Scale = scale }, minimumMatch, read.Preset);
                LastStage = "wheel";
            }
            var excludeLeft = Math.Max(0, at.X - anchor.Width); var excludeTop = Math.Max(0, at.Y - anchor.Height);
            var excludeRight = Math.Min(scores.Width, at.X + anchor.Width); var excludeBottom = Math.Min(scores.Height, at.Y + anchor.Height);
            if (excludeRight > excludeLeft && excludeBottom > excludeTop)
                Cv2.Rectangle(scores, new Rect(excludeLeft, excludeTop, excludeRight - excludeLeft, excludeBottom - excludeTop), Scalar.All(-1), -1);
        }
        return null;
    }

    /// <summary>The next supported size within half a step; anything else stays the rounded measurement.</summary>
    internal static double UiScale(double measured)
    {
        var nearest = UiScales.MinBy(scale => Math.Abs(scale - measured));
        return Math.Abs(nearest - measured) <= .031 ? nearest : Math.Round(measured, 2);
    }

    /// <summary>"Insight Info" and "All Applied Effects" share one place; the open tab has the clearly brighter label.</summary>
    private static bool? RollListShown(Mat gray, double scale)
    {
        var info = Brightness(425);
        var effects = Brightness(161);
        return info > effects * 1.4 && info > 110 ? true : effects > info * 1.4 && effects > 110 ? false : null;

        double Brightness(double fromRight)
        {
            var left = Math.Clamp((int)(gray.Width - (fromRight + 80) * scale), 0, gray.Width - 1);
            var right = Math.Clamp((int)(gray.Width - (fromRight - 80) * scale), left + 1, gray.Width);
            var top = Math.Clamp((int)(219 * scale), 0, gray.Height - 1);
            var bottom = Math.Clamp((int)(240 * scale), top + 1, gray.Height);
            var values = new List<byte>((right - left) * (bottom - top));
            for (var y = top; y < bottom; y++) for (var x = left; x < right; x++) values.Add(gray.At<byte>(y, x));
            values.Sort();
            return values[(int)(values.Count * .95)];
        }
    }

    private static (double Wheel, byte? Preset)? ReadLayout(Mat image, Point2d wheel, Point2d firstPreset, double scale, double minimumMatch)
    {
        var scores = WheelScores(image, wheel, scale);
        var preset = SelectedPreset(image, firstPreset, scale);
        // Unanalyzed slots have dimmer outlines. Accept them only with stronger glyphs
        // and an independently recognized preset border.
        return scores.Count(value => value >= .65) >= 7
            || minimumMatch >= .90 && preset is not null && scores.Count(value => value >= .50) >= 7 ? (scores.Sum(), preset) : null;
    }

    private static double[] WheelScores(Mat image, Point2d wheel, double scale) => Wheel.Select(offset => CircleScore(image,
        new(wheel.X + offset.X * scale, wheel.Y + offset.Y * scale), scale, selected: false)).ToArray();

    private static byte? SelectedPreset(Mat image, Point2d first, double scale)
    {
        const int legacyPresetCount = 3;
        // The frame is only a few pixels thick, so rounding of the measured UI scale needs a small search.
        // One offset applies to the whole row; two bright frames stay ambiguous at every offset.
        var best = Array.Empty<double>();
        for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
            {
                var row = Row(new(first.X + dx, first.Y + dy));
                if (best.Length == 0 || row.Max() > best.Max()) best = row;
            }
        var order = Enumerable.Range(0, best.Length).OrderByDescending(index => best[index]).ToArray();
        return best[order[0]] >= .65 && best[order[0]] - best[order[1]] >= .35 ? (byte)(order[0] + 1) : null;

        double[] Row(Point2d start) => Enumerable.Range(0, CharacterGenusMessage.MaximumPreset).Select(index =>
            Math.Max(Score(start, index, 48), index < legacyPresetCount ? Score(start, index, 56) : 0)).ToArray();

        double Score(Point2d start, int index, int spacing)
        {
            var center = new Point2d(start.X + index * spacing * scale, start.Y);
            var hits = 0;
            // Selected native preset has a bright square perimeter. The digits are never sampled.
            for (var side = 0; side < 4; side++)
                for (var step = -12; step <= 12; step += 3)
                {
                    var hit = false;
                    for (var radius = 18d; radius <= 22; radius++)
                    {
                        var dx = side < 2 ? step : (side == 2 ? -radius : radius);
                        var dy = side >= 2 ? step : (side == 0 ? -radius : radius);
                        var x = (int)Math.Round(center.X + dx * scale); var y = (int)Math.Round(center.Y + dy * scale);
                        if (x < 0 || y < 0 || x >= image.Width || y >= image.Height) continue;
                        var pixel = image.At<Vec3b>(y, x);
                        var maximum = Math.Max(pixel.Item0, Math.Max(pixel.Item1, pixel.Item2));
                        var minimum = Math.Min(pixel.Item0, Math.Min(pixel.Item1, pixel.Item2));
                        if (minimum >= 115 && maximum - minimum < 115) { hit = true; break; }
                    }
                    if (hit) hits++;
                }
            return hits / 36d;
        }
    }

    private static double CircleScore(Mat image, Point2d center, double scale, bool selected)
    {
        var samples = selected ? 64 : 32;
        var minimumRadius = (selected ? 68 : 30) * scale;
        var maximumRadius = (selected ? 77 : 44) * scale;
        var hits = 0;
        for (var index = 0; index < samples; index++)
        {
            var angle = 2 * Math.PI * index / samples;
            for (var radius = minimumRadius; radius <= maximumRadius + .1; radius += Math.Max(.5, scale))
            {
                var x = (int)Math.Round(center.X + Math.Cos(angle) * radius);
                var y = (int)Math.Round(center.Y + Math.Sin(angle) * radius);
                if (x < 0 || y < 0 || x >= image.Width || y >= image.Height) continue;
                var pixel = image.At<Vec3b>(y, x);
                var maximum = Math.Max(pixel.Item0, Math.Max(pixel.Item1, pixel.Item2));
                var minimum = Math.Min(pixel.Item0, Math.Min(pixel.Item1, pixel.Item2));
                var valid = selected ? pixel.Item0 > 140 && pixel.Item1 > 140 && pixel.Item2 > 100 && maximum - minimum < 95 : maximum > 145;
                if (!valid) continue;
                hits++; break;
            }
        }
        return hits / (double)samples;
    }

    internal static Mat ReadSymbols()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "wwwroot", "icons", "genus-menu", "symbols.png");
        using var decoded = Cv2.ImRead(file, ImreadModes.Grayscale);
        if (decoded.Width != 280 || decoded.Height != 56) throw new InvalidDataException("The five fixed genus-menu glyphs are unavailable.");
        return decoded.Clone();
    }

    private static Pattern[] LoadPatterns()
    {
        using var strip = ReadSymbols();
        return Scales.Select(scale => new Pattern(scale, Enumerable.Range(0, 5).Select(index =>
        {
            using var symbol = new Mat(strip, new Rect(index * 56, 0, 56, 56));
            var resized = new Mat();
            Cv2.Resize(symbol, resized, new OpenCvSharp.Size(), scale, scale, InterpolationFlags.Area);
            Cv2.GaussianBlur(resized, resized, new OpenCvSharp.Size(3, 3), .6);
            return resized;
        }).ToArray())).ToArray();
    }
}
