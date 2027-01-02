using Soulcrest.App.Services;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

public sealed partial class NetworkLootService
{
    private const int MaximumFarmStacks = 10000;
    private const int MaximumQueuedFarmDrops = 10000;
    private readonly Dictionary<long, CurrencyInventoryItem> _farmStacks = [];
    private readonly HashSet<long> _ambiguousFarmStacks = [];
    private readonly OrderedDelivery<NetworkFarmDrop> _farmDrops = new("Farmdrop-Netzwerkereignis", MaximumQueuedFarmDrops);
    private OwnCharacterContext? _farmCharacter;
    // Event sequence is monotone for this process, including source invalidations and Own changes.
    private long _farmDropSequence, _farmDropRevision;

    public event Action<NetworkFarmDrop>? FarmDropGained;

    /// <summary>Called only after the common entry transaction has qualified this list and Own.</summary>
    internal void BindFarmDropBaseline(CurrencyInventoryList? list)
    {
        BindStockBaseline(list, _kinaBaselineAt);
        ResetFarmDropContext();
        var character = _ownCharacter;
        if (character is null) return;
        _farmCharacter = character;
        if (list is null) return;
        if (list.AllItems.Count > MaximumFarmStacks) return;
        foreach (var item in list.AllItems)
        {
            if (item.InstanceKey <= 0 || !_farmStacks.TryAdd(item.InstanceKey, item))
            {
                _farmStacks.Clear();
                return;
            }
        }
    }

    /// <summary>Uses the common decoder result; no second inventory parser or capture.</summary>
    private void ProcessFarmInventoryChanges(string stream, CurrencyInventoryChanges? changes, DateTimeOffset at)
    {
        if (!TryGetFarmCharacter(stream, out var character)) return;
        if (changes is null || changes.AllChanges.Count > MaximumFarmStacks)
        {
            ResetFarmDropContext();
            return;
        }
        EnsureFarmCharacter(character);
        var inInstance = FarmDropInInstance(character, at);
        var drops = new List<(int DataId, long Quantity, NetworkFarmDropKind Kind)>(Math.Min(changes.AllChanges.Count, 64));
        try
        {
            foreach (var change in changes.AllChanges)
            {
                var item = change.Item;
                if (item.InstanceKey <= 0)
                {
                    ResetFarmDropContext();
                    return;
                }
                _farmStacks.TryGetValue(item.InstanceKey, out var previous);
                if (change.ModificationType == 2)
                {
                    _farmStacks.Remove(item.InstanceKey);
                    _ambiguousFarmStacks.Remove(item.InstanceKey);
                    continue;
                }
                if (_ambiguousFarmStacks.Contains(item.InstanceKey))
                {
                    // An explicit absolute modification may establish a new base without income.
                    // Repeated creation packets alone can never rehabilitate an ambiguous key.
                    if (change.ModificationType == 1)
                    {
                        if (_farmStacks.Count >= MaximumFarmStacks) { ResetFarmDropContext(); return; }
                        _ambiguousFarmStacks.Remove(item.InstanceKey);
                        _farmStacks[item.InstanceKey] = item;
                    }
                    continue;
                }
                if (change.ModificationType == 0 && previous is not null)
                {
                    // A second creation for a known key cannot safely replace its comparison base.
                    _farmStacks.Remove(item.InstanceKey);
                    if (_ambiguousFarmStacks.Count >= MaximumFarmStacks) { ResetFarmDropContext(); return; }
                    _ambiguousFarmStacks.Add(item.InstanceKey);
                    continue;
                }
                if (!_farmStacks.ContainsKey(item.InstanceKey) && _farmStacks.Count >= MaximumFarmStacks)
                {
                    ResetFarmDropContext();
                    return;
                }
                _farmStacks[item.InstanceKey] = item;
                // Only the observed personal-inventory drop is qualified; storage still updates the cache.
                if (item.Container != 1 || change.IncreaseReason != 5
                    || change.DecreaseReason != 0 || change.UpdateReason != 0) continue;
                long quantity = 0;
                if (change.ModificationType == 0 && previous is null)
                    quantity = item.Count;
                else if (change.ModificationType == 1 && previous is not null
                    && previous.ItemId == item.ItemId && previous.Container == item.Container && item.Count > previous.Count)
                    quantity = item.Count - previous.Count;
                if (quantity <= 0) continue;
                var catalog = MonsterLootItemCatalog.Default;
                // Prepared exact personal-inventory variant only; no cube-origin inference.
                if ((catalog.IsCurrency(item.ItemId) && item.ItemId != NetworkFarmDrop.UniversalSoulCrystalItemId)
                    || catalog.IsAutomaticallyConsumedSoul(item.ItemId)) continue;
                drops.Add((item.ItemId, quantity,
                    item.ItemId == NetworkFarmDrop.UniversalSoulCrystalItemId ? NetworkFarmDropKind.UniversalSoulCrystal : NetworkFarmDropKind.Item));
            }
        }
        catch (InvalidDataException error)
        {
            // Classification is part of duplicate exclusion; missing/corrupt labels fail closed.
            ResetFarmDropContext();
            LogFile.Error("Farmdrop-Katalog", error);
            return;
        }
        SendFarmDrops(stream, character, at, drops, inInstance);
    }

