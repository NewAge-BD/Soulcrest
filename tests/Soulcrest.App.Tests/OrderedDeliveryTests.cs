using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class OrderedDeliveryTests
{
    private readonly OrderedDelivery<string> _delivery = new("Synthetic", capacity: 3);
    private readonly List<string> _seen = [];
    private event Action<string>? Listeners;

    private bool Send(params string[] items) => _delivery.Send(items, _ => true, () => Listeners);

    [Fact]
    public void EveryListenerSeesTheFirstBeforeTheOneItCaused()
    {
        Listeners += item => { _seen.Add("a" + item); if (item == "1") Assert.True(Send("2", "3")); };
        Listeners += item => _seen.Add("b" + item);
        Assert.True(Send("1"));
        Assert.Equal(["a1", "b1", "a2", "b2", "a3", "b3"], _seen);
    }

    [Fact]
    public void AFailingListenerStopsNeitherTheOthersNorTheNextItem()
    {
        Listeners += _ => throw new InvalidOperationException("synthetic");
        Listeners += _seen.Add;
        Assert.True(Send("1", "2"));
        Assert.True(Send("3"));
        Assert.Equal(["1", "2", "3"], _seen);
    }

    [Fact]
    public void WhatDoesNotFitIsRefusedAsAWhole()
    {
        var accepted = new List<bool>();
        Listeners += item =>
        {
            _seen.Add(item);
            if (item != "1") return;
            accepted.Add(Send("2", "3"));
            accepted.Add(Send("x", "y")); // only one place is left
            accepted.Add(Send("4"));
        };
        Assert.True(Send("1"));
        Assert.Equal([true, false, true], accepted);
        Assert.Equal(["1", "2", "3", "4"], _seen);
        Assert.True(Send("5", "6", "7")); // and the places are free again
    }

    [Fact]
    public void AListenerThatEndsTheLoginKeepsTheItemFromTheNextOnes()
    {
        var login = 1;
        Listeners += item => { _seen.Add("a" + item); if (item == "2") login = 2; };
        Listeners += item => _seen.Add("b" + item);
        Assert.True(_delivery.Send(["1", "2", "3"], _ => login == 1, () => Listeners));
        Assert.Equal(["a1", "b1", "a2"], _seen);
    }

    [Fact]
    public void ClearingDropsWhatStillWaits()
    {
        Listeners += item => { _seen.Add(item); if (item == "1") { Send("2"); _delivery.Clear(); Send("3"); } };
        Send("1");
        Assert.Equal(["1", "3"], _seen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheTextOfAnErrorReachesTheLogOnlyWhenAllowed(bool logDetails)
    {
        var secret = "SyntheticName" + Guid.NewGuid().ToString("N");
        var source = "Synthetic" + Guid.NewGuid().ToString("N");
        new OrderedDelivery<string>(source, 1, logDetails).Send(secret, _ => true, () => item => throw new InvalidOperationException(item));
        var log = File.ReadAllText(Path.Combine(AppPaths.LogsDirectory, "errors.log"));
        Assert.Contains(source, log);
        Assert.Equal(logDetails, log.Contains(secret));
    }
}
