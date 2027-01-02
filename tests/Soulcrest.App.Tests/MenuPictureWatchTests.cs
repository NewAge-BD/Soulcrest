using System.Diagnostics;
using System.Drawing;
using OpenCvSharp;
using Soulcrest.App.Capture;
using Soulcrest.App.Overlay;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>When a menu overlay may read and show something, without a window or a running game.</summary>
public sealed class MenuPictureWatchTests
{
    private static readonly Rectangle Game = new(100, 50, 1280, 720);
    private static readonly Rectangle Header = new(10, 5, 200, 20);

    private sealed class Pictures : IGamePictures
    {
        public Rectangle? Focused = Game, Now = Game;
        public bool Closed;
        public long? FrameAt;
        public Rectangle? WrongSize;
        public List<Rectangle> Taken { get; } = [];
        public Rectangle? Window() => Focused;
        public Rectangle? WindowNow() => Now;
        public double? UiScale(System.Drawing.Size window) => 1;
        public bool SurelyClosed(Rectangle window) => Closed;
        public CapturedPicture? Take(Rectangle area)
        {
            Taken.Add(area);
            var size = (WrongSize ?? area).Size;
            return new(new Mat(size.Height, size.Width, MatType.CV_8UC3, Scalar.All(0)), FrameAt ?? Stopwatch.GetTimestamp(), true);
        }
    }

    private readonly Pictures _game = new();
    private bool _tab = true;
    private string? _menu = "helm";
    private MenuPictureWatch<string> Watch() => new(_game, (_, _) => Header, (_, _) => _tab);
    private Task<MenuSight<string>?> Look(MenuPictureWatch<string> watch, bool expected = false) => watch.LookAsync((_, _, _) => Task.FromResult(_menu), expected);

    [Fact]
    public async Task TheWholeWindowIsReadOnlyAfterTheTabWasSeen()
    {
        var watch = Watch();
        _game.Closed = true;
        Assert.Null(await Look(watch));
        Assert.Empty(_game.Taken);

        (_game.Closed, _tab) = (false, false);
        Assert.Null(await Look(watch));
        Assert.Equal([new Rectangle(110, 55, 200, 20)], _game.Taken);
        Assert.Equal(MenuPictureWatch<string>.SearchMs, watch.IntervalMs);

        _tab = true; _game.Taken.Clear();
        Assert.NotNull(await Look(watch));
        Assert.Equal([new Rectangle(110, 55, 200, 20), Game], _game.Taken);
    }

    [Fact]
    public async Task AKnownOrAnnouncedMenuIsReadWithoutSearchingAgain()
    {
        var watch = Watch();
        (_game.Closed, _tab) = (true, false);
        var sight = await Look(watch, expected: true);
        Assert.Equal([Game], _game.Taken);

        watch.Observe(sight!, string.Equals);
        Assert.Equal(MenuPictureWatch<string>.FollowMs, watch.IntervalMs);
        Assert.NotNull(await Look(watch));
        Assert.Equal([Game, Game], _game.Taken);

        watch.Forget();
        Assert.Null(await Look(watch));
        Assert.Equal(2, _game.Taken.Count);
    }

    [Fact]
    public async Task OnlyTwoDistinctPicturesThatAgreeConfirmAMenu()
    {
        var watch = Watch();
        _game.FrameAt = Stopwatch.GetTimestamp();
        Assert.Equal(MenuAgreement.New, watch.Observe((await Look(watch))!, string.Equals));
        Assert.Equal(MenuAgreement.SamePicture, watch.Observe((await Look(watch))!, string.Equals));
        _game.FrameAt = null;
        Assert.Equal(MenuAgreement.Confirmed, watch.Observe((await Look(watch))!, string.Equals));

        _menu = "gloves";
        Assert.Equal(MenuAgreement.New, watch.Observe((await Look(watch))!, string.Equals));
        // A moved window counts as a new one.
        _game.Focused = _game.Now = Game with { X = 0 };
        Assert.Equal(MenuAgreement.New, watch.Observe((await Look(watch))!, string.Equals));
        // Forgotten while the next look was already running.
        var running = await Look(watch);
        watch.Forget();
        Assert.Equal(MenuAgreement.New, watch.Observe(running!, string.Equals));
    }

    [Fact]
    public async Task AnOldPictureOrAnotherWindowIsNeverShown()
    {
        var watch = Watch();
        var sight = (await Look(watch))!;
        Assert.True(watch.StillShown(sight));
        _game.Now = Game with { Width = 1920 };
        Assert.False(watch.StillShown(sight));
        Assert.Null(await Look(watch));
        _game.Now = null;
        Assert.Null(await Look(watch));

        _game.Now = Game;
        _game.FrameAt = Stopwatch.GetTimestamp() - 60 * Stopwatch.Frequency;
        Assert.Null(await Look(watch));
        _game.FrameAt = null;
        _game.WrongSize = new(0, 0, 640, 360);
        Assert.Null(await Look(watch));
        _game.WrongSize = null;
        _game.Focused = new(0, 0, 639, 400);
        Assert.Null(await Look(watch));
        _game.Focused = Game;
        _menu = null;
        Assert.Null(await Look(watch));
    }
}
