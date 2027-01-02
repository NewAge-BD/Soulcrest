using System.Diagnostics;
using System.Drawing;
using OpenCvSharp;

namespace Soulcrest.App.Services;

/// <summary>
/// Whether the game shows its minimap although no window is open. While crafting, for example, it hides its whole HUD; neither a window
/// symbol nor the ESC menu tells that (user report 2027-01-02). The sign is the map symbol in the title row of the minimap, the same in
/// any game language. Measured at its place on user images of three UI sizes: shown at least 0.92, darkened behind the ESC menu 0.84,
/// otherwise at most 0.48; anywhere in a whole picture without a minimap at most 0.61 (2027-01-02).
/// </summary>
/// <param name="minimap">The minimap picture without its title row (screen coordinates), null when unknown.</param>
/// <param name="find">Searches the symbol in this part of the game window; null without a picture.</param>
internal sealed class MinimapPresence(Func<Rectangle?> minimap, Func<Rectangle, int, double?, MinimapPresence.Find?> find, Func<long> clock)
{
    /// <param name="Size">UI size of the best match.</param>
    internal readonly record struct Find(bool Shown, double Size);

    private const double Threshold = .7;
    // Centre of the symbol from the top right corner of the minimap picture, and the searched half width, in pixels at 1440 lines and UI size 1.
    private const double Left = 16, Above = 17, Reach = 40;
    /// <summary>A missing minimap is searched in the whole window at once and then this often, in case the player has moved it in the game.
    /// One search takes about 0.16 seconds of one core.</summary>
    internal static readonly TimeSpan SearchAgain = TimeSpan.FromSeconds(30);
    private static readonly GameSymbol Symbol = new("Soulcrest.MinimapTitle.png");
    private (Rectangle Window, Rectangle Minimap) _place;
    private bool _seen, _absentBefore, _missing;
    private double _size;
    private long _searchedAt;

    internal static Find FindIn(Mat picture, int windowHeight, double? uiScale)
    {
        var (score, size) = Symbol.Best(picture, windowHeight, uiScale);
        return new(score >= Threshold, size);
    }

    /// <summary>The surroundings of the symbol, about 0.3 percent of the picture.</summary>
    internal static Rectangle AreaOf(Rectangle window, Rectangle minimap, double? uiScale)
    {
        var unit = window.Height / 1440.0 * (uiScale ?? 1);
        var reach = (int)Math.Ceiling(Reach * unit);
        var (x, y) = (minimap.Right - (int)Math.Round(Left * unit), minimap.Top - (int)Math.Round(Above * unit));
        return Rectangle.Intersect(window, Rectangle.FromLTRB(x - reach, y - reach, x + reach, y + reach));
    }

    /// <summary>
    /// True only when the symbol was seen at this place before and is now gone from two looks in a row and from the whole window. A minimap
    /// that is switched off, marked elsewhere or not yet seen proves nothing. Null without a picture. Called by one reader at a time.
    /// </summary>
    internal bool? Missing(Rectangle window, double? uiScale)
    {
        if (minimap() is not { } map) return false;
        if (_place != (window, map)) { _place = (window, map); _seen = _absentBefore = _missing = false; }
        var area = AreaOf(window, map, uiScale);
        if (area.IsEmpty) return false;
        if (find(area, window.Height, uiScale) is not { } here) return null;
        if (here.Shown) { (_seen, _size) = (true, here.Size); return _absentBefore = _missing = false; }
        if (!_seen) return false;
        if (!_absentBefore) { _absentBefore = true; return false; }
        if (_missing && Stopwatch.GetElapsedTime(_searchedAt, clock()) < SearchAgain) return true;
        // Only in the size seen before: all sizes would cost five times as much.
        if (find(window, window.Height, _size) is not { } elsewhere) return null;
        _searchedAt = clock();
        if (elsewhere.Shown) _seen = _absentBefore = false; // moved: this place says nothing any more
        return _missing = !elsewhere.Shown;
    }
}
