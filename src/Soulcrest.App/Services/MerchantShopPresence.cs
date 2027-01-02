using System.Diagnostics;

namespace Soulcrest.App.Services;

/// <summary>
/// Whether the shop of the Black Cloud Merchant is open in the game. The network names neither its closing nor the origin of a soul gain, so
/// the merchant overlay reports what it sees: the shop opens with a confirmed picture of its cards. The purchase dialog covers these cards,
/// therefore it then stays open while the shared menu check still sees a game window.
/// </summary>
public sealed class MerchantShopPresence
{
    /// <summary>Another game window can take the place of the shop without a gap, so covered cards count only this long.</summary>
    internal static readonly TimeSpan CoveredFor = TimeSpan.FromMinutes(1);
    private readonly Func<long> _clock;
    private long _cardsAt; // 0 while the shop is closed

    public MerchantShopPresence() : this(Stopwatch.GetTimestamp) { }

    internal MerchantShopPresence(Func<long> clock) => _clock = clock;

    public bool IsOpen => Interlocked.Read(ref _cardsAt) is not 0 and var at && Stopwatch.GetElapsedTime(at, _clock()) < CoveredFor;

    /// <param name="cardsShown">The ten cards of the shop are confirmed in the picture right now.</param>
    /// <param name="gameWindowOpen">Whether any game window is open, null without an answer. Asked only while the cards of an open shop are missing.</param>
    internal void Observe(bool cardsShown, Func<bool?> gameWindowOpen)
    {
        if (cardsShown) Interlocked.Exchange(ref _cardsAt, _clock());
        else if (IsOpen && gameWindowOpen() == false) Interlocked.Exchange(ref _cardsAt, 0);
    }
}
