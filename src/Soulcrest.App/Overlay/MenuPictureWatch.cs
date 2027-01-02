using OpenCvSharp;
using Soulcrest.App.Capture;
using Soulcrest.App.Services;
using Size = System.Drawing.Size;

namespace Soulcrest.App.Overlay;

/// <summary>What a menu overlay may ask of the game: its window and pictures of that window alone.</summary>
internal interface IGamePictures
{
    /// <summary>The game window while it has the focus.</summary>
    Rectangle? Window();
    /// <summary>The place of the captured window right now, without a new picture; null when it lost the focus.</summary>
    Rectangle? WindowNow();
    double? UiScale(Size window);
    /// <summary>A cheap look shows that no game menu is open.</summary>
    bool SurelyClosed(Rectangle window);
    CapturedPicture? Take(Rectangle area);
}

internal sealed class GamePictures(GameCaptureService capture, GameMenuWatch menus, Func<Size, double?> uiScale) : IGamePictures
{
    public Rectangle? Window() => MonitorCapture.ForegroundGameWindowBounds();
    public Rectangle? WindowNow() => capture.TryGetCurrentGameWindowBounds(true);
    public double? UiScale(Size window) => uiScale(window);
    public bool SurelyClosed(Rectangle window) => menus.Look(window).SurelyClosed;
    public CapturedPicture? Take(Rectangle area) => capture.TryGrabGameWindowOnly(area);
}

/// <summary>What one picture of the game window showed.</summary>
internal sealed class MenuSight<T>(Rectangle game, long at, T content) where T : class
{
    public Rectangle Game { get; } = game;
    public long At { get; } = at;
    public T Content { get; } = content;
}

internal enum MenuAgreement
{
    /// <summary>Seen for the first time, or changed; nothing may be shown for it yet.</summary>
    New,
    /// <summary>The picture of the last look again; it confirms nothing.</summary>
    SamePicture,
    /// <summary>Two distinct pictures agree.</summary>
    Confirmed,
}

/// <summary>
/// Follows one game menu for an overlay. While the menu is not known to be open, only the shared check for open menus and a strip with its tabs
/// are read; the whole window is read after the tab was seen. What was read counts once two distinct pictures agree, so neither an
/// animation nor a half drawn menu is judged. Used by one window on its own thread; only the reading runs in the background.
/// </summary>
/// <param name="header">Place of the strip with the tabs inside a window of this size.</param>
/// <param name="hasTab">Whether the strip shows the tab of this menu.</param>
internal sealed class MenuPictureWatch<T>(IGamePictures pictures, Func<Size, float?, Rectangle> header, Func<Mat, float?, bool> hasTab) where T : class
{
    internal const int FollowMs = 160, SearchMs = 600;
    private static readonly Size Smallest = new(640, 400);

    /// <summary>What the last look saw; null while the menu is searched.</summary>
    public MenuSight<T>? Last { get; private set; }
    public int IntervalMs => Last is null ? SearchMs : FollowMs;

    /// <summary>The menu is gone or must not be shown: the next look starts with the cheap search again.</summary>
    public void Forget() => Last = null;

    /// <summary>One look at the game; null when the menu is not there or the picture is no longer current.</summary>
    /// <param name="read">Reads the whole window picture at the text pitch of the game; gets the time of the picture.</param>
    /// <param name="expected">The game has announced the menu, so the search for its tab is skipped.</param>
    public async Task<MenuSight<T>?> LookAsync(Func<Mat, float?, long, Task<T?>> read, bool expected = false)
    {
        bool search = Last is null && !expected;
        return await Task.Run(() => SeeAsync(read, search)) is { } sight && StillShown(sight) ? sight : null;
    }

    private async Task<MenuSight<T>?> SeeAsync(Func<Mat, float?, long, Task<T?>> read, bool search)
    {
        if (pictures.Window() is not { } window || window.Width < Smallest.Width || window.Height < Smallest.Height) return null;
        var pitch = ArcanaPanelReader.PitchFor(window.Height, pictures.UiScale(window.Size));
        if (search)
        {
            if (pictures.SurelyClosed(window)) return null;
            var area = header(window.Size, pitch);
            area.Offset(window.Location);
            using var strip = pictures.Take(area);
            if (strip is null || !hasTab(strip.Image, pitch)) return null;
        }
        using var picture = pictures.Take(window);
        if (picture is null || !DaevanionLayoutStability.Fresh(picture.FrameAt) ||
            picture.Image.Width != window.Width || picture.Image.Height != window.Height) return null;
        return await read(picture.Image, pitch, picture.FrameAt) is { } content ? new(window, picture.FrameAt, content) : null;
    }

    /// <summary>The picture is recent and the window has not moved or lost the focus since. Asked again right before something is shown.</summary>
    public bool StillShown(MenuSight<T> sight) => DaevanionLayoutStability.Fresh(sight.At) && pictures.WindowNow() == sight.Game;

    /// <summary>Compares a sight with the one before and keeps it.</summary>
    public MenuAgreement Observe(MenuSight<T> sight, Func<T, T, bool> same)
    {
        var prior = Last;
        bool agrees = prior is not null && prior.Game == sight.Game && same(prior.Content, sight.Content);
        if (agrees && prior!.At >= sight.At) return MenuAgreement.SamePicture;
        Last = sight;
        return agrees ? MenuAgreement.Confirmed : MenuAgreement.New;
    }
}
