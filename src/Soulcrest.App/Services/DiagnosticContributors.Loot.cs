using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Soulcrest.App.Network;

namespace Soulcrest.App.Services;

public static partial class DiagnosticContributors
{
    /// <summary>A total from history that is still loading or damaged is not a healthy one.</summary>
    /// <summary>What the loot tab leaves out and values, so "a session or item is missing" can be told from lost data.</summary>
    internal static (string, object?)[] LootTabFacts(LootTrackerSnapshot snapshot,
        IReadOnlyDictionary<string, LootSessionMarketValue>? market, LootTabFilter filter)
    {
        LootTabSessions tab = new(), period = new();
        tab.Read(snapshot with { Deleted = LootLifetimeTotals.Empty }, market, filter with { KinaPeriod = LootKinaPeriod.All });
        period.Read(snapshot, market, filter);
        var gaps = tab.Sessions.SelectMany(row => row.Gaps.Select(gap => gap.Reason)).ToArray();
        return [("minimumLengthMinutes", filter.MinimumMinutes), ("listedSessions", period.Listed.Length), ("listedSessionsLimit", filter.ListedSessions),
            ("blueGearCounted", filter.LegendGear), ("greenGearCounted", filter.RareGear), ("commonGearCounted", filter.CommonGear),
            ("countedItems", tab.ItemTotals.Items), ("marketKina", tab.KinaTotals.Market),
            ("kinaPeriodLimited", filter.KinaPeriod != LootKinaPeriod.All), ("sessionsInKinaPeriod", period.PeriodSessions.Length),
            ("deletedSessionsInKinaPeriod", period.DeletedPeriodSessions), ("daysOfDeletedSessions", snapshot.Deleted.Days.Length),
            ("deletedSessionsWithoutDay", snapshot.Deleted.SessionsWithoutDay),
            ("sessionsWithMarketValue", tab.Sessions.Count(row => row.MarketKina is not null)),
            ("sessionsWithValueGaps", tab.Sessions.Count(row => row.Gaps.Length > 0)),
            ("sessionsShowingAbyssPoints", tab.Sessions.Count(row => row.ShowsAbyssPoints)),
            ("sessionsShowingRankPoints", tab.Sessions.Count(row => row.ShowsRankPoints)),
            .. Enum.GetValues<LootValueGap>().Where(reason => reason != LootValueGap.None)
                .Select(reason => ("itemsWithoutValue" + reason, (object?)gaps.Count(gap => gap == reason)))];
    }

    internal static DiagnosticStatus LootTotalsStatus(LootTrackerSnapshot snapshot, bool statusIsError) =>
        statusIsError ? DiagnosticStatus.Error : snapshot.At is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy;

