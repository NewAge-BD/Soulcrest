using System.Drawing.Imaging;
using Soulcrest.App.Overlay;
using Soulcrest.Core.Daevanion;
using Soulcrest.Ocr.Daevanion;

namespace Soulcrest.App.Tests;

internal static class DaevanionHighlightImage
{
    /// <summary>One painted frame on a transparent picture; the app paints straight into its overlay window.</summary>
    public static Bitmap Render(this DaevanionHighlightRenderer renderer, Size size, DaevanionBoard board,
        IReadOnlyList<DaevanionNodeAnchor> anchors, IReadOnlySet<string> selected, Point origin = default, double? spacing = null, double phase = 0)
    {
        var image = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(image);
            renderer.Paint(graphics, board, anchors, selected, origin, spacing, phase);
            return image;
        }
        catch { image.Dispose(); throw; }
    }
}
