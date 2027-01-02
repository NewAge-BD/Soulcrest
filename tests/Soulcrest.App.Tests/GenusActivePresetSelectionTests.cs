using System.Collections.Immutable;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class GenusActivePresetSelectionTests
{
    private static CharacterCombatSnapshot Character(string profile = "example-a", long generation = 1, long sequence = 1, byte? preset = 1) => new()
    {
        ProfileId = profile, Generation = generation, IsFresh = true,
        Pets = new(new PetProgressSnapshot(ImmutableDictionary<int, int>.Empty, ImmutableDictionary<int, int>.Empty)
            { SelectedGenusPanel = preset }, NetworkCombatSourceStatus.Complete, true, DateTimeOffset.UnixEpoch,
            sequence, "own-pet-genus-list")
    };

    [Fact]
    public void ConfirmedGameClickImmediatelySelectsTheAppliedPresetAndSurvivesMenuClose()
    {
        long clock = 100;
        var selection = new GenusActivePresetSelection(() => clock);
        var character = Character();
        Assert.Equal((byte)1, selection.Evaluate(character, true, new(null, null, 0, 1)).Preset);
        clock = 200;
        Assert.Equal((byte)3, selection.Evaluate(character, true, new(true, "cogni", 200, 1, 3)).Preset);
        Assert.Equal((byte)3, selection.Evaluate(character, true, new(false, null, 210, 1)).Preset);
        var rolled = character with { Pets = character.Pets with { Source = "own-pet-genus-roll-update", Sequence = 2,
            Value = character.Pets.Value! with { SelectedGenusPanel = null } } };
        Assert.Null(selection.Evaluate(rolled, true, new(null, null, 0, 2)).Preset);
        clock = 300;
        Assert.Equal((byte)3, selection.Evaluate(rolled, true, new(true, "cogni", 300, 2, 3)).Preset);
    }

    [Fact]
    public void ARollForTheShownCategoryAndPresetKeepsTheSelectionAndEverythingElseWaitsForAPicture()
    {
        long clock = 100;
        var selection = new GenusActivePresetSelection(() => clock);
        var character = Character();
        selection.Evaluate(character, true, new(null, null, 0, 1));
        clock = 200;
        var menu = new GenusMenuSnapshot(true, "cogni", 200, 1, 3);
        Assert.Equal(new((byte)3, true, null), selection.Evaluate(character, true, menu));
        // Forty quick rolls of the shown board never need a newer picture.
        for (var roll = 2; roll < 42; roll++)
        {
            clock += 10;
            Assert.Equal(new((byte)3, true, true), selection.Evaluate(Rolled(roll, (2, 3)), true, menu));
            Assert.Equal(new((byte)3, true, null), selection.Evaluate(Rolled(roll, (2, 3)), true, menu));
        }
        // Another category, another preset or a roll without its board: the old picture proves nothing any more.
        foreach (var other in new (byte, byte)?[] { (3, 3), (2, 1), null, (9, 3) })
        {
            clock += 10; var sequence = clock * 100;
            Assert.Equal(new(null, false, false), selection.Evaluate(Rolled(sequence, other), true, menu));
            Assert.Equal(new(null, false, false), selection.Evaluate(Rolled(sequence + 1, (2, 3)), true, menu));
            clock += 10; menu = menu with { FrameAt = clock };
            Assert.Equal(new((byte)3, true, null), selection.Evaluate(Rolled(sequence + 1, (2, 3)), true, menu));
        }

        CharacterCombatSnapshot Rolled(long sequence, (byte, byte)? board) => character with { Pets = character.Pets with { Source = "own-pet-genus-roll-update",
            Sequence = sequence, Value = character.Pets.Value! with { SelectedGenusPanel = null, LastGenusRoll = board } } };
    }

    [Theory]
    [InlineData("profile")]
    [InlineData("generation")]
    [InlineData("full-list")]
    [InlineData("gap")]
    public void OldMenuFramesAndRememberedSelectionsNeverCrossAuthorityBarriers(string change)
    {
        long clock = 100;
        var selection = new GenusActivePresetSelection(() => clock);
        var character = Character();
        selection.Evaluate(character, true, new(null, null, 0, 1));
        clock = 200;
        Assert.Equal((byte)3, selection.Evaluate(character, true, new(true, "special", 200, 1, 3)).Preset);
        clock = 300;
        character = change switch
        {
            "profile" => Character(profile: "example-b", preset: 2),
            "generation" => Character(generation: 2, preset: 2),
            "full-list" => Character(sequence: 3, preset: 2),
            _ => character
        };
        if (change == "gap") Assert.Null(selection.Evaluate(character, false, new(true, "special", 200, 1, 3)).Preset);
        Assert.Equal(change == "gap" ? (byte)1 : (byte)2,
            selection.Evaluate(character, true, new(true, "special", 200, 1, 3)).Preset);
        clock = 400;
        Assert.Equal((byte)3, selection.Evaluate(character, true, new(true, "special", 400, 1, 3)).Preset);
    }

    [Fact]
    public void StoppedObservationRevokesBothRememberedSelectionAndOldNetworkPreset()
    {
        long clock = 100;
        var selection = new GenusActivePresetSelection(() => clock);
        var character = Character();
        selection.Evaluate(character, true, new(null, null, 0, 1));
        clock = 200;
        Assert.True(selection.Evaluate(character, true, new(true, "cogni", 200, 1, 3)).MenuQualified);
        clock = 300;
        var gap = selection.Evaluate(character, true, new(null, null, 0, 2));
        Assert.Null(gap.Preset); Assert.False(gap.MenuQualified);
        clock = 400;
        Assert.Null(selection.Evaluate(character, true, new(false, null, 400, 3)).Preset);
        clock = 500;
        var resumed = selection.Evaluate(character, true, new(true, "cogni", 500, 3, 2));
        Assert.Equal((byte)2, resumed.Preset); Assert.True(resumed.MenuQualified);
    }

    [Fact]
    public void NewContextCannotUseTheOldMenuFrameToReleaseViewedData()
    {
        long clock = 100;
        var selection = new GenusActivePresetSelection(() => clock);
        var first = Character();
        selection.Evaluate(first, true, new(null, null, 0, 1));
        clock = 200;
        var old = new GenusMenuSnapshot(true, "special", 200, 1, 3);
        Assert.True(selection.Evaluate(first, true, old).MenuQualified);
        clock = 300;
        var changed = selection.Evaluate(Character(profile: "example-b", preset: 2), true, old);
        Assert.Equal((byte)2, changed.Preset); Assert.False(changed.MenuQualified);
        Assert.False(selection.NeedsFreshMenu(old));
        Assert.True(selection.NeedsFreshMenu(old with { FrameAt = 400 }));
    }

    [Fact]
    public void UnrecognizedMenuOrPresetCannotSupplyActiveAuthority()
    {
        long clock = 100;
        var selection = new GenusActivePresetSelection(() => clock);
        var character = Character(preset: null);
        Assert.Null(selection.Evaluate(character, true, new(null, null, 0, 1)).Preset);
        clock = 200;
        Assert.Null(selection.Evaluate(character, true, new(null, "cogni", 200, 1, 3)).Preset);
        Assert.Null(selection.Evaluate(character, true, new(true, "unknown", 200, 1, 3)).Preset);
        Assert.Null(selection.Evaluate(character, true, new(true, "cogni", 200, 1, 0)).Preset);
        Assert.Null(selection.Evaluate(character, true, new(true, "cogni", 200, 1, null)).Preset);
    }
}
