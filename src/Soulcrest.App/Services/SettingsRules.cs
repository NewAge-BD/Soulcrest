using Soulcrest.App.Overlay;
using Soulcrest.Core.Alerts;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Services;

/// <summary>
/// What a settings file may contain. Loading and every change apply the same rules. A valid value keeps its instance:
/// views and rollbacks recognise an unchanged collection by its reference.
/// </summary>
internal static class SettingsRules
{
    /// <summary>One-time adjustments of files from older versions, only while loading.</summary>
    internal static void Upgrade(AppSettings settings, bool existed)
    {
        // User request 2026-11-10: normal startup always enables anonymous market prices; no startup write is needed.
        settings.OnlineMarketPricesEnabled = true;
        // The context choices replace the former Show/time-window UI. Keep the JSON field readable,
        // but never leave a hidden legacy lead filtering the selected timers after this upgrade.
        settings.TimerOverlayLeadMinutes = 0;
        if (settings.MonsterLootAutoSessionRevision < 1)
        {
            // The former false default was serialized in existing files. Subsequent opt-outs
            // save this revision with the preference, so a later launch never enables them again.
            settings.MonsterLootTrackingEnabled = true;
            settings.MonsterLootAutoSessionRevision = 1;
        }
        // 1: the old default was saved with every settings file; a radius the user picked stays.
        if (settings.SettingsRevision < 1 && settings.TargetArrivalRadius == 40) settings.TargetArrivalRadius = 15;
        // 2: the tutorial is for fresh installations; whoever used Soulcrest before has set it up already.
        if (settings.SettingsRevision < 2) settings.TutorialDone |= existed;
        if (settings.SettingsRevision < 3)
            (settings.ProgressionKinds, settings.ProgressionPetsClosest) = ProgressionFromMode(settings.ProgressionMode);
        // 4: banners previously used the HUD coordinates; retain that placement on upgrade.
        if (settings.SettingsRevision < 4 && existed)
        {
            settings.AlertNotificationsX = settings.AlertsOverlayX;
            settings.AlertNotificationsY = settings.AlertsOverlayY;
            settings.AlertNotificationsScale = settings.AlertsOverlayScale;
            settings.AlertNotificationsWidth = settings.AlertsOverlayWidth;
        }
        if (settings.SettingsRevision < 5) settings.SettingsRevision = 5;
    }

    internal static void Normalize(AppSettings settings)
    {
        General(settings);
        Loot(settings);
        Map(settings);
        Alerts(settings);
        Overlays(settings);
        var highlighted = new HashSet<string>(settings.DaevanionHighlightedStatIds ?? [], StringComparer.Ordinal);
        settings.DaevanionHighlightedStatIds = DaevanionCatalog.Default.Stats.Concat(MarchutanBoard.Stats).DistinctBy(stat => stat.Id)
            .Where(stat => highlighted.Contains(stat.Id)).Select(stat => stat.Id).ToList();
    }

    private static void General(AppSettings settings)
    {
        settings.AppTheme = AppThemeDefinition.NormalizeId(settings.AppTheme);
        if (settings.UiLanguage is not ("de" or "en")) settings.UiLanguage = settings.NameLanguage == "de" ? "de" : "en";
        if (settings.DetectedGameLanguage is not ("de" or "en")) settings.DetectedGameLanguage = null;
        if (settings.OcrLanguage is "de-DE" or "en-US") return;
        settings.OcrLanguage = "en-US";
        settings.AutoOcrLanguage = true;
    }

    private static void Loot(AppSettings settings)
    {
        settings.LootTrackerSmallSessionItemThreshold = LootRetentionPolicy.NormalizeItemThreshold(settings.LootTrackerSmallSessionItemThreshold);
        settings.LootTrackerMinimumSessionMinutes = LootRetentionPolicy.NormalizeMinimumMinutes(settings.LootTrackerMinimumSessionMinutes);
        settings.LootTrackerMaximumSessions = LootRetentionPolicy.NormalizeMaximumSessions(settings.LootTrackerMaximumSessions);
        settings.LootTab = LootTabFilter.Normalize(settings.LootTab);
        settings.ExchangeMarketProfiles = (settings.ExchangeMarketProfiles ?? [])
            .Where(pair => ExchangeMarketProfileSettings.IsProfileId(pair.Key))
            .ToDictionary(pair => pair.Key, pair => ExchangeMarketProfileSettings.Normalize(pair.Value), StringComparer.Ordinal);
        settings.LootDropSoundVolume = Volume(settings.LootDropSoundVolume);
        settings.AbyssRankSoundVolume = Volume(settings.AbyssRankSoundVolume);
        settings.LootDropRarityAlerts = DropRarityAlertSettings.Normalize(settings.LootDropRarityAlerts);
    }

    private static void Map(AppSettings settings)
    {
        settings.ProgressionKinds = Keep(settings.ProgressionKinds, (settings.ProgressionKinds ?? [])
            .Where(kind => kind is "pets" or "dungeon" or "stronghold").Distinct(StringComparer.Ordinal));
        string[] genera = ["cogni", "natura", "varian", "fera"];
        settings.ProgressionPetGenera = Keep(settings.ProgressionPetGenera, settings.ProgressionPetGenera is { } chosen
            ? genera.Where(genus => chosen.Contains(genus, StringComparer.OrdinalIgnoreCase)) : genera);
        settings.MapMinimapLayers = MapLayerVisibility.Normalize(settings.MapMinimapLayers);
        settings.MapWorldmapLayers = MapLayerVisibility.Normalize(settings.MapWorldmapLayers);
        if (settings.ResourceMapDefaultSelection is not { Any: true }) settings.ResourceMapDefaultSelection = ResourceMapSelection.Default;
        settings.TargetedResourceMapItems = Keep(settings.TargetedResourceMapItems,
            (settings.TargetedResourceMapItems ?? []).Where(id => id > 0).Distinct().Take(2048));
        settings.MapViewports = MapViewport.Normalize(settings.MapViewports);
        settings.BossNavigationPreviewCount = Math.Clamp(settings.BossNavigationPreviewCount, 0, 23);
    }

