namespace Soulcrest.Core.Network;

/// <summary>An absolute cumulative own AP farm total, never an acquisition delta or wallet.</summary>
/// <param name="Limit">The limit that applies to this total; null if the field is not a plausible limit.</param>
public sealed record AbyssFarmTotalObservation(long Total, long? Limit = null);

/// <summary>
/// Complete empirically observed envelope, FFAC since Season 2 (previously FFAB and FFA9): the total, then the current limit
/// (equal to the weekly limit in every recording from October to December 2026). It follows every gain and precedes the own
/// character of a world entry. It supplies no reset, time or identity; own-stream binding is the caller's job.
/// </summary>
public static class AbyssFarmTotalMessage
{
    public const ushort Opcode = 0xFFAC;

    public static AbyssFarmTotalObservation? TryParse(ReadOnlySpan<byte> message)
    {
        if (message.Length != 18 || !PetProgressMessage.HasOpcode(message, Opcode)) return null;
        try
        {
            var reader = new ProgressPacketReader(message[2..]);
            var total = reader.I64();
            var limit = reader.I64();
            reader.Exact();
            return total >= 0 ? new(total, limit > 0 && limit >= total ? limit : null) : null;
        }
        catch (InvalidDataException) { return null; }
    }
}
