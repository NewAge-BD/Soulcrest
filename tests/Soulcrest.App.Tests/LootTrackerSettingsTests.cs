using System.Text.Json;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class LootTrackerSettingsTests
{
    [Fact]
    public void FormerFalseDefaultMigratesOnceAndLaterOptOutSurvivesRestart()
    {
        WithSettings(() =>
        {
            File.WriteAllText(AppPaths.SettingsFile, """{"SettingsRevision":5,"MonsterLootTrackingEnabled":false}""");
            var settings = new SettingsService();
            Assert.True(settings.Current.MonsterLootTrackingEnabled);
            Assert.Equal(1, settings.Current.MonsterLootAutoSessionRevision);
            settings.SetMonsterLootTrackingEnabled(false);
            var restarted = new SettingsService();
            Assert.False(restarted.Current.MonsterLootTrackingEnabled);
            Assert.Equal(1, restarted.Current.MonsterLootAutoSessionRevision);
            restarted.SetLootDropAlertsEnabled(false);
            Assert.False(new SettingsService().Current.MonsterLootTrackingEnabled);
        });
    }

    [Fact]
    public void FreshSettingsEnablePveAndPreserveGlobalNetworkOptOut()
    {
        WithSettings(() =>
        {
            File.Delete(AppPaths.SettingsFile);
            var fresh = new SettingsService();
            Assert.True(fresh.Current.MonsterLootTrackingEnabled);
            Assert.True(fresh.Current.LootDropAlertsEnabled); Assert.True(fresh.Current.LootDropSoundEnabled);
            Assert.Equal(.6, fresh.Current.LootDropSoundVolume);
            fresh.Update(current => { current.LootTrackingEnabled = false; current.MonsterLootTrackingEnabled = false; });
            var restarted = new SettingsService();
            Assert.False(restarted.Current.LootTrackingEnabled); Assert.False(restarted.Current.MonsterLootTrackingEnabled);
        });
    }

    [Fact]
    public void DropOptionsPersistAndNormalizeVolumeWithoutChangingRecording()
    {
        WithSettings(() =>
        {
            var settings = new SettingsService(); settings.SetMonsterLootTrackingEnabled(false);
            settings.SetLootDropAlertsEnabled(false); settings.SetLootDropSoundEnabled(false);
            settings.SetLootDropAnimationsEnabled(false); settings.SetLootDropSoundVolume(2);
            var saved = new SettingsService().Current;
            Assert.False(saved.MonsterLootTrackingEnabled); Assert.False(saved.LootDropAlertsEnabled);
            Assert.False(saved.LootDropSoundEnabled); Assert.False(saved.LootDropAnimationsEnabled);
            Assert.Equal(1, saved.LootDropSoundVolume);
            settings.SetLootDropSoundVolume(double.NaN); Assert.Equal(.6, new SettingsService().Current.LootDropSoundVolume);
        });
    }

    private static void WithSettings(Action action)
    {
        var backup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        var language = UiText.Language;
        try { action(); }
        finally
        {
            if (backup is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, backup);
            UiText.Language = language;
        }
    }

    [Fact]
    public void AFailedSaveKeepsThePriorValueAndDoesNotPublishAChange()
    {
        // TestDataFolder redirects this entire assembly before AppPaths is initialized.
        var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Soulcrest");
        Assert.False(string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(userData)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppPaths.DataDirectory)),
            StringComparison.OrdinalIgnoreCase));
        Assert.False(Directory.Exists(AppPaths.SettingsFile));
        var backup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        var language = UiText.Language;
        try
        {
            JsonFile.Save(AppPaths.SettingsFile, new AppSettings
            {
                AchievementOverlayDisplaySeconds = 7,
                LootTrackingEnabled = false,
                NameLanguage = "en",
                UiLanguage = "en",
            });
            var settings = new SettingsService();
            var before = JsonSerializer.Serialize(settings.Current);
            var changes = 0;
            settings.Changed += () => changes++;
            File.Delete(AppPaths.SettingsFile);
            Directory.CreateDirectory(AppPaths.SettingsFile);

            var error = Record.Exception(() => settings.SetAchievementOverlayDisplaySeconds(9));

            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Equal(7, settings.Current.AchievementOverlayDisplaySeconds);
            Assert.False(settings.Current.LootTrackingEnabled);
            Assert.Equal(before, JsonSerializer.Serialize(settings.Current));
            Assert.Equal(0, changes);
        }
        finally
        {
            if (Directory.Exists(AppPaths.SettingsFile)) Directory.Delete(AppPaths.SettingsFile);
            if (backup is null) File.Delete(AppPaths.SettingsFile);
            else File.WriteAllBytes(AppPaths.SettingsFile, backup);
            UiText.Language = language;
        }
    }
}
