using System.Text.Json.Serialization;
using Soulcrest.App.Overlay;

namespace Soulcrest.App.Services;

/// <summary>Which overlays are shown, where and how large.</summary>
public sealed partial class AppSettings
{
    public string OverlayLanguage { get; set; } = "auto";
    public string OverlayShowMode { get; set; } = "foreground";

    /// <summary>User request 2026-10-20: the approved stylized Aion2 theme is the shared default.</summary>
    public string OverlayTheme { get; set; } = OverlayThemeDefinition.DefaultId;

    /// <summary>Loot names follow the game unless the overlay has an explicit language.</summary>
    [JsonIgnore]
    public string LootNameLanguage => OverlayLanguage is "de" or "en" ? OverlayLanguage
        : !AutoOcrLanguage ? (OcrLanguage == "de-DE" ? "de" : "en")
        : DetectedGameLanguage is "de" or "en" ? DetectedGameLanguage : NameLanguage;

    public Dictionary<string, OverlayHotkey?> OverlayHotkeys { get; set; } = Services.OverlayHotkeys.Defaults();
    public Dictionary<string, OverlayVisibilityRules> OverlayVisibility { get; set; } = new(StringComparer.Ordinal);
    public bool MapOverlayEnabled { get; set; } = true;

    /// <summary>User request 2027-01-01: tracking, Boss Rush, own routes and the progression mode as buttons on the in-game minimap.</summary>
    public bool MinimapButtonsEnabled { get; set; } = true;
    public bool BossOverlayVisible { get; set; } = true;
    public bool OverlayEnabled { get; set; } = true;
    public bool AchievementOverlayEnabled { get; set; } = true;
    public int? AchievementOverlayX { get; set; }
    public int? AchievementOverlayY { get; set; }
    public double AchievementOverlayScale { get; set; } = 1;
    public int AchievementOverlayDisplaySeconds { get; set; } = 20;
    public bool CraftingProgressOverlayEnabled { get; set; } = true;
    public int? CraftingProgressOverlayX { get; set; }
    public int? CraftingProgressOverlayY { get; set; }
    public double CraftingProgressOverlayScale { get; set; } = 1;
    public bool CraftingProgressOverlayPersistentGoal { get; set; } = true;
    public int CraftingProgressOverlayDisplaySeconds { get; set; } = 20;
    public bool CraftingProgressOverlayReducedMotion { get; set; }

    /// <summary>User request 2026-11-12: the freely placed Genus Insight sidebar starts enabled.</summary>
    public bool GenusInsightOverlayEnabled { get; set; } = true;

    /// <summary>User request 2026-12-25: draw the rolls into the game's own list; off restores the freely placed panel.</summary>
    public bool GenusInsightOverlayDocked { get; set; } = true;

    /// <summary>User request 2026-12-25: desired stats of every slot beside the game's list.</summary>
    public bool GenusInsightOverlayWishes { get; set; } = true;

    public int? GenusInsightOverlayX { get; set; }
    public int? GenusInsightOverlayY { get; set; }
    public double GenusInsightOverlayScale { get; set; } = 1;
    public bool MerchantOverlayEnabled { get; set; } = true;
    public bool DaevanionOverlayEnabled { get; set; } = true;
    public int OverlayX { get; set; } = 40;
    public int OverlayY { get; set; } = 200;

    /// <summary>Size of the pet overlay (1 = 360 px wide); dragged at a corner while Alt is held.</summary>
    public double OverlayScale { get; set; } = 1.0;

    /// <summary>
    /// Overlays appear in screen recordings and screenshots (OBS display capture). Off by default: then
    /// they are shown on the monitor only.
    /// </summary>
    public bool OverlaysInRecordings { get; set; }

    public bool BossOverlayEnabled { get; set; } = true;
    public int BossOverlayCount { get; set; } = 5;
    public int BossOverlayX { get; set; } = 420;
    public int BossOverlayY { get; set; } = 200;
    public double BossOverlayScale { get; set; } = 1;

    /// <summary>Compact leveling itinerary HUD; follows the selected character and active route.</summary>
    public bool LevelingOverlayEnabled { get; set; } = true;

    public int LevelingOverlayX { get; set; } = 840;
    public int LevelingOverlayY { get; set; } = 200;
    public double LevelingOverlayScale { get; set; } = 1;

    /// <summary>Event countdown HUD; alert definitions and delivery preferences live in alerts.json.</summary>
    public bool AlertsOverlayEnabled { get; set; } = true;

    // User request 2026-10-18: initial placement below the native currency strip; saved positions survive.
    public int AlertsOverlayX { get; set; } = 104;

    public int AlertsOverlayY { get; set; } = 36;
    public double AlertsOverlayScale { get; set; } = 1;
    public int AlertsOverlayWidth { get; set; } = 340;

    /// <summary>User request 2026-10-12: compact banners can be positioned and resized independently.</summary>
    public int AlertNotificationsX { get; set; } = 420;

    public int AlertNotificationsY { get; set; } = 520;
    public int AlertNotificationsWidth { get; set; } = 340;
    public double AlertNotificationsScale { get; set; } = 1;

    /// <summary>User request 2026-10-12: separate event/boss timeline with optional minimap visibility.</summary>
    public bool EventTimelineOverlayEnabled { get; set; }

    public int EventTimelineOverlayX { get; set; } = 40;
    public int EventTimelineOverlayY { get; set; } = 540;
    public double EventTimelineOverlayScale { get; set; } = 1;
    public int EventTimelineOverlayWidth { get; set; } = 720;
}
