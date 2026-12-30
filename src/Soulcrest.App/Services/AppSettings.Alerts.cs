namespace Soulcrest.App.Services;

/// <summary>Boss list, reminders, timer strip and event timeline.</summary>
public sealed partial class AppSettings
{
    public bool BossRushEnabled { get; set; }

    /// <summary>Include older spawned map targets beyond their first minute (user request 2026-10-26).</summary>
    public bool BossRushShowOlderSpawns { get; set; }

    /// <summary>Limit boss navigation to bosses with qualifying unique gear (user request 2026-11-09).</summary>
    public bool BossRushOnlyUniqueGearBosses { get; set; }

    /// <summary>Limit boss navigation to bosses with a configured alert (user request 2026-11-09).</summary>
    public bool BossRushOnlyAlertBosses { get; set; }

    /// <summary>Additional faded map spawns after the next boss, independent of the spawn panel (user request 2026-10-25).</summary>
    public int BossNavigationPreviewCount { get; set; } = 1;

    /// <summary>Independent timer strip; null inherits existing choices, an empty list explicitly selects none.</summary>
    public string[]? TimerOverlayTimerIds { get; set; }

    public int TimerOverlayGap { get; set; } = 18;
    public bool TimerOverlayShowSeconds { get; set; } = true;

    /// <summary>Legacy time-window preference, reset to permanent display when settings load.</summary>
    public int TimerOverlayLeadMinutes { get; set; }

    // User request 2026-10-18: independent positive visibility choices for the timer strip only.
    public bool TimerOverlayShowWorldMap { get; set; } = true;

    public bool TimerOverlayShowMenu { get; set; }
    public bool TimerOverlayShowInstances { get; set; }
    public int EventTimelineHours { get; set; } = 12;
    public bool EventTimelineFollowMinimap { get; set; } = true;
    public bool BossAlertsEnabled { get; set; }
    public string[] BossAlertIds { get; set; } = [];
    public int BossAlertLeadSeconds { get; set; } = 60;
    public int[]? BossAlertLeadSecondsList { get; set; }

    /// <summary>Missing entries inherit the global lead time; disabling a reminder keeps its timer selected.</summary>
    public Dictionary<string, BossReminderPreference> BossReminderOverrides { get; set; } = new(StringComparer.Ordinal);

    public int BossAlertDurationSeconds { get; set; } = 15;

    /// <summary>Global whole-warning-window mode: the warning ends when its captured countdown expires.</summary>
    public bool BossAlertUntilSpawn { get; set; }

    public bool BossAlertSound { get; set; }
}
