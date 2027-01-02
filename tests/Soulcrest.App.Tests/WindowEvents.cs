using System.Runtime.CompilerServices;

namespace Soulcrest.App.Tests;

/// <summary>
/// Raises the window events Windows Forms only offers to derived classes. They reach the production window exactly like the
/// real event, without a visible window, a pressed button or a private name of the window itself.
/// </summary>
internal static class WindowEvents
{
    public static void PressMouse(this Control window, Point at, MouseButtons button = MouseButtons.Left) => OnMouseDown(window, Mouse(at, button));
    public static void DragMouse(this Control window, Point at, MouseButtons button = MouseButtons.Left) => OnMouseMove(window, Mouse(at, button));
    public static void ReleaseMouse(this Control window, Point at, MouseButtons button = MouseButtons.Left) => OnMouseUp(window, Mouse(at, button));
    public static void ClickAt(this Control window, Point at) { window.PressMouse(at); window.ReleaseMouse(at); }
    public static void LoseCapture(this Control window) => OnMouseCaptureChanged(window, EventArgs.Empty);
    public static void GainFocus(this Form window) => OnActivated(window, EventArgs.Empty);
    public static void LoseFocus(this Form window) => OnDeactivate(window, EventArgs.Empty);
    public static void ChangeDpi(this Form window, DpiChangedEventArgs change) => OnDpiChanged(window, change);
    public static void PaintOn(this Control window, Graphics graphics) =>
        OnPaint(window, new PaintEventArgs(graphics, new Rectangle(Point.Empty, window.Size)));

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_CreateParams")] public static extern CreateParams NativeParameters(this Control window);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_ShowWithoutActivation")] public static extern bool ShowsWithoutActivation(this Form window);

    /// <returns>Whether the window refused to close.</returns>
    public static bool CloseByUser(this Form window)
    {
        var closing = new FormClosingEventArgs(CloseReason.UserClosing, false);
        OnFormClosing(window, closing);
        return closing.Cancel;
    }

    /// <returns>Whether the window handled the key itself.</returns>
    public static bool Press(this Control window, Keys key)
    {
        var message = new Message();
        return ProcessCmdKey(window, ref message, key);
    }

    /// <summary>Windows Forms creates the native window again, for example when a style changes.</summary>
    [UnsafeAccessor(UnsafeAccessorKind.Method)] public static extern void RecreateHandle(this Control window);
    [UnsafeAccessor(UnsafeAccessorKind.Method)] public static extern void UpdateStyles(this Control window);

    private static MouseEventArgs Mouse(Point at, MouseButtons button) => new(button, 1, at.X, at.Y, 0);

    [UnsafeAccessor(UnsafeAccessorKind.Method)] private static extern void OnMouseDown(Control window, MouseEventArgs e);
    [UnsafeAccessor(UnsafeAccessorKind.Method)] private static extern void OnMouseMove(Control window, MouseEventArgs e);
    [UnsafeAccessor(UnsafeAccessorKind.Method)] private static extern void OnMouseUp(Control window, MouseEventArgs e);
    [UnsafeAccessor(UnsafeAccessorKind.Method)] private static extern void OnMouseCaptureChanged(Control window, EventArgs e);
    [UnsafeAccessor(UnsafeAccessorKind.Method)] private static extern void OnPaint(Control window, PaintEventArgs e);
    [UnsafeAccessor(UnsafeAccessorKind.Method)] private static extern bool ProcessCmdKey(Control window, ref Message message, Keys key);
    [UnsafeAccessor(UnsafeAccessorKind.Method)] private static extern void OnDeactivate(Form window, EventArgs e);
    [UnsafeAccessor(UnsafeAccessorKind.Method)] private static extern void OnActivated(Form window, EventArgs e);
    [UnsafeAccessor(UnsafeAccessorKind.Method)] private static extern void OnDpiChanged(Form window, DpiChangedEventArgs e);
    [UnsafeAccessor(UnsafeAccessorKind.Method)] private static extern void OnFormClosing(Form window, FormClosingEventArgs e);
}
