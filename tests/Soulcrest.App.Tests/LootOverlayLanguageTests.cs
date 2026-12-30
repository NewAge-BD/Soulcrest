using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.Core.Pets;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class LootOverlayLanguageTests
{
    private static readonly MonsterName Monster = new("Drana Mutant", "Dranamutant");
    private static readonly PetDefinition Pet = new() { Id = "drana-mutant-brute", En = "Drana Mutant Brute", De = "Dranamutant-Rohling", Genus = "Fera" };

    [Theory]
    [InlineData("en", "de", "auto", "Dranamutant")]
    [InlineData("de", "en", "auto", "Drana Mutant")]
    [InlineData("en", "de", "en", "Drana Mutant")]
    [InlineData("de", "en", "de", "Dranamutant")]
    public void FocusAndLootRowsUseTheGameOrExplicitOverlayLanguage(string ui, string game, string overlay, string expected)
    {
        var settings = new AppSettings { UiLanguage = ui, NameLanguage = ui, DetectedGameLanguage = game, OverlayLanguage = overlay };
        Assert.Equal(expected, PetOverlayForm.RowName(settings, Monster, Pet, Pet.Id));
        settings.UiLanguage = settings.NameLanguage = ui == "de" ? "en" : "de";
        Assert.Equal(expected, PetOverlayForm.RowName(settings, Monster, Pet, Pet.Id));
    }

    [Fact]
    public void ManualGameLanguageTakesPrecedenceOverAnOlderDetection()
    {
        var settings = new AppSettings { AutoOcrLanguage = false, OcrLanguage = "de-DE", DetectedGameLanguage = "en", NameLanguage = "en" };
        Assert.Equal("Dranamutant", PetOverlayForm.RowName(settings, Monster, Pet, Pet.Id));
        settings.OverlayLanguage = "en";
        Assert.Equal("Drana Mutant", PetOverlayForm.RowName(settings, Monster, Pet, Pet.Id));
    }

    [Fact]
    public void UnrecognizedLanguageAndMissingNamesHaveSafeFallbacks()
    {
        var settings = new AppSettings { NameLanguage = "de" };
        Assert.Equal("Dranamutant", PetOverlayForm.RowName(settings, Monster, Pet, Pet.Id));
        Assert.Equal(Pet.De, PetOverlayForm.RowName(settings, null, Pet, Pet.Id));
        Assert.Equal(Monster.En, PetOverlayForm.RowName(settings, Monster with { De = null }, Pet, Pet.Id));
        Assert.Equal(Pet.En, PetOverlayForm.RowName(settings, null, Pet with { De = null }, Pet.Id));
        Assert.Equal(Pet.Id, PetOverlayForm.RowName(settings, null, null, Pet.Id));
    }
}
