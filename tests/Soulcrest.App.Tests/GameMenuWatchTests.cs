using System.Diagnostics;
using OpenCvSharp;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>The one check for open game windows that all overlays share (user order 2027-01-01).</summary>
public sealed class GameMenuWatchTests
{
    private static readonly Rectangle Window = new(0, 0, 2560, 1440);

    /// <summary>A game without pixels: the corner answers what the test sets, the clock only moves when the test says so.</summary>
    internal sealed class Game
    {
        internal long Now = Stopwatch.Frequency;
        internal bool? Open = false;
        internal double? UiScale = 1;
        internal bool EscMenu, WorldMap;
        internal long Session = 1;
        internal int Corners, EscRows, MapSymbols;
        private long _frame;
        internal GameMenuWatch Watch { get; }
        internal Game() => Watch = new((_, uiScale) => { Corners++; return Open is { } open ? new(open, uiScale is not null, Now, Session, ++_frame) : new(null, uiScale is not null); },
            _ => UiScale, () => Now, (_, _) => { EscRows++; return EscMenu; }, (_, _) => { MapSymbols++; return WorldMap; });
        internal void Wait(double seconds) => Now += (long)(Stopwatch.Frequency * seconds);
    }

    [Fact]
    public void ManyOverlaysShareAboutTwoLooksASecondAndWithoutAQuestionNothingIsRead()
    {
        var game = new Game();
        game.Wait(60);
        Assert.Equal(0, game.Corners);
        // Six overlays, each asking five times a second and not at the same moment.
        for (var step = 0; step < 300; step++) { Assert.True(game.Watch.Look(Window).SurelyClosed); game.Wait(1 / 30d); }
        Assert.InRange(game.Corners, 17, 23);
        Assert.Equal((game.Corners, 300L - game.Corners), ((int)game.Watch.Health.Looks, game.Watch.Health.Shared));
    }

    [Fact]
    public void AnotherWindowSizeOrUiSizeIsReadAgainAndAMissingPictureIsNeverRemembered()
    {
        var game = new Game();
        game.Watch.Look(Window);
        game.Watch.Look(Window with { Width = 3440 }); Assert.Equal(2, game.Corners);
        game.UiScale = 1.25;
        game.Watch.Look(Window with { Width = 3440 }); Assert.Equal(3, game.Corners);
        game.Open = null; game.Wait(1);
        Assert.Null(game.Watch.Look(Window).Open); Assert.Null(game.Watch.Look(Window).Open);
        Assert.Equal((5, 2L), (game.Corners, game.Watch.Health.WithoutPicture));
        game.Open = true;
        Assert.True(game.Watch.Look(Window).Open);
        game.Open = false;
        Assert.True(game.Watch.Look(Window).Open);
        Assert.False(game.Watch.Look(Window, again: true).Open);
    }

    [Fact]
    public void AFailedReadReachesItsCallerAndDoesNotBlockTheNextOne()
    {
        var fail = true;
        var watch = new GameMenuWatch((_, _) => fail ? throw new InvalidOperationException("busy") : new(true, true, 1, 1, 1), _ => 1, () => 1);
        Assert.Throws<InvalidOperationException>(() => watch.Look(Window));
        fail = false;
        Assert.True(watch.Look(Window).Open);
    }

    [Fact]
    public void TheEscMenuIsReadOnlyWhileNoOtherWindowIsOpen()
    {
        var game = new Game { EscMenu = true };
        Assert.True(game.Watch.MenuOpen(Window, 1)); Assert.Equal(1, game.EscRows);
        game.Wait(1); game.Open = true;
        Assert.True(game.Watch.MenuOpen(Window, 1)); Assert.Equal(1, game.EscRows);
        game.Wait(1); game.Open = null;
        Assert.Null(game.Watch.MenuOpen(Window, 1)); Assert.Equal(1, game.EscRows);
        game.Open = false; game.EscMenu = false;
        Assert.False(game.Watch.MenuOpen(Window, 1));
    }

    [Fact]
    public void WithoutTheUiSizeMenusAreStillSearchedForTheButtons()
    {
        var game = new Game { UiScale = null, EscMenu = true };
        Assert.True(game.Watch.MenuOpen(Window, null)); Assert.Equal(1, game.EscRows);
        game.Wait(1); game.Open = true;
        Assert.True(game.Watch.MenuOpen(Window, null)); Assert.Equal(1, game.EscRows);
        game.Wait(1); (game.Open, game.EscMenu) = (false, false);
        Assert.False(game.Watch.MenuOpen(Window, null));
    }

