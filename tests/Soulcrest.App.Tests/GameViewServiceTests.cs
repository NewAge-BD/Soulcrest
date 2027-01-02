using System.Diagnostics;
using OpenCvSharp;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>World map, ESC menu and covered minimap while player tracking is off (user order 2027-01-01).</summary>
public sealed class GameViewServiceTests
{
    private static readonly Rectangle Window = new(0, 0, 2560, 1440);
    private static readonly GameView Play = new(false, false, false), Map = new(true, false, false), Pets = new(false, false, true);

    private sealed class Game
    {
        internal long Now = Stopwatch.Frequency;
        internal GameView? Shown = Play;
        internal int Reads, Changes;
        internal bool Fail;
        internal Action? Waiting;
        internal bool Hold;
        internal GameViewService View { get; }
        internal Game()
        {
            View = new(_ => { Reads++; return Fail ? throw new InvalidOperationException("busy") : Shown; },
                work => { if (Hold) { Assert.Null(Waiting); Waiting = work; } else work(); }, () => Now);
            View.Changed += () => Changes++;
        }
        /// <summary>The host asks ten times a second.</summary>
        internal void Run(double seconds, bool needed = true, bool active = true, bool open = true)
        {
            for (var step = 0; step < Math.Round(seconds * 10); step++) { View.Update(open ? Window : null, needed, active); Now += Stopwatch.Frequency / 10; }
        }
    }

    [Fact]
    public void NothingIsReadWhileNobodyNeedsItAndOtherwiseTwiceASecond()
    {
        var game = new Game();
        game.Run(30, needed: false); game.Run(30, active: false); game.Run(30, open: false);
        Assert.Equal((0, 0), (game.Reads, game.Changes));
        game.Run(10);
        Assert.InRange(game.Reads, 19, 21);
        Assert.Equal(1, game.Changes); // the same view is reported once
        Assert.Equal(game.Reads, game.View.Checks);
    }

    [Fact]
    public void AnOpenedWindowIsReportedWithinHalfASecondAndAClosedOneToo()
    {
        var game = new Game();
        game.Run(2);
        foreach (var next in new[] { Map, Play, Pets, Play })
        {
            game.Shown = next; game.Run(.6);
            Assert.Equal(next, game.View.Current);
        }
        Assert.Equal(5, game.Changes);
        Assert.Equal((false, false, true, true), (Play.MinimapMissing, Map.MinimapMissing, Pets.MinimapMissing, new GameView(false, true, false).MinimapMissing));
    }

    [Fact]
    public void AMissingPictureKeepsTheAnswerBrieflyAndFailuresNeverEscape()
    {
        var game = new Game { Shown = Pets };
        game.Run(.6);
        game.Shown = null; game.Run(1.2);
        Assert.Equal(Pets, game.View.Current);
        game.Run(1.5);
        Assert.Null(game.View.Current);
        game.Shown = Map; game.Run(.6);
        Assert.Equal(Map, game.View.Current);
        game.Fail = true; game.Run(1.2);
        Assert.Equal(Map, game.View.Current);
        game.Run(1.5);
        Assert.Null(game.View.Current);
    }

    [Fact]
    public void TheBackgroundKeepsTheAnswerAndTheReturnLooksAtOnce()
    {
        var game = new Game { Shown = Pets };
        game.Run(.6);
        var reads = game.Reads;
        game.Run(60, active: false);
        Assert.Equal((Pets, reads), (game.View.Current, game.Reads));
        game.Shown = Play; game.Run(.1);
        Assert.Equal((Play, reads + 1), (game.View.Current, game.Reads));
    }

    [Theory]
    [InlineData(true)] // tracking was switched on again
    [InlineData(false)] // the game was closed
    public void ALateAnswerIsDroppedAfterNobodyAsksAnyMore(bool open)
    {
        var game = new Game { Hold = true, Shown = Pets };
        game.Run(3); // one slow picture: no second one is started beside it
        Assert.NotNull(game.Waiting);
        game.Run(.1, active: false);
        game.Run(.1, needed: !open, open: open);
        game.Waiting!();
        Assert.Equal((null, 0), (game.View.Current, game.Changes));
        (game.Hold, game.Waiting) = (false, null);
        game.Run(.1);
        Assert.Equal(Pets, game.View.Current);
        game.Run(.1, needed: !open, open: open);
        Assert.Null(game.View.Current);
    }

