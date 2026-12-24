using System.Drawing;
using Soulcrest.App.Overlay;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Services;

public sealed class AppSettings
{
    public string NameLanguage { get; set; } = "en";
    public string UiLanguage { get; set; } = "";
    /// <summary>User request 2026-11-11: app appearance is independent of all in-game overlay themes.</summary>
    public string AppTheme { get; set; } = AppThemeDefinition.DefaultId;
    public bool AutoOcrLanguage { get; set; } = true;
    public string OcrLanguage { get; set; } = "en-US";
    public string? DetectedGameLanguage { get; set; }
    public string OverlayLanguage { get; set; } = "auto";
    public string OverlayShowMode { get; set; } = "foreground";
    /// <summary>User request 2026-10-20: the approved stylized Aion2 theme is the shared default.</summary>
    public string OverlayTheme { get; set; } = OverlayThemeDefinition.DefaultId;
    [System.Text.Json.Serialization.JsonIgnore]
    public string EffectiveOcrLanguage => AutoOcrLanguage ? "auto" : OcrLanguage;

    /// <summary>Loot names follow the game unless the overlay has an explicit language.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string LootNameLanguage => OverlayLanguage is "de" or "en" ? OverlayLanguage
        : !AutoOcrLanguage ? (OcrLanguage == "de-DE" ? "de" : "en")
        : DetectedGameLanguage is "de" or "en" ? DetectedGameLanguage : NameLanguage;

    public bool LootTrackingEnabled { get; set; } = true;

    /// <summary>User request 2026-11-01: public reference prices are optional and independent of passive tracking.</summary>
    public bool OnlineMarketPricesEnabled { get; set; } = true;
    public Dictionary<string, ExchangeMarketProfileSettings> ExchangeMarketProfiles { get; set; } = [];

    /// <summary>Legacy persisted timeout; shared sessions now use the fixed pause/finish policy from 2026-11-09.</summary>
    public int LootTrackerIdleTimeoutMinutes { get; set; } = LootTrackerPresentation.DefaultIdleTimeoutMinutes;
    public AbyssCombatGrouping AbyssCombatGrouping { get; set; } = AbyssCombatGrouping.Class;
    public AbyssCombatSort AbyssCombatSort { get; set; } = AbyssCombatSort.KillsDescending;
    public LootResourceSort LifeskillResourceSort { get; set; } = LootResourceSort.SuccessesDescending;
    public LootQuantitySort PveLootSort { get; set; } = LootQuantitySort.QuantityDescending;
    public LootQuantitySort PveMobSort { get; set; } = LootQuantitySort.QuantityDescending;
    public LootTimelineValueMode LootTimelineValueMode { get; set; } = LootTimelineValueMode.Cumulative;
    public LootTrackerReplayKillIconMode LootReplayKillIconMode { get; set; } = LootTrackerReplayKillIconMode.Rank;
    public LootTrackerViewMode LootTrackerViewMode { get; set; } = LootTrackerViewMode.Mixed;
    public Dictionary<LootTrackerViewMode, string[]> LootTimelineLayersByView { get; set; } = [];
    /// <summary>Legacy activity-filter preferences retained for settings compatibility; the item cleanup policy is independent.</summary>
    public bool LootTrackerHideSmallSessions { get; set; } = true;
    public int LootTrackerSmallSessionMaxActivities { get; set; } = LootTrackerSessionSize.DefaultMaxActivities;
    /// <summary>User request 2026-11-09: delete finished non-Abyss sessions below this known item quantity; zero disables cleanup.</summary>
    public long LootTrackerSmallSessionItemThreshold { get; set; } = LootTrackerSessionSize.DefaultItemThreshold;

    /// <summary>User request 2026-10-25: explicitly opt into gathering sessions and their position recorder.</summary>
    public bool LifeskillTrackingEnabled { get; set; }

    /// <summary>User request 2026-10-26: record own open-world gains automatically.</summary>
    public bool MonsterLootTrackingEnabled { get; set; } = true;
    /// <summary>User request 2026-10-26: an Abyss visit records its complete duration.</summary>
    public bool AbyssTrackingEnabled { get; set; } = true;
    public AbyssPointRatePeriod AbyssPointRatePeriod { get; set; } = AbyssPointRatePeriod.Hour;
    public int MonsterLootAutoSessionRevision { get; set; }
    public bool LootDropAlertsEnabled { get; set; } = true;
    public bool LootDropSoundEnabled { get; set; } = true;
    public bool LootDropAnimationsEnabled { get; set; } = true;
    public double LootDropSoundVolume { get; set; } = .6;
    public Dictionary<LootItemRarity, DropRarityAlertSettings> LootDropRarityAlerts { get; set; } = [];
    public bool LootOverlayEnabled { get; set; }
    public int LootOverlayX { get; set; } = 48;
    public int LootOverlayY { get; set; } = 300;
    public double LootOverlayScale { get; set; } = 1;
    public double LootOverlayBackgroundOpacity { get; set; } = 1;
    public bool LootOverlayShowOnSessionStart { get; set; }
    public bool LootOverlayOnlyDuringSession { get; set; }
    public bool AbyssRankOverlayEnabled { get; set; }
    public bool AbyssRankReducedMotion { get; set; }
    public bool AbyssRankSoundEnabled { get; set; } = true;
    public double AbyssRankSoundVolume { get; set; } = .6;
    public bool AbyssKillFeedEnabled { get; set; } = true;
    public bool AbyssKillFeedShowKills { get; set; } = true;
    public bool AbyssKillFeedShowDeaths { get; set; }
    public bool AbyssKillFeedShowAssists { get; set; } = true;
    public int AbyssRankOverlayX { get; set; } = 48;
    public int AbyssRankOverlayY { get; set; } = 220;
    public double AbyssRankOverlayScale { get; set; } = 1;

    /// <summary>Look for a new version on GitHub after every start (UpdateService).</summary>
    public bool CheckUpdatesOnStart { get; set; } = true;

    public Dictionary<string, OverlayHotkey?> OverlayHotkeys { get; set; } = Services.OverlayHotkeys.Defaults();
    public Dictionary<string, OverlayVisibilityRules> OverlayVisibility { get; set; } = new(StringComparer.Ordinal);
    public bool MapOverlayEnabled { get; set; } = true;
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
    public int? GenusInsightOverlayX { get; set; }
    public int? GenusInsightOverlayY { get; set; }
    public double GenusInsightOverlayScale { get; set; } = 1;
    public bool MerchantOverlayEnabled { get; set; } = true;
    public bool DaevanionOverlayEnabled { get; set; } = true;
    /// <summary>User request 2026-10-22: remember node visibility independently of the master switch.</summary>
    public bool DaevanionNodeContentVisible { get; set; } = true;
    /// <summary>User request 2026-10-22: persistent independent stat highlights, replaced as a whole.</summary>
    public List<string> DaevanionHighlightedStatIds { get; set; } = [];
    public int OverlayX { get; set; } = 40;
    public int OverlayY { get; set; } = 200;
    public string LastMap { get; set; } = "altgard";
    /// <summary>Last interactive center in native map pixels and Leaflet zoom, independently per map.</summary>
    public Dictionary<string, MapViewport> MapViewports { get; set; } = new(StringComparer.Ordinal);