    [Fact] // The corner of a stream picture: a dialog over the pet window darkens everything behind it to about a quarter.
    public void ADialogThatDarkensTheWindowDoesNotHideItsSymbol()
    {
        using var corner = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "fixtures", "ui-size", "genus-dialog-dimmed-corner.png"));
        Assert.False(corner.Empty());
        Assert.True(MapWindowEmblem.ShowsInCorner(corner, 1116, 1.0625));
        Assert.True(MapWindowEmblem.ShowsInCorner(corner, 1116)); // UI size unknown
    }

    [Fact]
    public void TheKindOfWindowIsReadOncePerAnswerForAllAskers()
    {
        var game = new Game { EscMenu = true };
        // The minimap buttons and the visibility rules ask at the same time.
        Assert.True(game.Watch.MenuOpen(Window, 1));
        Assert.Equal(new(false, true, false), game.Watch.View(Window)); Assert.Equal(new(false, true, false), game.Watch.View(Window));
        Assert.Equal((1, 1, 0), (game.Corners, game.EscRows, game.MapSymbols));
        game.Wait(1); game.Open = true; game.WorldMap = true;
        Assert.Equal(new(true, false, false), game.Watch.View(Window)); Assert.Equal(new(true, false, false), game.Watch.View(Window));
        Assert.True(game.Watch.MenuOpen(Window, 1));
        Assert.Equal((2, 1, 1), (game.Corners, game.EscRows, game.MapSymbols));
        game.Wait(1); game.WorldMap = false;
        Assert.Equal(new(false, false, true), game.Watch.View(Window));
        game.Wait(1); (game.Open, game.EscMenu) = (false, false);
        Assert.Equal(new(false, false, false), game.Watch.View(Window));
        // No picture is no answer. An unknown UI size only means a search in every size.
        game.Wait(1); game.Open = null;
        Assert.Null(game.Watch.View(Window));
        (game.Open, game.UiScale, game.WorldMap) = (true, null, true);
        Assert.Equal(new(true, false, false), game.Watch.View(Window));
        game.Wait(1); game.WorldMap = false;
        Assert.Equal(new(false, false, true), game.Watch.View(Window));
        game.Wait(1); (game.Open, game.EscMenu) = (false, true);
        Assert.Equal(new(false, true, false), game.Watch.View(Window));
        game.Wait(1); game.EscMenu = false;
        Assert.Equal(new(false, false, false), game.Watch.View(Window));
    }

    [Fact]
    public void AnOverlaySearchesOnlyInAnOpenWindowAndSlowsDownInOneThatIsNotItsOwn()
    {
        var game = new Game();
        var search = new GameMenuSearch(game.Watch, () => game.Now);
        Assert.Equal(0, Searches(10));
        game.Open = true;
        // The window may still be fading in, so the first second runs at the pace of the overlay.
        Assert.InRange(Searches(1.4), 4, 6);
        Assert.InRange(Searches(10), 15, 22);
        // Its own window: a tooltip over it must not slow down the return of the overlay.
        search.Found();
        Assert.InRange(Searches(9.8), 48, 50);
        // The user went on to another tab of the same window.
        Assert.InRange(Searches(10), 15, 22);
        search.Found();
        game.Open = false; Searches(1); Assert.Equal(0, Searches(10));
        game.Open = true; Searches(2.4);
        Assert.InRange(Searches(10), 15, 22);
        // Without a picture the overlay decides itself, as before.
        game.Open = null; game.Wait(1);
        Assert.Equal(5, Searches(1));

        int Searches(double seconds)
        {
            var count = 0;
            for (var step = 0; step < Math.Round(seconds * 5); step++) { if (search.Allowed(Window)) count++; game.Wait(.2); }
            return count;
        }
    }

    [Fact]
    public void WithoutTheUiSizeAMissingSymbolOnlyMakesTheSearchRare()
    {
        var game = new Game { UiScale = null };
        var search = new GameMenuSearch(game.Watch, () => game.Now);
        var count = 0;
        for (var step = 0; step < 50; step++) { if (search.Allowed(Window, out var look)) count++; Assert.False(look.SurelyClosed); game.Wait(.2); }
        Assert.InRange(count, 5, 6);
    }

    [Theory] // All five UI sizes on user images, 16:9 as photographed and the same corner in a 21:9 window.
    [InlineData("genus-menu", "en-2026-12-25-uiscale-very-small.png", .9375, true)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-small.png", 1, true)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-medium.png", 1.0625, true)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-large.png", 1.125, true)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-very-large.png", 1.25, true)]
    [InlineData("ui-size", "merchant-larger.png", 1.25, true)]
    [InlineData("ui-size", "daevanion-triniel-medium.png", 1.0625, true)]
    [InlineData("ui-size", "arcana-equip-larger.png", 1.25, true)]
    [InlineData("ui-size", "soul-binding-larger.png", 1.25, true)]
    [InlineData("map-tracking", "live-2026-10-03-screen.png", 1, false)]
    public void OnePercentOfThePictureTellsWhetherAnyOfTheWindowsIsOpen(string folder, string name, double uiScale, bool open)
    {
        using var picture = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "fixtures", folder, name));
        Assert.False(picture.Empty(), name);
        foreach (var width in new[] { picture.Width, picture.Height * 21 / 9 })
        {
            using var screen = new Mat(picture.Height, width, picture.Type(), Scalar.All(20));
            using (var left = new Mat(picture, new Rect(0, 0, Math.Min(width, picture.Width), picture.Height)))
            using (var target = new Mat(screen, new Rect(0, 0, left.Width, left.Height))) left.CopyTo(target);
            var corner = MapWindowEmblem.CornerOf(new(0, 0, width, picture.Height));
            Assert.InRange((double)corner.Width * corner.Height / (width * picture.Height), 0, .01);
            using var cut = new Mat(screen, new Rect(corner.X, corner.Y, corner.Width, corner.Height));
            Assert.Equal(open, MapWindowEmblem.ShowsInCorner(cut, picture.Height, uiScale));
            Assert.Equal(open, MapWindowEmblem.ShowsInCorner(cut, picture.Height));
        }
    }

    [Fact]
    public void DiagnosisReadsTheCountersWithoutLookingItself()
    {
        var game = new Game();
        var contributor = DiagnosticContributors.Create(new Provider(game.Watch)).Single(item => item.FeatureIds.Contains("game-windows"));
        Assert.Equal(DiagnosticStatus.Waiting, contributor.Collect("game-windows").Status);
        game.Open = true; game.Watch.Look(Window); game.Watch.Look(Window);
        var result = contributor.Collect("game-windows");
        Assert.Equal(DiagnosticStatus.Healthy, result.Status);
        Assert.Equal((1L, 1L, true, true), ((long)result.Facts["looks"]!, (long)result.Facts["answersShared"]!, (bool)result.Facts["windowOpen"]!, (bool)result.Facts["uiSizeKnown"]!));
        Assert.Equal(1, game.Corners);
        foreach (var id in new[] { "overlay-genus-insight", "overlay-merchant", "overlay-daevanion", "minimap-buttons" })
            Assert.Contains("game-windows", DiagnosticFeatureCatalog.All.Single(feature => feature.Id == id).Dependencies);
    }

    private sealed class Provider(params object[] services) : IServiceProvider
    {
        public object? GetService(Type type) => services.FirstOrDefault(type.IsInstanceOfType);
    }
}

