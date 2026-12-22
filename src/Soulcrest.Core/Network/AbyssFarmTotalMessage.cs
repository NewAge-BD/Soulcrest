namespace Soulcrest.Core.Network;

/// <summary>An absolute cumulative own AP farm total, never an acquisition delta or wallet.</summary>
public sealed record AbyssFarmTotalObservation(long Total);

/// <summary>
/// Complete empirically observed envelope, FFAC since Season 2 (previously FFAB and FFA9). The final eight bytes remain opaque and
/// supply no reset, time, identity or maximum semantics. Own-stream binding is the caller's job.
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
            reader.Skip(8);
            reader.Exact();
            return total >= 0 ? new(total) : null;
        }
        catch (InvalidDataException) { return null; }
    }
}
