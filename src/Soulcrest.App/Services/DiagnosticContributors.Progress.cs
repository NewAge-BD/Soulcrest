using Soulcrest.App.Network;

namespace Soulcrest.App.Services;

public static partial class DiagnosticContributors
{
    private sealed class ProgressReader(IServiceProvider services, string featureId) : Reader(services, featureId)
    {
        public static readonly Area<ProgressReader> Features = new((services, id) => new(services, id))
        {
            { "pets", "Pets/Erkundung", "Pet-Fortschritt", reader => reader.Pets(), "network" },
            { "dungeon-pets", "Pets/Erkundung", "Dungeon-Petkarten", reader => reader.DungeonPets(), "system" },
            { "exploration", "Pets/Erkundung", "Erkundungsfortschritt", reader => reader.Exploration(), "network" },
            { "merchant", "Pets/Erkundung", "Händler-Souls", reader => reader.Merchant(), "network" },
            { "boss-rush", "Boss/Alerts", "Boss Rush", reader => reader.Bosses(), "network" },
            { "alerts", "Boss/Alerts", "Alerts und Erinnerungen", reader => reader.Alerts(), "system" },
        };

        private DiagnosticResult Pets()
        {
            if (Existing<ProgressService>() is not { } progress) return Missing();
            var pets = progress.Catalog.Pets.Select(pet => progress.EntrySnapshot(pet.Id)).ToArray();
            var sources = Soulcrest.Core.Pets.PetAcquisitionCatalog.All.Values.ToArray();
            var network = Existing<NetworkLootService>();
            return Result(Settings?.LootTrackingEnabled == false ? DiagnosticStatus.Disabled
                : network?.PetBaselineAt is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("dungeonPets", sources.Length),
                ("dungeonAvailablePets", sources.Count(pet => pet.Sources.Any(source => source.HasAvailableVariants))),
                ("dungeonUpcomingPets", sources.Count(pet => pet.Sources.Any(source => source.HasUpcomingVariants))),
                ("dungeonUnconfirmedPets", sources.Count(pet => pet.Sources.Any(source => source.HasUnconfirmedVariants))),
                ("catalogPets", pets.Length), ("manualOverrides", pets.Count(pet => pet.ManualOverride)),
                ("focusedPets", pets.Count(pet => pet.Focus)), ("baselineAtUtc", network?.PetBaselineAt?.ToUniversalTime()),
                ("sourceRunning", network?.Running), ("acceptedSoulMessages", network?.ProgressDiagnostics.AcceptedSoulMessages),
                ("acceptedSoulPoints", network?.ProgressDiagnostics.AcceptedSoulPoints));
        }

        private DiagnosticResult DungeonPets()
        {
            if (Existing<PetDungeonMapService>() is not { } service) return Missing();
            var state = service.Diagnostics();
            return Result(state.DisplayState == DungeonPetMapDisplayState.Error ? DiagnosticStatus.Error
                : state.Maps == 0 ? DiagnosticStatus.Waiting
                : state.MissingImages > 0 ? DiagnosticStatus.Warning
                : state.DisplayState == DungeonPetMapDisplayState.Ready ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting,
                ("catalogMaps", state.Maps), ("petSpecies", state.PetSpecies),
                ("placements", state.Placements), ("missingOrInvalidImages", state.MissingImages),
                ("displayState", state.DisplayState.ToString()), ("displayObservedAtUtc", state.DisplayObservedAt),
                ("imageChecksumsRequired", true), ("changesTracking", false));
        }

        private DiagnosticResult Exploration()
        {
            if (Existing<ExplorationService>() is not { } exploration) return Missing();
            var snapshot = exploration.Snapshot();
            var source = Existing<NetworkLootService>()?.ProgressSources;
            return Result(Settings?.LootTrackingEnabled == false ? DiagnosticStatus.Disabled
                : source?.IdentityIsLive != true ? DiagnosticStatus.Waiting
                : source.QuestFormatRejected || source.TeleportFormatRejected ? DiagnosticStatus.Warning : DiagnosticStatus.Healthy,
                ("profileCount", exploration.Characters.Count), ("completedPlaces", snapshot.Completed.Count),
                ("knownPlaces", snapshot.Progress.Count(pair => pair.Value.State is not null)),
                ("manualOverrides", snapshot.Progress.Count(pair => pair.Value.ManualOverride)),
                ("ownBound", source?.IdentityIsLive), ("questBaselineAtUtc", source?.QuestBaselineAt?.ToUniversalTime()),
                ("teleportBaselineAtUtc", source?.TeleportBaselineAt?.ToUniversalTime()),
                ("questFormatRejected", source?.QuestFormatRejected), ("teleportFormatRejected", source?.TeleportFormatRejected));
        }

        private DiagnosticResult Merchant()
        {
            if (Existing<MerchantService>() is not { } merchant) return Missing();
            var snapshot = merchant.Snapshot;
            var rows = merchant.Rows;
            var petRows = rows.Count;
            return Result(Settings?.LootTrackingEnabled == false ? DiagnosticStatus.Disabled
                : snapshot is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("hasOfferSnapshot", snapshot is not null), ("offerCount", snapshot?.Offers.Count),
                ("observedAtUtc", snapshot?.At.ToUniversalTime()), ("petRowCount", petRows),
                ("dungeonRows", rows.Count(row => row.DungeonAvailability is not null)),
                ("counterEnabled", Settings?.MerchantOverlayEnabled));
        }

        private DiagnosticResult Bosses()
        {
            if (Existing<BossRushService>() is not { } bosses) return Missing();
            var rows = bosses.Schedule;
            return Result(rows.Count == 0 ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("catalogBosses", bosses.Catalogue.Count), ("timerRows", rows.Count),
                ("cachedRows", rows.Count(row => row.Cached)), ("calendarRows", rows.Count(row => row.Calendar)),
                ("confirmedSpawns", rows.Count(row => row.Spawned)), ("dueUnconfirmed", rows.Count(row => row.Phase == BossPhase.Due)), ("expiredTimers", rows.Count(row => row.Expired)),
                ("capturedAreas", rows.Where(row => !row.Calendar).Select(row => row.Place.MapId).Distinct().Count()), ("navigationRows", bosses.NavigationSchedule.Count),
                ("navigationEnabled", Settings?.BossRushEnabled), ("remindersEnabled", Settings?.BossAlertsEnabled));
        }

        private DiagnosticResult Alerts()
        {
            if (Existing<AlertsService>() is not { } alerts) return Missing();
            var items = alerts.Items;
            var health = alerts.Diagnostics;
            return Result(!health.StoreReadable || health.StorageFailures > 0 ? DiagnosticStatus.Error
                : health.TimerRunning ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting,
                ("reminderCount", items.Count), ("enabledReminders", items.Count(item => item.Enabled)),
                ("soundReminders", items.Count(item => item.Enabled && item.PlaySound)),
                ("upcomingReminders", alerts.Upcoming.Count(item => item.At is not null)),
                ("catalogTimers", alerts.EventTimers.Count), ("timerRunning", health.TimerRunning),
                ("storeReadable", health.StoreReadable), ("storageFailures", health.StorageFailures),
                ("lastTickAtUtc", health.LastTickUtc), ("retainedNotices", health.RetainedNotices),
                ("bossRemindersEnabled", Settings?.BossAlertsEnabled));
        }
    }
}
