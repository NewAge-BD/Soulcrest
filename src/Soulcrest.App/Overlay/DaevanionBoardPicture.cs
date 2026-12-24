using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Soulcrest.Core.Daevanion;
using Soulcrest.Ocr.Daevanion;

namespace Soulcrest.App.Overlay;

/// <summary>Two equally sized layers of one board: the native nodes and the production overlay artwork above them.</summary>
public sealed record DaevanionBoardLayers(string Board, string Overlay, int Width, int Height);

/// <summary>Offline board view for the planner, drawn by the renderers of the in-game overlay.</summary>
public static class DaevanionBoardPicture
{
    public const int Spacing = 144, NodeSize = 114, Margin = 26;
    private static readonly ConcurrentDictionary<string, string> Icons = new();
    private static DaevanionOverlayRenderer? _iconRenderer;

    /// <summary>Left upper corner of a node in the pixels of both layers.</summary>
    public static Point Position(DaevanionBoard board, DaevanionNode node) => new(
        Margin + (node.Column - board.Nodes.Min(n => n.Column)) * Spacing,
        Margin + (node.Row - board.Nodes.Min(n => n.Row)) * Spacing);

    /// <param name="lit">Nodes drawn as activated.</param>
    /// <param name="route">Planned nodes; null draws no route.</param>
    /// <param name="removed">Activated in the game, but not part of the route.</param>
    public static DaevanionBoardLayers Render(DaevanionBoard board, IReadOnlySet<int> lit, IReadOnlySet<int>? route,
        IReadOnlySet<int> removed, string language, string? assetRoot = null)
    {
        var root = Path.GetFullPath(assetRoot ?? Path.Combine(AppContext.BaseDirectory, "wwwroot"));
        int left = board.Nodes.Min(n => n.Column), top = board.Nodes.Min(n => n.Row);
        var size = new Size((board.Nodes.Max(n => n.Column) - left) * Spacing + NodeSize + 2 * Margin,
            (board.Nodes.Max(n => n.Row) - top) * Spacing + NodeSize + 2 * Margin);
        var anchors = board.Nodes.Select(node => new DaevanionNodeAnchor(node.Row, node.Column,
            new(Position(board, node).X, Position(board, node).Y, NodeSize, NodeSize), 1)
        {
            Appearance = lit.Contains(node.Id) ? DaevanionNodeAppearance.Active : DaevanionNodeAppearance.Inactive
        }).ToArray();

        using var frames = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(frames))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var images = new Dictionary<string, Bitmap?>();
            try
            {
                foreach (var node in board.Nodes)
                {
                    bool start = node.Kind == DaevanionNodeKind.Start;
                    var id = start || lit.Contains(node.Id) ? node.FrameAssetId
                        : node.FrameAssetId.Replace("_sprite", "_disabled_sprite", StringComparison.Ordinal);
                    if (!images.TryGetValue(id, out var image))
                        images[id] = image = DaevanionCatalog.Default.GetAsset(id) is { } asset ? OverlayAsset.Load(root, asset.Path) : null;
                    if (image is null) continue;
                    var at = Position(board, node);
                    var box = new RectangleF(at.X, at.Y, NodeSize, NodeSize);
                    if (!start) box = Sprite(box);
                    g.DrawImage(image, box);
                }
            }
            finally { foreach (var image in images.Values) image?.Dispose(); }
        }

        using var overlay = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(overlay))
        {
            g.Clear(Color.Transparent);
            using var renderer = new DaevanionOverlayRenderer(root);
            renderer.Paint(g, board, anchors, language, spacing: Spacing);
            var detection = new DaevanionBoardDetection(board.FamilyId,
                new(Margin + NodeSize / 2d - (left - 1) * Spacing, Margin + NodeSize / 2d - (top - 1) * Spacing),
                Spacing, NodeSize, anchors.Where(a => board.Nodes.Any(n => n.Row == a.Row && n.Column == a.Column
                    && n.Kind != DaevanionNodeKind.Start)).ToArray(), 1) { StartVisible = true };
            var lines = new DaevanionRouteRenderer();
            if (route is not null)
            {
                var chosen = board.Nodes.Where(n => route.Contains(n.Id)).ToArray();
                var edges = chosen.SelectMany(a => chosen.Where(b => b.Id > a.Id
                    && Math.Abs(a.Row - b.Row) + Math.Abs(a.Column - b.Column) == 1).Select(b => (a.Id, b.Id))).ToArray();
                lines.Paint(g, board, detection, route, edges, true);
            }
            lines.PaintChanges(g, board, detection, new HashSet<int>(), removed);
        }
        return new(Encode(frames), Encode(overlay), size.Width, size.Height);
    }

    /// <summary>One activated node of a stat exactly as it looks on the board with the overlay, for the planner cards.</summary>
    public static string NodeIcon(DaevanionBoard board, DaevanionNode node, string language, string? assetRoot = null) =>
        Icons.GetOrAdd(language + "|" + node.FrameAssetId + "|" + string.Join("|", node.Effects.Select(e => e.StatId + "=" + e.Amount)), _ =>
        {
            var root = Path.GetFullPath(assetRoot ?? Path.Combine(AppContext.BaseDirectory, "wwwroot"));
            // The label plate of the overlay reaches below the node.
            const int margin = 6, plate = 16;
            using var image = new Bitmap(NodeSize + 2 * margin, NodeSize + 2 * margin + plate, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(image))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if (DaevanionCatalog.Default.GetAsset(node.FrameAssetId) is { } asset)
                {
                    using var frame = OverlayAsset.Load(root, asset.Path);
                    if (frame is not null) g.DrawImage(frame, Sprite(new(margin, margin, NodeSize, NodeSize)));
                }
                lock (Icons)
                    (_iconRenderer ??= new(root)).Paint(g, board with { Nodes = [node] },
                        [new(node.Row, node.Column, new(margin, margin, NodeSize, NodeSize), 1) { Appearance = DaevanionNodeAppearance.Active }],
                        language, spacing: Spacing);
            }
            return Encode(image);
        });

    // Sprites have a 134px canvas with visible bounds (5,6,126,125), see DaevanionOverlayRenderer.Preview.
    private static RectangleF Sprite(RectangleF box) => new(box.X - box.Width * 5 / 126, box.Y - box.Height * 6 / 125,
        box.Width * 134 / 126, box.Height * 134 / 125);

    private static string Encode(Bitmap image)
    {
        using var stream = new MemoryStream();
        image.Save(stream, ImageFormat.Png);
        return "data:image/png;base64," + Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
    }
}