/// <summary>Genus Insight reads the whole picture only for its own menu, twice a second while nothing changes.</summary>
public sealed class GenusMenuLookTests
{
    private sealed class Play : IDisposable
    {
        internal readonly GameMenuWatchTests.Game Game = new() { UiScale = 1 };
        internal readonly GenusMenuObservationService Menu;
        private readonly Mat _blank = new(720, 1280, MatType.CV_8UC3, Scalar.All(4));
        private readonly IDisposable _lease;
        internal Mat? Picture;
        internal int Pictures;
        private long _frame = 1_000_000;
        internal Play()
        {
            var bounds = new Rectangle(0, 0, 1280, 720);
            Menu = new(() => { Pictures++; return new((Picture ?? _blank).Clone(), bounds, Game.Now, 1, ++_frame); }, () => bounds, () => Game.Now, menus: Game.Watch);
            _lease = Menu.Acquire();
        }
        /// <summary>The loop of the service on the clock of the test; returns the whole pictures it read.</summary>
        internal int Run(double seconds, Action? eachLook = null)
        {
            var (before, end) = (Pictures, Game.Now + (long)(Stopwatch.Frequency * seconds));
            while (Game.Now < end) { Menu.Look(Menu.Revision); eachLook?.Invoke(); Game.Now += (long)(Stopwatch.Frequency * Menu.NextLook.TotalSeconds); }
            return Pictures - before;
        }
        public void Dispose() { _lease.Dispose(); Menu.Dispose(); _blank.Dispose(); }
    }

