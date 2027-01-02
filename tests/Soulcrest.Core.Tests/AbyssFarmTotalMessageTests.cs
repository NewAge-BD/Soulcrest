using System.Buffers.Binary;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class AbyssFarmTotalMessageTests
{
    [Theory]
    [InlineData(0L)] [InlineData(676_730L)] [InlineData(717_422L)] [InlineData(717_427L)]
    [InlineData(0x0123456789abcdefL)] [InlineData(long.MaxValue)]
    public void ReadsTheCompleteNonnegativeAbsoluteTotalOnly(long total)
    {
        var message = Message(total);
        Assert.Equal(total, Assert.IsType<AbyssFarmTotalObservation>(AbyssFarmTotalMessage.TryParse(message)).Total);
        NetworkProgressMessageTests.EveryCutRejected(message, data => AbyssFarmTotalMessage.TryParse(data));
        Assert.Null(AbyssFarmTotalMessage.TryParse([.. message, 0]));
    }

    [Theory]
    [InlineData(-1L)] [InlineData(long.MinValue)]
    public void RejectsNegativeTotals(long total) => Assert.Null(AbyssFarmTotalMessage.TryParse(Message(total)));

    [Theory]
    [InlineData(0)] [InlineData(0xFFA8)] [InlineData(0xFFA9)] [InlineData(0xFFAB)] [InlineData(0xFFAD)] [InlineData(0xFFA5)] [InlineData(0xFFA6)] [InlineData(0xE273)]
    public void NeitherNeighborsNorOtherExistingMessagesAreInitialSources(ushort opcode)
    {
        var message = Message(100); BinaryPrimitives.WriteUInt16LittleEndian(message, opcode);
        Assert.Null(AbyssFarmTotalMessage.TryParse(message));
    }

    [Theory]
    [InlineData(0L, 7_000_000L, 7_000_000L)] [InlineData(6_999_999L, 7_000_000L, 7_000_000L)] [InlineData(7_000_000L, 7_000_000L, 7_000_000L)]
    [InlineData(100L, 99L, null)] [InlineData(0L, 0L, null)] [InlineData(100L, 0L, null)] [InlineData(100L, -1L, null)]
    public void ReadsTheLimitAfterTheTotalAndKeepsTheTotalIfTheLimitIsImplausible(long total, long limit, long? expected)
    {
        var message = Message(total); BinaryPrimitives.WriteInt64LittleEndian(message.AsSpan(10), limit);
        Assert.Equal(new AbyssFarmTotalObservation(total, expected), AbyssFarmTotalMessage.TryParse(message));
    }

    private static byte[] Message(long total)
    {
        var message = new byte[18]; BinaryPrimitives.WriteUInt16LittleEndian(message, 0xFFAC);
        BinaryPrimitives.WriteInt64LittleEndian(message.AsSpan(2), total);
        return message;
    }
}
