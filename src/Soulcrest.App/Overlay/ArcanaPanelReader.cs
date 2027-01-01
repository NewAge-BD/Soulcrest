using System.Runtime.InteropServices;
using OpenCvSharp;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Text;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Soulcrest.App.Overlay;

internal sealed record ArcanaPanel(bool Enhancement, int X, int Y, float Pitch, ArcanaCard Card, int[] Skills,
    bool Redistribution = false, bool Inventory = false)
{
    // Rolled level per skill as the game shows it, 0 where it could not be read.
    internal int[] Levels { get; init; } = [];
    internal int Level(int row) => row < Levels.Length ? Levels[row] : 0;

    // A level counts once two frames agree, so an animation never confirms a target.
    internal ArcanaPanel Confirm(ArcanaPanel previous) =>
        this with { Levels = Skills.Select((_, i) => Level(i) == previous.Level(i) ? Level(i) : 0).ToArray() };

    // Anti-aliasing may move an icon by a pixel between two frames of the same selection.
    internal static bool SameSelection(ArcanaPanel? previous, ArcanaPanel? current) =>
        ReferenceEquals(previous, current) || previous != null && current != null &&
        previous.Redistribution == current.Redistribution && previous.Enhancement == current.Enhancement &&
        previous.Inventory == current.Inventory && previous.Card == current.Card &&
        Math.Abs(previous.X - current.X) <= 2 && Math.Abs(previous.Y - current.Y) <= 2 &&
        Math.Abs(previous.Pitch - current.Pitch) <= .02f * current.Pitch &&
        previous.Skills.AsSpan().SequenceEqual(current.Skills);
}

internal enum ArcanaTab { None, Equip, Extract }

// Selecting another inventory item is local to the game. Identify the large card and
// read only its cyan skill labels, independently of any previous opening event.
internal sealed class ArcanaPanelReader
{
    private enum View { Equip, Enhance, Redistribute, Inventory }
    private sealed record Reading(string Job, ArcanaCard? Card, byte[] Text, (ArcanaCard Card, int[] Skills)? Result);

    private readonly Lazy<List<(ArcanaCard Card, float[] Pixels)>> _art = new(LoadArt);
    private readonly Reading?[] _last = new Reading?[4];
    private static readonly Lazy<(int Digit, float Aspect, float[] Pixels)[]> Digits = new(LoadDigits);

    // How far the latest frame got, for the diagnosis of a selection that is not recognised.
    internal string Stage { get; private set; } = "none";
    internal const int LineHeight = 96;
    internal const int LineWidth = 1000;

    // The glow under the active tab, in rows from the top. Measured at three UI sizes: 3.12 to 3.39.
    private const float GlowTop = 3.05f, GlowBottom = 3.45f;

    /// <summary>
    /// Row height of the Arcana and enhancement menus with a known UI size, otherwise it is measured in the picture.
    /// User pictures 2027-01-01 at three sizes: within 0.4 % (docs/UI_SCALE.md).
    /// </summary>
    internal static float? PitchFor(int height, double? uiScale) => uiScale is { } size ? (float)(40 * size * height / 1440) : null;

    internal static Rectangle Header(System.Drawing.Size game, float? pitch = null) =>
        new(game.Width / 4, 0, game.Width * 3 / 8, HeaderHeight(game, pitch));

    internal static int HeaderHeight(System.Drawing.Size game, float? pitch) =>
        pitch is { } p ? Math.Min(game.Height, (int)(GlowBottom * p) + 1) : game.Height / 6;

    // Probe only the top strip while idle. The active tab has a pale blue glow under its
    // label, with the other tabs dark. The tabs stand 5.96 rows apart around the centre.
    internal static ArcanaTab ActiveTab(Mat strip, float? pitch = null)
    {
        if (strip.Empty() || strip.Type() != MatType.CV_8UC3) return ArcanaTab.None;
        int centre = strip.Width * 2 / 3;
        return HasTab(strip, centre, -5.2f, true, pitch) ? ArcanaTab.Equip
            : HasTab(strip, centre, .76f, false, pitch) ? ArcanaTab.Extract : ArcanaTab.None;
    }

