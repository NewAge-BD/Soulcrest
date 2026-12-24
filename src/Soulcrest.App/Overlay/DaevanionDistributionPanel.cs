using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Soulcrest.App.Services;
using Soulcrest.Core.Daevanion;
using Soulcrest.Ocr.Daevanion;

namespace Soulcrest.App.Overlay;

public enum DaevanionPanelTone { Buy, Refund, Paused, Done }
/// <param name="Value">Nodes still to buy.</param>
/// <param name="Remove">Nodes that have to go.</param>
public sealed record DaevanionPanelRow(string Name, string Value, bool Selected, bool Done, string Remove = "");

/// <summary>Everything the panel says; also the source of the texts in tests and previews.</summary>
public sealed record DaevanionPanelContent(DaevanionPanelTone Tone, string Title, string Headline, string Step, string Detail,
    string? Notice, double Progress, string FreeLabel, string Free, IReadOnlyList<DaevanionPanelRow> Rows)
{
    public static DaevanionPanelContent From(DaevanionDistributionView view, int? shown, string language)
    {
        bool german = language.StartsWith("de", StringComparison.OrdinalIgnoreCase);
        string T(string de, string en) => german ? de : en;
        string Points(int n) => n + " " + (n == 1 ? T("Punkt", "point") : T("Punkte", "points"));
        var rows = view.Boards.Select(b =>
        {
            int Count(IReadOnlyList<int>? ids) => ids is null ? 0 : b.Board.Nodes.Count(n => ids.Contains(n.Id));
            int remove = Count(view.Steps?.Refunds), add = Count(view.Steps?.Purchases);
            return new DaevanionPanelRow(b.Board.Name.For(language), b.Open is null ? "?" : b.Open == 0 ? "✓" : add > 0 ? "+" + add : "",
                b.Board.Id == shown, b.Open == 0, remove > 0 ? "−" + remove : "");
        }).ToArray();
        DaevanionPanelContent Build(DaevanionPanelTone tone, string headline, string step, string detail, string? notice = null) =>
            new(tone, T("Punkte verteilen", "Assign points"), headline, step, detail, notice,
                view.Steps is { PlannedCost: > 0 } s ? Math.Clamp(1 - s.OpenCost / (double)s.PlannedCost, 0, 1) : view.Steps is null ? 0 : 1,
                T("Freie Punkte", "Free points"), view.Steps is null ? "—" : view.Steps.Free?.ToString() ?? "?", rows);
        if (view.Steps is not { } steps)
            return Build(DaevanionPanelTone.Paused, T("Pausiert", "Paused"), T("Stand unklar", "State unclear"),
                T("Neu einloggen, dann geht es weiter", "Log in again to continue"));
        string? outside = steps.Outside.Count switch
        {
            0 => null,
            1 when view.Node(steps.Outside[0]) is { } node => DaevanionDistributionView.Label(node, language)
                + T(" ist nicht im Plan und bereits gekauft", " is not planned, but already bought"),
            var n => n + T(" gekaufte Nodes sind nicht im Plan", " bought nodes are not planned")
        };
        if (steps.Done) return Build(DaevanionPanelTone.Done, view.Boards.Count > 1 ? T("Alle Boards", "All boards") : rows[0].Name,
            T("Fertig verteilt", "All assigned"), outside is null ? T("Entspricht dem Plan", "Matches the plan") : T("Alle geplanten Nodes sind aktiv", "All planned nodes are active"), outside);
        bool refund = steps.NextRefund is not null;
        if ((steps.NextRefund ?? steps.NextPurchase) is not int next || view.Node(next) is not { } target)
            return Build(DaevanionPanelTone.Paused, T("Punkte fehlen", "Points missing"), T("Kein Kauf möglich", "Nothing to buy"),
                F(T("Für den Plan fehlen {0}", "The plan needs {0} more"), Points(steps.Shortage)), outside);
        var board = view.BoardOf(next)!;
        int count = refund ? steps.Refunds.Count : steps.Purchases.Count;
        var detail = (board.Id != shown ? T("Auf ", "On ") + board.Name.For(language) + " · " : "")
            + (refund ? T("gibt ", "returns ") : "") + Points(view.CostOf(next)) + " · " + T("noch ", "") + count + T("", " left");
        // The open board may miss nodes that cannot be bought yet, while the next step is on another board.
        bool waiting = board.Id != shown && view.Boards.FirstOrDefault(b => b.Board.Id == shown).Board is { } open
            && steps.Purchases.Any(id => open.Nodes.Any(n => n.Id == id)) && !steps.Buyable.Any(id => open.Nodes.Any(n => n.Id == id));
        // Enough points, but another step has to come first.
        bool held = waiting && steps.Held.Any(id => view.BoardOf(id)?.Id == shown);
        return Build(refund ? DaevanionPanelTone.Refund : DaevanionPanelTone.Buy,
            steps.Temporary ? T("Vorübergehend zurücknehmen", "Refund for now") : refund ? T("Als Nächstes zurücknehmen", "Refund next") : T("Als Nächstes kaufen", "Buy next"),
            DaevanionDistributionView.Label(target, language), detail,
            steps.Shortage > 0 ? F(T("Für den ganzen Plan fehlen {0}", "The whole plan needs {0} more"), Points(steps.Shortage)) : steps.Temporary ? T("Gehört zum Plan und wird später wieder gekauft", "Part of the plan, will be bought again later") : held ? T("Dieses Board kommt nach dem nächsten Schritt", "This board follows after the next step") : waiting ? T("Auf diesem Board reichen die Punkte noch nicht", "Not enough points for this board yet")
            : refund || steps.Refunds.Count > 0 ? null : outside);
        static string F(string text, string value) => text.Replace("{0}", value);
    }
}