    private static void Alerts(AppSettings settings)
    {
        settings.BossAlertLeadSeconds = Math.Clamp(settings.BossAlertLeadSeconds, 0, 3600);
        if (settings.BossAlertLeadSecondsList is { } leads)
            settings.BossAlertLeadSecondsList = Keep(leads, AdvanceWarnings.Resolve(leads, 0, 3600));
        settings.BossAlertDurationSeconds = Math.Clamp(settings.BossAlertDurationSeconds, 3, 60);
        settings.BossAlertIds ??= [];
        if (settings.BossReminderOverrides is not { } reminders || reminders.Any(pair => !IsValid(pair)))
            settings.BossReminderOverrides = (settings.BossReminderOverrides ?? [])
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Value is not null)
                .ToDictionary(pair => pair.Key, pair => pair.Value with { LeadSeconds = Math.Clamp(pair.Value.LeadSeconds, 0, 3600),
                    LeadSecondsList = pair.Value.LeadSecondsList is null ? null : pair.Value.WarningSeconds }, StringComparer.Ordinal);
        TimerOverlayPresentation.NormalizeSettings(settings);
        if (settings.EventTimelineHours is not (12 or 24 or 48)) settings.EventTimelineHours = 12;

        static bool IsValid(KeyValuePair<string, BossReminderPreference> pair) => !string.IsNullOrWhiteSpace(pair.Key)
            && pair.Value is { LeadSeconds: >= 0 and <= 3600 } reminder
            && (reminder.LeadSecondsList is null || reminder.LeadSecondsList.SequenceEqual(reminder.WarningSeconds));
    }

    private static void Overlays(AppSettings settings)
    {
        if (settings.OverlayLanguage is not ("auto" or "de" or "en")) settings.OverlayLanguage = "auto";
        if (settings.OverlayShowMode is not ("foreground" or "always")) settings.OverlayShowMode = "foreground";
        settings.OverlayTheme = OverlayThemeDefinition.NormalizeId(settings.OverlayTheme);
        OverlayHotkeys.Normalize(settings);
        OverlayVisibilityPolicy.Normalize(settings);
        settings.OverlayScale = Scale(settings.OverlayScale, .6, 2.5);
        settings.AchievementOverlayScale = Scale(settings.AchievementOverlayScale, .6, 2.5);
        settings.AchievementOverlayDisplaySeconds = DisplaySeconds(settings.AchievementOverlayDisplaySeconds);
        settings.CraftingProgressOverlayScale = Scale(settings.CraftingProgressOverlayScale, .8, 2.5);
        settings.CraftingProgressOverlayDisplaySeconds = DisplaySeconds(settings.CraftingProgressOverlayDisplaySeconds);
        settings.GenusInsightOverlayScale = Scale(settings.GenusInsightOverlayScale, .6, 2);
        settings.BossOverlayCount = Math.Clamp(settings.BossOverlayCount, 1, 12);
        settings.BossOverlayScale = Scale(settings.BossOverlayScale, .6, 2);
        settings.LevelingOverlayScale = Scale(settings.LevelingOverlayScale, .7, 1.6);
        settings.AlertsOverlayScale = Scale(settings.AlertsOverlayScale, .6, 2);
        settings.AlertsOverlayWidth = Math.Clamp(settings.AlertsOverlayWidth, 240, 1000);
        settings.AlertNotificationsScale = Scale(settings.AlertNotificationsScale, .6, 2);
        settings.AlertNotificationsWidth = Math.Clamp(settings.AlertNotificationsWidth, 240, 1000);
        settings.EventTimelineOverlayScale = Scale(settings.EventTimelineOverlayScale, .6, 2);
        settings.EventTimelineOverlayWidth = Math.Clamp(settings.EventTimelineOverlayWidth, 360, 1600);
    }

    internal static int DisplaySeconds(int seconds) => Math.Clamp(seconds, 5, 300);
    internal static double Volume(double volume) => double.IsFinite(volume) ? Math.Clamp(volume, 0, 1) : .6;
    private static double Scale(double scale, double min, double max) => double.IsFinite(scale) ? Math.Clamp(scale, min, max) : 1;

    private static T[] Keep<T>(T[]? current, IEnumerable<T> valid)
    {
        var result = valid.ToArray();
        return current is not null && current.SequenceEqual(result) ? current : result;
    }

    /// <summary>The former single mode as kinds: "exploration" meant sealed dungeons and strongholds.</summary>
    internal static (string[] Kinds, bool PetsClosest) ProgressionFromMode(string? mode) => mode switch
    {
        "closest" => (["pets"], true),
        "dungeon" => (["dungeon"], false),
        "stronghold" => (["stronghold"], false),
        "exploration" => (["dungeon", "stronghold"], false),
        _ => (["pets"], false),
    };
}
