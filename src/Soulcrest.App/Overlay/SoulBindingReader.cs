using System.Runtime.InteropServices;
using OpenCvSharp;
using Soulcrest.App.Combat;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Text;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Soulcrest.App.Overlay;

/// <param name="Target">Pool name of an attribute or a decimal skill ID, null where the name could not be read.</param>
internal readonly record struct SoulBindingRow(string? Target, bool Extra);

/// <param name="Types">Equipment types whose items carry the shown name; empty where the name was not recognised.</param>
/// <param name="Details">The game shows the description of a skill where the overlay has its column.</param>
internal sealed record SoulBindingPanel(float Pitch, SoulBindingRow[] Rows, string[] Types, bool Details = false)
{
    internal static bool Same(SoulBindingPanel? a, SoulBindingPanel? b) => a != null && b != null &&
        Math.Abs(a.Pitch - b.Pitch) <= .02f * a.Pitch && a.Rows.AsSpan().SequenceEqual(b.Rows) && a.Types.SequenceEqual(b.Types);

    /// <summary>
    /// The animation of a roll covers one row for a moment. Everything else that can be read still shows the item from before.
    /// </summary>
    internal static bool Rolling(SoulBindingPanel before, SoulBindingPanel now)
    {
        if (Math.Abs(before.Pitch - now.Pitch) > .02f * before.Pitch || now.Rows.Length > before.Rows.Length || now.Rows.Length < before.Rows.Length - 1 ||
            now.Types.Length > 0 && !now.Types.SequenceEqual(before.Types)) return false;
        return before.Rows.Where((row, i) => i >= now.Rows.Length || now.Rows[i] != row).Count() <= 1;
    }
}

// The Soul Binding tab of the enhancement menu. Everything on its left side scales from the upper left corner.
internal sealed class SoulBindingReader
{
    internal const float FirstRow = 16.96f, RowStep = 1.9f, Left = 2.935f, Right = 13f, RateBar = 15.43f;
    private const int MaximumRows = 8;
    private sealed record Reading(string Job, byte[] Text, (string?[] Names, string[] Types) Result);
    private Reading? _last;

    internal string Stage { get; private set; } = "none";

    internal static Rectangle Header(System.Drawing.Size game, float? pitch = null) =>
        new(game.Width / 4, 0, game.Width / 2, ArcanaPanelReader.HeaderHeight(game, pitch));

    // The enhancement menu has five tabs, the fourth one lies six rows right of the centre.
    internal static bool HasTab(Mat strip, float? pitch = null) =>
        !strip.Empty() && strip.Type() == MatType.CV_8UC3 && ArcanaPanelReader.HasTab(strip, strip.Width / 2, 4.4f, false, pitch);

    internal async Task<SoulBindingPanel?> ReadAsync(Mat frame, string job, float? known = null)
    {
        Stage = "tab";
        if (frame.Empty() || frame.Type() != MatType.CV_8UC3 || frame.Height < 400) return null;
        var header = Header(new(frame.Width, frame.Height), known);
        using (var strip = new Mat(frame, new Rect(header.X, header.Y, header.Width, header.Height)))
            if (!HasTab(strip, known)) return null;
        Stage = "layout";
        float p = 0;
        Names? sheet = null;
        foreach (float pitch in Pitches(frame, known))
        {
            Stage = "rows";
            if ((sheet = Sheet(frame, p = pitch)) != null) break;
        }
        if (sheet == null) return null;
        Stage = "text";
        var last = _last;
        if (last == null || last.Job != job || !ArcanaPanelReader.SameText(last.Text, sheet.Text))
            _last = last = new(job, sheet.Text, await ReadNamesAsync(sheet, job));
        var rows = last.Result.Names.Select((name, i) => new SoulBindingRow(name, sheet.Rows[i].Extra)).ToArray();
        // Text below the last binding has no bar. A row in between always stays, because later rows keep their place.
        int count = rows.Length;
        while (count > 0 && rows[count - 1].Target == null && !sheet.Rows[count - 1].Bar) count--;
        rows = rows[..count];
        Stage = "read";
        return new(p, rows, last.Result.Types, HasDetails(frame, p));
    }

    private static bool Coloured(Vec3b c)
    {
        int high = Math.Max(c.Item0, Math.Max(c.Item1, c.Item2)), low = Math.Min(c.Item0, Math.Min(c.Item1, c.Item2));
        return high > 130 && high - low > 45;
    }

