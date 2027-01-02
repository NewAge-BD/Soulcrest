using System.ComponentModel;

namespace Soulcrest.App.Overlay;

/// <summary>
/// The window every overlay is: borderless, always on top, drawn from a bitmap, absent from the taskbar and never taking the focus from
/// the game. Mouse input passes through to the game unless the overlay says otherwise.
/// </summary>
public abstract class OverlayForm : Form
{
    private readonly OverlayCaptureVisibility _capture;

    private protected OverlayForm()
    {
        _capture = new(this);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
    }

    /// <summary>Whether recordings and screenshots show the window; not until the overlay allows it.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool VisibleInRecordings { get => _capture.Visible; set => _capture.Visible = value; }

    /// <summary>Read when Windows creates the window; call <see cref="NativeMethods.SetClickThrough"/> for a later change.</summary>
    private protected virtual bool ClickThrough => true;

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW
                | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOPMOST;
            if (ClickThrough) parameters.ExStyle |= NativeMethods.WS_EX_TRANSPARENT;
            else parameters.ExStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
            return parameters;
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == NativeMethods.WM_MOUSEACTIVATE) { message.Result = NativeMethods.MA_NOACTIVATE; return; }
        base.WndProc(ref message);
    }
}
