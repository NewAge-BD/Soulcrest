using System.Text.Json;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class SettingsServiceTests : IDisposable
{
    private readonly byte[]? _backup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
    private readonly string _language = UiText.Language;

    public void Dispose()
    {
        UiText.Language = _language;
        if (_backup is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, _backup);
    }

    [Fact]
    public void AChangeThatCannotBeSavedLeavesEverythingAsItWas()
    {
        var settings = Saved();
        var (before, rules, revision) = (JsonSerializer.Serialize(settings.Current), settings.Current.OverlayVisibility, settings.NetworkTrackingRevision);
        var changes = 0;
        settings.Changed += () => changes++;

        using (new UnwritableSettings())
            Assert.True(Record.Exception(() => settings.Update(ChangeEverything)) is IOException or UnauthorizedAccessException);

        Assert.Equal(before, JsonSerializer.Serialize(settings.Current));
        Assert.Same(rules, settings.Current.OverlayVisibility);
        Assert.Equal("de", UiText.Language);
        Assert.Equal(revision, settings.NetworkTrackingRevision);
        Assert.Equal(0, changes);

        settings.Update(ChangeEverything);
        Assert.NotEqual(before, JsonSerializer.Serialize(settings.Current));
        Assert.Equal("en", UiText.Language);
        Assert.Equal(revision + 1, settings.NetworkTrackingRevision);
        Assert.Equal(1, changes);
        Assert.Equal(JsonSerializer.Serialize(settings.Current), JsonSerializer.Serialize(new SettingsService().Current));
    }

    [Fact]
    public void AnExceptionInsideAChangeAlsoLeavesEverythingAsItWas()
    {
        var settings = Saved();
        var before = JsonSerializer.Serialize(settings.Current);
        Assert.Throws<InvalidOperationException>(() => settings.Update(s => { ChangeEverything(s); throw new InvalidOperationException(); }));
        Assert.Equal(before, JsonSerializer.Serialize(settings.Current));
    }

    [Fact]
    public void NobodySeesAValueBeforeItIsSaved()
    {
        var settings = Saved();
        settings.Update(s =>
        {
            s.LootTrackingEnabled = false;
            s.BossAlertIds = ["1:2"];
            Assert.True(settings.Current.LootTrackingEnabled);
            Assert.Empty(settings.Current.BossAlertIds);
        });
        Assert.False(settings.Current.LootTrackingEnabled);
        Assert.Equal(["1:2"], settings.Current.BossAlertIds);
    }

    [Fact]
    public void AnUnchangedListKeepsItsInstanceSoThatTheMapIsNotDrawnAgain()
    {
        var settings = Saved();
        settings.Update(s => s.MapCategories = new() { ["altgard"] = ["Bosse/Elite"] });
        var (holder, categories, kinds) = (settings.Current, settings.Current.MapCategories, settings.Current.MapHiddenKinds);
        settings.Update(s => s.FollowPlayer = !s.FollowPlayer);
        Assert.Same(holder, settings.Current);
        Assert.Same(categories, settings.Current.MapCategories);
        Assert.Same(kinds, settings.Current.MapHiddenKinds);
    }

    private static SettingsService Saved()
    {
        JsonFile.Save(AppPaths.SettingsFile, new AppSettings { UiLanguage = "de", NameLanguage = "de" });
        return new();
    }

    private static void ChangeEverything(AppSettings settings)
    {
        settings.UiLanguage = "en";
        settings.LootTrackingEnabled = !settings.LootTrackingEnabled;
        settings.MapRegion = new(1, 2, 300, 400);
        settings.BossAlertIds = ["1:2"];
        OverlayVisibilityPolicy.Set(settings, "alerts", new(false, false, false, false));
    }
}