    internal static bool HasTab(Mat strip, int centre, float left, bool modal, float? known = null)
    {
        int height = strip.Height, width = strip.Width;
        for (int y = known is { } p ? (int)(GlowTop * p) : height / 3; y < height; y++)
        {
            float pitch = known ?? y / 3.27f;
            int count = 0, dim = 0;
            for (int dx = 0; dx <= 16; dx++)
            {
                int x = centre + (int)((left + dx * .2f) * pitch);
                if (x < 0 || x >= width) continue;
                var bgr = strip.At<Vec3b>(y, x);
                if (bgr.Item0 > 155 && bgr.Item0 > bgr.Item2 + 24 && bgr.Item1 > 90) count++;
                // The modal scrim leaves a faint blue highlight over an almost black tab.
                if (modal && bgr.Item0 is >= 25 and <= 50 && bgr.Item0 > bgr.Item2 + 10 &&
                    bgr.Item0 > bgr.Item1 + 4 && strip.At<Vec3b>(y - (int)(pitch * .5), x).Item0 < 19)
                    dim++;
            }
            if (count >= 8 || dim >= 9) return true;
        }
        return false;
    }

    // The enhancement view can show two cards: the one being enhanced and the tooltip of a
    // card selected in the inventory. All other views show exactly one. The Extract tab
    // only has that tooltip, at the same place beside the list.
    internal async Task<ArcanaPanel[]> ReadAsync(Mat frame, string job, float? pitch = null)
    {
        Stage = "frame";
        if (frame.Empty() || frame.Type() != MatType.CV_8UC3 || frame.Height < 400) return [];
        var header = Header(new(frame.Width, frame.Height), pitch);
        ArcanaTab tab;
        using (var strip = new Mat(frame, new Rect(header.X, header.Y, header.Width, header.Height)))
        {
            Stage = "tab";
            tab = ActiveTab(strip, pitch);
            if (tab == ArcanaTab.None) return [];
        }
        Stage = "rows";
        if (tab == ArcanaTab.Extract)
            return await ReadViewAsync(frame, job, View.Inventory, pitch) is { } material ? [material] : [];
        if (await ReadViewAsync(frame, job, View.Equip, pitch) is { } equip) return [equip];
        var enhanced = await ReadViewAsync(frame, job, View.Enhance, pitch);
        if (enhanced == null && await ReadViewAsync(frame, job, View.Redistribute, pitch) is { } popup) return [popup];
        var inventory = await ReadViewAsync(frame, job, View.Inventory, pitch, enhanced?.Pitch);
        return new[] { enhanced, inventory }.OfType<ArcanaPanel>().ToArray();
    }

