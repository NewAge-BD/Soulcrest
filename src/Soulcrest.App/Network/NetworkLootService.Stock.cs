using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

public sealed partial class NetworkLootService : INetworkStockSource
{
    private readonly StockInventoryReducer _stockInventory = new();
    private OwnCharacterContext? _stockCharacter;
    private long _stockSequence;
    private event Action? StockChanged;
    // Stock observes ordinary lifecycle/status changes, but its own updates must not duplicate
    // the existing AP/wallet Changed contract or alter its reentrant publication order.
    event Action? INetworkStockSource.Changed
    {
        add { Changed += value; StockChanged += value; }
        remove { Changed -= value; StockChanged -= value; }
    }

    public NetworkStockSnapshot StockSnapshot
    {
        get
        {
            lock (_gate)
            {
                var value = _stockInventory.Snapshot;
                if (!Running || _stockCharacter is null || !ReferenceEquals(_stockCharacter, _ownCharacter) || !value.Available)
                    return NetworkStockSnapshot.Empty with { Sequence = _stockSequence };
                return new(_stockCharacter, value.Items, true, value.ObservedAt, _stockSequence)
                {
                    Scopes = [new(StockScope.Bag, StockCompleteness.Partial), new(StockScope.CharacterStorage, StockCompleteness.Unknown),
                        new(StockScope.ServerStorage, StockCompleteness.Unknown)]
                };
            }
        }
    }

    private void BindStockBaseline(CurrencyInventoryList? list, DateTimeOffset? at)
    {
        ResetStockContext();
        if (_ownCharacter is null || list is null || at is null) return;
        _stockCharacter = _ownCharacter;
        _stockInventory.Baseline(list, at.Value);
        _stockSequence++;
    }

    private void ProcessStockInventoryChanges(string stream, CurrencyInventoryChanges? changes, DateTimeOffset at)
    {
        if (!Running || _ownCharacter is not { } own || _identityStream != stream) return;
        if (!ReferenceEquals(_stockCharacter, own)) { ResetStockContext(); _stockCharacter = own; }
        _stockInventory.Apply(changes, at);
        _stockSequence++;
    }

    private void ResetStockContext()
    {
        _stockSequence++; _stockInventory.Reset(); _stockCharacter = null;
    }
}
