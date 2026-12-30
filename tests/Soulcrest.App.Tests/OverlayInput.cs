using System.Windows.Forms;
using Soulcrest.App.Overlay;

namespace Soulcrest.App.Tests;

internal static class OverlayInput
{
    /// <summary>What Windows itself decides by: a click-through overlay leaves every click to the game.</summary>
    internal static bool ClickThrough(Form overlay) =>
        (NativeMethods.GetWindowLongPtr(overlay.Handle, NativeMethods.GWL_EXSTYLE) & NativeMethods.WS_EX_TRANSPARENT) != 0;
}
