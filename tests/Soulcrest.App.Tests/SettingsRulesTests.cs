using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public class SettingsRulesTests
{
    /// <summary>A value the next start would correct must not stay in use until then.</summary>
    [Fact]
    public void AChangeObeysTheSameRulesAsLoading()
    {
        var settings = new AppSettings
        {
            BossOverlayScale = double.NaN, LevelingOverlayScale = 9, EventTimelineHours = 5, BossAlertDurationSeconds = 900, OcrLanguage = "fr-FR",
            OverlayShowMode = "sometimes", ProgressionKinds = ["pets", "unknown", "pets"], TargetedResourceMapItems = [7, -1, 7],
            BossAlertIds = null!, BossReminderOverrides = new() { ["boss"] = new() { LeadSeconds = 99_999 }, [" "] = new() }
        };
        SettingsRules.Normalize(settings);
        Assert.Equal(1, settings.BossOverlayScale);
        Assert.Equal(1.6, settings.LevelingOverlayScale);
        Assert.Equal(12, settings.EventTimelineHours);
        Assert.Equal(60, settings.BossAlertDurationSeconds);
        Assert.Equal("en-US", settings.OcrLanguage);
        Assert.Equal("foreground", settings.OverlayShowMode);
        Assert.Equal(["pets"], settings.ProgressionKinds);
        Assert.Equal([7], settings.TargetedResourceMapItems);
        Assert.Empty(settings.BossAlertIds);
        Assert.Equal(3600, Assert.Single(settings.BossReminderOverrides).Value.LeadSeconds);
    }

    /// <summary>The map and the reminder rollback recognise an unchanged collection by its reference.</summary>
    [Fact]
    public void ValidCollectionsKeepTheirInstance()
    {
        var settings = new AppSettings
        {
            TargetedResourceMapItems = [7, 8],
            BossReminderOverrides = new() { ["boss"] = new() { LeadSeconds = 30, LeadSecondsList = [30] } }
        };
        SettingsRules.Normalize(settings);
        var before = (settings.TargetedResourceMapItems, settings.BossReminderOverrides, settings.ProgressionKinds, settings.OverlayVisibility);
        SettingsRules.Normalize(settings);
        Assert.Same(before.TargetedResourceMapItems, settings.TargetedResourceMapItems);
        Assert.Same(before.BossReminderOverrides, settings.BossReminderOverrides);
        Assert.Same(before.ProgressionKinds, settings.ProgressionKinds);
        Assert.Same(before.OverlayVisibility, settings.OverlayVisibility);
    }
}
