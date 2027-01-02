namespace Soulcrest.App.Services;

/// <summary>Loot sessions, drop alerts, market prices and the Abyss.</summary>
public sealed partial class AppSettings
{
    public bool LootTrackingEnabled { get; set; } = true;

    /// <summary>User request 2026-11-01: public reference prices are optional and independent of passive tracking.</summary>
    public bool OnlineMarketPricesEnabled { get; set; } = true;

    public Dictionary<string, ExchangeMarketProfileSettings> ExchangeMarketProfiles { get; set; } = [];

    /// <summary>User request 2026-11-09: delete finished non-Abyss sessions below this known item quantity; zero disables cleanup.</summary>
    public long LootTrackerSmallSessionItemThreshold { get; set; } = LootRetentionPolicy.DefaultItemThreshold;

    /// <summary>User request 2027-01-01: finished sessions shorter than this are deleted, Abyss included; zero disables it.</summary>
    public int LootTrackerMinimumSessionMinutes { get; set; } = LootRetentionPolicy.DefaultMinimumMinutes;

    /// <summary>
    /// Retired 2027-01-02, always zero. Release 0.30.0 and the test builds around it delete every session above this number and read zero as "keep all";
    /// without the value they would fall back to 100. The list length is <see cref="LootTabFilter.ListedSessions"/>.
    /// </summary>
    public int LootTrackerMaximumSessions { get; set; }

    public LootTabFilter LootTab { get; set; } = new();

    /// <summary>User request 2026-10-25: explicitly opt into gathering sessions and their position recorder.</summary>
    public bool LifeskillTrackingEnabled { get; set; }

    /// <summary>User request 2026-10-26: record own open-world gains automatically.</summary>
    public bool MonsterLootTrackingEnabled { get; set; } = true;

    /// <summary>User request 2026-10-26: an Abyss visit records its complete duration.</summary>
    public bool AbyssTrackingEnabled { get; set; } = true;

    public int MonsterLootAutoSessionRevision { get; set; }
    public bool LootDropAlertsEnabled { get; set; } = true;
    public bool LootDropSoundEnabled { get; set; } = true;
    public bool LootDropAnimationsEnabled { get; set; } = true;
    public double LootDropSoundVolume { get; set; } = .6;
    public Dictionary<LootItemRarity, DropRarityAlertSettings> LootDropRarityAlerts { get; set; } = [];
    public bool AbyssRankReducedMotion { get; set; }
    public bool AbyssRankSoundEnabled { get; set; } = true;
    public double AbyssRankSoundVolume { get; set; } = .6;
    public bool AbyssKillFeedEnabled { get; set; } = true;
    public bool AbyssKillFeedShowKills { get; set; } = true;
    public bool AbyssKillFeedShowDeaths { get; set; }
    public bool AbyssKillFeedShowAssists { get; set; } = true;
}
