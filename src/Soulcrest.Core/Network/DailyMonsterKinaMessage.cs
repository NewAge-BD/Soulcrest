namespace Soulcrest.Core.Network;

/// <summary>An observed absolute daily monster-Kina total, never a wallet balance or an income delta.</summary>
public sealed record DailyMonsterKinaObservation(long Total);

/// <summary>
/// The complete observed initial/update envelopes. The final eight bytes stay opaque: they do
/// not establish a reset time, timezone or maximum. Own-entry binding belongs to the caller.
/// </summary>
public static class DailyMonsterKinaMessage
{
    // Season 2 moved the whole limit block (FFA5 to FFAE) up by one; see NETWORK_LOOT.md.
    public const ushort InitialOpcode = 0xFFA6;
    public const ushort UpdateOpcode = 0xFFA7;

    public static DailyMonsterKinaObservation? TryParseInitial(ReadOnlySpan<byte> message) => Parse(message, InitialOpcode);

    public static DailyMonsterKinaObservation? TryParseUpdate(ReadOnlySpan<byte> message) => Parse(message, UpdateOpcode);

    private static DailyMonsterKinaObservation? Parse(ReadOnlySpan<byte> message, ushort opcode)
    {
        if (message.Length != 18 || !PetProgressMessage.HasOpcode(message, opcode)) return null;
        try
        {
            var reader = new ProgressPacketReader(message[2..]);
            var total = reader.I64();
            reader.Skip(8);
            reader.Exact();
            return total >= 0 ? new(total) : null;
        }
        catch (InvalidDataException) { return null; }
    }
}
