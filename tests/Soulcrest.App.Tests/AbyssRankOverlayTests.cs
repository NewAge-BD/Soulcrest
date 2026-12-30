using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class AbyssRankOverlayTests
{
    [Fact]
    public void KillFeedIsTypedBoundedAndNewestFirstWithoutGuessingFromPoints()
    {
        var at = new DateTimeOffset(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);
        var entries = Enumerable.Range(0, 13).Select(index => new AbyssKillFeedEntry(at.AddSeconds(index),
            index % 2 == 0 ? AbyssKillFeedKind.Kill : AbyssKillFeedKind.Death, "Synthetic opponent", index - 4)
            { Generation = 2, Sequence = index }).ToArray();
        var snapshot = new AbyssRankOverlaySnapshot(null, true, false)
        {
            ShowDeaths = true,
            KillFeed = [.. entries, new(at.AddMinutes(1), (AbyssKillFeedKind)123, "Invalid", null)]
        };
        var selected = AbyssKillFeedPresentation.Entries(snapshot);
        Assert.Equal(new long[] { 12, 11, 10, 9, 8, 7, 6, 5, 4, 3 }, selected.Select(entry => entry.Sequence));
        Assert.Empty(AbyssKillFeedPresentation.Entries(snapshot with { CharacterBound = false }));
        Assert.Empty(AbyssKillFeedPresentation.Entries(snapshot with { KillFeedEnabled = false }));
        Assert.Empty(AbyssKillFeedPresentation.Entries(new(long.MaxValue, true, true)));
    }

    [Theory]
    [InlineData("de", "Unbekannter Gegner")]
    [InlineData("en", "Unknown opponent")]
    public void OpponentNamesLoseControlCharactersAndMissingOnesAreCalledUnknown(string language, string unknown)
    {
        var previous = UiText.Language;
        try
        {
            UiText.Language = language;
            Assert.Equal(unknown, AbyssKillFeedPresentation.OpponentLabel(null));
            Assert.Equal(unknown, AbyssKillFeedPresentation.OpponentLabel("\r\n\t"));
            Assert.Equal("Syntheticopponent", AbyssKillFeedPresentation.OpponentLabel("Synthetic\n\u202Eopponent"));
        }
        finally { UiText.Language = previous; }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void EachFeedCategoryCanBeSelectedIndependently(bool kills, bool deaths, bool assists)
    {
        AbyssKillFeedEntry Entry(AbyssKillFeedKind kind, int sequence) =>
            new(DateTimeOffset.UnixEpoch.AddSeconds(sequence), kind, "Synthetic opponent") { Generation = 1, Sequence = sequence };
        var snapshot = new AbyssRankOverlaySnapshot(12_500, CharacterBound: true, Confirmed: true)
        {
            ShowKills = kills, ShowDeaths = deaths, ShowAssists = assists,
            KillFeed = [Entry(AbyssKillFeedKind.Death, 1), Entry(AbyssKillFeedKind.Assist, 2), Entry(AbyssKillFeedKind.Kill, 3)],
        };
        var selected = AbyssKillFeedPresentation.Entries(snapshot);
        AbyssKillFeedKind[] all = [AbyssKillFeedKind.Kill, AbyssKillFeedKind.Assist, AbyssKillFeedKind.Death];
        var expected = all.Where(kind => kind switch
        { AbyssKillFeedKind.Kill => kills, AbyssKillFeedKind.Assist => assists, _ => deaths });
        Assert.Equal(expected, selected.Select(entry => entry.Kind));
        Assert.Equal(0, (int)AbyssKillFeedKind.Kill);
        Assert.Equal(1, (int)AbyssKillFeedKind.Death);
        Assert.Equal(2, (int)AbyssKillFeedKind.Assist);
    }

    [Fact]
    public void TrackingAndFeedChoicesSurviveARestart()
    {
        var backup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        var language = UiText.Language;
        try
        {
            JsonFile.Save(AppPaths.SettingsFile, new { SettingsRevision = 5 });
            var originalFile = File.ReadAllBytes(AppPaths.SettingsFile);
            var settings = new SettingsService();
            Assert.True(settings.Current.AbyssTrackingEnabled);
            Assert.True(settings.Current.AbyssKillFeedEnabled);
            Assert.True(settings.Current.AbyssKillFeedShowKills);
            Assert.False(settings.Current.AbyssKillFeedShowDeaths);
            Assert.True(settings.Current.AbyssKillFeedShowAssists);
            Assert.Equal(originalFile, File.ReadAllBytes(AppPaths.SettingsFile));
            settings.SetAbyssTrackingEnabled(false);
            settings.SetAbyssKillFeedEnabled(false);
            settings.SetAbyssKillFeedShowKills(false);
            settings.SetAbyssKillFeedShowDeaths(true);
            settings.SetAbyssKillFeedShowAssists(false);
            var loaded = new SettingsService().Current;
            Assert.False(loaded.AbyssTrackingEnabled);
            Assert.False(loaded.AbyssKillFeedEnabled);
            Assert.False(loaded.AbyssKillFeedShowKills);
            Assert.True(loaded.AbyssKillFeedShowDeaths);
            Assert.False(loaded.AbyssKillFeedShowAssists);
        }
        finally
        {
            if (backup is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, backup);
            UiText.Language = language;
        }
    }
}