    [Fact]
    public void NormalPlayReadsNoWholePictureAndStillReportsTheClosedMenu()
    {
        using var play = new Play();
        Assert.Equal(0, play.Run(30, () => Assert.False(play.Menu.Snapshot.MenuVisible)));
        Assert.InRange(play.Game.Corners, 48, 62);
        // Without the corner's answer the old way stays: the whole picture is asked.
        play.Game.Open = null;
        Assert.Equal(5, play.Run(1));
    }

    [Fact]
    public void AnOpenMenuIsConfirmedQuicklyAndThenReadTwiceASecondUntilItCloses()
    {
        using var play = new Play();
        using var first = GenusMenuDetectorTests.AnchoredMenu("cogni", 1280, 720, 2);
        using var second = GenusMenuDetectorTests.AnchoredMenu("fera", 1280, 720, 2);
        play.Run(2);
        (play.Game.Open, play.Picture) = (true, first);
        Assert.InRange(play.Run(.9), 2, 4);
        Assert.Equal(("cogni", (byte?)2), (play.Menu.Snapshot.Genus, play.Menu.Snapshot.ViewedPreset));
        Assert.InRange(play.Run(20, () => Assert.Equal("cogni", play.Menu.Snapshot.Genus)), 39, 41);
        // Another category is confirmed by a second picture shortly after the first.
        play.Picture = second;
        Assert.InRange(play.Run(.7), 2, 3);
        Assert.Equal("fera", play.Menu.Snapshot.Genus);
        // One unreadable picture of the still open window changes nothing, a closed window ends the overlay at once.
        play.Picture = null; play.Menu.Look(play.Menu.Revision);
        Assert.Equal("fera", play.Menu.Snapshot.Genus);
        play.Picture = second; play.Game.Wait(.2); play.Run(1);
        Assert.Equal("fera", play.Menu.Snapshot.Genus);
        (play.Game.Open, play.Picture) = (false, null); play.Menu.Look(play.Menu.Revision);
        Assert.False(play.Menu.Snapshot.MenuVisible);
        play.Game.Wait(.2);
        Assert.Equal(0, play.Run(10));
    }

    [Fact]
    public void AnotherOpenWindowCostsAtMostAboutTwoPicturesASecond()
    {
        using var play = new Play();
        play.Game.Open = true;
        play.Run(2);
        Assert.InRange(play.Run(10), 15, 22);
        Assert.False(play.Menu.Snapshot.MenuVisible);
    }

    [Theory]
    [InlineData(1280, 720)] [InlineData(1680, 720)]
    public void EveryUiSizeIsFoundBehindTheSharedCheckAlsoWithoutAKnownSize(int width, int height)
    {
        foreach (var uiScale in GenusMenuDetector.UiScales)
            foreach (var known in new[] { true, false })
            {
                using var picture = GenusMenuDetectorTests.AnchoredMenu("varian", width, height, 4, uiScale: uiScale);
                var game = new GameMenuWatchTests.Game { Open = true, UiScale = known ? uiScale : null };
                var bounds = new Rectangle(0, 0, width, height); var frame = 1_000_000L;
                using var menu = new GenusMenuObservationService(() => new(picture.Clone(), bounds, game.Now, 1, ++frame), () => bounds, () => game.Now, menus: game.Watch);
                using var lease = menu.Acquire();
                for (var look = 0; look < 3; look++) { menu.Look(menu.Revision); game.Wait(.2); }
                Assert.Equal(("varian", (byte?)4, uiScale), (menu.Snapshot.Genus, menu.Snapshot.ViewedPreset, menu.Snapshot.Placement!.UiScale));
            }
    }
}