/// <summary>Panel right of the board; the button below the rows is a window of its own, everything else is click-through.</summary>
public sealed record DaevanionPanelLayout(Rectangle Bounds, Rectangle Button, float Scale)
{
    public const int LogicalWidth = 220, LogicalMinimum = 168;
    private const int Header = 34, Step = 78, Notice = 46, Bar = 16, Free = 30, Row = 27, Footer = 48;
    public static readonly DaevanionPanelLayout Empty = new(Rectangle.Empty, Rectangle.Empty, 1);
    public bool HasSpace => !Bounds.IsEmpty;

    internal static int Height(DaevanionPanelContent content) => Header + Step + (content.Notice is null ? 0 : Notice) + Bar + Free
        + content.Rows.Count * Row + Footer;

    public static DaevanionPanelLayout Build(DaevanionPanelContent content, DaevanionBoard board, DaevanionBoardDetection detection,
        Size client, Rectangle controls = default, int dpi = 96)
    {
        if (dpi is <= 0 or > 960 || DaevanionToggleLayout.BoardArea(board, detection) is not { } area) return Empty;
        float scale = dpi / 96f;
        int S(int value) => (int)Math.Round(value * scale);
        int left = (int)Math.Ceiling(area.Right) + S(12);
        int width = Math.Min(S(LogicalWidth), client.Width - S(8) - left), height = S(Height(content));
        if (left < S(8) || width < S(LogicalMinimum)) return Empty;
        int top = S(8);
        if (!controls.IsEmpty && controls.Right > left && controls.Left < left + width) top = Math.Max(top, controls.Bottom + S(6));
        if (top + height > client.Height - S(8)) return Empty;
        var bounds = new Rectangle(left, Math.Clamp((int)Math.Floor(area.Top), top, client.Height - S(8) - height), width, height);
        return new(bounds, new(bounds.X + (width - S(DaevanionToggleRenderer.LogicalWidth)) / 2,
            bounds.Bottom - S(DaevanionToggleRenderer.LogicalHeight + 10), S(DaevanionToggleRenderer.LogicalWidth), S(DaevanionToggleRenderer.LogicalHeight)), scale);
    }

