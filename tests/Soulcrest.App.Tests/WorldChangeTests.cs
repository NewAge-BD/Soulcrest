using Soulcrest.App.Network;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class WorldChangeTests
{
    private const string Game = "game", Other = "other";
    private static readonly DateTimeOffset At = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
    private readonly Dictionary<string, object> _transports = [];
    private long _capture = 1;
    private readonly WorldChange _change;

    public WorldChangeTests() => _change = new(stream => (_capture, _transports.GetValueOrDefault(stream)));

    [Theory]
    [InlineData(-1, null)]
    [InlineData(0, "value")]
    [InlineData(120_000, "value")]
    [InlineData(120_001, null)]
    public void AHeldValueCanBeConfirmedForExactlyTwoMinutesAndNeverBackInTime(int milliseconds, string? expected) =>
        Assert.Equal(expected, _change.Hold(Game, At, "value").For(Game, At.AddMilliseconds(milliseconds)));

    [Fact]
    public void OnlyTheOwnConnectionConfirmsAHeldValue()
    {
        var held = _change.Hold(Game, At, "value");
        Assert.Null(held.For(Other, At)); Assert.Null(held.On(Other)); Assert.Null(held.On(null));
        Assert.Equal("value", held.On(Game));
    }

    [Theory]
    [InlineData(Game, false)]
    [InlineData("*", false)]
    [InlineData(Other, true)]
    public void AnInterruptionEndsEverythingHeldOnThatConnection(string interrupted, bool kept)
    {
        var first = _change.Hold(Game, At, "first"); var second = _change.Hold(Game, At, "second");
        // A caller may already have taken the value into its next step.
        var taken = second.With("taken");
        _change.Interrupt(interrupted);
        Assert.Equal(kept ? ["first", "second", "taken"] : new string?[] { null, null, null },
            new[] { first.For(Game, At), second.Value, taken.On(Game) });
        Assert.Equal("new", _change.Hold(Game, At, "new").For(Game, At));
        Assert.Equal(kept ? "first" : null, first.Value);
    }

    [Theory]
    [InlineData("capture")]
    [InlineData("transport")]
    [InlineData("closed")]
    public void AnotherConnectionUnderTheSameNameConfirmsNothingOlder(string replaced)
    {
        _transports[Game] = new object();
        var held = _change.Hold(Game, At, "value");
        if (replaced == "capture") _capture++;
        else if (replaced == "transport") _transports[Game] = new object();
        else _transports.Remove(Game);
        Assert.Null(held.For(Game, At));
        var next = _change.Hold(Game, At, "next");
        Assert.Equal("next", next.For(Game, At)); Assert.Null(held.Value);
    }

    [Fact]
    public void UpdatedContentsKeepTheDeadlineOfTheFirstValue()
    {
        var held = _change.Hold(Game, At, "value").With("next");
        Assert.Equal(At, held.Since);
        Assert.Equal("next", held.For(Game, At.AddMinutes(2))); Assert.Null(held.For(Game, At.AddMinutes(2).AddMilliseconds(1)));
    }
}