    // The thick bar of the binding rate gives the scale and proves the layout: its left edge and its height
    // on the screen must fit together. The glowing edge of a selected row can pass for it, but lies further down.
    // With a known UI size only the place of the bar is read, as proof that an item with bindings is shown.
    private static float[] Pitches(Mat frame, float? known)
    {
        int width = frame.Width / 3, top = frame.Height * 3 / 10, height = frame.Height * 3 / 10;
        if (known is { } size) (width, top, height) = (Math.Min(frame.Width, (int)(14 * size)), (int)(14.9f * size), (int)(1.1f * size));
        using var mask = new Mat(height, width, MatType.CV_8UC1, Scalar.Black);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            if (Coloured(frame.At<Vec3b>(top + y, x))) mask.Set(y, x, (byte)255);
        Cv2.FindContours(mask, out OpenCvSharp.Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var pitches = new List<float>();
        foreach (var bar in contours.Select(c => Cv2.BoundingRect(c)).OrderBy(bar => bar.Y))
        {
            float p = (top + bar.Y + bar.Height / 2f) / RateBar;
            if (known is { } sure)
            {
                if (Math.Abs(p - sure) > .02f * sure) continue;
                p = sure;
            }
            if (p >= frame.Height / 55f && p <= frame.Height / 25f && Math.Abs(bar.X / p - Left) < .12f &&
                bar.Width >= .6f * p && bar.Width <= (Right - Left + .15f) * p && bar.Height >= .24f * p && bar.Height <= .5f * p) pitches.Add(p);
        }
        return pitches.ToArray();
    }

    // The description is a lighter box with a long straight left edge beside the bindings.
    private static bool HasDetails(Mat frame, float p)
    {
        int step = Math.Max(2, (int)(.1f * p)), bottom = Math.Min(frame.Height, (int)(27 * p)), last = Math.Min(frame.Width - step, (int)(15.6f * p));
        for (int x = (int)(14.6f * p); x < last; x++)
        for (int y = (int)(13 * p), run = 0; y < bottom; y++)
        {
            run = Light(y, x + step) - Light(y, x - step) > 36 ? run + 1 : 0;
            if (run > 3 * p) return true;
        }
        return false;

        int Light(int y, int x)
        {
            var c = frame.At<Vec3b>(y, x);
            return c.Item0 + c.Item1 + c.Item2;
        }
    }

    private sealed record Names(byte[] Text, (bool Skill, bool Extra, bool Bar, int NameEnd)[] Rows);

    private static Names? Sheet(Mat frame, float p)
    {
        const int height = ArcanaPanelReader.LineHeight, width = ArcanaPanelReader.LineWidth;
        var rows = new List<(bool, bool, bool, int)>();
        using var sheet = new Mat(height * (MaximumRows + 1), width, MatType.CV_8UC1, Scalar.White);
        // The item name stands above its picture. It is only a hint, an unreadable one does not matter.
        Line(new Rect((int)(1.2f * p), (int)(4.25f * p), (int)(13 * p), (int)(.92f * p)), 0);
        for (int i = 0; i < MaximumRows; i++)
        {
            float y = (FirstRow + i * RowStep) * p;
            int half = (int)Math.Round(.27f * p);
            if (y + p > frame.Height) break;
            bool skill = Share(3.02f, 3.42f, y - .18f * p, y + .18f * p, c => Coloured(c) && c.Item2 < c.Item1) > .4f;
            float start = skill ? 3.52f : Left - .07f;
            var box = new Rect((int)(start * p), (int)Math.Round(y) - half, (int)((Right + .05f - start) * p), 2 * half);
            if (Line(box, i + 1) is not { } end) break;
            // The additional binding has a violet strip behind it.
            bool extra = Share(5, 6.5f, y + .33f * p, y + .43f * p, c => c.Item0 > c.Item1 + 24 && c.Item2 > c.Item1 + 10) > .6f;
            bool bar = Share(Left + .05f, Left + .25f, y + .58f * p, y + .64f * p, Coloured) > .4f;
            rows.Add((skill, extra, bar, end));
        }
        if (!rows.Any(row => row.Item3)) return null;
        var bytes = new byte[sheet.Rows * sheet.Cols];
        Marshal.Copy(sheet.Data, bytes, 0, bytes.Length);
        return new(bytes, rows.ToArray());

        float Share(float left, float right, float top, float bottom, Func<Vec3b, bool> match)
        {
            int hits = 0, all = 0, last = Math.Min((int)bottom, frame.Height - 1), end = Math.Min((int)(right * p), frame.Width);
            for (int y = (int)top; y <= last; y++)
            for (int x = (int)(left * p); x < end; x++, all++)
                if (match(frame.At<Vec3b>(y, x))) hits++;
            return all == 0 ? 0 : hits / (float)all;
        }

        // Copies one line and returns where its name ends: before the first gap that is wider than a space.
        int? Line(Rect box, int line)
        {
            box &= new Rect(0, 0, frame.Width, frame.Height);
            if (box.Width < 8 || box.Height < 6) return null;
            using var part = new Mat(frame, box);
            using var ink = new Mat();
            Cv2.ExtractChannel(part, ink, 1);
            Cv2.MinMaxLoc(ink, out _, out double peak);
            if (peak < 110) return null;
            ink.ConvertTo(ink, MatType.CV_8UC1, 255 / (.7 * peak), -.2 / .7 * 255);
            int end = box.Width, gap = 0;
            bool begun = false;
            for (int x = 0; x < box.Width; x++)
            {
                bool empty = true;
                for (int y = 0; y < box.Height && empty; y++) empty = ink.At<byte>(y, x) < 90;
                if (!empty) { begun = true; gap = 0; }
                else if (begun && ++gap > .42f * p) { end = x - gap / 2; break; }
            }
            if (!begun) return null;
            Cv2.BitwiseNot(ink, ink);
            double scale = Math.Min(48d / box.Height, (width - 48d) / box.Width);
            using var target = new Mat(sheet, new Rect(24, line * height + 24, (int)(box.Width * scale), (int)(box.Height * scale)));
            Cv2.Resize(ink, target, target.Size(), 0, 0, InterpolationFlags.Cubic);
            return 24 + (int)(end * scale);
        }
    }

    private static async Task<(string?[] Names, string[] Types)> ReadNamesAsync(Names sheet, string job)
    {
        var names = new string?[sheet.Rows.Length];
        string[] types = [];
        var engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"))
            ?? OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null) return (names, types);
        for (int attempt = 0; attempt < 4 && (types.Length == 0 || names.Contains(null)); attempt++)
        {
            using var writer = new DataWriter();
            writer.WriteBytes(ArcanaPanelReader.Variant(sheet.Text, attempt));
            using var image = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Gray8,
                ArcanaPanelReader.LineWidth, sheet.Text.Length / ArcanaPanelReader.LineWidth);
            var words = (await engine.RecognizeAsync(image)).Lines.SelectMany(line => line.Words).ToArray();
            string Text(int line, int end) => string.Join(" ", words.Select(w => (w.Text, Box: w.BoundingRect))
                .Where(w => (int)((w.Box.Y + w.Box.Height / 2) / ArcanaPanelReader.LineHeight) == line && w.Box.X + w.Box.Width / 2 < end)
                .OrderBy(w => w.Box.X).Select(w => w.Text));
            if (types.Length == 0) types = ItemTypes(job, Text(0, int.MaxValue));
            for (int i = 0; i < names.Length; i++)
                names[i] ??= Resolve(job, Text(i + 1, sheet.Rows[i].NameEnd), sheet.Rows[i].Skill);
        }
        return (names, types);
    }

    private static string Key(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    // Pool names are English. The German client is covered where the catalogue has a German stat name.
    private static readonly Lazy<(string Name, string Key)[]> Attributes = new(() => Enumerable.Range(1, 1023)
        .Select(id => (Name: GearPresentation.Stat((ushort)id), Native: NativeStatDisplayBindings.Stats.GetValueOrDefault((ushort)id)))
        .Where(stat => SkillGear.Attributes.Contains(stat.Name))
        .SelectMany(stat => new[] { stat.Name, stat.Native is { } id ? CombatEffectCatalog.Default.StatLabel(id, "de") : stat.Name }
            .Select(label => (stat.Name, Key: Key(label))))
        .Where(stat => stat.Key.Length > 1).Distinct().ToArray());

    internal static string? Resolve(string job, string label, bool skill)
    {
        if (skill) return ArcanaPanelReader.Resolve(job, ArcanaCard.Scale, label) is > 0 and var id ? id.ToString() : null;
        var key = Key(label);
        if (key.Length < 2) return null;
        var best = Attributes.Value.GroupBy(a => a.Name)
            .Select(g => (Name: g.Key, Distance: g.Min(a => NameText.Levenshtein(key, a.Key)))).OrderBy(a => a.Distance).Take(2).ToArray();
        // Several attributes differ in two letters only, so a misread name needs a clear lead.
        return best[0].Distance == 0 && best[1].Distance > 0 ||
            best[0].Distance <= key.Length / 4 && best[1].Distance - best[0].Distance >= 2 ? best[0].Name : null;
    }

    /// <summary>"+15 Splendent Ebony Dragon Lo..." is cut off, so every item with that beginning counts.</summary>
    internal static string[] ItemTypes(string job, string title)
    {
        var text = title.Trim();
        int name = text.IndexOf(' ');
        if (name > 0 && text[..name].Any(char.IsDigit)) text = text[name..];
        bool cut = text.EndsWith('.') || text.EndsWith('…');
        var key = Key(text);
        if (key.Length < 5) return [];
        var matches = SkillGear.Items.Where(item => item.Job.Length == 0 || item.Job == job)
            .Select(item => (item.Type, Key: Key(item.Name)))
            .Select(item => (item.Type, Distance: NameText.Levenshtein(key, cut && item.Key.Length > key.Length ? item.Key[..key.Length] : item.Key)))
            .ToArray();
        int best = matches.Min(item => item.Distance);
        return best > key.Length / 6 ? [] : matches.Where(item => item.Distance == best).Select(item => item.Type).Distinct().Order().ToArray();
    }
}
