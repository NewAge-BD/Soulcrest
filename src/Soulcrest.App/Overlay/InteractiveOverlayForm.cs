using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>
/// A freely placed overlay window with a lock. It decides when the window is hidden, when it takes mouse input and what Alt, the lock
/// and the hotkey do. An overlay only supplies its content and its own gestures.
/// </summary>
public abstract class InteractiveOverlayForm : OverlayForm, IInteractiveOverlayWindow
{
    private protected readonly SettingsService _settings;
    private bool _suppressed, _placementHidden, _foregroundSuppressed;
    private bool _locked = true, _manualInteraction, _altRequested, _blockAltUntilRelease;

    private protected InteractiveOverlayForm(SettingsService settings, OverlayLockButtonStyle lockStyle = OverlayLockButtonStyle.Default)
    {
        _settings = settings;
        DoubleBuffered = true;
        LockButton = new(this, LockBounds, lockStyle);
        LockButton.SetTheme(OverlayThemeDefinition.Resolve(settings.Current.OverlayTheme));
        ApplyRecordingVisibility();
        LockButton.Toggled += ToggleManualInteraction;
    }

    internal OverlayLockButton LockButton { get; }
    public bool Locked => _locked;
    internal bool ManualInteractionEnabled => _manualInteraction;

    /// <summary>Hidden by the game context (world map, menu, instance).</summary>
    protected bool Suppressed => _suppressed;
    /// <summary>Hidden because another window is in front or overlays are being placed; the content keeps its deadlines.</summary>
    protected bool HiddenByHost => _placementHidden || _foregroundSuppressed;
    protected bool Hidden => _suppressed || HiddenByHost;

    /// <summary>Position of the lock in physical pixels relative to this window.</summary>
    private protected abstract Rectangle LockBounds();
    /// <summary>Ends a running gesture where it is and saves the result. Does nothing without a gesture.</summary>
    private protected abstract void FinishGesture();
    /// <summary>Drops a running gesture without saving it.</summary>
    private protected abstract void CancelGesture();
    /// <summary>Reads the current content and shows or hides the window accordingly.</summary>
    internal abstract void RefreshOverlay();
    /// <summary>Draws the present content again, because the lock has changed.</summary>
    private protected abstract void RedrawOverlay();
    private protected virtual bool CanInteract => !Hidden;
    private protected virtual Cursor UnlockedCursor => Cursors.SizeAll;
    private protected virtual bool AltHeld => OverlayInteraction.IsAltHeld;

    private protected override bool ClickThrough => _locked;

    /// <summary>Temporarily hides the overlay without changing the user's preference. A dragged window stays where it is.</summary>
    public void SetSuppressed(bool suppressed)
    {
        if (_suppressed == suppressed) return;
        _suppressed = suppressed;
        FinishGesture();
        ApplyHidden();
    }

    /// <summary>Hides live windows for placement without changing settings or executing pending actions.</summary>
    public void SetPlacementHidden(bool hidden)
    {
        if (_placementHidden == hidden) return;
        _placementHidden = hidden;
        CancelGesture();
        ApplyHidden();
    }

    /// <summary>Temporarily hides presentation while retaining live content deadlines and user preferences.</summary>
    public void SetForegroundSuppressed(bool suppressed)
    {
        if (_foregroundSuppressed == suppressed) return;
        _foregroundSuppressed = suppressed;
        CancelGesture();
        ApplyHidden();
    }

    private void ApplyHidden()
    {
        Relock();
        if (Hidden)
        {
            Hide();
            LockButton.Hide();
        }
        RefreshOverlay();
        // A key held while the window was hidden must be released before native input resumes.
        _blockAltUntilRelease = true;
    }

    /// <summary>Alt was pressed or released.</summary>
    public void SetInteractionEnabled(bool enabled)
    {
        _altRequested = enabled;
        if (!enabled) _blockAltUntilRelease = false;
        var locked = !(CanInteract && (_manualInteraction || enabled && !_blockAltUntilRelease));
        if (LockButton.Locked != locked) LockButton.SetLocked(locked);
        if (_locked == locked)
        {
            // WinForms may capture a queued mouse-down before a relocked window can reject it.
            if (_locked) Capture = false;
            return;
        }
        _locked = locked;
        if (IsHandleCreated) NativeMethods.SetClickThrough(Handle, _locked);
        Cursor = _locked ? Cursors.Default : UnlockedCursor;
        if (_locked)
        {
            // Saving the place can fail; the window already lets clicks through by then.
            FinishGesture();
            Capture = false;
        }
        RedrawOverlay();
    }

    internal void ToggleManualInteraction() => SetManualInteraction(_locked);
    // A hotkey can itself contain Alt: toggle the persistent choice, not its temporary Alt unlock.
    public void ToggleManualInteractionFromHotkey() => SetManualInteraction(!_manualInteraction);
    private void SetManualInteraction(bool enabled)
    {
        // An explicit lock wins over an already active Alt signal until its next release.
        _manualInteraction = enabled && CanInteract;
        var alt = _altRequested || AltHeld;
        _blockAltUntilRelease = !enabled && alt;
        SetInteractionEnabled(alt);
    }

    /// <summary>Withdraws the opened lock and a held Alt key.</summary>
    protected void Relock()
    {
        _manualInteraction = false;
        SetInteractionEnabled(false);
    }

    /// <summary>Saves where a gesture ended. When that fails, the window returns to the saved place.</summary>
    private protected void SavePlace(Action<AppSettings> change)
    {
        try { _settings.Update(change); }
        catch
        {
            RefreshOverlay();
            throw;
        }
    }

    protected bool InteractionAllowed => CanInteract
        && (_manualInteraction || !_blockAltUntilRelease && AltHeld);

    /// <summary>Whether a mouse message may be used. A missed key release is caught up here, so check it first in every mouse handler.</summary>
    protected bool AcceptsMouse()
    {
        if (InteractionAllowed) return true;
        SetInteractionEnabled(AltHeld);
        return false;
    }

    /// <summary>Follows the setting for recordings and screenshots.</summary>
    protected void ApplyRecordingVisibility() => VisibleInRecordings = LockButton.VisibleInRecordings = _settings.Current.OverlaysInRecordings;

    protected override void SetVisibleCore(bool value) => base.SetVisibleCore(value && !Hidden);
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible && !Disposing && !IsDisposed) Relock();
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyRecordingVisibility();
        NativeMethods.SetClickThrough(Handle, _locked);
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) FinishGesture();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            LockButton.Toggled -= ToggleManualInteraction;
            LockButton.Dispose();
        }
        base.Dispose(disposing);
    }
}