    private async Task<ArcanaPanel?> ReadViewAsync(Mat frame, string job, View view, float? exact, float? known = null)
    {
        int width = frame.Width, height = frame.Height;
        bool popup = view == View.Redistribute;
        var region = view switch
        {
            View.Equip => new Rect(width * 2 / 3, height / 5, width / 3, height / 2),
            View.Enhance => new Rect(width / 4, height / 2, width / 4, height / 2),
            View.Redistribute => new Rect(width / 4, height / 4, width / 4, height / 3),
            _ => new Rect(width / 10, height / 5, width * 3 / 10, height / 2)
        };
        using var crop = new Mat(frame, region);
        using var cyan = Cyan(crop);
        using var solid = new Mat();
        Cv2.Threshold(cyan, solid, 60, 255, ThresholdTypes.Binary);
        Cv2.FindContours(solid, out OpenCvSharp.Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var books = contours.Select(c => Cv2.BoundingRect(c))
            .Where(r => r.Height >= height / 125f && r.Height <= height / 45f &&
                r.Width >= .58f * r.Height && r.Width <= 1.05f * r.Height)
            .OrderBy(r => r.Y).ThenBy(r => r.X).ToArray();
        var seen = new HashSet<(int, int)>();
        foreach (var book in books)
        {
            int bx = book.X + book.Width / 2, by = book.Y + book.Height / 2;
            int x = region.X + bx;
            foreach (float p in Pitches(x, bx, by))
            {
                if (p < height / 55f || p > height / 25f || Math.Abs(book.Height / p - (popup ? .53f : .46f)) > .13f) continue;
                float step = popup ? 1.8f * p : p;
                // One icon can be missed or merged. Walk the column from any icon that was found.
                int above = 0, below = 0;
                while (above < 5 && IsRow(bx, by - (above + 1) * step, p)) above++;
                while (below < 5 && IsRow(bx, by + (below + 1) * step, p)) below++;
                int count = above + below + 1;
                if (count > 4 || popup && count < 2) continue;
                int y = region.Y + by - (int)Math.Round(above * step);
                if (!seen.Add((x / 4, y / 4))) continue;
                // The modal covers the artwork. Read the dim slot heading in the same OCR pass.
                ArcanaCard? card = null;
                if (popup)
                {
                    if (Math.Abs((y + (count - 1) * step / 2 - height / 2f) / p + 1.85f) > .45f) continue;
                }
                else
                {
                    if (view != View.Inventory && Math.Abs(y / p - (view == View.Enhance ? 24.85f : 13.2f)) > 1.05f) continue;
                    if (Stage == "rows") Stage = "art";
                    card = view == View.Inventory ? TooltipCard(frame, x, y, p) : CardAt(frame, p);
                    if (card == null || view != View.Inventory && Math.Abs(y / p -
                        ((view == View.Enhance ? 24.36f : 12.69f) + (card == ArcanaCard.Scale ? 1 : 0))) > .45f) continue;
                }
                if (Stage is "rows" or "art") Stage = "text";
                if (Labels(frame, x, y, p, count, view) is not { } pixels) continue;
                var last = _last[(int)view];
                if (last == null || last.Job != job || last.Card != card || !SameText(last.Text, pixels))
                {
                    last = new(job, card, pixels, await ReadSkillsAsync(pixels, count, job, card));
                    _last[(int)view] = last;
                }
                if (last.Result is not { } match) return null;
                Stage = "read";
                return new(view == View.Enhance, x, y, p, match.Card, match.Skills, popup, view == View.Inventory)
                    { Levels = ReadLevels(frame, x, y, p, count, view) };
            }
        }
        return null;

        IEnumerable<float> Pitches(int x, int bx, int by)
        {
            float? column = view == View.Equip ? (width - x) / 11.88f : view == View.Enhance ? (width / 2f - x) / 6.13f
                : popup ? (width / 2f - x) / 7.48f : null;
            if (exact is { } sure)
            {
                // The UI size gives the row height. The icon must still stand where this view has its column.
                if (column is not { } measured || Math.Abs(measured - sure) <= .03f * sure) yield return sure;
            }
            else if (column is { } measured) yield return measured;
            else
            {
                // The tooltip opens beside the list and shares the scale of the enhanced card.
                if (known is { } pitch) yield return pitch;
                yield return x / 17.05f;
                foreach (var other in books.Where(r => Math.Abs(r.X + r.Width / 2 - bx) <= 2 && r.Y > by))
                    yield return other.Y + other.Height / 2 - by;
            }
        }

        // A name without a recognised icon still belongs to the card. Leaving it out would report the skill
        // as missing; if it turns out to be unreadable, the whole card stays unread instead.
        bool IsRow(int x, float y, float p)
        {
            if (IsBook(x, y, p)) return true;
            if (popup) return false;
            var box = new Rect(x + (int)(.4f * p), (int)Math.Round(y - .25f * p), (int)(2.4f * p), (int)(.5f * p));
            if (box.Left < 0 || box.Top < 0 || box.Right > cyan.Width || box.Bottom > cyan.Height) return false;
            using var area = new Mat(cyan, box);
            using var text = new Mat();
            Cv2.Threshold(area, text, 40, 255, ThresholdTypes.Binary);
            return Cv2.CountNonZero(text) > .06 * box.Width * box.Height;
        }

        bool IsBook(int x, float y, float p)
        {
            int half = (int)Math.Round(.19f * p);
            var box = new Rect(x - half, (int)Math.Round(y) - half, 2 * half + 1, 2 * half + 1);
            if (box.Left < 0 || box.Top < 0 || box.Right > solid.Width || box.Bottom > solid.Height) return false;
            using var area = new Mat(solid, box);
            return Cv2.CountNonZero(area) > .4 * box.Width * box.Height;
        }
    }

    // Distance from grey towards cyan, tolerant of the absolute brightness of the game image.
    private static Mat Cyan(Mat image)
    {
        var channels = Cv2.Split(image);
        try
        {
            var result = new Mat();
            Cv2.Min(channels[0], channels[1], result);
            Cv2.Subtract(result, channels[2], result);
            return result;
        }
        finally
        {
            foreach (var channel in channels) channel.Dispose();
        }
    }

    // Drifting particles behind the text must not trigger another OCR pass for each frame.
    internal static bool SameText(byte[] previous, byte[] current)
    {
        if (previous.Length != current.Length) return false;
        int changed = 0;
        for (int i = 0; i < current.Length; i++)
            if (Math.Abs(previous[i] - current[i]) > 64 && ++changed > 60) return false;
        return true;
    }

    private static byte[]? Labels(Mat frame, int x, int y, float pitch, int count, View view)
    {
        bool popup = view == View.Redistribute;
        int lines = popup ? count + 1 : count;
        using var sheet = new Mat(LineHeight * lines, LineWidth, MatType.CV_8UC1, Scalar.White);
        for (int row = 0; row < lines; row++)
        {
            bool heading = row == count;
            int cy = y + (int)Math.Round(row * pitch * (popup ? 1.8 : 1));
            int half = (int)Math.Round(pitch * (popup ? .29 : .25));
            double span = view switch { View.Redistribute => 11.8, View.Enhance => 9.2, View.Inventory => 6.1, _ => 7.9 };
            var box = heading
                ? new Rect(frame.Width - (int)(12.31 * pitch), (int)(4.98 * pitch), (int)(10 * pitch), (int)(.64 * pitch))
                : new Rect(x + (int)Math.Round((popup ? .39 : .32) * pitch), cy - half, (int)(span * pitch), 2 * half - 1);
            if (box.Left < 0 || box.Top < 0 || box.Right > frame.Width || box.Bottom > frame.Height) return null;
            using var label = new Mat(frame, box);
            using var ink = heading ? new Mat() : Cyan(label);
            if (heading) Cv2.InRange(label, new Scalar(25, 24, 20), new Scalar(55, 55, 50), ink);
            else
            {
                Cv2.MinMaxLoc(ink, out _, out double tint);
                if (tint < 60) return null;
                // Bright stroke centres contain red as well and would become hollow. The green
                // channel carries the shape, the tint only separates the name from other text.
                using var near = new Mat();
                Cv2.Threshold(ink, near, .3 * tint, 255, ThresholdTypes.Binary);
                using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new OpenCvSharp.Size(5, 5));
                Cv2.Dilate(near, near, kernel);
                using var green = new Mat();
                Cv2.ExtractChannel(label, green, 1);
                ink.SetTo(Scalar.Black);
                green.CopyTo(ink, near);
                Cv2.MinMaxLoc(ink, out _, out double peak);
                ink.ConvertTo(ink, MatType.CV_8UC1, 255 / (.7 * peak), -.25 / .7 * 255);
            }
            if (Cv2.CountNonZero(ink) < pitch) return null;
            Cv2.BitwiseNot(ink, ink);
            using var destination = new Mat(sheet, new Rect(24, row * LineHeight + 24,
                Math.Min(LineWidth - 48, (int)Math.Round(box.Width * 48d / box.Height)), 48));
            Cv2.Resize(ink, destination, destination.Size(), 0, 0, InterpolationFlags.Cubic);
        }
        var bytes = new byte[sheet.Rows * sheet.Cols];
        Marshal.Copy(sheet.Data, bytes, 0, bytes.Length);
        return bytes;
    }

