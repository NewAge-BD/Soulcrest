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

internal sealed record ArcanaPanel(bool Enhancement, int X, int Y, float Pitch, ArcanaCard Card, int[] Skills, bool Redistribution = false)
{
    internal static bool SameSelection(ArcanaPanel? previous, ArcanaPanel? current) =>
        ReferenceEquals(previous, current) || previous != null && current != null &&
        previous.Redistribution == current.Redistribution && previous.Enhancement == current.Enhancement && previous.Card == current.Card &&
        previous.X == current.X && previous.Y == current.Y && previous.Pitch == current.Pitch &&
        previous.Skills.AsSpan().SequenceEqual(current.Skills);
}

// Selecting another inventory item is local to the game. Identify the large card and
// read only its cyan skill labels, independently of any previous opening event.
internal sealed class ArcanaPanelReader
{
    private readonly Lazy<List<(ArcanaCard Card, byte[] Pixels)>> _art = new(LoadArt);
    private (string Job, ArcanaCard? Card, byte[] Text, (ArcanaCard Card, int[] Skills)? Result)? _last;
    private byte[] _scratch = [];
    private const int LineHeight = 96;
    private const int LineWidth = 1000;

    internal static Rectangle Header(System.Drawing.Size game) =>
        new(game.Width / 4, 0, game.Width / 4, game.Height / 6);

    // Probe only the top strip while idle. The active Equip tab has a pale blue glow
    // under the label in both views, with the other tabs dark.
    internal static bool HasEquipTab(Mat strip)
    {
        if (strip.Empty() || strip.Type() != MatType.CV_8UC3) return false;
        int height = strip.Height, width = strip.Width;
        for (int y = height / 3; y < height; y++)
        {
            float pitch = y / 3.27f;
            int count = 0, dim = 0;
            for (int dx = 0; dx <= 16; dx++)
            {
                int x = width - (int)((2 + dx * .2f) * pitch);
                if (x < 0 || x >= width) continue;
                var bgr = strip.At<Vec3b>(y, x);
                if (bgr.Item0 > 155 && bgr.Item0 > bgr.Item2 + 24 && bgr.Item1 > 90) count++;
                // The modal scrim leaves a faint blue highlight over an almost black tab.
                if (bgr.Item0 is >= 25 and <= 50 && bgr.Item0 > bgr.Item2 + 10 &&
                    bgr.Item0 > bgr.Item1 + 4 && strip.At<Vec3b>(y - (int)(pitch * .5), x).Item0 < 19)
                    dim++;
            }
            if (count >= 8 || dim >= 9) return true;
        }
        return false;
    }

