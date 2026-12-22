using System.Collections.Immutable;

namespace Soulcrest.Core.Network;

/// <summary>
/// The three Arcana sets of the own character: slot 41 to 46 to transient item instance. A set the list does not
/// name holds no card (own recording 2026-12-22: the used but empty set 3 is missing).
/// </summary>
public sealed record CharacterArcanaPresets(byte Active, ImmutableDictionary<byte, ImmutableDictionary<byte, long>> Sets)
{
    public ImmutableDictionary<byte, long> Cards(byte set) => Sets.GetValueOrDefault(set, ImmutableDictionary<byte, long>.Empty);
    // Instance keys change with every login and never leave memory.
    public override string ToString() => $"CharacterArcanaPresets {{ Active = {Active}, Sets = {Sets.Count} }}";
}

/// <summary>Strict readers. Successful decoding alone grants no own-character authority.</summary>
public static class CharacterArcanaPresetMessage
{
    public const ushort ListOpcode = 0xE28C, UpdateOpcode = 0xE28E, SwitchOpcode = 0xE290;
    public const byte SetCount = 3;
    private const int MaximumMessageBytes = 1 << 16;

    /// <summary>Login list: gear presets, then Arcana presets, each as active number, count and rows. The rest stays unread.</summary>
    public static CharacterArcanaPresets? TryParseList(ReadOnlySpan<byte> message)
    {
        if (message.Length > MaximumMessageBytes || !PetProgressMessage.HasOpcode(message, ListOpcode)) return null;
        try
        {
            var reader = new ProgressPacketReader(message[2..]);
            reader.U8();
            for (int presets = reader.Count(2, 16); presets > 0; presets--)
            {
                reader.U8();
                for (int items = reader.Count(9, 64); items > 0; items--)
                {
                    reader.I64();
                    if (reader.U8() is 0 or >= 41) return null;
                }
            }
            var active = reader.U8();
            if (active is 0 or > SetCount) return null;
            var sets = ImmutableDictionary.CreateBuilder<byte, ImmutableDictionary<byte, long>>();
            for (int presets = reader.Count(2, SetCount); presets > 0; presets--)
            {
                var number = reader.U8();
                if (number is 0 or > SetCount || ReadCards(ref reader) is not { } cards || !sets.TryAdd(number, cards)) return null;
            }
            return new(active, sets.ToImmutable());
        }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>The new active set. Only the observed Arcana form is accepted.</summary>
    public static byte? TryParseSwitch(ReadOnlySpan<byte> message)
    {
        if (message.Length != 8 || !PetProgressMessage.HasOpcode(message, SwitchOpcode)) return null;
        return message[2] == 0 && message[3] == 0 && message[4] == 1 && message[6] == 0 && message[7] == 0
            && message[5] is > 0 and <= SetCount and var set ? set : null;
    }

    /// <summary>
    /// The complete cards of one edited set. The recording edited set 2 with the prefix 02 01 02, so either outer byte
    /// can be the set and the other is the constant 2. Both readings give the same set number for every such prefix.
    /// </summary>
    public static (byte Set, ImmutableDictionary<byte, long> Cards)? TryParseUpdate(ReadOnlySpan<byte> message)
    {
        if (message.Length > MaximumMessageBytes || !PetProgressMessage.HasOpcode(message, UpdateOpcode)) return null;
        try
        {
            var reader = new ProgressPacketReader(message[2..]);
            byte first = reader.U8(), middle = reader.U8(), last = reader.U8();
            if (middle != 1 || first != 2 && last != 2) return null;
            var set = first == 2 ? last : first;
            if (set is 0 or > SetCount || ReadCards(ref reader) is not { } cards) return null;
            reader.Exact();
            return (set, cards);
        }
        catch (InvalidDataException) { return null; }
    }

    private static ImmutableDictionary<byte, long>? ReadCards(ref ProgressPacketReader reader)
    {
        var cards = ImmutableDictionary.CreateBuilder<byte, long>();
        for (int count = reader.Count(9, 6); count > 0; count--)
        {
            var key = reader.I64();
            var slot = reader.U8();
            if (key == 0 || slot is < 41 or > 46 || cards.ContainsValue(key) || !cards.TryAdd(slot, key)) return null;
        }
        return cards.ToImmutable();
    }
}