    internal static DiagnosticResult LootSessionSnapshot(LootTrackerSnapshot snapshot, bool sourceAvailable,
        bool statusError, LootRetentionPolicy? retention, long automaticallyDeleted, bool cleanupIncomplete, DateTimeOffset now,
        bool? trackingEnabled, bool? waitingForWorldContext = null, LootRecordingFaultSnapshot? recordingFault = null,
        LootHistoryStorage? storage = null, bool? startPending = null, long emptyAbyssVisits = 0,
        bool? merchantShopOpen = null, long merchantSoulGains = 0)
    {
        var sessions = snapshot.Sessions;
        var age = snapshot.At is { } observed ? now - observed : (TimeSpan?)null;
        var fresh = age is { } elapsed ? elapsed >= TimeSpan.Zero && elapsed <= TimeSpan.FromSeconds(5) : (bool?)null;
        var status = statusError || cleanupIncomplete || recordingFault is not null ? DiagnosticStatus.Error
            : trackingEnabled == false ? DiagnosticStatus.Disabled
            : trackingEnabled is null || !sourceAvailable || fresh != true || retention is null
                ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy;
        return new("loot-sessions", status,
            now.ToUniversalTime(), status == DiagnosticStatus.Error ? "Ein Fehler wurde erkannt; Details prüfen."
                : status == DiagnosticStatus.Disabled ? "Loot-Aufzeichnung ist ausgeschaltet."
                : status == DiagnosticStatus.Waiting ? "Warte auf einen bestätigten eigenen Weltkontext."
                : "Zustand verfügbar, keine Auffälligkeit erkannt.",
            new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>
            {
                ["sessions"] = sessions.Length,
                ["liveSessions"] = sessions.Count(session => session.Status == LootTrackerSessionStatus.Live),
                ["pausedSessions"] = sessions.Count(session => session.Status == LootTrackerSessionStatus.Live && session.IsPaused),
                ["interruptedSessions"] = sessions.Count(session => session.Status == LootTrackerSessionStatus.Interrupted),
                ["sourceAvailable"] = sourceAvailable,
                ["trackingEnabled"] = trackingEnabled,
                ["waitingForWorldContext"] = waitingForWorldContext,
                ["snapshotFresh"] = fresh,
                ["snapshotAgeMilliseconds"] = age?.Ticks / TimeSpan.TicksPerMillisecond,
                ["sessionStartSeconds"] = LootTrackerPresentation.SessionStartSeconds,
                ["sessionStartPending"] = startPending,
                ["emptyAbyssVisitsNotKept"] = Math.Max(0, emptyAbyssVisits),
                ["merchantShopOpen"] = merchantShopOpen,
                ["merchantSoulGainsNotCounted"] = Math.Max(0, merchantSoulGains),
                ["idlePauseSeconds"] = LootTrackerPresentation.IdlePauseSeconds,
                ["idleCloseSeconds"] = LootTrackerPresentation.IdleCloseSeconds,
                ["smallSessionItemThreshold"] = retention?.ItemThreshold,
                ["minimumSessionMinutes"] = retention?.MinimumMinutes,
                ["automaticDeletionEnabled"] = retention is { } policy ? !policy.DeletesNothing : null,
                ["expiredSessionsNotYetDeleted"] = retention?.Expired(sessions.IsDefault ? [] : sessions).Count,
                ["automaticallyDeletedSessions"] = Math.Max(0, automaticallyDeleted),
                ["sessionCleanupIncomplete"] = cleanupIncomplete,
                ["abyssSessionsExcludedFromItemRule"] = true,
                ["historyRead"] = storage is not null,
                ["sessionsConvertedThisStart"] = storage?.Converted,
                ["sessionsInOldFormat"] = storage?.OldFormat,
                ["sessionsFromOverview"] = storage?.FromOverview,
                ["observedAtUtc"] = snapshot.At?.ToUniversalTime(),
                ["recordingFaultPresent"] = recordingFault is not null,
                ["recordingFaultAtUtc"] = recordingFault?.At.ToUniversalTime(),
                ["recordingFaultStage"] = recordingFault?.Stage.ToString(),
                ["recordingFaultKind"] = recordingFault?.Kind.ToString(),
                ["recordingFaultExceptionType"] = recordingFault?.ExceptionType,
                ["recordingFaultHResult"] = recordingFault?.HResult
            }));
    }

    private sealed class LootReader(IServiceProvider services, string featureId) : Reader(services, featureId)
    {
        public static readonly Area<LootReader> Features = new((services, id) => new(services, id))
        {
            { "loot-pve", "Loot", "Open-World-PvE", reader => reader.Loot(), "network" },
            { "loot-lifeskill", "Loot", "Lifeskill", reader => reader.Loot(), "network" },
            { "loot-abyss", "Loot", "Abyss, AP und Rangpunkte", reader => reader.Abyss(), "network" },
            { "loot-market", "Loot", "Exchange-Preisbewertung", reader => reader.Market(), "system" },
            { "loot-alerts", "Loot", "Fundhinweise und Ton", reader => reader.DropAlerts(), "system" },
            { "loot-sessions", "Loot", "Gemeinsame Loot-Sessions", reader => reader.Loot(), "network" },
            { "loot-killfeed", "Loot", "Abyss-Killfeed", reader => reader.KillFeed(), "loot-abyss" },
            { "loot-statistics", "Loot", "Gesamtzähler und Sessionliste", reader => reader.Loot(), "loot-sessions" },
        };

        private DiagnosticResult Loot()
        {
            if (Existing<UnifiedLootTrackerService>() is not { } tracker) return Missing();
            var snapshot = tracker.Snapshot;
            var sessions = snapshot.Sessions;
            var fault = tracker.RecordingFault;
            var items = FeatureId != "loot-statistics" ? [] : LootTrackerPresentation.OrderedItems(
                sessions.Where(session => !session.Loot.IsDefaultOrEmpty).SelectMany(session => session.Loot));
            if (FeatureId == "loot-statistics") return Result(LootTotalsStatus(snapshot, tracker.StatusIsError), [
                ("sessions", sessions.Length), ("totalItems", LootTrackerPresentation.ItemTotals(sessions).Items),
                ("sessionsWithUnknownItems", LootTrackerPresentation.ItemTotals(sessions).Unknown), ("sessionsWithUnknownKina", LootTrackerPresentation.KinaTotals(sessions).Unknown),
                ("totalKina", LootTrackerPresentation.KinaTotals(sessions).Total), ("distinctItems", items.Length),
                ("itemsWithoutIcon", items.Count(item => MonsterLootIconCatalog.Default.DropAsset(item.Id) is null)),
                ("deletedSessions", snapshot.Deleted.Sessions), ("itemsOfDeletedSessions", snapshot.Deleted.Items),
                ("kinaOfDeletedSessions", LootTrackerPresentation.AddKnown(snapshot.Deleted.KinaUnbound, snapshot.Deleted.KinaBound)),
                ("abyssPointsOfDeletedSessions", snapshot.Deleted.AbyssPoints),
                ("distinctItemsOfDeletedSessions", snapshot.Deleted.Loot.Length),
                ("timelineEvents", sessions.Sum(session => session.TimelineEvents.Length)),
                ("minuteBins", sessions.Sum(session => session.MinuteIncome.Length)),
                ("routeSegments", sessions.Sum(session => session.RouteSegments.Length)),
                ("limitedCoverageSessions", sessions.Count(session => session.CoverageLimited)), ("observedAtUtc", snapshot.At?.ToUniversalTime()),
                .. LootTabFacts(snapshot, Existing<ExchangeLootValuationService>()?.GetSessionValues(sessions), Settings?.LootTab ?? new())]);
            if (FeatureId == "loot-sessions") return LootSessionSnapshot(snapshot, tracker.SourceAvailable,
                tracker.StatusIsError, Existing<SettingsService>()?.GetLootRetention(),
                tracker.AutomaticallyDeletedSessionCount, tracker.SessionCleanupIncomplete, DateTimeOffset.UtcNow,
                Settings?.LootTrackingEnabled, tracker.OverlayState.WaitingForWorldContext, fault, tracker.HistoryStorage,
                tracker.SessionStartPending, tracker.EmptyAbyssVisitCount, Existing<MerchantShopPresence>()?.IsOpen, tracker.MerchantSoulGainCount);
            var enabled = FeatureId == "loot-pve" ? Settings?.MonsterLootTrackingEnabled : Settings?.LifeskillTrackingEnabled;
            return Result(enabled == false ? DiagnosticStatus.Disabled : tracker.StatusIsError ? DiagnosticStatus.Error
                : tracker.SourceAvailable ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting,
                ("enabled", enabled), ("sourceAvailable", tracker.SourceAvailable),
                ("waitingForWorldContext", tracker.OverlayState.WaitingForWorldContext), ("sessions", sessions.Length),
                ("dailyKinaConfirmed", FeatureId == "loot-pve" ? tracker.DailyMonsterKinaConfirmed : null),
                ("dailyKinaCurrency", FeatureId == "loot-pve" ? "bound" : null),
                ("sessionsWithActivity", FeatureId == "loot-pve" ? sessions.Count(session => session.MonsterCount > 0)
                    : sessions.Count(session => session.HarvestCount > 0 || session.FailedHarvestCount > 0)),
                ("idlePauseSeconds", LootTrackerPresentation.IdlePauseSeconds),
                ("idleCloseSeconds", LootTrackerPresentation.IdleCloseSeconds), ("observedAtUtc", snapshot.At?.ToUniversalTime()),
                ("recordingFaultPresent", fault is not null), ("recordingFaultAtUtc", fault?.At.ToUniversalTime()),
                ("recordingFaultStage", fault?.Stage.ToString()), ("recordingFaultKind", fault?.Kind.ToString()),
                ("recordingFaultExceptionType", fault?.ExceptionType), ("recordingFaultHResult", fault?.HResult));
        }

        private DiagnosticResult Abyss()
        {
            if (Existing<AbyssProgressService>() is not { } abyss) return Missing();
            var snapshot = abyss.ProgressSnapshot;
            var source = Existing<INetworkAbyssSource>() ?? Existing<NetworkLootService>();
            var currency = source?.AbyssSnapshot;
            return Result(Settings?.AbyssTrackingEnabled == false ? DiagnosticStatus.Disabled
                : abyss.StatusIsError ? DiagnosticStatus.Error : snapshot.Confirmed ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting,
                ("enabled", Settings?.AbyssTrackingEnabled), ("confirmed", snapshot.Confirmed),
                ("balanceConfirmed", snapshot.AbyssPointBalanceConfirmed), ("farmConfirmed", snapshot.FarmedAbyssPointsConfirmed),
                ("rankConfirmed", snapshot.RankPointsConfirmed), ("rankTrackingActive", snapshot.RankTrackingActive),
                ("capKnown", snapshot.Cap is not null), ("capFromGame", snapshot.CapFromGame), ("remainingBudgetKnown", snapshot.Remaining is not null),
                ("apSourceRunning", source?.Running), ("apGainsQualified", currency?.AbyssPointGainsQualified),
                ("apBalanceObservedAtUtc", currency?.AbyssPointBalanceObservedAt?.ToUniversalTime()),
                ("boundKinaSourceRunning", source?.Running), ("boundKinaGainsQualified", currency?.BoundKinaGainsQualified),
                ("boundKinaGainsObservedAtUtc", currency?.BoundKinaGainsObservedAt?.ToUniversalTime()),
                ("observedAtUtc", snapshot.ObservedAt?.ToUniversalTime()), ("rankObservedAtUtc", snapshot.RankPointsObservedAt?.ToUniversalTime()));
        }

        private DiagnosticResult KillFeed()
        {
            if (Existing<AbyssKillFeedService>() is not { } feed) return Missing();
            var snapshot = feed.Snapshot;
            return Result(Settings?.AbyssKillFeedEnabled == false ? DiagnosticStatus.Disabled : DiagnosticStatus.Healthy,
                ("enabled", Settings?.AbyssKillFeedEnabled), ("entries", snapshot.Length),
                ("showKills", Settings?.AbyssKillFeedShowKills), ("showDeaths", Settings?.AbyssKillFeedShowDeaths),
                ("showAssists", Settings?.AbyssKillFeedShowAssists), ("maximumEntries", AbyssKillFeedService.MaximumEntries));
        }

        private DiagnosticResult Market()
        {
            var snapshot = Existing<ExchangeLootValuationService>()?.Snapshot;
            var automatic = Existing<ExchangeMarketAutoSelectionService>()?.Snapshot;
            var cache = Existing<ExchangeMarketCache>();
            var servers = cache?.GetServers();
            var archive = cache?.LastPriceArchive;
            var liveMarket = Existing<OverlayEditorMarketService>()?.Snapshot;
            if (snapshot is null && automatic is null && liveMarket is null && cache is null) return Missing();
            var online = snapshot?.OnlineEnabled ?? liveMarket?.OnlineEnabled ?? Settings?.OnlineMarketPricesEnabled;
            return Result(online == false ? DiagnosticStatus.Disabled : snapshot?.StatusIsError == true || automatic?.IsError == true || liveMarket?.StatusIsError == true
                || cache?.PersistenceError is not null ? DiagnosticStatus.Error
                : automatic is not null && (!automatic.OwnCharacterKnown || automatic.Automatic && (!automatic.MappingKnown || automatic.Loading))
                    || snapshot is null && liveMarket is null || snapshot?.PendingCount > 0 || liveMarket is { Available: true } && (liveMarket.Loading || liveMarket.UnknownRows > 0)
                    ? DiagnosticStatus.Waiting : liveMarket is { Available: true, Stale: true } ? DiagnosticStatus.Warning : DiagnosticStatus.Healthy,
                ("onlineEnabled", online), ("entries", snapshot?.Entries.Length), ("pending", snapshot?.PendingCount),
                ("sessionsWithFinalValue", snapshot?.SettledSessions), ("receiptsOfFinalValues", snapshot?.SettledReceipts),
                ("estimated", snapshot?.Entries.Count(entry => entry.Status == ExchangeLootValueStatus.Estimated)),
                ("referenceOnly", snapshot?.Entries.Count(entry => entry.Status == ExchangeLootValueStatus.ReferenceOnly)),
                ("unknown", snapshot?.Entries.Count(entry => entry.Status == ExchangeLootValueStatus.Unknown)),
                ("gearPricesFrozen", snapshot?.Entries.Count(entry => entry.CheckedUnitPrice is not null)),
                ("gearPricesUnchecked", snapshot?.Entries.Count(ExchangeLootValuationService.LacksUsualPrice)),
                ("automaticSelectionAvailable", automatic is not null), ("detectedOwnProfileAvailable", automatic?.OwnCharacterKnown),
                ("automaticServerSelection", automatic?.Automatic), ("automaticServerMapped", automatic?.MappingKnown),
                ("automaticServerLoading", automatic?.Loading), ("automaticServerError", automatic?.IsError),
                ("catalogueServers", servers?.Length), ("nativeServerKeys", servers?.Count(server => server.GameServerKey is > 0)),
                ("priceArchivePersistent", archive?.Persistent), ("lastQuoteCount", archive?.Quotes),
                ("lastAverageCount", archive?.Averages), ("lastQuoteObservedAtUtc", archive?.NewestQuoteObservedAt),
                ("lastAverageWindowEndUtc", archive?.NewestAverageWindowEnd), ("cacheStorageError", cache?.PersistenceError is not null),
                ("ambiguousNativeServerKeys", servers?.Where(server => server.GameServerKey is > 0)
                    .GroupBy(server => server.GameServerKey).Count(group => group.Count() > 1)),
                ("liveMarketAverage24Hours", liveMarket?.Uses24HourAverage), ("liveMarketAvailable", liveMarket?.Available),
                ("liveMarketAverageFallbackEnabled", liveMarket?.AverageFallbackEnabled),
                ("liveMarketCurrentRows", liveMarket?.CurrentRows), ("liveMarketAverageRows", liveMarket?.AverageRows),
                ("liveMarketPricedRows", liveMarket?.PricedRows), ("liveMarketUnknownRows", liveMarket?.UnknownRows),
                ("liveMarketUnclassifiedRows", liveMarket?.UnclassifiedRows), ("liveMarketSwitchedOffRows", liveMarket?.SwitchedOffRows),
                ("liveMarketLastKnownRows", liveMarket?.LastKnownRows), ("lastServerScanAtUtc", cache?.LastServerScanAt),
                ("liveMarketFilteredRows", liveMarket?.FilteredRows), ("liveMarketUnverifiedRows", liveMarket?.UnverifiedRows),
                ("liveMarketSamples", liveMarket?.AverageSamples), ("liveMarketLoading", liveMarket?.Loading),
                ("liveMarketStale", liveMarket?.Stale), ("liveMarketWindowStart", liveMarket?.AverageWindowStart),
                ("liveMarketWindowEnd", liveMarket?.AverageWindowEnd));
        }

        private DiagnosticResult DropAlerts()
        {
            if (Settings is not { } settings) return Missing();
            var health = Existing<RareDropAlertService>()?.Diagnostics;
            return Result(!settings.LootDropAlertsEnabled ? DiagnosticStatus.Disabled
                : health is null || health.Disposed ? DiagnosticStatus.Unavailable
                : health.AudioFailures > 0 ? DiagnosticStatus.Warning
                : health.ReceivedDrops == 0 && health.AudioCompletions == 0 ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("enabled", settings.LootDropAlertsEnabled), ("soundEnabled", settings.LootDropSoundEnabled),
                ("animationsEnabled", settings.LootDropAnimationsEnabled), ("soundVolume", settings.LootDropSoundVolume),
                ("serviceAvailable", health is not null), ("rarityOverrides", settings.LootDropRarityAlerts.Count),
                ("sourceAttached", health?.SourceAttached), ("presentationVisible", health?.PresentationVisible),
                ("receivedDrops", health?.ReceivedDrops), ("audioStarts", health?.AudioStarts),
                ("audioCompletions", health?.AudioCompletions), ("audioFailures", health?.AudioFailures),
                ("retainedNotices", health?.RetainedNotices), ("audioActive", health?.AudioActive));
        }
    }
}