    internal async Task<ArcanaPanel?> ReadAsync(Mat frame, string job)
    {
        if (frame.Empty() || frame.Type() != MatType.CV_8UC3 || frame.Height < 400) return null;
        var header = Header(new(frame.Width, frame.Height));
        using var strip = new Mat(frame, new Rect(header.X, header.Y, header.Width, header.Height));
        if (!HasEquipTab(strip)) return null;
        int height = frame.Height;
        foreach (var (enhance, popup) in new[] { (false, false), (true, false), (false, true) })
        {
            var region = popup
                ? new Rect(frame.Width / 4, height / 4, frame.Width / 4, height / 3)
                : enhance
                ? new Rect(frame.Width / 4, frame.Height / 2, frame.Width / 4, frame.Height / 2)
                : new Rect(frame.Width * 2 / 3, frame.Height / 5, frame.Width / 3, frame.Height / 2);
            using var crop = new Mat(frame, region);
            using var cyan = new Mat();
            Cv2.InRange(crop, new Scalar(150, 145, 0), new Scalar(255, 255, 100), cyan);
            Cv2.FindContours(cyan, out OpenCvSharp.Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            var books = contours.Select(c => Cv2.BoundingRect(c))
                .Where(r => r.Height >= height / 125f && r.Height <= height / 49f &&
                    r.Width >= .58f * r.Height && r.Width <= .95f * r.Height)
                .OrderBy(r => r.Y).ToArray();
            foreach (var book in books)
            {
                int x = region.X + book.X + book.Width / 2;
                int y = region.Y + book.Y + book.Height / 2;
                float p = popup ? (frame.Width / 2f - x) / 7.48f : (enhance ? (frame.Width / 2f - x) / 6.13f : (frame.Width - x) / 11.88f);
                if (p < frame.Height / 55f || p > frame.Height / 25f ||
                    Math.Abs(book.Height / p - (popup ? .53f : .46f)) > .1f ||
                    (!popup && Math.Abs(y / p - (enhance ? 24.85f : 13.2f)) > 1.05f)) continue;
                float step = popup ? 1.8f * p : p;
                int count = 1;
                while (count < 5 && books.Any(r => Math.Abs(r.X - book.X) <= 2 &&
                    Math.Abs(r.Y - book.Y - count * step) < .14f * p)) count++;
                if (count is < 2 or > 4) continue;
                // The modal covers the artwork. Read the dim slot heading in the same OCR pass.
                ArcanaCard? card = popup ? null : CardAt(frame, p);
                if (popup)
                {
                    if (Math.Abs((y + (count - 1) * step / 2 - height / 2f) / p + 1.85f) > .45f) continue;
                }
                else if (card == null ||
                    Math.Abs(y / p - ((enhance ? 24.36f : 12.69f) + (card == ArcanaCard.Scale ? 1 : 0))) > .45f)
                    continue;
                var pixels = Labels(frame, x, y, p, count, enhance, popup);
                if (pixels == null) continue;
                if (_last is not { } last || last.Job != job || last.Card != card || !pixels.AsSpan().SequenceEqual(last.Text))
                {
                    var skills = await ReadSkillsAsync(pixels, count, job, card);
                    _scratch = _last?.Text ?? [];
                    _last = (job, card, pixels, skills);
                }
                return _last.Value.Result is { } match ? new(enhance, x, y, p, match.Card, match.Skills, popup) : null;
            }
        }
        return null;
    }

    private byte[]? Labels(Mat frame, int x, int y, float pitch, int count, bool enhance, bool popup)
    {
        int lines = popup ? count + 1 : count;
        using var sheet = new Mat(LineHeight * lines, LineWidth, MatType.CV_8UC1, Scalar.White);
        for (int row = 0; row < lines; row++)
        {
            bool heading = row == count;
            int cy = y + (int)Math.Round(row * pitch * (popup ? 1.8 : 1));
            int half = (int)Math.Round(pitch * (popup ? .29 : .25));
            var box = heading
                ? new Rect(frame.Width - (int)(12.31 * pitch), (int)(4.98 * pitch), (int)(10 * pitch), (int)(.64 * pitch))
                : new Rect(x + (int)Math.Round((popup ? .39 : .32) * pitch), cy - half,
                    (int)((popup ? 11.8 : enhance ? 9.2 : 7.9) * pitch), 2 * half - 1);
            if (box.Left < 0 || box.Top < 0 || box.Right > frame.Width || box.Bottom > frame.Height) return null;
            using var label = new Mat(frame, box);
            using var mask = new Mat();
            if (heading) Cv2.InRange(label, new Scalar(25, 24, 20), new Scalar(55, 55, 50), mask);
            else Cv2.InRange(label, new Scalar(100, 100, 0), new Scalar(255, 255, 95), mask);
            if (Cv2.CountNonZero(mask) < pitch) return null;
            Cv2.BitwiseNot(mask, mask);
            using var destination = new Mat(sheet, new Rect(24, row * LineHeight + 24,
                Math.Min(LineWidth - 48, (int)Math.Round(box.Width * 48d / box.Height)), 48));
            Cv2.Resize(mask, destination, destination.Size(), 0, 0, InterpolationFlags.Cubic);
        }
        int length = sheet.Rows * sheet.Cols;
        if (_scratch.Length != length) _scratch = new byte[length];
        Marshal.Copy(sheet.Data, _scratch, 0, length);
        return _scratch;
    }

    private static async Task<(ArcanaCard Card, int[] Skills)?> ReadSkillsAsync(
        byte[] text, int count, string job, ArcanaCard? expected)
    {
        var engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"))
            ?? OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null) return null;
        using var writer = new DataWriter();
        writer.WriteBytes(text);
        using var image = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Gray8, LineWidth, text.Length / LineWidth);
        var result = await engine.RecognizeAsync(image);
        string Row(int row) => string.Join(" ", result.Lines.SelectMany(l => l.Words)
            .Where(w => (int)((w.BoundingRect.Y + w.BoundingRect.Height / 2) / LineHeight) == row)
            .OrderBy(w => w.BoundingRect.X).Select(w => w.Text));
        if ((expected ?? Slot(Row(count))) is not { } card) return null;
        var ids = new HashSet<int>();
        var ordered = new int[count];
        for (int row = 0; row < count; row++)
        {
            int id = Resolve(job, card, Row(row));
            if (id == 0 || !ids.Add(id)) return null;
            ordered[row] = id;
        }
        return (card, ordered);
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
        var best = pool.Where(pair => card is ArcanaCard.Chalice or ArcanaCard.Scale || pair.Value == card)
            .Select(pair => DaevanionCatalog.Default.GetSkill(pair.Key)!)
            .Select(s => (s.Id, Distance: Math.Min(NameText.Levenshtein(key, Key(s.Name.En)),
                NameText.Levenshtein(key, Key(s.Name.De)))))
            .OrderBy(s => s.Distance).Take(2).ToArray();
        return best.Length == 2 && best[0].Distance <= key.Length / 5 && best[0].Distance < best[1].Distance
            ? best[0].Id : 0;
    }

    private static List<(ArcanaCard, byte[])> LoadArt()
    {
        var art = new List<(ArcanaCard, byte[])>();
        foreach (var card in Enum.GetValues<ArcanaCard>())
        foreach (var set in ArcanaSet.For(card))
        {
            using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "wwwroot", set.Image(card)));
            if (!image.Empty()) art.Add((card, Sample(image, image.Width / 2f, image.Height / 2f, image.Width / 9.4f)));
        }
        return art;
    }

    private static byte[] Sample(Mat frame, float x, float y, float pitch)
    {
        int half = (int)(pitch * 2.4f);
        using var crop = new Mat(frame, new Rect((int)Math.Round(x) - half, (int)Math.Round(y) - half, half * 2, half * 2));
        using var small = new Mat();
        Cv2.Resize(crop, small, new OpenCvSharp.Size(24, 24), 0, 0, InterpolationFlags.Area);
        var bytes = new byte[24 * 24 * 3];
        Marshal.Copy(small.Data, bytes, 0, bytes.Length);
        return bytes;
    }

    internal ArcanaCard? CardAt(Mat frame, float pitch)
    {
        if (frame.Width < 7 * pitch) return null;
        var target = Sample(frame, frame.Width / 2f - .6f * pitch, 12 * pitch, pitch);
        int Distance(byte[] pixels)
        {
            int sum = 0;
            for (int i = 0; i < pixels.Length; i++) sum += Math.Abs(pixels[i] - target[i]);
            return sum / pixels.Length;
        }
        var matches = _art.Value.Select(a => (a.Card, Error: Distance(a.Pixels)))
            .OrderBy(a => a.Error).ToArray();
        if (matches.Length == 0 || matches[0].Error > 28 ||
            matches.Any(m => m.Card != matches[0].Card && m.Error <= matches[0].Error + 4)) return null;
        return matches[0].Card;
    }
}