    /// <summary>User request 2026-10-11: null follows the detected game map; a map id pins the exploration overview.</summary>
    public string? ExplorationPinnedMap { get; set; }
    public int? MainX { get; set; }
    public int? MainY { get; set; }
    public int? MainWidth { get; set; }
    public int? MainHeight { get; set; }
    public bool MainWindowMaximized { get; set; }

    /// <summary>Position and size of the Soulcrest window (restored on the next start).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Rectangle? MainWindowBounds
    {
        get => MainX is { } x && MainY is { } y && MainWidth is { } w && MainHeight is { } h && w > 0 && h > 0 ? new Rectangle(x, y, w, h) : null;
        set
        {
            MainX = value?.X;
            MainY = value?.Y;
            MainWidth = value?.Width;
            MainHeight = value?.Height;
        }
    }
    public int? PetWindowX { get; set; }
    public int? PetWindowY { get; set; }
    public int? PetWindowWidth { get; set; }
    public int? PetWindowHeight { get; set; }

    public int? MapRegionX { get; set; }
    public int? MapRegionY { get; set; }
    public int? MapRegionWidth { get; set; }
    public int? MapRegionHeight { get; set; }

    /// <summary>Where the player marker sits in the marked map area (fractions; the in-game map keeps it there).</summary>
    public double PlayerAnchorX { get; set; } = 0.5;
    public double PlayerAnchorY { get; set; } = 0.5;

    /// <summary>Follow the tracked player by default (user request 2026-10-11); explicit saved choices stay.</summary>
    public bool FollowPlayer { get; set; } = true;

    /// <summary>
    /// Usual zoom of the small map (screen pixels per map unit). Remembered so that a world map that is
    /// already open when tracking starts is not taken for the small map.
    /// </summary>
    public double? MiniMapZoom { get; set; }

    /// <summary>Tracking is enabled by default (user request 2026-10-11); resume after minimap setup and remember explicit choices.</summary>
    public bool MapTrackingActive { get; set; } = true;

    /// <summary>Lines to the marked targets over the in-game map (RouteOverlayForm).</summary>
    public bool ShowRoutesInGame { get; set; } = true;

    /// <summary>Pet symbols with level and souls on the in-game map (RouteOverlayForm).</summary>
    public bool ShowPetsInGame { get; set; } = true;

    /// <summary>Resources and hidden cubes shown in the map legend also on the in-game map (RouteOverlayForm).</summary>
    public bool ShowResourcesInGame { get; set; } = true;

    /// <summary>
    /// Maps (ids) whose guards get a red danger circle on the in-game map: the guards at the Kibelisks
    /// (&lt;Dawn Legion&gt; Guard, &lt;Vigilante Group&gt; Guard) kill players of the other faction with one hit
    /// (user request 2026-10-07). Off by default; chosen per map (Altgard, Verteron).
    /// </summary>
    public string[] GuardZoneMaps { get; set; } = [];

    /// <summary>Radius of a guard's danger circle in game metres (user decision 2026-10-07: 40 m, adjustable).</summary>
    public int GuardRadiusMeters { get; set; } = 40;

    /// <summary>The player's faction (<see cref="Factions"/>), chosen in the setup; sets <see cref="GuardZoneMaps"/>.</summary>
    public string? Faction { get; set; }

    /// <summary>Size of the pet overlay (1 = 360 px wide); dragged at a corner while Alt is held.</summary>
    public double OverlayScale { get; set; } = 1.0;

    /// <summary>
    /// Legend selection of the interactive map per map id: shown categories as "Group/Name" (names stay
    /// when the data package is rebuilt, indices do not). Replaced as a whole on every change, so the
    /// in-game overlay can read it from another thread.
    /// </summary>
    public Dictionary<string, string[]> MapCategories { get; set; } = [];

    /// <summary>
    /// Resource kinds hidden in the legend per map id, as "Group/Category/Kind" (Gem: Ruby hidden while
    /// Sapphire and Diamond stay). Replaced as a whole on every change, like <see cref="MapCategories"/>.
    /// </summary>
    public Dictionary<string, string[]> MapHiddenKinds { get; set; } = [];

    /// <summary>Independent per-map legend selection for the in-game minimap; missing entries retain legacy choices.</summary>
    public Dictionary<string, MapLayerSelection> MapMinimapLayers { get; set; } = [];

    /// <summary>Independent per-map legend selection for the in-game world map; an empty selection hides all base symbols.</summary>
    public Dictionary<string, MapLayerSelection> MapWorldmapLayers { get; set; } = [];
    public ResourceMapSelection ResourceMapDefaultSelection { get; set; } = ResourceMapSelection.Default;
    public bool ResourceMapDontShowAgain { get; set; }
    public int[] TargetedResourceMapItems { get; set; } = [];

    /// <summary>Player tracking rests in instances without a world map and comes back by itself (saves power).</summary>
    public bool PauseTrackingInInstances { get; set; } = true;

    /// <summary>
    /// Overlays appear in screen recordings and screenshots (OBS display capture). Off by default: then
    /// they are shown on the monitor only.
    /// </summary>
    public bool OverlaysInRecordings { get; set; }

    /// <summary>Progression mode: always lead to the nearest pet below <see cref="ProgressionGoal"/> souls.</summary>
    public bool ProgressionEnabled { get; set; }
    public bool BossRushEnabled { get; set; }
    /// <summary>Include older spawned map targets beyond their first minute (user request 2026-10-26).</summary>
    public bool BossRushShowOlderSpawns { get; set; }
    /// <summary>Limit boss navigation to bosses with qualifying unique gear (user request 2026-11-09).</summary>
    public bool BossRushOnlyUniqueGearBosses { get; set; }
    /// <summary>Limit boss navigation to bosses with a configured alert (user request 2026-11-09).</summary>
    public bool BossRushOnlyAlertBosses { get; set; }
    /// <summary>Additional faded map spawns after the next boss, independent of the spawn panel (user request 2026-10-25).</summary>
    public int BossNavigationPreviewCount { get; set; } = 1;
    public bool BossOverlayEnabled { get; set; } = true;
    public int BossOverlayCount { get; set; } = 5;
    public int BossOverlayX { get; set; } = 420;
    public int BossOverlayY { get; set; } = 200;
    public double BossOverlayScale { get; set; } = 1;
    public bool BossOverlayLocked { get; set; } = true;

