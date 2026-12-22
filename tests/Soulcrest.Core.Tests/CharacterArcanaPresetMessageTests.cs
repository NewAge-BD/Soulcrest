using System.Collections.Immutable;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class CharacterArcanaPresetMessageTests
{
    private static byte[] Row(long key, byte slot) => [.. BitConverter.GetBytes(key), slot];
    private static byte[] Cards(params (long Key, byte Slot)[] cards) =>
        [(byte)cards.Length, .. cards.SelectMany(c => Row(c.Key, c.Slot))];
    // Own recording 2026-12-22 with synthetic keys: gear sets 1 and 2, then the active Arcana set and the filled ones.
    private static byte[] List(byte active, params byte[][] sets) =>
        [0x8C, 0xE2, 1, 2, 1, .. Cards((900, 1), (901, 24)), 2, 0, active, (byte)sets.Length, .. sets.SelectMany(s => s), 1, 0x3C, 3];

    [Fact]
    public void TheLoginListNamesTheActiveSetAndLeavesAnEmptyOneOut()
    {
        var list = CharacterArcanaPresetMessage.TryParseList(List(2, [1, .. Cards((11, 41), (12, 42))], [2, .. Cards((11, 41), (13, 42))]))!;
        Assert.Equal(2, list.Active);
        Assert.Equal(12, list.Cards(1)[42]);
        Assert.Equal(13, list.Cards(2)[42]);
        Assert.Empty(list.Cards(3));
        Assert.DoesNotContain("13", list.ToString());
    }

    [Fact]
    public void DamagedOrUnknownListsAreRejected()
    {
        byte[] set = [1, .. Cards((11, 41))];
        Assert.Null(CharacterArcanaPresetMessage.TryParseList(List(0, set)));
        Assert.Null(CharacterArcanaPresetMessage.TryParseList(List(4, set)));
        Assert.Null(CharacterArcanaPresetMessage.TryParseList(List(1, set, set)));
        Assert.Null(CharacterArcanaPresetMessage.TryParseList(List(1, [1, .. Cards((11, 41), (12, 41))])));
        Assert.Null(CharacterArcanaPresetMessage.TryParseList(List(1, [1, .. Cards((11, 41), (11, 42))])));
        Assert.Null(CharacterArcanaPresetMessage.TryParseList(List(1, [1, .. Cards((11, 40))])));
        var valid = List(1, set);
        for (int length = 0; length < valid.Length - 3; length++) Assert.Null(CharacterArcanaPresetMessage.TryParseList(valid.AsSpan(0, length)));
    }

    [Theory]
    [InlineData("90E2000001020000", 2)]
    [InlineData("90E2000001030000", 3)]
    [InlineData("90E2000001010000", 1)]
    [InlineData("90E2000001000000", null)]
    [InlineData("90E2000001040000", null)]
    [InlineData("90E2000002010000", null)]
    [InlineData("90E2010001010000", null)]
    [InlineData("90E20000010100", null)]
    public void OnlyTheObservedSwitchIsRead(string hex, int? set) =>
        Assert.Equal((byte?)set, CharacterArcanaPresetMessage.TryParseSwitch(Convert.FromHexString(hex)));

    [Theory]
    [InlineData(2, 1, 2, 2)]
    [InlineData(2, 1, 1, 1)]
    [InlineData(1, 1, 2, 1)]
    [InlineData(2, 1, 3, 3)]
    [InlineData(3, 1, 2, 3)]
    [InlineData(1, 1, 3, null)]
    [InlineData(2, 2, 1, null)]
    [InlineData(2, 1, 4, null)]
    public void AnEditNamesItsSetInEitherReading(byte first, byte middle, byte last, int? set)
    {
        byte[] message = [0x8E, 0xE2, first, middle, last, .. Cards((21, 41), (22, 46))];
        var update = CharacterArcanaPresetMessage.TryParseUpdate(message);
        Assert.Equal((byte?)set, update?.Set);
        if (update is { } read) Assert.Equal(22, read.Cards[46]);
        Assert.Null(CharacterArcanaPresetMessage.TryParseUpdate([.. message, 0]));
    }

    [Fact]
    public void SetsTakeStoredCardsAndOnlyMatchingWornCardsProveTheActiveSet()
    {
        CharacterEquipmentItem Card(long key, int item, byte slot, int skill) => new(item, new(5, 0, 0, 0, 0, 80, false, slot,
            [], 0, [], [], [], [], [new(skill, 2)], [], [], [], 0)) { InstanceKey = key };
        var chalice = Card(11, 810130001, 41, 17150000);
        var worn = Card(12, 810330001, 43, 17040000);
        var stored = Card(13, 810330005, 0, 17090000);
        ImmutableDictionary<byte, long> Of(params (byte Slot, long Key)[] cards) => cards.ToImmutableDictionary(c => c.Slot, c => c.Key);
        var sets = ImmutableDictionary<byte, ImmutableDictionary<byte, long>>.Empty
            .Add(1, Of((41, 11), (43, 12))).Add(2, Of((41, 11), (43, 13), (44, 99)));
        var gear = new CharacterEquipmentState([chalice, worn]) { StoredArcana = [stored] };

        var read = EquippedArcana.ReadLoadouts("Cleric", new(1, sets), gear);
        Assert.Equal(1, read.Active);
        Assert.Equal(("vigor", "punishment"), (read.Sets[1].Sets[ArcanaCard.Compass], read.Sets[2].Sets[ArcanaCard.Compass]));
        Assert.Equal(new ArcanaLine(17090000, 2), Assert.Single(read.Sets[2].Cards[ArcanaCard.Compass]));
        // The unknown card counts as occupied, the unused set stays empty.
        Assert.Equal((3, 2, 0), (read.Sets[2].Occupied, read.Sets[2].Cards.Count, read.Sets[3].Occupied));

        Assert.Null(EquippedArcana.ReadLoadouts("Cleric", new(2, sets), gear).Active);
        Assert.Null(EquippedArcana.ReadLoadouts("Cleric", new(3, sets), gear).Active);
        Assert.Equal(3, EquippedArcana.ReadLoadouts("Cleric", new(3, sets), new([]) { StoredArcana = [chalice, worn, stored] }).Active);
    }
}