    public Bitmap Render(DaevanionPanelContent content)
    {
        var image = new Bitmap(Bounds.Width, Bounds.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var g = Graphics.FromImage(image);
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(Scale, Scale);
            Paint(g, content, Bounds.Width / Scale);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    private static void Paint(Graphics g, DaevanionPanelContent content, float width)
    {
        float height = Height(content), inner = width - 24;
        var ink = Color.FromArgb(248, 237, 202);
        var accent = content.Tone switch
        {
            DaevanionPanelTone.Refund => DaevanionRouteRenderer.RemovalColor, DaevanionPanelTone.Paused => Color.FromArgb(211, 190, 137),
            _ => DaevanionRouteRenderer.AdditionColor
        };
        using (var fill = new LinearGradientBrush(new RectangleF(0, 0, width, height), Color.FromArgb(246, 34, 42, 48), Color.FromArgb(246, 18, 24, 28), 90))
            g.FillRectangle(fill, .5f, .5f, width - 1, height - 1);
        using (var edge = new Pen(Color.FromArgb(143, 155, 162), .85f)) g.DrawRectangle(edge, .5f, .5f, width - 1, height - 1);
        Text(g, content.Title, new(12, 9, inner, 20), 14, ink, true, StringAlignment.Center);
        float y = Header;
        Box(y, Step - 8, accent, Color.FromArgb(215, 11, 15, 18));
        Text(g, content.Headline, new(22, y + 5, inner - 16, 17), 12, accent);
        Text(g, content.Step, new(22, y + 22, inner - 16, 24), 18, ink, true);
        Text(g, content.Detail, new(22, y + 47, inner - 16, 17), 12, Color.FromArgb(205, 212, 210));
        y += Step;
        if (content.Notice is { } notice)
        {
            Box(y, Notice - 8, DaevanionRouteRenderer.RemovalColor, Color.FromArgb(215, 48, 38, 34));
            Text(g, notice, new(22, y + 3, inner - 14, Notice - 14), 11.5f, ink, wrap: true);
            y += Notice;
        }
        using (var empty = new SolidBrush(Color.FromArgb(230, 8, 11, 13))) g.FillRectangle(empty, 12, y + 2, inner, 5);
        using (var done = new SolidBrush(content.Tone == DaevanionPanelTone.Done ? DaevanionRouteRenderer.AdditionColor : DaevanionRouteRenderer.RouteColor))
            g.FillRectangle(done, 12, y + 2, (float)(inner * content.Progress), 5);
        y += Bar;
        Text(g, content.FreeLabel, new(18, y, inner - 60, 20), 13, ink);
        Text(g, content.Free, new(12, y, inner - 6, 20), 14, ink, true, StringAlignment.Far);
        using (var line = new Pen(Color.FromArgb(70, 143, 155, 162), .8f)) g.DrawLine(line, 12, y + 23, 12 + inner, y + 23);
        y += Free;
        foreach (var row in content.Rows)
        {
            if (row.Selected) using (var mark = new SolidBrush(Color.FromArgb(60, 160, 175, 182))) g.FillRectangle(mark, 12, y - 2, inner, Row - 2);
            Text(g, row.Name, new(18, y + 1, inner - 88, 20), 13, ink);
            if (row.Done)
            {
                using var tick = new Pen(DaevanionRouteRenderer.AdditionColor, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(tick, [new PointF(width - 30, y + 11), new PointF(width - 26, y + 15), new PointF(width - 19, y + 5)]);
            }
            else
            {
                Text(g, row.Value, new(12, y + 1, inner - 6, 20), 13, Color.FromArgb(120, 190, 255), true, StringAlignment.Far);
                Text(g, row.Remove, new(12, y + 1, inner - 44, 20), 13, DaevanionRouteRenderer.RemovalColor, true, StringAlignment.Far);
            }
            y += Row;
        }

        void Box(float top, float size, Color bar, Color back)
        {
            using var fill = new SolidBrush(back);
            g.FillRectangle(fill, 12, top, inner, size);
            using var side = new SolidBrush(bar);
            g.FillRectangle(side, 12, top, 4, size);
        }
    }

    private static void Text(Graphics g, string text, RectangleF area, float size, Color color, bool bold = false,
        StringAlignment align = StringAlignment.Near, bool wrap = false)
    {
        // The shared generic format must stay unchanged, so this is always a copy.
        using var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = StringAlignment.Center };
        if (!wrap) format.FormatFlags |= StringFormatFlags.NoWrap;
        format.Trimming = StringTrimming.EllipsisCharacter;
        var style = bold ? FontStyle.Bold : FontStyle.Regular;
        var font = new Font("Palatino Linotype", size, style, GraphicsUnit.Pixel);
        try
        {
            // Long skill names shrink to the panel; only a very long one is cut.
            while (font.Size > size * .62f && (wrap ? g.MeasureString(text, font, new SizeF(area.Width, 999), format).Height > area.Height
                : g.MeasureString(text, font, 9999, format).Width > area.Width))
            {
                var smaller = new Font("Palatino Linotype", font.Size - .5f, style, GraphicsUnit.Pixel);
                font.Dispose();
                font = smaller;
            }
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, area, format);
        }
        finally { font.Dispose(); }
    }
}

/// <summary>Click-through picture of the panel. It never takes focus and never covers a click for the game.</summary>
internal sealed class DaevanionDistributionPanelForm : Form
{
    private (DaevanionPanelContent Content, IReadOnlyList<DaevanionPanelRow> Rows, Rectangle Bounds)? _shown;
    private bool? _recordings;
    internal DaevanionPanelContent? Content => Visible ? _shown?.Content : null;

    internal DaevanionDistributionPanelForm()
    {
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false; TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
    }
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT
            | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST; return cp; }
    }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { e.Cancel = true; base.OnDpiChanged(e); }

    internal bool Present(DaevanionPanelContent content, DaevanionPanelLayout layout, Point game, bool recordings)
    {
        var bounds = layout.Bounds;
        bounds.Offset(game);
        if (Visible && _shown is { } old && old.Bounds == bounds && old.Content with { Rows = content.Rows } == content
            && old.Rows.SequenceEqual(content.Rows) && _recordings == recordings) return true;
        try
        {
            using var image = layout.Render(content);
            Bounds = bounds;
            _ = Handle;
            NativeMethods.SetCaptureVisibility(Handle, recordings);
            _recordings = recordings;
            LayeredOverlayPresenter.Configure(this, true, 1);
            if (!LayeredOverlayPresenter.Present(this, image)) { Suppress(); return false; }
            _shown = (content, content.Rows, bounds);
            if (!Visible) Show();
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or ExternalException)
        {
            System.Diagnostics.Trace.TraceWarning("Daevanion distribution panel: {0}", error.GetType().Name);
            Suppress();
            return false;
        }
    }

    internal void Suppress() { _shown = null; if (!IsDisposed) Hide(); }
}