    /// <summary>Compact leveling itinerary HUD; follows the selected character and active route.</summary>
    public bool LevelingOverlayEnabled { get; set; } = true;
    public int LevelingOverlayX { get; set; } = 840;
    public int LevelingOverlayY { get; set; } = 200;
    public double LevelingOverlayScale { get; set; } = 1;
    public bool LevelingOverlayLocked { get; set; } = true;
    /// <summary>Event countdown HUD; alert definitions and delivery preferences live in alerts.json.</summary>
    public bool AlertsOverlayEnabled { get; set; } = true;
    // User request 2026-10-18: initial placement below the native currency strip; saved positions survive.
    public int AlertsOverlayX { get; set; } = 104;
    public int AlertsOverlayY { get; set; } = 36;
    public double AlertsOverlayScale { get; set; } = 1;
    public int AlertsOverlayWidth { get; set; } = 340;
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
    private int? _targetArrivalRadius, _legacyArrivalRadius;

    /// <summary>Radius for advancing navigation stops; never changes game exploration progress.</summary>
    public int TargetArrivalRadius
    {
        get => _targetArrivalRadius ?? _legacyArrivalRadius ?? 15;
        set => _targetArrivalRadius = value;
    }

    /// <summary>Read old preferences once; new saves contain only TargetArrivalRadius.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("ExplorationCompletionRadius")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LegacyArrivalRadius
    {
        get => null;
        set => _legacyArrivalRadius = value;
    }

    /// <summary>
    /// One-time adjustments of saved settings (1: arrival radius default 40 → 15, 2026-10-05;
    /// 2: existing installations count the first-start tutorial as seen, 2026-10-07;
    /// 3: the single progression mode becomes a selection of kinds, 2026-10-10;
    /// 4: notification banners inherit their former shared HUD position and scale, 2026-10-12).
    /// </summary>
    public int SettingsRevision { get; set; }

    /// <summary>The first-start tutorial (minimap) was closed.</summary>
    public bool TutorialDone { get; set; }
    /// <summary>Before revision 3 the only progression choice; read once to fill <see cref="ProgressionKinds"/>.</summary>
    public string ProgressionMode { get; set; } = "pets";

    /// <summary>
    /// What the progression mode leads to, any combination of "pets", "dungeon" and "stronghold" (user request
    /// 2026-10-10: several at once). The nearest open target of the chosen kinds is next.
    /// </summary>
    public string[] ProgressionKinds { get; set; } = ["pets"];

    /// <summary>User request 2026-10-24: only these genera are eligible for automatic pet progression targets.</summary>
    public string[] ProgressionPetGenera { get; set; } = ["cogni", "natura", "varian", "fera"];

    /// <summary>Catalog labels use title case; special and unknown genera are never automatic progression targets.</summary>
    public bool ProgressionIncludesGenus(string genus) => genus?.ToLowerInvariant() is "cogni" or "natura" or "varian" or "fera"
        && (ProgressionPetGenera is null || ProgressionPetGenera.Contains(genus, StringComparer.OrdinalIgnoreCase));

    /// <summary>Pets: true = the pet missing the fewest souls to finish its level, false = up to <see cref="ProgressionGoal"/>.</summary>
    public bool ProgressionPetsClosest { get; set; }

    /// <summary>Prefer the most source-monster spawns on this map, then its densest 200-metre pet-symbol area (user request 2026-10-20).</summary>
    public bool ProgressionPetsHighestDensity { get; set; }

    public bool ProgressionIncludes(string kind) => ProgressionKinds.Contains(kind, StringComparer.Ordinal);

    /// <summary>Total souls a pet should reach: 5 (unlocked), 30 (level 2) or 105 (max).</summary>
    public int ProgressionGoal { get; set; } = 5;

    /// <summary>Pets of these levels are hidden on the map and in the in-game map overlay (3 = finished).</summary>
    public bool HideLevel1 { get; set; }
    public bool HideLevel2 { get; set; }
    public bool HideLevel3 { get; set; }

    /// <summary>Show only pets found on no other map than the one shown (map and in-game map overlay).</summary>
    public bool ExclusivePetsOnly { get; set; }

    public bool HidesLevel(int level) => level switch
    {
        1 => HideLevel1,
        2 => HideLevel2,
        >= 3 => HideLevel3,
        _ => false,
    };

    /// <summary>Screen area of the in-game map for player tracking (docs/MAP_TRACKING.md).</summary>
    public Rectangle? MapRegion
    {
        get => MapRegionX is { } x && MapRegionY is { } y && MapRegionWidth is { } w && MapRegionHeight is { } h && w > 0 && h > 0
            ? new Rectangle(x, y, w, h) : null;
        set
        {
            MapRegionX = value?.X;
            MapRegionY = value?.Y;
            MapRegionWidth = value?.Width;
            MapRegionHeight = value?.Height;
        }
    }

    /// <summary>Screen area of the game window for reading the in-game pet window (null = primary screen).</summary>
    public Rectangle? PetWindowRegion
    {
        get => PetWindowX is { } x && PetWindowY is { } y && PetWindowWidth is { } w && PetWindowHeight is { } h && w > 0 && h > 0
            ? new Rectangle(x, y, w, h) : null;
        set
        {
            PetWindowX = value?.X;
            PetWindowY = value?.Y;
            PetWindowWidth = value?.Width;
            PetWindowHeight = value?.Height;
        }
    }


}