    private void ProcessFarmCrystalMessage(string stream, byte[] message, DateTimeOffset at)
    {
        if (!TryGetFarmCharacter(stream, out var character)) return;
        var gains = SoulCrystalMessage.TryParseGains(message);
        if (gains is null) return;
        EnsureFarmCharacter(character);
        SendFarmDrops(stream, character, at, gains.Select(gain => ((int)gain.Type, (long)gain.Amount, NetworkFarmDropKind.SoulCrystal)),
            FarmDropInInstance(character, at));
    }

    internal void ProcessFarmPetSoulGain(string stream, int petNumber, int quantity, DateTimeOffset at)
    {
        if (petNumber <= 0 || quantity <= 0 || !TryGetFarmCharacter(stream, out var character)) return;
        EnsureFarmCharacter(character);
        SendFarmDrops(stream, character, at, [(petNumber, quantity, NetworkFarmDropKind.PetSoul)], FarmDropInInstance(character, at));
    }

    private bool TryGetFarmCharacter(string stream, out OwnCharacterContext character)
    {
        character = _ownCharacter!;
        return Running && character is not null && _identityStream == stream;
    }

    private void EnsureFarmCharacter(OwnCharacterContext character)
    {
        if (ReferenceEquals(_farmCharacter, character)) return;
        ResetFarmDropContext();
        _farmCharacter = character;
    }

    private bool FarmDropInInstance(OwnCharacterContext character, DateTimeOffset at)
    {
        var world = WorldContext.Snapshot;
        return world.Kind == WorldContextKind.Instance && world.ConfirmedFor(character, at);
    }

    private void SendFarmDrops(string stream, OwnCharacterContext character, DateTimeOffset at,
        IEnumerable<(int DataId, long Quantity, NetworkFarmDropKind Kind)> gains, bool inInstance)
    {
        var drops = gains.Select(gain => new NetworkFarmDrop(at, ++_farmDropSequence, character, gain.DataId, gain.Quantity, gain.Kind, inInstance)).ToArray();
        var revision = _farmDropRevision;
        if (!_farmDrops.Send(drops, drop => Running && revision == _farmDropRevision && _identityStream == stream
            && ReferenceEquals(drop.Character, _ownCharacter) && ReferenceEquals(_farmCharacter, _ownCharacter), () => FarmDropGained))
            ResetFarmDropContext();
    }

    private void ResetFarmDropContext()
    {
        _farmStacks.Clear();
        _ambiguousFarmStacks.Clear();
        _farmCharacter = null;
        _farmDropRevision++;
        _farmDrops.Clear();
    }
}
