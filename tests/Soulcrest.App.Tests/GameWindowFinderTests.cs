using Soulcrest.App.Capture;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class GameWindowFinderTests
{
    private long _now = 1000;
    private int _searches;
    private bool _alive = true;
    private GameWindowFinder.Match _found = new(11, 1);
    private readonly Queue<Action> _background = new();

    private GameWindowFinder Finder() => new(() => { _searches++; return _found; }, _ => _alive, () => _now, _background.Enqueue);

    [Fact]
    public void ManyCallersShareOneSearch()
    {
        var finder = Finder();
        for (var i = 0; i < 100; i++) Assert.Equal(11, finder.Find());
        Assert.Equal(1, _searches);
        Assert.Empty(_background);
    }

    [Fact]
    public void ALargerWindowReplacesTheRememberedOneWithoutBlockingTheCaller()
    {
        var finder = Finder();
        finder.Find();
        _found = new(22, 2);
        _now += GameWindowFinder.RefreshMs;
        Assert.Equal(11, finder.Find());
        finder.Find();
        Assert.Equal(1, _searches);
        Assert.Single(_background).Invoke();
        Assert.Equal(22, finder.Find());
        Assert.Equal(2, finder.Searches);
    }

    [Fact]
    public void AClosedWindowIsNeverReturnedAndANewGameIsFoundAgain()
    {
        var finder = Finder();
        finder.Find();
        _alive = false;
        Assert.Equal(0, finder.Find());
        Assert.Empty(_background);
        _now += GameWindowFinder.MissingMs;
        Assert.Equal(0, finder.Find());
        _alive = true;
        _found = new(33, 3);
        _background.Dequeue().Invoke();
        Assert.Equal(33, finder.Find());
    }

    [Fact]
    public void AFailedSearchIsRepeated()
    {
        var fail = true;
        var finder = new GameWindowFinder(() => fail ? throw new InvalidOperationException() : _found, _ => true, () => _now, work => work());
        Assert.Equal(0, finder.Find());
        fail = false;
        _now += GameWindowFinder.MissingMs;
        finder.Find();
        Assert.Equal(11, finder.Find());
    }
}
