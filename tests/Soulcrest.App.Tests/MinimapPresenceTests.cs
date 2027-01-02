using System.Diagnostics;
using System.Drawing;
using OpenCvSharp;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>The game hides its whole HUD while crafting, without any open window (user report 2027-01-02).</summary>
public sealed class MinimapPresenceTests
{
    private static readonly Rectangle Window = new(0, 0, 2560, 1440), Map = new(2148, 88, 412, 456);

    /// <summary>A game without pixels that answers for the place of the symbol and for the whole window.</summary>
    private sealed class Game
    {
        internal long Now = Stopwatch.Frequency;
        internal Rectangle? Minimap = Map;
        internal bool? Here = true, Anywhere = false;
        internal int Looks, Searches;
        internal double? Searched;
        internal MinimapPresence Presence { get; }
        internal Game() => Presence = new(() => Minimap, (area, _, uiScale) =>
        {
            if (area.Width < 2560) { Looks++; return Here is { } here ? new(here, uiScale ?? 1.125) : null; }
            (Searches, Searched) = (Searches + 1, uiScale); return Anywhere is { } anywhere ? new(anywhere, uiScale ?? 0) : null;
        }, () => Now);
        internal bool? Ask(double wait = .5, double? uiScale = 1) { Now += (long)(Stopwatch.Frequency * wait); return Presence.Missing(Window, uiScale); }
    }

    [Theory]
    [InlineData(1d)]
    [InlineData(null)]
    public void AMinimapThatWasSeenAndIsGoneTwiceIsMissingUntilItReturns(double? uiScale)
    {
        var game = new Game();
        Assert.False(game.Ask(uiScale: uiScale));
        game.Here = false;
        Assert.False(game.Ask(uiScale: uiScale)); // a single look may hit a tooltip
        Assert.Equal(0, game.Searches);
        Assert.True(game.Ask(uiScale: uiScale)); Assert.True(game.Ask(uiScale: uiScale));
        Assert.Equal(uiScale ?? 1.125, game.Searched); // never in all sizes at once
        game.Here = true;
        Assert.False(game.Ask(uiScale: uiScale));
        game.Here = false;
        Assert.False(game.Ask(uiScale: uiScale)); Assert.True(game.Ask(uiScale: uiScale));
    }

    [Fact]
    public void TheWholeWindowIsReadOnlyTwiceAMinuteWhileTheMinimapIsMissing()
    {
        var game = new Game();
        for (var step = 0; step < 120; step++) game.Ask();
        Assert.Equal((120, 0), (game.Looks, game.Searches));
        game.Here = false;
        for (var step = 0; step < 120; step++) game.Ask();
        Assert.InRange(game.Searches, 2, 3);
    }

    [Fact]
    public void WithoutProofTheMinimapIsNeverMissing()
    {
        var unseen = new Game { Here = false }; // switched off in the game or marked elsewhere
        for (var step = 0; step < 20; step++) Assert.False(unseen.Ask());
        Assert.Equal(0, unseen.Searches);

        var unknown = new Game { Minimap = null };
        Assert.False(unknown.Ask()); Assert.Equal(0, unknown.Looks);

        var moved = new Game();
        moved.Ask(); (moved.Here, moved.Anywhere) = (false, true);
        for (var step = 0; step < 20; step++) Assert.False(moved.Ask());
        Assert.Equal(1, moved.Searches);

        var other = new Game();
        other.Ask(); other.Here = false; other.Minimap = Map with { Y = 300 }; // another character
        for (var step = 0; step < 20; step++) Assert.False(other.Ask());
    }

    [Fact]
    public void AMissingPictureIsNoAnswer()
    {
        var game = new Game();
        game.Ask(); game.Here = null;
        Assert.Null(game.Ask());
        (game.Here, game.Anywhere) = (false, null);
        Assert.False(game.Ask()); Assert.Null(game.Ask());
        game.Anywhere = false;
        Assert.True(game.Ask());
    }