    private static async Task<(ArcanaCard Card, int[] Skills)?> ReadSkillsAsync(
        byte[] text, int count, string job, ArcanaCard? expected)
    {
        var engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"))
            ?? OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null) return null;
        var card = expected;
        var ordered = new int[count];
        // A single misread row used to discard the whole card. Repeat unread rows with other stroke weights.
        for (int attempt = 0; attempt < 4 && (card == null || ordered.Contains(0)); attempt++)
        {
            var rows = await RecognizeAsync(engine, Variant(text, attempt));
            card ??= Slot(rows.GetValueOrDefault(count, ""));
            if (card is not { } slot) continue;
            for (int row = 0; row < count; row++)
                if (ordered[row] == 0) ordered[row] = Resolve(job, slot, rows.GetValueOrDefault(row, ""));
        }
        return card is { } found && !ordered.Contains(0) && ordered.Distinct().Count() == count ? (found, ordered) : null;
    }

    // The level stands at the right end of the row as "Lv. +3". Text recognition drops such short labels,
    // so compare the last digit itself. An unread level stays 0 and never discards the card.
    private static int[] ReadLevels(Mat frame, int x, int y, float pitch, int count, View view)
    {
        var (from, to) = view switch
        {
            View.Redistribute => (12.1f, 15.2f), View.Enhance => (9.6f, 11.4f), View.Inventory => (6.25f, 7.95f), _ => (8.2f, 9.95f)
        };
        float step = view == View.Redistribute ? 1.8f * pitch : pitch;
        int half = (int)Math.Round(pitch * .36f);
        var levels = new int[count];
        for (int row = 0; row < count; row++)
        {
            var box = new Rect(x + (int)(from * pitch), y + (int)Math.Round(row * step) - half, (int)((to - from) * pitch), 2 * half);
            if (box.Left < 0 || box.Top < 0 || box.Right > frame.Width || box.Bottom > frame.Height) continue;
            using var label = new Mat(frame, box);
            levels[row] = ReadLevel(label);
        }
        return levels;
    }

    internal static int ReadLevel(Mat label)
    {
        // White only: names are cyan, the arrows of the redistribution window red or green.
        using var ink = new Mat();
        var channels = Cv2.Split(label);
        Cv2.Min(channels[0], channels[1], ink);
        Cv2.Min(ink, channels[2], ink);
        foreach (var channel in channels) channel.Dispose();
        Cv2.MinMaxLoc(ink, out double floor, out double peak);
        if (peak - floor < 60) return 0;
        // Enlarge before the threshold, a digit may be only eight pixels high.
        using var large = new Mat();
        Cv2.Resize(ink, large, new OpenCvSharp.Size(), 4, 4, InterpolationFlags.Cubic);
        // At small sizes the plus sign touches a round digit. A higher threshold separates them.
        foreach (double part in new[] { .5, .62, .74, .84 })
        {
            using var solid = new Mat();
            Cv2.Threshold(large, solid, floor + part * (peak - floor), 255, ThresholdTypes.Binary);
            if (LastDigit(solid) is > 0 and var digit) return digit;
        }
        return 0;
    }

    private static int LastDigit(Mat solid)
    {
        Cv2.FindContours(solid, out OpenCvSharp.Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var parts = contours.Select(c => Cv2.BoundingRect(c)).Where(r => r.Height >= 8 && r.Width >= 4).OrderBy(r => r.X).ToArray();
        // "L" and the digit are the tall parts, with "v" and the plus sign between them.
        if (parts.Length < 4) return 0;
        int tall = parts.Max(r => r.Height);
        int last = Array.FindLastIndex(parts, r => r.Height >= .85f * tall);
        if (last < 3) return 0;
        var digit = parts[last];
        var plus = parts[last - 1];
        if (plus.Height > .85f * tall || Math.Abs(plus.Width - plus.Height) > .35f * plus.Height) return 0;
        var pixels = Shape(solid, digit);
        float aspect = digit.Width / (float)digit.Height;
        var matches = Digits.Value.Select(d => (d.Digit, Score: d.Pixels.Zip(pixels, (a, b) => a * b).Sum() - .5f * Math.Abs(d.Aspect - aspect)))
            .GroupBy(d => d.Digit).Select(g => (Digit: g.Key, Score: g.Max(d => d.Score))).OrderByDescending(d => d.Score).ToArray();
        return matches[0].Score >= .55f && matches[0].Score - matches[1].Score >= .15f ? matches[0].Digit : 0;
    }

    private static float[] Shape(Mat solid, Rect box)
    {
        using var part = new Mat(solid, box);
        using var small = new Mat();
        Cv2.Resize(part, small, new OpenCvSharp.Size(10, 14), 0, 0, InterpolationFlags.Area);
        var bytes = new byte[140];
        Marshal.Copy(small.Data, bytes, 0, bytes.Length);
        float mean = (float)bytes.Average(b => (double)b);
        var values = bytes.Select(b => b - mean).ToArray();
        float length = Math.Max(1, MathF.Sqrt(values.Sum(v => v * v)));
        for (int i = 0; i < values.Length; i++) values[i] /= length;
        return values;
    }

    private static (int, float, float[])[] LoadDigits()
    {
        var digits = new List<(int, float, float[])>();
        foreach (var (family, style) in new[] { ("Segoe UI", FontStyle.Regular), ("Segoe UI Semibold", FontStyle.Regular), ("Segoe UI", FontStyle.Bold) })
        // A card row holds one to four levels.
        for (int digit = 1; digit <= 4; digit++)
        {
            using var bitmap = new Bitmap(80, 100, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bitmap))
            using (var font = new Font(family, 64, style, GraphicsUnit.Pixel))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.DrawString(digit.ToString(System.Globalization.CultureInfo.InvariantCulture), font, Brushes.White, 10, 5);
            }
            using var image = new Mat(100, 80, MatType.CV_8UC1, Scalar.Black);
            for (int y = 0; y < 100; y++)
            for (int x = 0; x < 80; x++)
                if (bitmap.GetPixel(x, y).R > 127) image.Set(y, x, (byte)255);
            using var points = new Mat();
            Cv2.FindNonZero(image, points);
            var box = Cv2.BoundingRect(points);
            digits.Add((digit, box.Width / (float)box.Height, Shape(image, box)));
        }
        return digits.ToArray();
    }

    internal static byte[] Variant(byte[] text, int attempt)
    {
        if (attempt == 0) return text;
        using var sheet = new Mat(text.Length / LineWidth, LineWidth, MatType.CV_8UC1);
        Marshal.Copy(text, 0, sheet.Data, text.Length);
        if (attempt == 1) Cv2.Threshold(sheet, sheet, 128, 255, ThresholdTypes.Binary);
        else if (attempt == 2) Cv2.GaussianBlur(sheet, sheet, new OpenCvSharp.Size(5, 5), 0);
        else
        {
            using var kernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new OpenCvSharp.Size(3, 3));
            Cv2.Erode(sheet, sheet, kernel);
        }
        var bytes = new byte[text.Length];
        Marshal.Copy(sheet.Data, bytes, 0, bytes.Length);
        return bytes;
    }

    private static async Task<Dictionary<int, string>> RecognizeAsync(OcrEngine engine, byte[] text)
    {
        using var writer = new DataWriter();
        writer.WriteBytes(text);
        using var image = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Gray8, LineWidth, text.Length / LineWidth);
        var result = await engine.RecognizeAsync(image);
        return result.Lines.SelectMany(l => l.Words)
            .GroupBy(w => (int)((w.BoundingRect.Y + w.BoundingRect.Height / 2) / LineHeight))
            .ToDictionary(g => g.Key, g => string.Join(" ", g.OrderBy(w => w.BoundingRect.X).Select(w => w.Text)));
    }

    internal static ArcanaCard? Slot(string heading) => heading.Split(' ')[0].ToLowerInvariant() switch
    {
        "chalice" or "kelch" => ArcanaCard.Chalice,
        "parchment" or "pergament" => ArcanaCard.Parchment,
        "compass" or "kompass" => ArcanaCard.Compass,
        "bell" or "glocke" => ArcanaCard.Bell,
        "mirror" or "spiegel" => ArcanaCard.Mirror,
        "scale" or "scales" or "waage" => ArcanaCard.Scale,
        _ => null
    };

    internal static int Resolve(string job, ArcanaCard card, string label)
    {
        static string Key(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var key = Key(label);
        if (key.Length < 3) return 0;
        var pool = ArcanaPools.ForClass(job);
        var names = pool.Select(pair => (pair.Value, Skill: DaevanionCatalog.Default.GetSkill(pair.Key)!))
            .Select(s => (s.Skill.Id, Allowed: card is ArcanaCard.Chalice or ArcanaCard.Scale || s.Value == card,
                Distance: Math.Min(NameText.Levenshtein(key, Key(s.Skill.Name.En)),
                    NameText.Levenshtein(key, Key(s.Skill.Name.De)))))
            .OrderBy(s => s.Distance).ToArray();
        var best = names.Where(s => s.Allowed).Take(2).ToArray();
        // The pool is closed and small, so a clear lead allows a few misread letters. A closer
        // name from another card means that the card or the text was not read correctly.
        return best.Length == 2 && best[0].Distance <= key.Length / 3 && names[0].Distance == best[0].Distance &&
            best[1].Distance - best[0].Distance >= (best[0].Distance <= key.Length / 5 ? 1 : 3)
            ? best[0].Id : 0;
    }

    private static List<(ArcanaCard, float[])> LoadArt()
    {
        var art = new List<(ArcanaCard, float[])>();
        foreach (var card in Enum.GetValues<ArcanaCard>())
        foreach (var set in ArcanaSet.For(card))
        {
            using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "wwwroot", set.Image(card)));
            if (!image.Empty() && Sample(image, image.Width / 2f, image.Height / 2f, image.Width / 9.4f) is { } pixels)
                art.Add((card, pixels));
        }
        return art;
    }

    // Normalised, so gamma, HDR conversion and the dimming of a card do not change the match.
    private static float[]? Sample(Mat frame, float x, float y, float pitch)
    {
        int half = (int)(pitch * 2.4f);
        var box = new Rect((int)Math.Round(x) - half, (int)Math.Round(y) - half, half * 2, half * 2);
        if (half < 8 || box.Left < 0 || box.Top < 0 || box.Right > frame.Width || box.Bottom > frame.Height) return null;
        using var crop = new Mat(frame, box);
        using var small = new Mat();
        Cv2.Resize(crop, small, new OpenCvSharp.Size(24, 24), 0, 0, InterpolationFlags.Area);
        var bytes = new byte[24 * 24 * 3];
        Marshal.Copy(small.Data, bytes, 0, bytes.Length);
        float mean = (float)bytes.Average(b => (double)b);
        var values = bytes.Select(b => b - mean).ToArray();
        float length = MathF.Sqrt(values.Sum(v => v * v));
        // Less than three levels of contrast is an empty background.
        if (length < 3 * MathF.Sqrt(values.Length)) return null;
        for (int i = 0; i < values.Length; i++) values[i] /= length;
        return values;
    }

    internal ArcanaCard? CardAt(Mat frame, float pitch) =>
        CardAt(frame, frame.Width / 2f - .6f * pitch, 12 * pitch, pitch);

    // The tooltip header carries a small copy of the card. Scale has one more stat line below it.
    internal ArcanaCard? TooltipCard(Mat frame, int x, int y, float pitch)
    {
        const float size = .366f;
        var single = CardAt(frame, x + 6.96f * pitch, y - 5.43f * pitch, size * pitch);
        if (single is { } card && card != ArcanaCard.Scale) return card;
        return CardAt(frame, x + 6.96f * pitch, y - 6.43f * pitch, size * pitch) == ArcanaCard.Scale ? ArcanaCard.Scale : null;
    }

    private ArcanaCard? CardAt(Mat frame, float x, float y, float pitch)
    {
        if (Sample(frame, x, y, pitch) is not { } target) return null;
        var matches = _art.Value.Select(a =>
        {
            float score = 0;
            for (int i = 0; i < target.Length; i++) score += a.Pixels[i] * target[i];
            return (a.Card, Score: score);
        }).OrderByDescending(a => a.Score).ToArray();
        if (matches.Length == 0 || matches[0].Score < .7f ||
            matches.Any(m => m.Card != matches[0].Card && m.Score >= matches[0].Score - .08f)) return null;
        return matches[0].Card;
    }
}