public sealed class SettingsService
{
    private readonly object _gate = new();
    private long _networkTrackingRevision;
    private string? _appThemeSaveError;
    /// <summary>Anonymous failure type from the last failed app-theme save; no paths or exception messages.</summary>
    public string? AppThemeSaveError { get { lock (_gate) return _appThemeSaveError; } }
    /// <summary>In-memory switch revision; rapid round trips must still revoke old visual work.</summary>
    public long NetworkTrackingRevision => Interlocked.Read(ref _networkTrackingRevision);
    public SettingsService()
    {
        var existed = File.Exists(AppPaths.SettingsFile);
        Current = JsonFile.Load<AppSettings>(AppPaths.SettingsFile);
        Current.AppTheme = AppThemeDefinition.NormalizeId(Current.AppTheme);
        if (Current.UiLanguage is not ("de" or "en")) Current.UiLanguage = Current.NameLanguage == "de" ? "de" : "en";
        if (Current.OverlayLanguage is not ("auto" or "de" or "en")) Current.OverlayLanguage = "auto";
        if (Current.OverlayShowMode is not ("foreground" or "always")) Current.OverlayShowMode = "foreground";
        Current.OverlayTheme = OverlayThemeDefinition.NormalizeId(Current.OverlayTheme);
        Current.LootTrackerIdleTimeoutMinutes = LootTrackerPresentation.NormalizeIdleTimeoutMinutes(Current.LootTrackerIdleTimeoutMinutes);
        NormalizeSessionPresentation(Current);
        NormalizeExchangeMarketProfiles(Current);
        // User request 2026-11-10: normal startup always enables anonymous market prices; no startup write is needed.
        Current.OnlineMarketPricesEnabled = true;
        if (Current.MonsterLootAutoSessionRevision < 1)
        {
            // The former false default was serialized in existing files. Subsequent opt-outs
            // save this revision with the preference, so a later launch never enables them again.
            Current.MonsterLootTrackingEnabled = true;
            Current.MonsterLootAutoSessionRevision = 1;
        }
        Current.LootDropSoundVolume = NormalizeLootDropSoundVolume(Current.LootDropSoundVolume);
        Current.AbyssRankSoundVolume = NormalizeAbyssRankSoundVolume(Current.AbyssRankSoundVolume);
        Current.LootDropRarityAlerts = DropRarityAlertSettings.Normalize(Current.LootDropRarityAlerts);
        NormalizeDaevanionHighlights(Current);
        if (Current.DetectedGameLanguage is not ("de" or "en")) Current.DetectedGameLanguage = null;
        if (Current.OcrLanguage is not ("de-DE" or "en-US"))
        {
            Current.OcrLanguage = "en-US";
            Current.AutoOcrLanguage = true;
        }
        if (Current.SettingsRevision < 1)
        {
            // The old default was saved with every settings file; a radius the user picked stays.
            if (Current.TargetArrivalRadius == 40)
                Current.TargetArrivalRadius = 15;
            Current.SettingsRevision = 1;
        }
        if (Current.SettingsRevision < 2)
        {
            // The tutorial is for fresh installations; whoever used Soulcrest before has set it up already.
            Current.TutorialDone |= existed;
            Current.SettingsRevision = 2;
        }
        if (Current.SettingsRevision < 3)
        {
            (Current.ProgressionKinds, Current.ProgressionPetsClosest) = ProgressionFromMode(Current.ProgressionMode);
            Current.SettingsRevision = 3;
        }
        Current.ProgressionKinds = (Current.ProgressionKinds ?? []).Where(k => k is "pets" or "dungeon" or "stronghold")
            .Distinct(StringComparer.Ordinal).ToArray();
        NormalizeProgressionPetGenera(Current);
        Current.MapMinimapLayers = MapLayerVisibility.Normalize(Current.MapMinimapLayers);
        Current.MapWorldmapLayers = MapLayerVisibility.Normalize(Current.MapWorldmapLayers);
        Current.ResourceMapDefaultSelection = Current.ResourceMapDefaultSelection is { Any: true } selection ? selection : ResourceMapSelection.Default;
        Current.TargetedResourceMapItems = (Current.TargetedResourceMapItems ?? []).Where(id => id > 0).Distinct().Take(2048).ToArray();
        Current.MapViewports = MapViewport.Normalize(Current.MapViewports);
        OverlayHotkeys.Normalize(Current);
        Current.OverlayScale = double.IsFinite(Current.OverlayScale) ? Math.Clamp(Current.OverlayScale, .6, 2.5) : 1;
        Current.AchievementOverlayScale = double.IsFinite(Current.AchievementOverlayScale) ? Math.Clamp(Current.AchievementOverlayScale, .6, 2.5) : 1;
        Current.CraftingProgressOverlayScale = double.IsFinite(Current.CraftingProgressOverlayScale) ? Math.Clamp(Current.CraftingProgressOverlayScale, .8, 2.5) : 1;
        Current.CraftingProgressOverlayDisplaySeconds = NormalizeAchievementOverlayDisplaySeconds(Current.CraftingProgressOverlayDisplaySeconds);
        Current.GenusInsightOverlayScale = double.IsFinite(Current.GenusInsightOverlayScale) ? Math.Clamp(Current.GenusInsightOverlayScale, .6, 2) : 1;
        Current.AchievementOverlayDisplaySeconds = NormalizeAchievementOverlayDisplaySeconds(Current.AchievementOverlayDisplaySeconds);
        Current.LootOverlayScale = LootOverlayRenderer.NormalizedScale(Current.LootOverlayScale);
        Current.AbyssRankOverlayScale = AbyssRankOverlayRenderer.NormalizedScale(Current.AbyssRankOverlayScale);
        Current.AbyssPointRatePeriod = NormalizeAbyssPointRatePeriod(Current.AbyssPointRatePeriod);
        Current.LootOverlayBackgroundOpacity = NormalizeLootBackgroundOpacity(Current.LootOverlayBackgroundOpacity);
        Current.BossNavigationPreviewCount = Math.Clamp(Current.BossNavigationPreviewCount, 0, 23);
        Current.BossOverlayCount = Math.Clamp(Current.BossOverlayCount, 1, 12);
        Current.BossOverlayScale = double.IsFinite(Current.BossOverlayScale) ? Math.Clamp(Current.BossOverlayScale, .6, 2) : 1;
        Current.LevelingOverlayScale = double.IsFinite(Current.LevelingOverlayScale) ? Math.Clamp(Current.LevelingOverlayScale, .7, 1.6) : 1;
        Current.BossAlertLeadSeconds = Math.Clamp(Current.BossAlertLeadSeconds, 0, 3600);
        if (Current.BossAlertLeadSecondsList is not null)
            Current.BossAlertLeadSecondsList = Soulcrest.Core.Alerts.AdvanceWarnings.Resolve(Current.BossAlertLeadSecondsList, 0, 3600);
        Current.BossAlertDurationSeconds = Math.Clamp(Current.BossAlertDurationSeconds, 3, 60);
        Current.BossAlertIds ??= [];
        Current.AlertsOverlayScale = double.IsFinite(Current.AlertsOverlayScale) ? Math.Clamp(Current.AlertsOverlayScale, .6, 2) : 1;
        Current.EventTimelineOverlayScale = double.IsFinite(Current.EventTimelineOverlayScale) ? Math.Clamp(Current.EventTimelineOverlayScale, .6, 2) : 1;
        Current.AlertsOverlayWidth = Math.Clamp(Current.AlertsOverlayWidth, 240, 1000);
        TimerOverlayPresentation.NormalizeSettings(Current);
        // The context choices replace the former Show/time-window UI. Keep the JSON field readable,
        // but never leave a hidden legacy lead filtering the selected timers after this upgrade.
        Current.TimerOverlayLeadMinutes = 0;
        Current.EventTimelineOverlayWidth = Math.Clamp(Current.EventTimelineOverlayWidth, 360, 1600);
        if (Current.SettingsRevision < 4)
        {
            // Banners previously used the HUD coordinates; retain that placement on upgrade.
            if (existed)
            {
                Current.AlertNotificationsX = Current.AlertsOverlayX;
                Current.AlertNotificationsY = Current.AlertsOverlayY;
                Current.AlertNotificationsScale = Current.AlertsOverlayScale;
                Current.AlertNotificationsWidth = Current.AlertsOverlayWidth;
            }
            Current.SettingsRevision = 4;
        }
        Current.AlertNotificationsWidth = Math.Clamp(Current.AlertNotificationsWidth, 240, 1000);
        Current.AlertNotificationsScale = double.IsFinite(Current.AlertNotificationsScale) ? Math.Clamp(Current.AlertNotificationsScale, .6, 2) : 1;
        if (Current.EventTimelineHours is not (12 or 24 or 48)) Current.EventTimelineHours = 12;
        Current.BossReminderOverrides = (Current.BossReminderOverrides ?? [])
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Value is not null)
            .ToDictionary(pair => pair.Key, pair => pair.Value with { LeadSeconds = Math.Clamp(pair.Value.LeadSeconds, 0, 3600),
                LeadSecondsList = pair.Value.LeadSecondsList is null ? null : pair.Value.WarningSeconds }, StringComparer.Ordinal);
        OverlayVisibilityPolicy.Normalize(Current);
        if (Current.SettingsRevision < 5) Current.SettingsRevision = 5;
        UiText.Language = Current.UiLanguage;
    }

    public AppSettings Current { get; }

    public event Action? Changed;

    /// <summary>The former single mode as kinds: "exploration" meant sealed dungeons and strongholds.</summary>
    internal static (string[] Kinds, bool PetsClosest) ProgressionFromMode(string? mode) => mode switch
    {
        "closest" => (["pets"], true),
        "dungeon" => (["dungeon"], false),
        "stronghold" => (["stronghold"], false),
        "exploration" => (["dungeon", "stronghold"], false),
        _ => (["pets"], false),
    };

    /// <summary>Only confident OCR hints replace the last known game language; unchanged frames do not write settings.</summary>
    public void RememberGameLanguage(string? language)
    {
        if (language is not ("de" or "en")) return;
        lock (_gate)
        {
            if (Current.DetectedGameLanguage == language) return;
            Current.DetectedGameLanguage = language;
            Current.MapViewports = MapViewport.Normalize(Current.MapViewports);
            JsonFile.Save(AppPaths.SettingsFile, Current);
        }
        Changed?.Invoke();
    }

    private static void NormalizeDaevanionHighlights(AppSettings settings)
    {
        var selected = new HashSet<string>(settings.DaevanionHighlightedStatIds ?? [], StringComparer.Ordinal);
        settings.DaevanionHighlightedStatIds = DaevanionCatalog.Default.Stats.Concat(MarchutanBoard.Stats).DistinctBy(stat => stat.Id).Where(stat => selected.Contains(stat.Id))
            .Select(stat => stat.Id).ToList();
    }

    private static void NormalizeProgressionPetGenera(AppSettings settings)
    {
        string[] canonical = ["cogni", "natura", "varian", "fera"];
        if (settings.ProgressionPetGenera is null)
        {
            settings.ProgressionPetGenera = canonical;
            return;
        }
        var selected = new HashSet<string>(settings.ProgressionPetGenera, StringComparer.OrdinalIgnoreCase);
        settings.ProgressionPetGenera = canonical.Where(selected.Contains).ToArray();
    }

    /// <summary>Publish a main-window theme only after its atomic save succeeds.</summary>
    public void SetAppTheme(string? theme)
    {
        lock (_gate)
        {
            var previous = Current.AppTheme;
            var normalized = AppThemeDefinition.NormalizeId(theme);
            if (previous == normalized) return;
            Current.AppTheme = normalized;
            try
            {
                JsonFile.Save(AppPaths.SettingsFile, Current);
                _appThemeSaveError = null;
            }
            catch (Exception error)
            {
                Current.AppTheme = previous;
                _appThemeSaveError = error.GetType().Name;
                throw;
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Commits the shared overlay theme before publishing it; a failed save keeps the previous theme.</summary>
    public void SetOverlayTheme(string? theme)
    {
        lock (_gate)
        {
            var previous = Current.OverlayTheme;
            var normalized = OverlayThemeDefinition.NormalizeId(theme);
            if (previous == normalized) return;
            Current.OverlayTheme = normalized;
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.OverlayTheme = previous; throw; }
        }
        Changed?.Invoke();
    }

    /// <summary>Only this preference changes, with rollback before releasing the settings lock on write failure.</summary>
    public void SetLootTrackerIdleTimeoutMinutes(int minutes)
    {
        lock (_gate)
        {
            var previous = Current.LootTrackerIdleTimeoutMinutes;
            var normalized = LootTrackerPresentation.NormalizeIdleTimeoutMinutes(minutes);
            if (previous == normalized) return;
            Current.LootTrackerIdleTimeoutMinutes = normalized;
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.LootTrackerIdleTimeoutMinutes = previous; throw; }
        }
        Changed?.Invoke();
    }

    public static int NormalizeAchievementOverlayDisplaySeconds(int seconds) => Math.Clamp(seconds, 5, 300);

    /// <summary>Only the achievement display duration changes; a failed save retains the previous value.</summary>
    public void SetAchievementOverlayDisplaySeconds(int seconds)
    {
        lock (_gate)
        {
            var previous = Current.AchievementOverlayDisplaySeconds;
            var normalized = NormalizeAchievementOverlayDisplaySeconds(seconds);
            if (previous == normalized) return;
            Current.AchievementOverlayDisplaySeconds = normalized;
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.AchievementOverlayDisplaySeconds = previous; throw; }
        }
        Changed?.Invoke();
    }

    public void SetLifeskillTrackingEnabled(bool enabled)
    {
        lock (_gate)
        {
            var previous = Current.LifeskillTrackingEnabled;
            if (previous == enabled) return;
            Current.LifeskillTrackingEnabled = enabled;
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.LifeskillTrackingEnabled = previous; throw; }
        }
        Changed?.Invoke();
    }

    public void SetMonsterLootTrackingEnabled(bool enabled)
    {
        lock (_gate)
        {
            var previous = Current.MonsterLootTrackingEnabled;
            if (previous == enabled) return;
            Current.MonsterLootTrackingEnabled = enabled;
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.MonsterLootTrackingEnabled = previous; throw; }
        }
        Changed?.Invoke();
    }

    public void SetLootOverlayEnabled(bool enabled)
    {
        lock (_gate)
        {
            var previous = Current.LootOverlayEnabled;
            if (previous == enabled) return;
            Current.LootOverlayEnabled = enabled;
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.LootOverlayEnabled = previous; throw; }
        }
        Changed?.Invoke();
    }

    public void SetLootDropAlertsEnabled(bool enabled) => SetDropOption(
        () => Current.LootDropAlertsEnabled, value => Current.LootDropAlertsEnabled = value, enabled);
    public void SetAbyssCombatGrouping(AbyssCombatGrouping grouping) => SetDropOption(
        () => Current.AbyssCombatGrouping, value => Current.AbyssCombatGrouping = value,
        DefinedOr(grouping, AbyssCombatGrouping.Class));
    public void SetAbyssCombatSort(AbyssCombatSort sort) => SetDropOption(
        () => Current.AbyssCombatSort, value => Current.AbyssCombatSort = value,
        DefinedOr(sort, AbyssCombatSort.KillsDescending));
    public void SetLifeskillResourceSort(LootResourceSort sort) => SetDropOption(
        () => Current.LifeskillResourceSort, value => Current.LifeskillResourceSort = value,
        DefinedOr(sort, LootResourceSort.SuccessesDescending));
    public void SetPveLootSort(LootQuantitySort sort) => SetDropOption(
        () => Current.PveLootSort, value => Current.PveLootSort = value,
        DefinedOr(sort, LootQuantitySort.QuantityDescending));
    public void SetPveMobSort(LootQuantitySort sort) => SetDropOption(
        () => Current.PveMobSort, value => Current.PveMobSort = value,
        DefinedOr(sort, LootQuantitySort.QuantityDescending));
    public void SetLootTrackerViewMode(LootTrackerViewMode mode) => SetDropOption(
        () => Current.LootTrackerViewMode, value => Current.LootTrackerViewMode = value,
        DefinedOr(mode, LootTrackerViewMode.Mixed));
    public string[] GetLootTimelineLayers(LootTrackerViewMode view)
    {
        lock (_gate)
            return LootTrackerTimelineLayers.Normalize(Current.LootTimelineLayersByView.GetValueOrDefault(
                DefinedOr(view, LootTrackerViewMode.Mixed)));
    }

    public void SetLootTimelineLayers(LootTrackerViewMode view, IEnumerable<string> layers)
    {
        view = DefinedOr(view, LootTrackerViewMode.Mixed);
        var selected = LootTrackerTimelineLayers.Normalize(layers);
        lock (_gate)
        {
            if (GetLootTimelineLayers(view).SequenceEqual(selected, StringComparer.Ordinal)) return;
            var previous = Current.LootTimelineLayersByView;
            Current.LootTimelineLayersByView = new(previous) { [view] = selected };
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.LootTimelineLayersByView = previous; throw; }
        }
        Changed?.Invoke();
    }

    public void SetLootTrackerHideSmallSessions(bool enabled) => SetDropOption(
        () => Current.LootTrackerHideSmallSessions, value => Current.LootTrackerHideSmallSessions = value, enabled);
    public void SetLootTrackerSmallSessionMaxActivities(int activities) => SetDropOption(
        () => Current.LootTrackerSmallSessionMaxActivities, value => Current.LootTrackerSmallSessionMaxActivities = value,
        LootTrackerSessionSize.NormalizeMaxActivities(activities));

    public void SetLootTimelineValueMode(LootTimelineValueMode mode) => SetDropOption(
        () => Current.LootTimelineValueMode, value => Current.LootTimelineValueMode = value,
        DefinedOr(mode, LootTimelineValueMode.Cumulative));

    public void SetLootTrackerSmallSessionItemThreshold(long threshold) => SetDropOption(
        () => Current.LootTrackerSmallSessionItemThreshold, value => Current.LootTrackerSmallSessionItemThreshold = value,
        LootTrackerSessionSize.NormalizeItemThreshold(threshold));

    /// <summary>Cleanup must not observe a candidate value before its settings transaction commits or rolls back.</summary>
    public long GetLootTrackerSmallSessionItemThreshold()
    {
        lock (_gate) return LootTrackerSessionSize.NormalizeItemThreshold(Current.LootTrackerSmallSessionItemThreshold);
    }

    public void SetLootReplayKillIconMode(LootTrackerReplayKillIconMode mode) => SetDropOption(
        () => Current.LootReplayKillIconMode, value => Current.LootReplayKillIconMode = value,
        DefinedOr(mode, LootTrackerReplayKillIconMode.Rank));

    public void SetAbyssTrackingEnabled(bool enabled) => SetDropOption(
        () => Current.AbyssTrackingEnabled, value => Current.AbyssTrackingEnabled = value, enabled);
    public void SetAbyssPointRatePeriod(AbyssPointRatePeriod period) => SetDropOption(
        () => Current.AbyssPointRatePeriod, value => Current.AbyssPointRatePeriod = value, NormalizeAbyssPointRatePeriod(period));
    public void SetAbyssRankOverlayEnabled(bool enabled) => SetDropOption(
        () => Current.AbyssRankOverlayEnabled, value => Current.AbyssRankOverlayEnabled = value, enabled);
    public void SetAbyssRankReducedMotion(bool enabled) => SetDropOption(
        () => Current.AbyssRankReducedMotion, value => Current.AbyssRankReducedMotion = value, enabled);
    public void SetAbyssRankSoundEnabled(bool enabled) => SetDropOption(
        () => Current.AbyssRankSoundEnabled, value => Current.AbyssRankSoundEnabled = value, enabled);
    public void SetAbyssRankSoundVolume(double volume) => SetDropOption(
        () => Current.AbyssRankSoundVolume, value => Current.AbyssRankSoundVolume = value, NormalizeAbyssRankSoundVolume(volume));
    public void SetAbyssKillFeedEnabled(bool enabled) => SetDropOption(
        () => Current.AbyssKillFeedEnabled, value => Current.AbyssKillFeedEnabled = value, enabled);
    public void SetAbyssKillFeedShowKills(bool enabled) => SetDropOption(
        () => Current.AbyssKillFeedShowKills, value => Current.AbyssKillFeedShowKills = value, enabled);
    public void SetAbyssKillFeedShowDeaths(bool enabled) => SetDropOption(
        () => Current.AbyssKillFeedShowDeaths, value => Current.AbyssKillFeedShowDeaths = value, enabled);
    public void SetAbyssKillFeedShowAssists(bool enabled) => SetDropOption(
        () => Current.AbyssKillFeedShowAssists, value => Current.AbyssKillFeedShowAssists = value, enabled);
    public void SetLootDropSoundEnabled(bool enabled) => SetDropOption(
        () => Current.LootDropSoundEnabled, value => Current.LootDropSoundEnabled = value, enabled);
    public void SetLootDropAnimationsEnabled(bool enabled) => SetDropOption(
        () => Current.LootDropAnimationsEnabled, value => Current.LootDropAnimationsEnabled = value, enabled);
    public void SetLootDropSoundVolume(double volume) => SetDropOption(
        () => Current.LootDropSoundVolume, value => Current.LootDropSoundVolume = value, NormalizeLootDropSoundVolume(volume));

    public DropRarityAlertSettings GetLootDropRarityAlert(LootItemRarity rarity)
    {
        if (!DropRarityAlertSettings.Supports(rarity)) throw new ArgumentOutOfRangeException(nameof(rarity));
        lock (_gate) return DropRarityAlertSettings.Normalize(Current.LootDropRarityAlerts.GetValueOrDefault(rarity));
    }

    public void SetLootDropRarityAlert(LootItemRarity rarity, DropRarityAlertSettings settings)
    {
        if (!DropRarityAlertSettings.Supports(rarity)) throw new ArgumentOutOfRangeException(nameof(rarity));
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = DropRarityAlertSettings.Normalize(settings);
        lock (_gate)
        {
            var previous = Current.LootDropRarityAlerts;
            if (previous.TryGetValue(rarity, out var existing) && existing == normalized) return;
            Current.LootDropRarityAlerts = new(previous) { [rarity] = normalized };
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.LootDropRarityAlerts = previous; throw; }
        }
        Changed?.Invoke();
    }

    public void SetLootOverlayBackgroundOpacity(double opacity) => SetDropOption(
        () => Current.LootOverlayBackgroundOpacity, value => Current.LootOverlayBackgroundOpacity = value, NormalizeLootBackgroundOpacity(opacity));
    public void SetLootOverlayShowOnSessionStart(bool enabled) => SetDropOption(
        () => Current.LootOverlayShowOnSessionStart, value => Current.LootOverlayShowOnSessionStart = value, enabled);

    public void SetLootOverlayOnlyDuringSession(bool enabled) => SetDropOption(
        () => Current.LootOverlayOnlyDuringSession, value => Current.LootOverlayOnlyDuringSession = value, enabled);

    // Called only for a newly persisted session; opening a view or recovering history never calls this.
    public bool TryShowLootOverlayForSessionStart()
    {
        lock (_gate)
        {
            if (!Current.LootOverlayShowOnSessionStart || Current.LootOverlayEnabled) return false;
            Current.LootOverlayEnabled = true;
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.LootOverlayEnabled = false; throw; }
        }
        Changed?.Invoke();
        return true;
    }

    private static T DefinedOr<T>(T value, T fallback) where T : struct, Enum => Enum.IsDefined(value) ? value : fallback;
    private static void NormalizeSessionPresentation(AppSettings settings)
    {
        settings.AbyssCombatGrouping = DefinedOr(settings.AbyssCombatGrouping, AbyssCombatGrouping.Class);
        settings.AbyssCombatSort = DefinedOr(settings.AbyssCombatSort, AbyssCombatSort.KillsDescending);
        settings.LifeskillResourceSort = DefinedOr(settings.LifeskillResourceSort, LootResourceSort.SuccessesDescending);
        settings.PveLootSort = DefinedOr(settings.PveLootSort, LootQuantitySort.QuantityDescending);
        settings.PveMobSort = DefinedOr(settings.PveMobSort, LootQuantitySort.QuantityDescending);
        settings.LootTimelineValueMode = DefinedOr(settings.LootTimelineValueMode, LootTimelineValueMode.Cumulative);
        settings.LootReplayKillIconMode = DefinedOr(settings.LootReplayKillIconMode, LootTrackerReplayKillIconMode.Rank);
        settings.LootTrackerViewMode = DefinedOr(settings.LootTrackerViewMode, LootTrackerViewMode.Mixed);
        settings.LootTrackerSmallSessionMaxActivities = LootTrackerSessionSize.NormalizeMaxActivities(settings.LootTrackerSmallSessionMaxActivities);
        settings.LootTrackerSmallSessionItemThreshold = LootTrackerSessionSize.NormalizeItemThreshold(settings.LootTrackerSmallSessionItemThreshold);
        settings.LootTimelineLayersByView = (settings.LootTimelineLayersByView ?? [])
            .Where(pair => Enum.IsDefined(pair.Key)).ToDictionary(pair => pair.Key,
                pair => LootTrackerTimelineLayers.Normalize(pair.Value));
    }

    private static double NormalizeLootBackgroundOpacity(double opacity) => double.IsFinite(opacity) ? Math.Clamp(opacity, 0, 1) : 1;
    private static AbyssPointRatePeriod NormalizeAbyssPointRatePeriod(AbyssPointRatePeriod period) =>
        Enum.IsDefined(period) ? period : AbyssPointRatePeriod.Hour;

    private static double NormalizeLootDropSoundVolume(double volume) => double.IsFinite(volume) ? Math.Clamp(volume, 0, 1) : .6;
    private static double NormalizeAbyssRankSoundVolume(double volume) => double.IsFinite(volume) ? Math.Clamp(volume, 0, 1) : .6;
    private void SetDropOption<T>(Func<T> read, Action<T> write, T value)
    {
        lock (_gate)
        {
            var previous = read();
            if (EqualityComparer<T>.Default.Equals(previous, value)) return;
            write(value);
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { write(previous); throw; }
        }
        Changed?.Invoke();
    }

    public ExchangeMarketProfileSettings GetExchangeMarketProfile(string? profileId)
    {
        lock (_gate)
            return profileId is not null && Current.ExchangeMarketProfiles.TryGetValue(profileId, out var value)
                ? ExchangeMarketProfileSettings.Normalize(value) : new();
    }

    /// <summary>Automatic prices never use an old server while the newly qualified own server is still being assigned.</summary>
    internal ExchangeMarketProfileSettings GetExchangeMarketProfileForOwnServer(string? profileId, int? observedServerId)
    {
        var model = GetExchangeMarketProfile(profileId);
        return model.AutomaticServerSelection && (observedServerId is not > 0 || model.GameServerKey != observedServerId)
            ? model with { Region = null, Faction = null, ServerId = null, GameServerKey = null } : model;
    }

    public void SetOnlineMarketPricesEnabled(bool enabled) => SetDropOption(
        () => Current.OnlineMarketPricesEnabled, value => Current.OnlineMarketPricesEnabled = value, enabled);

    public void SetExchangeMarketProfile(string profileId, ExchangeMarketProfileSettings value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!ExchangeMarketProfileSettings.IsProfileId(profileId)) throw new ArgumentException("A local profile GUID is required.", nameof(profileId));
        if (!value.HasValidFees) throw new ArgumentOutOfRangeException(nameof(value), "Fee percentages must be between zero and 100 in total.");
        value = ExchangeMarketProfileSettings.Normalize(value);
        lock (_gate)
        {
            var previous = Current.ExchangeMarketProfiles;
            if (previous.TryGetValue(profileId, out var old) && old == value) return;
            Current.ExchangeMarketProfiles = new(previous, StringComparer.Ordinal) { [profileId] = value };
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.ExchangeMarketProfiles = previous; throw; }
        }
        Changed?.Invoke();
    }

    public void SetExchangeMarketFees(string profileId, decimal salesTaxPercent, decimal registrationFeePercent)
    {
        if (!ExchangeMarketProfileSettings.IsProfileId(profileId)) throw new ArgumentException("A local profile GUID is required.", nameof(profileId));
        if (!(new ExchangeMarketProfileSettings { SalesTaxPercent = salesTaxPercent, RegistrationFeePercent = registrationFeePercent }).HasValidFees)
            throw new ArgumentOutOfRangeException(nameof(salesTaxPercent), "Fee percentages must be between zero and 100 in total.");
        lock (_gate)
        {
            var current = Current.ExchangeMarketProfiles.TryGetValue(profileId, out var saved)
                ? ExchangeMarketProfileSettings.Normalize(saved) : new();
            var next = current with { SalesTaxPercent = salesTaxPercent, RegistrationFeePercent = registrationFeePercent };
            if (next == current) return;
            var previous = Current.ExchangeMarketProfiles;
            Current.ExchangeMarketProfiles = new(previous, StringComparer.Ordinal) { [profileId] = next };
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.ExchangeMarketProfiles = previous; throw; }
        }
        Changed?.Invoke();
    }

    /// <summary>Updates only an authorized automatic market selection; concurrent fees and manual choices win.</summary>
    internal bool TrySetDetectedExchangeMarketProfile(string profileId, ExchangeMarketServer? server, Func<bool> stillCurrent)
    {
        if (!ExchangeMarketProfileSettings.IsProfileId(profileId)) return false;
        var selection = new ExchangeMarketProfileSettings { Region = server?.Region, Faction = server?.Faction, ServerId = server?.ServerId, GameServerKey = server?.GameServerKey };
        if (server is not null && (!selection.HasServerSelection || selection.GameServerKey is not > 0)) return false;
        var changed = false;
        lock (_gate)
        {
            var current = Current.ExchangeMarketProfiles.TryGetValue(profileId, out var saved)
                ? ExchangeMarketProfileSettings.Normalize(saved) : new();
            if (!Current.OnlineMarketPricesEnabled || !current.AutomaticServerSelection || !stillCurrent()) return false;
            var next = current with { Region = selection.Region, Faction = selection.Faction, ServerId = selection.ServerId, GameServerKey = selection.GameServerKey, AutoDetectServer = true };
            if (next == current) return true;
            var previous = Current.ExchangeMarketProfiles;
            Current.ExchangeMarketProfiles = new(previous, StringComparer.Ordinal) { [profileId] = next };
            try { JsonFile.Save(AppPaths.SettingsFile, Current); }
            catch { Current.ExchangeMarketProfiles = previous; throw; }
            changed = true;
        }
        if (changed) Changed?.Invoke();
        return true;
    }

    private static void NormalizeExchangeMarketProfiles(AppSettings settings) =>
        settings.ExchangeMarketProfiles = (settings.ExchangeMarketProfiles ?? [])
            .Where(pair => ExchangeMarketProfileSettings.IsProfileId(pair.Key))
            .ToDictionary(pair => pair.Key, pair => ExchangeMarketProfileSettings.Normalize(pair.Value), StringComparer.Ordinal);

    public void Update(Action<AppSettings> change)
    {
        lock (_gate)
        {
            var networkEnabled = Current.LootTrackingEnabled;
            change(Current);
            if (networkEnabled != Current.LootTrackingEnabled) Interlocked.Increment(ref _networkTrackingRevision);
            Current.AppTheme = AppThemeDefinition.NormalizeId(Current.AppTheme);
            Current.OverlayTheme = OverlayThemeDefinition.NormalizeId(Current.OverlayTheme);
            Current.LootTrackerIdleTimeoutMinutes = LootTrackerPresentation.NormalizeIdleTimeoutMinutes(Current.LootTrackerIdleTimeoutMinutes);
            NormalizeSessionPresentation(Current);
            NormalizeExchangeMarketProfiles(Current);
            Current.LootDropSoundVolume = NormalizeLootDropSoundVolume(Current.LootDropSoundVolume);
            Current.AbyssRankSoundVolume = NormalizeAbyssRankSoundVolume(Current.AbyssRankSoundVolume);
            Current.LootDropRarityAlerts = DropRarityAlertSettings.Normalize(Current.LootDropRarityAlerts);
            Current.LootOverlayScale = LootOverlayRenderer.NormalizedScale(Current.LootOverlayScale);
            Current.AbyssRankOverlayScale = AbyssRankOverlayRenderer.NormalizedScale(Current.AbyssRankOverlayScale);
            Current.AbyssPointRatePeriod = NormalizeAbyssPointRatePeriod(Current.AbyssPointRatePeriod);
            Current.LootOverlayBackgroundOpacity = NormalizeLootBackgroundOpacity(Current.LootOverlayBackgroundOpacity);
            NormalizeDaevanionHighlights(Current);
            NormalizeProgressionPetGenera(Current);
            Current.MapViewports = MapViewport.Normalize(Current.MapViewports);
            Current.BossNavigationPreviewCount = Math.Clamp(Current.BossNavigationPreviewCount, 0, 23);
            Current.AchievementOverlayDisplaySeconds = NormalizeAchievementOverlayDisplaySeconds(Current.AchievementOverlayDisplaySeconds);
            Current.GenusInsightOverlayScale = double.IsFinite(Current.GenusInsightOverlayScale) ? Math.Clamp(Current.GenusInsightOverlayScale, .6, 2) : 1;
            UiText.Language = Current.UiLanguage;
            JsonFile.Save(AppPaths.SettingsFile, Current);
        }
        Changed?.Invoke();
    }
}
