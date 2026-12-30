using System.Collections.Frozen;
using System.Text.Json;
using Soulcrest.Core.Network;

namespace Soulcrest.Core.Combat;

/// <summary>Fixed values of equippable items and mana stones in raw units, limited to percentages, main stats and stats of the combat score.</summary>
public sealed class GearStats
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<GearStats> Embedded = new(Load);
    private readonly FrozenDictionary<int, Table> _items;
    private readonly FrozenDictionary<int, Dictionary<string, Dictionary<byte, int>>> _stones;

    public static GearStats Default => Embedded.Value;

    private readonly FrozenDictionary<int, Dictionary<ushort, int[]>> _rolls;

    private GearStats(Document document)
    {
        if (document.Schema != 4 || document.Rolls.Any(table => table.Ranges.Values.Any(range => range is not [> 0, var high] || high < range[0])) || document.Tables.Any(table => table.Stars < 0 || table.Levels <= table.Stars || table.Stats.Values.Any(values => values.Length != 1 && values.Length != table.Levels))) throw new InvalidDataException("Invalid gear table.");
        _items = document.Tables.SelectMany(table => table.Items.Select(id => (id, table))).ToFrozenDictionary(row => row.id, row => row.table);
        _stones = document.Stones.SelectMany(table => table.Items.Select(id => (id, table.Steps))).ToFrozenDictionary(row => row.id, row => row.Steps);
        _rolls = document.Rolls.SelectMany(table => table.Items.Select(id => (id, table.Ranges))).ToFrozenDictionary(row => row.id, row => row.Ranges);
    }

    /// <summary>
    /// Everything one worn piece adds to one stat: fixed values at its enchant level (levels above the last enchant step are stars),
    /// rolled values and mana stones. A level beyond the table counts as unknown and adds nothing.
    /// </summary>
    public decimal Of(CharacterEquipmentItem item, string statId, ushort nativeId)
    {
        var detail = item.Detail;
        long sum = 0;
        if (_items.TryGetValue(item.ItemId, out var table) && detail.EnchantLevel < table.Levels && table.Stats.TryGetValue(statId, out var fixedValues))
            sum += At(fixedValues, detail.EnchantLevel);
        foreach (var rolls in new[] { detail.SubStats, detail.AdditionalSubStats, detail.SoulAdditionalSubStats })
            if (!rolls.IsDefault) sum += rolls.Where(roll => roll.StatType == nativeId).Sum(roll => (long)roll.Value);
        if (!detail.Magicstones.IsDefault)
            foreach (var stone in detail.Magicstones)
                if (stone.StatType == nativeId) sum += Stone(stone, statId) ?? 0;
        return sum / 100m;
    }

    /// <summary>The fixed raw values of one worn piece at its enchant level; null when this item or level is not known.</summary>
    public IReadOnlyDictionary<string, int>? Fixed(CharacterEquipmentItem item) => Fixed(item.ItemId, item.Detail.EnchantLevel);

    // The values of a level never change, so each level is put together only once.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int ItemId, int Level), IReadOnlyDictionary<string, int>> _fixed = new();

    public IReadOnlyDictionary<string, int>? Fixed(int itemId, int level) =>
        level >= 0 && _items.TryGetValue(itemId, out var table) && level < table.Levels
            ? _fixed.GetOrAdd((itemId, level), _ => table.Stats.ToDictionary(stat => stat.Key, stat => At(stat.Value, level), StringComparer.Ordinal)) : null;

    /// <summary>The last enchant level of an item and the number of stars after it; the game counts both on as one level. Null when the item is not known.</summary>
    public (int Enchant, int Stars)? Steps(int itemId) =>
        _items.TryGetValue(itemId, out var table) ? (table.Levels - 1 - table.Stars, table.Stars) : null;

    /// <summary>The raw value of one mana stone; null when it is not known.</summary>
    public int? Stone(CharacterMagicstone stone, string statId) => _stones.TryGetValue(stone.ItemId, out var steps)
        && steps.TryGetValue(statId, out var values) && values.TryGetValue(stone.Grade, out var value) ? value : null;

    /// <summary>Lowest and highest amount of every stat a soulbind of this item can roll, by transmitted stat; null when the item is not known.</summary>
    public IReadOnlyDictionary<ushort, int[]>? Rolls(int itemId) => _rolls.GetValueOrDefault(itemId);
    /// <summary>Items with known roll ranges.</summary>
    public IReadOnlyCollection<int> RolledItems => _rolls.Keys;

    private static int At(int[] values, int level) => values.Length == 1 ? values[0] : values[level];

    private static GearStats Load()
    {
        using var stream = typeof(GearStats).Assembly.GetManifestResourceStream("Soulcrest.GearStats.json")
            ?? throw new InvalidDataException("Missing embedded gear table.");
        return new(JsonSerializer.Deserialize<Document>(stream, Options) ?? throw new InvalidDataException("Invalid gear table."));
    }

    private sealed record Document(int Schema, Table[] Tables, StoneTable[] Stones, RollTable[] Rolls);
    private sealed record Table(int[] Items, int Levels, int Stars, Dictionary<string, int[]> Stats);
    private sealed record RollTable(int[] Items, Dictionary<ushort, int[]> Ranges);
    private sealed record StoneTable(int[] Items, Dictionary<string, Dictionary<byte, int>> Steps);
}