    private static Mat Picture(string folder, string name)
    {
        var picture = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "fixtures", folder, name));
        Assert.False(picture.Empty(), name);
        return picture;
    }

    private static bool ShowsMap(Mat screen, double? uiScale)
    {
        var area = WorldMapControls.AreaOf(new(0, 0, screen.Width, screen.Height), uiScale);
        Assert.InRange((double)area.Width * area.Height / (screen.Width * screen.Height), 0, uiScale is null ? .006 : .004);
        using var cut = new Mat(screen, new Rect(area.X, area.Y, area.Width, area.Height));
        return WorldMapControls.ShowsInArea(cut, screen.Height, uiScale);
    }

    /// <summary>The symbols hang on the bottom right corner and grow with the UI size, so real pictures of size 1 give the other sizes.</summary>
    [Theory]
    [InlineData(.9375)]
    [InlineData(1)]
    [InlineData(1.0625)]
    [InlineData(1.125)]
    [InlineData(1.25)]
    public void TheOpenWorldMapIsKnownInAllUiSizesAndWindowShapes(double uiScale)
    {
        foreach (var name in new[] { "live-2026-10-03-worldmap-drift-screen.png", "live-2026-10-03-lost-screen.png" })
        {
            using var picture = Picture("map-tracking", name);
            using var corner = new Mat(picture, new Rect(picture.Width - 300, picture.Height - 300, 300, 300));
            foreach (var height in new[] { 1080, 1440, 2160 })
                foreach (var width in new[] { height * 16 / 9, height * 21 / 9, height * 32 / 9 })
                {
                    using var screen = new Mat(height, width, picture.Type(), Scalar.All(20));
                    using var sized = new Mat();
                    Cv2.Resize(corner, sized, new OpenCvSharp.Size(), uiScale * height / 1440, uiScale * height / 1440, InterpolationFlags.Area);
                    using (var target = new Mat(screen, new Rect(width - sized.Width, height - sized.Height, sized.Width, sized.Height))) sized.CopyTo(target);
                    Assert.True(ShowsMap(screen, uiScale), $"{name} {width}x{height} {uiScale}");
                    Assert.True(ShowsMap(screen, null), $"{name} {width}x{height} {uiScale}, size unknown");
                }
        }
    }

    [Theory]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-very-small.png", .9375)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-small.png", 1)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-medium.png", 1.0625)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-large.png", 1.125)]
    [InlineData("genus-menu", "en-2026-12-25-uiscale-very-large.png", 1.25)]
    [InlineData("ui-size", "merchant-larger.png", 1.25)]
    [InlineData("ui-size", "daevanion-triniel-medium.png", 1.0625)]
    [InlineData("ui-size", "arcana-equip-larger.png", 1.25)]
    [InlineData("ui-size", "soul-binding-larger.png", 1.25)]
    [InlineData("map-tracking", "live-2026-10-03-screen.png", 1)]
    public void OtherWindowsAndNormalPlayAreNotTheWorldMap(string folder, string name, double uiScale)
    {
        using var picture = Picture(folder, name);
        Assert.False(ShowsMap(picture, uiScale));
        Assert.False(ShowsMap(picture, null));
    }

    [Fact]
    public void DiagnosisShowsTheAnswerForTheVisibilityRulesWithoutLookingItself()
    {
        var game = new Game { Shown = Map };
        var watch = new GameMenuWatch((_, _) => new(true, true), _ => 1, () => 1);
        var contributor = DiagnosticContributors.Create(new Provider(watch, game.View)).Single(item => item.FeatureIds.Contains("game-windows"));
        Assert.False((bool)contributor.Collect("game-windows").Facts["visibilityKnown"]!);
        game.Run(.1);
        var facts = contributor.Collect("game-windows").Facts;
        Assert.Equal((true, true, false, false), ((bool)facts["visibilityKnown"]!, (bool)facts["visibilityWorldMap"]!,
            (bool)facts["visibilityEscMenu"]!, (bool)facts["visibilityMinimapMissing"]!));
        Assert.Equal(1, game.Reads);
    }

    private sealed class Provider(params object[] services) : IServiceProvider
    {
        public object? GetService(Type type) => services.FirstOrDefault(type.IsInstanceOfType);
    }
}