    private static Mat Picture(string folder, string name)
    {
        var picture = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "fixtures", folder, name));
        Assert.False(picture.Empty(), name);
        return picture;
    }

    private static bool ShowsIn(Mat screen, Rectangle map, double? uiScale)
    {
        var area = MinimapPresence.AreaOf(new(0, 0, screen.Width, screen.Height), map, uiScale);
        Assert.InRange((double)area.Width * area.Height / (screen.Width * screen.Height), 0, .004);
        using var cut = new Mat(screen, new Rect(area.X, area.Y, area.Width, area.Height));
        return MinimapPresence.FindIn(cut, screen.Height, uiScale).Shown;
    }

    [Theory] // The minimap grows with the UI size, so the real picture of size 1 gives the other sizes.
    [InlineData(.9375)]
    [InlineData(1)]
    [InlineData(1.0625)]
    [InlineData(1.125)]
    [InlineData(1.25)]
    public void TheMinimapIsKnownInAllUiSizesAndWindowShapes(double uiScale)
    {
        using var picture = Picture("map-tracking", "live-2026-10-03-screen.png");
        using var corner = new Mat(picture, new Rect(2260, 60, 273, 200)); // ends at the right edge of the minimap, its picture starts at line 125
        foreach (var height in new[] { 1080, 1440, 2160 })
            foreach (var width in new[] { height * 16 / 9, height * 21 / 9, height * 32 / 9 })
            {
                using var screen = new Mat(height, width, picture.Type(), Scalar.All(20));
                using var sized = new Mat();
                var factor = uiScale * height / 1440;
                Cv2.Resize(corner, sized, new OpenCvSharp.Size(), factor, factor, InterpolationFlags.Area);
                using (var target = new Mat(screen, new Rect(width - sized.Width, 0, sized.Width, sized.Height))) sized.CopyTo(target);
                var map = Rectangle.FromLTRB(width - sized.Width, (int)Math.Round(65 * factor), width, sized.Height);
                Assert.True(ShowsIn(screen, map, uiScale), $"{width}x{height}");
                Assert.True(ShowsIn(screen, map, null), $"{width}x{height}, size unknown");
            }
    }

    [Theory]
    [InlineData("map-tracking", "live-2026-10-03-worldmap-drift-screen.png")]
    [InlineData("map-tracking", "live-2026-10-03-lost-screen.png")]
    [InlineData("pet-window", "en-2026-10-03-all.png")]
    [InlineData("pet-window", "en-2026-10-03-locked.png")]
    [InlineData("ui-size", "merchant-larger.png")]
    [InlineData("ui-size", "arcana-equip-larger.png")]
    public void APictureWithoutTheMinimapHasTheSymbolNowhere(string folder, string name)
    {
        using var picture = Picture(folder, name);
        Assert.False(MinimapPresence.FindIn(picture, picture.Height, null).Shown);
    }

    [Fact]
    public void ButtonsAndRulesShareOneLookAndAnOpenWindowNeedsNone()
    {
        long now = Stopwatch.Frequency;
        bool open = false, esc = false, shown = true;
        int looks = 0;
        var watch = new GameMenuWatch((_, _) => new(open, true), _ => 1, () => now, (_, _) => esc, (_, _) => false,
            new(() => Map, (area, _, _) => { if (area.Width < 2560) looks++; return new(shown && area.Width < 2560, 1); }, () => now));
        void Wait() => now += Stopwatch.Frequency / 2;
        Assert.False(watch.MenuOpen(Window, 1)); Assert.Equal(new(false, false, false), watch.View(Window)); Assert.Equal(1, looks);
        shown = false; Wait(); Assert.False(watch.MenuOpen(Window, 1));
        Wait(); Assert.Equal(new(false, false, false, true), watch.View(Window)); Assert.True(watch.MenuOpen(Window, 1)); Assert.Equal(3, looks);
        Wait(); esc = true; Assert.Equal(new(false, true, false), watch.View(Window)); Assert.True(watch.MenuOpen(Window, 1));
        Wait(); open = true; Assert.Equal(new(false, false, true), watch.View(Window));
        Assert.Equal(3, looks);
        Wait(); (open, esc, shown) = (false, false, true);
        Assert.Equal(new(false, false, false), watch.View(Window)); Assert.False(watch.MenuOpen(Window, 1));
    }

    [Fact]
    public void AHiddenHudCountsAsAMissingMinimapForTheRules()
    {
        var view = new GameView(false, false, false, HudHidden: true);
        Assert.True(view.MinimapMissing);
        var context = OverlayContext.FromMenuCheck(view, inInstance: false, networkInInstance: null);
        Assert.False(context.EscMenuOpen);
        Assert.True(OverlayVisibilityPolicy.IsSuppressed(new(false, false, true, false), context)); // achievement progress
        Assert.False(OverlayVisibilityPolicy.IsSuppressed(new(), context)); // crafting progress stays visible while crafting
    }
}
