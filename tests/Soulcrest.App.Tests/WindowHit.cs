using System.Runtime.InteropServices;

namespace Soulcrest.App.Tests;

/// <summary>Asks Windows which window a click would reach.</summary>
internal static class WindowHit
{
    /// <summary>
    /// The window at a screen point. Other programs and parallel test runs may cover the spot; then the windows of this test are raised
    /// above them in their own order and Windows is asked again.
    /// </summary>
    internal static nint At(Point point)
    {
        var hit = WindowFromPoint(point);
        for (var attempt = 0; attempt < 20 && GetWindowThreadProcessId(hit, 0) != GetCurrentThreadId(); attempt++)
        {
            var own = new List<nint>();
            EnumThreadWindows(GetCurrentThreadId(), (window, _) => { if (IsWindowVisible(window)) own.Add(window); return true; }, 0);
            own.Reverse(); // Windows lists them from top to bottom.
            foreach (var window in own) SetWindowPos(window, Topmost, 0, 0, 0, 0, NoSizeMoveOrActivation);
            hit = WindowFromPoint(point);
        }
        return hit;
    }

    private const nint Topmost = -1;
    private const uint NoSizeMoveOrActivation = 0x0001 | 0x0002 | 0x0010;
    private delegate bool WindowCallback(nint window, nint state);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, nint process);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, WindowCallback callback, nint state);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
