using System.Diagnostics;
using System.Drawing;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>When the Black Cloud Merchant shop counts as open (user order 2027-01-02).</summary>
public sealed class MerchantShopPresenceTests
{
    private static readonly Rectangle Window = new(0, 0, 2560, 1440);

    /// <summary>The merchant overlay looks five times a second; the corner of the game answers through the real shared menu check.</summary>
    private sealed class Play
    {
        internal GameMenuWatchTests.Game Game { get; } = new();
        internal MerchantShopPresence Shop { get; }
        internal Play() => Shop = new(() => Game.Now);
        internal void Looks(double seconds, bool cards)
        {
            for (var step = 0; step < (int)Math.Round(seconds * 5); step++)
            {
                Game.Wait(.2);
                Shop.Observe(cards, () => Game.Watch.Look(Window).Open);
            }
        }
        internal static Play InShop() { var play = new Play(); play.Game.Open = true; play.Looks(1, cards: true); return play; }
    }

    [Fact]
    public void TheShopIsOpenFromItsConfirmedCardsThroughThePurchaseDialogUntilNoWindowIsOpen()
    {
        var play = new Play();
        Assert.False(play.Shop.IsOpen);
        play.Game.Open = true; play.Looks(3, cards: false);
        Assert.False(play.Shop.IsOpen); // any other window of the game
        play.Looks(.2, cards: true); Assert.True(play.Shop.IsOpen);
        play.Looks(20, cards: false); Assert.True(play.Shop.IsOpen); // the dialog covers the cards
        play.Looks(1, cards: true); Assert.True(play.Shop.IsOpen);
        play.Game.Open = false; play.Looks(.8, cards: false);
        Assert.False(play.Shop.IsOpen);
        play.Game.Open = true; play.Looks(5, cards: false);
        Assert.False(play.Shop.IsOpen); // the next window is not the shop again
    }

    [Fact]
    public void WithoutAPictureOrWithTheGameInTheBackgroundTheLastAnswerStays()
    {
        var play = Play.InShop();
        play.Game.Open = null; play.Looks(5, cards: false); Assert.True(play.Shop.IsOpen);
        play.Shop.Observe(false, () => null); Assert.True(play.Shop.IsOpen);
        play.Game.Open = false; play.Looks(.8, cards: false); Assert.False(play.Shop.IsOpen);
    }

    [Fact]
    public void CoveredCardsCountAtMostOneMinuteSoThatAnotherWindowCannotKeepTheShopOpen()
    {
        var play = Play.InShop();
        play.Looks(59, cards: false); Assert.True(play.Shop.IsOpen);
        play.Looks(2, cards: false); Assert.False(play.Shop.IsOpen);
        // The same holds when nobody looks any more.
        play = Play.InShop();
        play.Game.Wait(61); Assert.False(play.Shop.IsOpen);
    }

    [Fact]
    public void NormalPlayAndAVisibleShopCostNoFurtherLook()
    {
        var play = new Play();
        play.Looks(60, cards: false); Assert.Equal(0, play.Game.Corners);
        play.Game.Open = true; play.Looks(60, cards: true); Assert.Equal(0, play.Game.Corners);
        // Under the dialog the corner is read at the shared pace of about twice a second.
        play.Looks(10, cards: false); Assert.InRange(play.Game.Corners, 15, 23);
        play.Game.Open = false; play.Looks(1, cards: false);
        var closed = play.Game.Corners;
        play.Looks(60, cards: false); Assert.Equal(closed, play.Game.Corners);
    }

    [Fact]
    public void TheOverlayDiagnosisNamesTheStateWithoutLookingItself()
    {
        var play = Play.InShop();
        var settings = new SettingsService(); settings.Current.MerchantOverlayEnabled = true;
        var health = new MerchantOverlayHealth(); health.SetWorkerState("running");
        var contributor = DiagnosticContributors.Create(new DiagnosticServiceRegistry(settings, health, play.Shop))
            .Single(item => item.FeatureIds.Contains("overlay-merchant"));
        Assert.Equal(true, contributor.Collect("overlay-merchant").Facts["shopOpen"]);
        play.Game.Open = false; play.Looks(.8, cards: false);
        var looks = play.Game.Corners;
        Assert.Equal(false, contributor.Collect("overlay-merchant").Facts["shopOpen"]);
        Assert.Equal(looks, play.Game.Corners);
        var without = DiagnosticContributors.Create(new DiagnosticServiceRegistry(settings, health))
            .Single(item => item.FeatureIds.Contains("overlay-merchant")).Collect("overlay-merchant");
        Assert.Null(without.Facts["shopOpen"]);
    }
}
