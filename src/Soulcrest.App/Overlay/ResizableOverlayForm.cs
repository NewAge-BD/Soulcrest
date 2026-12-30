using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>An overlay that is dragged anywhere inside and scaled at its corners; the opposite corner stays put.</summary>
public abstract class ResizableOverlayForm : InteractiveOverlayForm
{
    private const int CornerGrip = 16;
    [Flags] private enum Corner { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }
    internal Point? _dragStart;
    private Corner _resizing;
    private Point _resizeFrom;
    private Rectangle _resizeBounds;
    private double _resizeScale;
    private protected double _scale;

    private protected ResizableOverlayForm(SettingsService settings) : base(settings) { }

    /// <summary>While this is true, the saved position and size must not be applied.</summary>
    protected bool GestureActive => _dragStart is not null || _resizing != Corner.None;
    /// <summary>Window size for the current scale.</summary>
    private protected abstract Size MeasureWindow();
    private protected abstract double NormalizeScale(double scale);
    private protected abstract void SavePlacement(AppSettings settings, Point location, double scale);
    /// <summary>The window has a new size for the current scale and needs a new picture.</summary>
    private protected virtual void OnScaled() => RedrawOverlay();

    /// <summary>Mouse on the screen: it stays valid while the window itself moves under it.</summary>
    private protected virtual Point Pointer => Cursor.Position;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!AcceptsMouse() || Locked || e.Button != MouseButtons.Left) return;
        _resizing = CornerAt(e.Location);
        if (_resizing == Corner.None) _dragStart = e.Location;
        else (_resizeFrom, _resizeBounds, _resizeScale) = (Pointer, Bounds, _scale);
        Capture = true;
    }

    // Windows ends the capture when the button is released, and that finishes the gesture.
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!AcceptsMouse()) return;
        if (_resizing != Corner.None) ResizeTo(Pointer);
        else if (_dragStart is { } start) Location = new(Left + e.X - start.X, Top + e.Y - start.Y);
        else if (!Locked) Cursor = CornerAt(e.Location) switch
        {
            Corner.Top | Corner.Left or Corner.Bottom | Corner.Right => Cursors.SizeNWSE,
            Corner.Top | Corner.Right or Corner.Bottom | Corner.Left => Cursors.SizeNESW,
            _ => Cursors.SizeAll
        };
    }

    // Only the four corners resize; edges and the inside move the overlay.
    private Corner CornerAt(Point point)
    {
        var corner = Corner.None;
        if (point.X < CornerGrip) corner |= Corner.Left; else if (point.X >= Width - CornerGrip) corner |= Corner.Right;
        if (point.Y < CornerGrip) corner |= Corner.Top; else if (point.Y >= Height - CornerGrip) corner |= Corner.Bottom;
        return (corner & (Corner.Left | Corner.Right)) != 0 && (corner & (Corner.Top | Corner.Bottom)) != 0 ? corner : Corner.None;
    }

    private void ResizeTo(Point mouse)
    {
        var (dx, dy) = (mouse.X - _resizeFrom.X, mouse.Y - _resizeFrom.Y);
        if (_resizing.HasFlag(Corner.Left)) dx = -dx;
        if (_resizing.HasFlag(Corner.Top)) dy = -dy;
        // The larger pull wins, so a diagonal or a straight drag both work.
        var byWidth = (_resizeBounds.Width + dx) / (double)_resizeBounds.Width;
        var byHeight = (_resizeBounds.Height + dy) / (double)_resizeBounds.Height;
        _scale = NormalizeScale(_resizeScale * (Math.Abs(byWidth - 1) >= Math.Abs(byHeight - 1) ? byWidth : byHeight));
        var size = MeasureWindow();
        Bounds = new(_resizing.HasFlag(Corner.Left) ? _resizeBounds.Right - size.Width : _resizeBounds.Left,
            _resizing.HasFlag(Corner.Top) ? _resizeBounds.Bottom - size.Height : _resizeBounds.Top, size.Width, size.Height);
        OnScaled();
    }

    private protected override void FinishGesture()
    {
        if (!GestureActive) return;
        CancelGesture();
        _settings.Update(settings => SavePlacement(settings, Location, Math.Round(_scale, 3)));
    }

    private protected override void CancelGesture()
    {
        _dragStart = null;
        _resizing = Corner.None;
        Capture = false;
    }
}
