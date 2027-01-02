using System.Globalization;
using Soulcrest.App.Network;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

/// <summary>
/// The key of a counted drop: "Item:210230006", "SoulCrystal:2", "UniversalSoulCrystal:930500001" or "PetSoul:17". Saved
/// sessions contain this text, so it never changes.
/// </summary>
public readonly record struct LootKey(NetworkFarmDropKind Kind, int Id)
{
    // The game sends crystals as types 1 to 5, independent of the genus numbers of the pets.
    private static readonly int[] CrystalItems = [531900005, 531900004, 531900006, 531900007, 531900008];

    public static IEnumerable<LootKey> Crystals => Enumerable.Range(1, CrystalItems.Length).Select(type => new LootKey(NetworkFarmDropKind.SoulCrystal, type))
        .Append(new(NetworkFarmDropKind.UniversalSoulCrystal, NetworkFarmDrop.UniversalSoulCrystalItemId));

    /// <summary>Null for anything that is no exact key. Names and ID ranges never stand in for one.</summary>
    public static LootKey? Parse(string? text)
    {
        var separator = text?.IndexOf(':') ?? -1;
        if (separator <= 0 || !int.TryParse(text.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return null;
        NetworkFarmDropKind? kind = text.AsSpan(0, separator) switch
        {
            "Item" or "item" => NetworkFarmDropKind.Item,
            "SoulCrystal" when id <= CrystalItems.Length => NetworkFarmDropKind.SoulCrystal,
            "UniversalSoulCrystal" when id == NetworkFarmDrop.UniversalSoulCrystalItemId => NetworkFarmDropKind.UniversalSoulCrystal,
            "PetSoul" => NetworkFarmDropKind.PetSoul,
            _ => null
        };
        return kind is { } known ? new(known, id) : null;
    }

    public static bool TryItem(string? text, out int itemId)
    {
        var key = Parse(text);
        itemId = key is { Kind: NetworkFarmDropKind.Item } ? key.Value.Id : 0;
        return itemId > 0;
    }

    /// <summary>The item that gives this drop its name, colour and picture; null for pet souls.</summary>
    public int? ItemId => Kind switch
    {
        NetworkFarmDropKind.PetSoul => null,
        NetworkFarmDropKind.SoulCrystal => Id >= 1 && Id <= CrystalItems.Length ? CrystalItems[Id - 1] : null,
        _ => Id
    };

    /// <summary>Null if the bundled data does not know the drop.</summary>
    public string? Name(string language) => ItemId is not { } id ? PetIdTable.Find(Id)?.En
        : MonsterLootItemCatalog.Default.Contains(id) ? MonsterLootItemCatalog.Default.Name(id, language) : null;

    public override string ToString() => $"{Kind}:{Id.ToString(CultureInfo.InvariantCulture)}";
}
