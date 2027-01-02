using System.Collections.ObjectModel;
using Soulcrest.App.Capture;
using Soulcrest.App.Network;
using Soulcrest.App.Overlay;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

public static partial class DiagnosticContributors
{
    internal static DiagnosticResult CraftingProgressOverlayState(bool enabled, DiagnosticOverlayRuntimeState? runtime,
        CraftingProgressSnapshot? snapshot, bool stockAvailable, bool committedLootAvailable, bool networkStockAvailable,
        DateTimeOffset now, IReadOnlyList<(string Key, object? Value)>? contextFacts = null)
    {
        var age = runtime is null ? (double?)null : (now - runtime.ObservedAt).TotalMilliseconds;
        var status = !enabled ? DiagnosticStatus.Disabled
            : runtime?.Disposed == true || snapshot?.Error is not null ? DiagnosticStatus.Error
            : runtime is null || snapshot is null ? DiagnosticStatus.Waiting
            : age is < 0 or > 5000 ? DiagnosticStatus.Warning : DiagnosticStatus.Healthy;
        var rows = snapshot?.Rows ?? [];
        var facts = contextFacts?.ToList() ?? [];
        void Set(string key, object? value) { facts.RemoveAll(row => row.Key == key); facts.Add((key, value)); }
        Set("enabled", enabled); Set("nativeVisibilityKnown", runtime is not null);
        Set("nativeVisible", runtime?.Visible); Set("handleCreated", runtime?.HandleCreated);
        Set("disposed", runtime?.Disposed); Set("runtimeAgeMs", age);
        Set("progressServiceAvailable", snapshot is not null); Set("goalPinned", snapshot?.Pinned is not null);
        Set("targetQuantity", snapshot?.Pinned?.TargetQuantity); Set("confirmedQuantity", snapshot?.Pinned?.ConfirmedQuantity);
        Set("rowCount", snapshot is null ? null : rows.Length); Set("planItemCount", snapshot?.Pinned?.PlanItems.Length);
        Set("planFresh", snapshot?.PlanIsFresh); Set("planBusy", snapshot?.PlanBusy);
        Set("fresh", snapshot?.IsFresh); Set("historical", snapshot?.IsHistorical);
        Set("hasContent", snapshot?.HasContent); Set("error", snapshot?.Error is not null);
        Set("ignoredReceiptCount", snapshot?.IgnoredReceipts);
        Set("stockSourceAvailable", stockAvailable); Set("committedLootSourceAvailable", committedLootAvailable);
        Set("networkStockSourceAvailable", networkStockAvailable);
        Set("availableSourceCount", (stockAvailable ? 1 : 0) + (committedLootAvailable ? 1 : 0) + (networkStockAvailable ? 1 : 0));
        foreach (var source in Enum.GetValues<CraftingProgressSource>())
            Set(char.ToLowerInvariant(source.ToString()[0]) + source.ToString()[1..] + "SourceRows",
                snapshot is null ? null : rows.Count(row => row.SourceQuantities.GetValueOrDefault(source) > 0));
        return AnonymousState("overlay-crafting-progress", status, now, facts.ToArray());
    }

    internal static DiagnosticResult GenusInsightOverlaySnapshot(bool enabled, DiagnosticOverlayRuntimeState? runtime,
        GenusInsightSnapshot? source, GenusMenuSnapshot? menu, DateTimeOffset now,
        IReadOnlyList<(string Key, object? Value)>? contextFacts = null)
    {
        var age = runtime is null ? (double?)null : (now - runtime.ObservedAt).TotalMilliseconds;
        var categoryKnown = GenusInsightPresentation.KnownGenus(menu?.Genus);
        var presetKnown = menu?.ViewedPreset is >= 1 and <= CharacterGenusMessage.MaximumPreset;
        var current = source is { IsCurrent: true, IsHistorical: false, Generation: > 0 }
            && !string.IsNullOrWhiteSpace(source.ProfileId);
        var board = categoryKnown ? source?.Boards.FirstOrDefault(item => item.Genus == menu!.Genus) : null;
        var confirmed = board?.Slots.Count(slot => slot.IsCurrent) ?? 0;
        var allowed = current && menu is { MenuVisible: true, SourceGeneration: > 0 } && categoryKnown && presetKnown;
        var status = !enabled ? DiagnosticStatus.Disabled : runtime?.Disposed == true ? DiagnosticStatus.Error
            : runtime is null ? DiagnosticStatus.Waiting : age is < 0 or > 5000 ? DiagnosticStatus.Warning
            : !allowed || !runtime.Visible || !runtime.HandleCreated ? DiagnosticStatus.Waiting
            : board?.Slots.Count != 9 || confirmed != 9 ? DiagnosticStatus.Warning : DiagnosticStatus.Healthy;
        var facts = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in contextFacts ?? []) facts[key] = value;
        facts["enabled"] = enabled;
        facts["nativeVisibilityKnown"] = runtime is not null;
        facts["nativeVisible"] = runtime?.Visible;
        facts["handleCreated"] = runtime?.HandleCreated;
        facts["disposed"] = runtime?.Disposed;
        facts["runtimeObservedAtUtc"] = runtime?.ObservedAt.ToUniversalTime();
        facts["runtimeAgeMs"] = age;
        facts["sourceCurrent"] = current;
        facts["historical"] = source?.IsHistorical;
        facts["menuVisible"] = menu?.MenuVisible;
        facts["categoryKnown"] = categoryKnown;
        facts["lockedSlots"] = board?.Slots.Count(slot => slot.IsLocked == true);
        facts["viewedPresetKnown"] = presetKnown;
        facts["liveDisplayAllowed"] = allowed;
        facts["slots"] = board?.Slots.Count;
        facts["confirmedSlots"] = confirmed;
        for (byte rank = 1; rank <= GenusInsightOverlaySpectrum.RankCount; rank++)
        {
            facts[$"spectrum{GenusInsightPresentation.RankName(rank)}Slots"] =
                board?.Slots.Count(slot => slot.IsCurrent && new GenusInsightOverlaySpectrum(slot).Interval(rank) is not null);
        }
        return new("overlay-genus-insight", status, now.ToUniversalTime(), Summary(status), new ReadOnlyDictionary<string, object?>(facts));
    }

    internal static DiagnosticResult MerchantOverlaySnapshot(bool enabled, DiagnosticOverlayRuntimeState? runtime,
        MerchantOverlayHealthSnapshot health, DateTimeOffset now,
        IReadOnlyList<(string Key, object? Value)>? contextFacts = null)
    {
        var status = MerchantOverlayStatus(enabled, runtime, health, now);
        var facts = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["enabled"] = enabled, ["nativeVisibilityKnown"] = runtime is not null,
            ["nativeVisible"] = runtime?.Visible, ["handleCreated"] = runtime?.HandleCreated,
            ["disposed"] = runtime?.Disposed, ["runtimeObservedAtUtc"] = runtime?.ObservedAt.ToUniversalTime(),
            ["runtimeAgeMs"] = runtime is null ? null : (now - runtime.ObservedAt).TotalMilliseconds,
            ["serviceAvailable"] = null, ["hasOfferSnapshot"] = null, ["offers"] = null, ["petRowCount"] = null
        };
        foreach (var (key, value) in contextFacts ?? []) facts[key] = value;
        foreach (var (key, value) in MerchantOverlayFacts(health)) facts[key] = value;
        if (status == DiagnosticStatus.Healthy && (facts["serviceAvailable"] is not true || facts["hasOfferSnapshot"] is not true
            || facts["offers"] is not 10 || facts["petRowCount"] is not int or <= 0
            || health.PetRows == 0 || health.BadgeCount == 0)) status = DiagnosticStatus.Waiting;
        return new("overlay-merchant", status, now.ToUniversalTime(), Summary(status), new ReadOnlyDictionary<string, object?>(facts));
    }

    internal static DiagnosticStatus MerchantOverlayStatus(bool enabled, DiagnosticOverlayRuntimeState? runtime,
        MerchantOverlayHealthSnapshot health, DateTimeOffset now)
    {
        if (!enabled) return DiagnosticStatus.Disabled;
        if (runtime?.Disposed == true || health.WorkerState == "faulted" || health.Observation == "capture-error"
            || health.Presentation == "presentation-error") return DiagnosticStatus.Error;
        if (runtime is null) return DiagnosticStatus.Waiting;
        var runtimeAge = (now - runtime.ObservedAt).TotalMilliseconds;
        if (runtimeAge is < 0 or > 5000 || health.AnalysisAgeMilliseconds > 1000 || health.FrameAgeMilliseconds > 1000
            || health.WorkerState == "unknown" || health.Observation == "unknown" || health.Presentation == "unknown")
            return DiagnosticStatus.Warning;
        // A successful native transfer may be old while unchanged badges use new accepted frames.
        // Presentation time is informational; analysis/frame freshness and current visibility decide.
        return runtime.Visible && runtime.HandleCreated && health.WorkerState == "running"
            && !health.PlacementHidden && !health.ForegroundSuppressed && health.Presentation == "shown"
            && health.Observation is "layout-ready" or "capture-held"
            && health.AnalysisAgeMilliseconds is >= 0 and <= 1000 && health.FrameAgeMilliseconds is >= 0 and <= 1000
                ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting;
    }

    private static IEnumerable<(string Key, object? Value)> MerchantOverlayFacts(MerchantOverlayHealthSnapshot health)
    {
        yield return ("analysisReason", health.Observation);
        yield return ("presentationState", health.Presentation);
        yield return ("workerState", health.WorkerState);
        yield return ("placementHidden", health.PlacementHidden);
        yield return ("foregroundSuppressed", health.ForegroundSuppressed);
        yield return ("totalOffers", health.TotalOffers);
        yield return ("petRows", health.PetRows);
        yield return ("badgeCount", health.BadgeCount);
        yield return ("analysisObservedAtUtc", health.AnalysisObservedAtUtc);
        yield return ("presentationObservedAtUtc", health.PresentationObservedAtUtc);
        yield return ("analysisAgeMs", health.AnalysisAgeMilliseconds);
        yield return ("analysisFrameAgeMs", health.FrameAgeMilliseconds);
        yield return ("analysisFresh", health.AnalysisAgeMilliseconds is >= 0 and <= 1000);
        yield return ("analysisFrameFresh", health.FrameAgeMilliseconds is >= 0 and <= 1000);
        yield return ("layoutMisses", health.LayoutMisses);
        yield return ("captureMisses", health.CaptureMisses);
        yield return ("heldFrames", health.Held);
        yield return ("renders", health.Renders);
        yield return ("errors", health.Errors);
        yield return ("transitionCount", health.Transitions.Count);
        for (var index = 0; index < health.Transitions.Count; index++)
        {
            yield return ($"transition{index}AtUtc", health.Transitions[index].At);
            yield return ($"transition{index}Reason", health.Transitions[index].Reason);
        }
    }

    private sealed class OverlayReader(IServiceProvider services, string featureId) : Reader(services, featureId)
    {
        public static readonly Area<OverlayReader> Features = new((services, id) => new(services, id))
        {
            { "overlay-editor", "Overlays", "Overlay Editor", reader => reader.Editor(), "system" },
            { "overlay-hotkeys", "Overlays", "Overlay-Hotkeys", reader => reader.Hotkeys(), "system" },
            { "overlay-loot", "Overlays", "Pet-Fortschritt-Overlay", reader => reader.Overlay(), "pets" },
            { "overlay-achievements", "Overlays", "Achievement-Overlay", reader => reader.Overlay(), "combat-achievements" },
            { "overlay-genus-insight", "Overlays", "Genus-Insight-Overlay", reader => reader.Overlay(), "combat-genus-insight", "capture", "game-windows" },
            { "overlay-boss", "Overlays", "Boss-Overlay", reader => reader.Overlay(), "boss-rush" },
            { "overlay-leveling", "Overlays", "Leveling-Overlay", reader => reader.Overlay(), "routes" },
            { "overlay-alerts", "Overlays", "Timer-Leiste", reader => reader.Overlay(), "alerts" },
            { "overlay-notifications", "Overlays", "Benachrichtigungen", reader => reader.Overlay(), "alerts" },
            { "overlay-event-timeline", "Overlays", "Event-Timeline", reader => reader.Overlay(), "alerts", "boss-rush" },
            { "overlay-map", "Overlays", "Karten-Overlay", reader => reader.Overlay(), "map" },
            { "overlay-merchant", "Overlays", "Händler-Soulcounter", reader => reader.Overlay(), "merchant", "capture", "game-windows" },
            { "overlay-daevanion", "Overlays", "Daevanion-Overlay", reader => reader.Overlay(), "combat-daevanion", "capture", "game-windows" },
            { "widget-drop-grid", "Overlays", "Widget: Drop-Raster", reader => reader.Widget(), "overlay-editor", "loot-pve" },
            { "widget-drop-strip", "Overlays", "Widget: Drop-Leiste", reader => reader.Widget(), "overlay-editor", "loot-pve" },
            { "widget-drop-list", "Overlays", "Widget: Drop-Liste", reader => reader.Widget(), "overlay-editor", "loot-pve" },
            { "widget-duration", "Overlays", "Widget: Sessiondauer", reader => reader.Widget(), "overlay-editor", "loot-pve" },
            { "widget-clock", "Overlays", "Widget: Lokale Uhrzeit", reader => reader.Widget(), "overlay-editor" },
            { "widget-market-kina", "Overlays", "Widget: Market-Kina", reader => reader.Widget(), "overlay-editor", "loot-market" },
            { "widget-dropped-kina", "Overlays", "Widget: Erbeutete Kina", reader => reader.Widget(), "overlay-editor", "loot-pve" },
            { "widget-bound-kina", "Overlays", "Widget: Gebundene Kina", reader => reader.Widget(), "overlay-editor", "loot-pve", "loot-abyss", "loot-sessions" },
            { "widget-abyss-points", "Overlays", "Widget: Erhaltene AP", reader => reader.Widget(), "overlay-editor", "loot-sessions" },
            { "widget-rank-net", "Overlays", "Widget: Rangpunkte netto", reader => reader.Widget(), "overlay-editor", "loot-abyss" },
            { "widget-rank-gained", "Overlays", "Widget: Erhaltene Rangpunkte", reader => reader.Widget(), "overlay-editor", "loot-abyss" },
            { "widget-rank-lost", "Overlays", "Widget: Verlorene Rangpunkte", reader => reader.Widget(), "overlay-editor", "loot-abyss" },
            { "widget-daily-gathering-limit", "Overlays", "Widget: Tägliches Sammellimit", reader => reader.Widget(), "overlay-editor", "network" },
            { "widget-daily-kina", "Overlays", "Widget: Tages-Kina", reader => reader.Widget(), "overlay-editor", "loot-pve" },
            { "widget-abyss-points-limit", "Overlays", "Widget: Abyss-Punkte-Limit", reader => reader.Widget(), "overlay-editor", "loot-abyss" },
            { "widget-market-kina-hour", "Overlays", "Widget: Market-Kina pro Stunde", reader => reader.Widget(), "overlay-editor", "loot-market" },
            { "widget-dropped-kina-hour", "Overlays", "Widget: Kina pro Stunde", reader => reader.Widget(), "overlay-editor", "loot-pve" },
            { "widget-bound-kina-hour", "Overlays", "Widget: Gebundene Kina pro Stunde", reader => reader.Widget(), "overlay-editor", "loot-pve", "loot-abyss", "loot-sessions" },
            { "widget-abyss-points-hour", "Overlays", "Widget: AP pro Stunde", reader => reader.Widget(), "overlay-editor", "loot-sessions" },
            { "widget-rank-net-hour", "Overlays", "Widget: Rangpunkte netto pro Stunde", reader => reader.Widget(), "overlay-editor", "loot-abyss" },
            { "widget-rank-gained-hour", "Overlays", "Widget: Rangpunkte pro Stunde", reader => reader.Widget(), "overlay-editor", "loot-abyss" },
            { "widget-rank-lost-hour", "Overlays", "Widget: Rangpunktverluste pro Stunde", reader => reader.Widget(), "overlay-editor", "loot-abyss" },
            { "widget-abyss-killfeed", "Overlays", "Widget: Killfeed", reader => reader.Widget(), "overlay-editor", "loot-abyss" },
            { "widget-abyss-rank-progress", "Overlays", "Widget: Abyss-Rangfortschritt", reader => reader.Widget(), "overlay-editor", "loot-abyss" },
            { "widget-genus-insight", "Overlays", "Widget: Gattungsverständnis", reader => reader.Widget(), "overlay-editor", "combat-genus-insight" },
            { "widget-rare-notice", "Overlays", "Widget: Besonderer Fund", reader => reader.Widget(), "overlay-editor", "loot-alerts" },
            { "widget-overlay-lock", "Overlays", "Widget: Overlay-Sperre", reader => reader.Widget(), "overlay-editor" },
        };

        private DiagnosticResult Editor()
        {
            if (Existing<IOverlayService>() is not { } editor) return Missing();
            var overlays = editor.Overlays;
            var runtime = OverlayEditorLiveDiagnostics.CaptureRecorded();
            var rendering = OverlayEditorRenderDiagnostics.Current.Capture();
            return Result(editor.LoadError is not null ? DiagnosticStatus.Error
                : overlays.All(overlay => !overlay.Settings.Enabled) ? DiagnosticStatus.Disabled
                : overlays.Any(overlay => editor.GetState(overlay.Id).IsError) || rendering.LastAttemptFailed ? DiagnosticStatus.Error
                : overlays.Any(overlay => editor.GetState(overlay.Id).IsVisible || editor.GetState(overlay.Id).Previewing)
                    ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting, ("overlays", overlays.Count),
                ("enabledOverlays", overlays.Count(overlay => overlay.Settings.Enabled)),
                ("lockedWindows", overlays.Count(overlay => overlay.Settings.Locked)),
                ("unlockedWindows", overlays.Count(overlay => !overlay.Settings.Locked)),
                ("visibleOverlays", overlays.Count(overlay => editor.GetState(overlay.Id).IsVisible)),
                ("previewingOverlays", overlays.Count(overlay => editor.GetState(overlay.Id).Previewing)),
                ("recordingRequestedOverlays", overlays.Count(overlay => !overlay.Settings.CaptureExcluded)),
                ("recordingExcludedOverlays", overlays.Count(overlay => overlay.Settings.CaptureExcluded)),
                ("recordingSettingRefusedWindows", RefusedRecordingWindows),
                ("recordingSourceSafe", Existing<GameCaptureService>()?.CapturesGameWindowOnly),
                ("widgets", overlays.Sum(overlay => overlay.Settings.Widgets.Count)), ("templates", editor.Templates.Count),
                ("loadError", editor.LoadError is not null), ("templateError", editor.TemplateError is not null),
                ("runtimeObservations", runtime.Entries.Count), ("runtimeErrors", runtime.Entries.Count(entry => entry.Action == "error")),
                ("blockedPolicies", runtime.Entries.Count(entry => entry.Policy is { Result: false })),
                ("lastFailedGates", runtime.Entries.LastOrDefault(entry => entry.Policy is not null)?.Policy?.FailedGates.ToString()),
                ("animationFramesPerSecond", OverlayEditorLiveDiagnostics.AnimationFramesPerSecond()),
                ("renderSucceeded", rendering.Succeeded), ("renderFailed", rendering.Failed),
                ("lastRenderAttemptFailed", rendering.LastAttemptFailed), ("lastRenderFailureStage", rendering.FailureStage?.ToString()),
                ("lastRenderExceptionType", rendering.ExceptionType), ("lastRenderHResult", rendering.HResult),
                ("observationEnabled", OverlayEditorLiveDiagnostics.Enabled));
        }

        private DiagnosticResult Widget()
        {
            if (Existing<IOverlayService>() is not { } editor) return Missing();
            var kind = FeatureId[7..];
            var overlays = editor.Overlays;
            var mandatory = kind == OverlayLockWidget.Kind;
            var applicable = mandatory ? overlays.ToArray()
                : overlays.Where(overlay => overlay.Settings.Widgets.Any(widget => widget.Kind == kind)).ToArray();
            var status = applicable.Length == 0 ? DiagnosticStatus.Disabled
                : applicable.Any(overlay => editor.GetState(overlay.Id).IsError) ? DiagnosticStatus.Error
                : applicable.All(overlay => !overlay.Settings.Enabled) ? DiagnosticStatus.Disabled
                : applicable.Any(overlay => editor.GetState(overlay.Id).IsVisible || editor.GetState(overlay.Id).Previewing)
                    ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting;
            var facts = new List<(string, object?)>
            {
                ("configuredWindows", applicable.Length), ("enabledWindows", applicable.Count(overlay => overlay.Settings.Enabled)),
                ("visibleWindows", applicable.Count(overlay => editor.GetState(overlay.Id).IsVisible)),
                ("instances", mandatory ? applicable.Length : applicable.Sum(overlay => overlay.Settings.Widgets.Count(widget => widget.Kind == kind))),
                ("mandatoryControl", mandatory), ("invalidTriggerRules", applicable.Count(overlay => overlay.Settings.TriggerRules is { } rules && !OverlayTriggerRules.Valid(rules))),
            };
            if (kind is "abyss-points" or "abyss-points-hour")
            {
                var tracker = Existing<UnifiedLootTrackerService>();
                var source = Existing<INetworkAbyssSource>() ?? Existing<NetworkLootService>();
                var now = DateTimeOffset.UtcNow;
                var state = tracker?.OverlayState;
                var session = state is null ? null : OverlayEditorPresentation.CurrentSession(state, now);
                var snapshot = source?.AbyssSnapshot;
                var own = source?.OwnCharacter;
                var available = tracker?.SourceAvailable == true && state?.TrackingAvailable == true
                    && source?.Running == true && own is not null;
                var pointsKnown = session is { AbyssPoints: >= 0 };
                var qualified = available && snapshot is { AbyssPointGainsQualified: true, FormatRejected: false, Sequence: > 0 }
                    && ReferenceEquals(snapshot.Character, own)
                    && snapshot.At is { } latest && latest != default && latest <= now
                    && (snapshot.AbyssPointBalanceObservedAt ?? snapshot.At) is { } observed
                    && observed != default && observed <= latest
                    && session?.TimelineEvents.LastOrDefault(row => row.Kind == LootTrackerTimelineEventKind.Availability
                        && row.Metric == LootTrackerTimelineMetric.AbyssPoints)?.Available == true;
                var rateAvailable = pointsKnown && session!.Elapsed > TimeSpan.Zero;
                facts.AddRange([("sourceAvailable", available), ("qualified", qualified), ("pointsKnown", pointsKnown),
                    ("hourlyRateAvailable", rateAvailable), ("trackingEnabled", Settings?.LootTrackingEnabled),
                    ("apBalanceObservedAtUtc", snapshot?.AbyssPointBalanceObservedAt?.ToUniversalTime())]);
                var channelDisabled = session is null
                    ? Settings?.AbyssTrackingEnabled == false && Settings?.MonsterLootTrackingEnabled == false
                    : (session.Kind == LootTrackerSessionKind.Abyss ? Settings?.AbyssTrackingEnabled : Settings?.MonsterLootTrackingEnabled) == false;
                status = Settings?.LootTrackingEnabled == false || channelDisabled || status == DiagnosticStatus.Disabled
                    ? DiagnosticStatus.Disabled : status == DiagnosticStatus.Error || tracker?.StatusIsError == true ? DiagnosticStatus.Error
                    : tracker is null || source is null ? DiagnosticStatus.Unavailable
                    : status != DiagnosticStatus.Healthy || !qualified || !pointsKnown
                        || kind == "abyss-points-hour" && !rateAvailable ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy;
            }
            if (kind is "bound-kina" or "bound-kina-hour")
            {
                // A rendered example or an unknown live value does not qualify the income source.
                var settings = Settings;
                var tracker = Existing<UnifiedLootTrackerService>();
                var source = Existing<INetworkAbyssSource>() ?? Existing<NetworkLootService>();
                var farm = Existing<INetworkFarmSource>() ?? Existing<NetworkLootService>();
                var now = DateTimeOffset.UtcNow;
                var state = tracker?.OverlayState;
                var session = state is null ? null : OverlayEditorPresentation.CurrentSession(state, now);
                var abyss = session?.Kind == LootTrackerSessionKind.Abyss;
                var own = abyss ? source?.OwnCharacter : farm?.OwnCharacter;
                var snapshot = source?.AbyssSnapshot;
                var daily = farm?.DailyMonsterKinaSnapshot;
                var sourceAvailable = tracker?.SourceAvailable == true && state?.TrackingAvailable == true
                    && (abyss ? source?.Running : farm?.Running) == true && own is not null;
                var boundKnown = session is { KinaBound: >= 0 };
                var abyssQualified = abyss && snapshot is { BoundKinaGainsQualified: true, FormatRejected: false, Sequence: > 0 }
                    && ReferenceEquals(snapshot.Character, own)
                    && snapshot.At is { } latest && latest != default && latest <= now
                    && snapshot.BoundKinaGainsObservedAt is { } observed && observed != default && observed <= latest;
                var dailyQualified = !abyss && tracker?.DailyMonsterKinaConfirmed == true
                    && daily is { Total: >= 0, Sequence: > 0 } && ReferenceEquals(daily.Character, own)
                    && daily.At is { } dailyAt && dailyAt != default && dailyAt <= now
                    && LootFarmDay.Get(dailyAt) == LootFarmDay.Get(now);
                var qualified = sourceAvailable && (abyssQualified || dailyQualified)
                    && session?.TimelineEvents.LastOrDefault(row => row.Kind == LootTrackerTimelineEventKind.Availability
                        && row.Metric == LootTrackerTimelineMetric.KinaBound)?.Available == true;
                var rateAvailable = boundKnown && session!.Elapsed > TimeSpan.Zero;
                facts.AddRange([("sourceAvailable", sourceAvailable), ("qualified", qualified), ("boundKnown", boundKnown),
                    ("hourlyRateAvailable", rateAvailable), ("trackingEnabled", settings?.LootTrackingEnabled),
                    ("abyssTrackingEnabled", settings?.AbyssTrackingEnabled), ("pveTrackingEnabled", settings?.MonsterLootTrackingEnabled),
                    ("boundSource", session is null ? null : abyss ? "abyss-wallet" : "daily-monster"),
                    ("dailyKinaConfirmed", tracker?.DailyMonsterKinaConfirmed)]);
                var channelDisabled = session is null
                    ? settings?.AbyssTrackingEnabled == false && settings?.MonsterLootTrackingEnabled == false
                    : (abyss ? settings?.AbyssTrackingEnabled : settings?.MonsterLootTrackingEnabled) == false;
                status = settings?.LootTrackingEnabled == false
                    || channelDisabled || status == DiagnosticStatus.Disabled
                    ? DiagnosticStatus.Disabled : status == DiagnosticStatus.Error || tracker?.StatusIsError == true ? DiagnosticStatus.Error
                    : tracker is null || (abyss ? (object?)source : farm) is null ? DiagnosticStatus.Unavailable
                    : status != DiagnosticStatus.Healthy || !sourceAvailable || !qualified || !boundKnown
                        || kind == "bound-kina-hour" && !rateAvailable ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy;
            }
            if (kind == "daily-gathering-limit")
            {
                var network = Existing<NetworkLootService>();
                var snapshot = network?.DailyGatheringLimit;
                facts.AddRange([("dailyLimit", DailyGatheringLimitMessage.Limit), ("dailyCount", snapshot?.Count),
                    ("observedAtUtc", snapshot?.At.ToUniversalTime()), ("sourceRunning", network?.Running),
                    ("formatRejected", snapshot is { Count: null }),
                    ("ownCharacterBound", network is null ? null : network.OwnCharacter is not null)]);
                status = status == DiagnosticStatus.Disabled || Settings?.LootTrackingEnabled == false ? DiagnosticStatus.Disabled
                    : status == DiagnosticStatus.Error || network?.StatusIsError == true ? DiagnosticStatus.Error
                    : network is null ? DiagnosticStatus.Unavailable
                    : snapshot is { Count: null } ? DiagnosticStatus.Warning
                    : status != DiagnosticStatus.Healthy || snapshot is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy;
            }
            if (kind == "abyss-points-limit")
            {
                var service = Existing<AbyssProgressService>();
                var progress = service?.ProgressSnapshot;
                var confirmed = progress?.FarmedAbyssPointsConfirmed == true;
                facts.AddRange([("limit", progress?.Cap), ("limitSource", progress?.Cap is null ? null : progress.CapFromGame ? "game" : "schedule"),
                    ("totalKnown", progress?.FarmedAbyssPoints is not null), ("totalConfirmed", confirmed),
                    ("bookingsPerBarStep", OverlayProgressPaces.BookingsPerStep),
                    ("goalReached", progress is { FarmedAbyssPoints: { } total, Cap: { } cap } ? total >= cap : null),
                    ("observedAtUtc", progress?.FarmedAbyssPointsObservedAt?.ToUniversalTime())]);
                status = Settings?.LootTrackingEnabled == false || status == DiagnosticStatus.Disabled ? DiagnosticStatus.Disabled
                    : status == DiagnosticStatus.Error || service?.StatusIsError == true ? DiagnosticStatus.Error
                    : service is null ? DiagnosticStatus.Unavailable
                    : status != DiagnosticStatus.Healthy || !confirmed ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy;
            }
            if (kind == "daily-kina")
            {
                var tracker = Existing<UnifiedLootTrackerService>();
                var state = tracker?.OverlayState;
                var now = DateTimeOffset.UtcNow;
                var known = state?.CachedDaily is { Total: >= 0 } saved && saved.ObservedAt != default
                    && saved.ObservedAt <= now && LootFarmDay.Get(saved.ObservedAt) == LootFarmDay.Get(now);
                var available = tracker?.SourceAvailable == true && state?.TrackingAvailable == true;
                var confirmed = known && available && tracker?.DailyMonsterKinaConfirmed == true;
                facts.AddRange([("currency", "bound"), ("dailyLimit", 1_000_000), ("dailyKnown", known),
                    ("bookingsPerBarStep", OverlayProgressPaces.BookingsPerStep),
                    ("goalReached", known ? state!.CachedDaily!.Total >= LootTrackerDailyKinaPresentation.DailyLimit : null),
                    ("dailyConfirmed", confirmed), ("sourceAvailable", available)]);
                status = Settings?.LootTrackingEnabled == false || Settings?.MonsterLootTrackingEnabled == false
                    || status == DiagnosticStatus.Disabled ? DiagnosticStatus.Disabled
                    : status == DiagnosticStatus.Error || tracker?.StatusIsError == true ? DiagnosticStatus.Error
                    : tracker is null ? DiagnosticStatus.Unavailable
                    : status != DiagnosticStatus.Healthy || !confirmed ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy;
            }
            return Result(status, facts.ToArray());
        }

        private DiagnosticResult Hotkeys()
        {
            if (Settings is not { } settings) return Missing();
            var service = Existing<OverlayHotkeyService>();
            var rows = OverlayHotkeys.Actions.Select(action => new
            {
                action.Id,
                Binding = settings.OverlayHotkeys.GetValueOrDefault(action.Id),
                Error = service?.Error(action.Id) is not null
            }).ToArray();
            var configured = rows.Count(row => row.Binding is not null);
            var invalid = rows.Count(row => row.Binding is { IsValid: false });
            var duplicates = rows.Where(row => row.Binding is not null).GroupBy(row => row.Binding).Sum(group => Math.Max(0, group.Count() - 1));
            var health = service?.Diagnostics;
            var facts = new List<(string, object?)>
            {
                ("knownActions", rows.Length), ("configuredActions", configured), ("invalidBindings", invalid),
                ("duplicateBindings", duplicates), ("registeredActions", health?.RegisteredActions),
                ("registrationErrors", health?.RegistrationErrors), ("attached", health?.Attached),
                ("capturingAssignment", health?.Capturing), ("disposed", health?.Disposed)
            };
            foreach (var row in rows)
            {
                facts.Add((row.Id + "Configured", row.Binding is not null));
                facts.Add((row.Id + "RegistrationError", service is null ? null : row.Error));
            }
            return Result(configured == 0 ? DiagnosticStatus.Disabled : health is null ? DiagnosticStatus.Unavailable
                : invalid > 0 || duplicates > 0 || health.RegistrationErrors > 0 || health.Disposed ? DiagnosticStatus.Error
                : !health.Attached || health.Capturing ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy, facts.ToArray());
        }

        private int RefusedRecordingWindows => (Existing<CaptureRefusals>() ?? OverlayCaptureVisibility.Refusals).Windows;

        private DiagnosticResult Overlay()
        {
            var result = OverlayState();
            // The overlay itself works, but a recording shows or misses it against the setting.
            return result.Status == DiagnosticStatus.Healthy && RefusedRecordingWindows > 0 
                ? result with { Status = DiagnosticStatus.Warning, Summary = Summary(DiagnosticStatus.Warning) } : result;
        }

        private DiagnosticResult OverlayState()
        {
            if (Settings is not { } settings) return Missing();
            var overlayId = FeatureId[8..];
            var enabled = OverlayRegistry.IsEnabled(settings, overlayId);
            var facts = new List<(string, object?)> { ("enabled", enabled), ("includedInRecordings", settings.OverlaysInRecordings),
                ("recordingSettingRefusedWindows", RefusedRecordingWindows) };
            var runtime = Existing<DiagnosticOverlayRuntime>()?.Get(overlayId);
            var age = runtime is null ? (double?)null : Math.Max(0, (DateTimeOffset.UtcNow - runtime.ObservedAt).TotalMilliseconds);
            facts.Add(("nativeVisibilityKnown", runtime is not null));
            facts.Add(("nativeVisible", runtime?.Visible)); facts.Add(("handleCreated", runtime?.HandleCreated));
            facts.Add(("disposed", runtime?.Disposed)); facts.Add(("runtimeObservedAtUtc", runtime?.ObservedAt.ToUniversalTime()));
            facts.Add(("runtimeAgeMs", age));
            var descriptor = OverlayRegistry.Get(overlayId);
            facts.Add(("freelyPositioned", descriptor.CanPlace));
            if (descriptor.CanPlace)
            {
                var layout = OverlayRegistry.ReadLayout(settings, overlayId);
                facts.Add(("scale", layout.Scale)); facts.Add(("width", layout.Width));
            }
            facts.Add(("playerTrackingRunning", Existing<MapTrackingService>()?.Running));
            MerchantOverlayHealthSnapshot? merchantHealth = null;
            bool? daevanionSourceCurrent = null;
            switch (overlayId)
            {
                case "loot":
                    facts.Add(("petBaselineAtUtc", Existing<NetworkLootService>()?.PetBaselineAt?.ToUniversalTime()));
                    facts.Add(("catalogPets", Existing<ProgressService>()?.Catalog.Pets.Count));
                    break;
                case "achievements":
                    var achievements = Existing<AchievementTrackerService>()?.Snapshot;
                    facts.Add(("trackerLive", achievements?.IsLive)); facts.Add(("trackerRows", achievements?.Rows.Length));
                    break;
                case "genus-insight":
                    // Read immutable producer/menu observations only. The display service evaluates
                    // and persists preset authority, so diagnosis must never call its Snapshot getter.
                    var genusCharacter = Existing<CharacterCombatStateService>()?.Snapshot;
                    var genusMenu = Existing<GenusMenuObservationService>()?.Snapshot;
                    var sharedGenus = Existing<INetworkGenusInsightSource>()?.GenusInsightSnapshot;
                    facts.Add(("combatPetSourceStatus", genusCharacter is null ? null : EnumValue(genusCharacter.Pets.Status)));
                    if (genusCharacter is not null)
                        genusCharacter = GenusInsightStateService.ForGenusSource(genusCharacter, sharedGenus);
                    if (genusCharacter?.Pets.Value is { } genusValue && genusMenu?.ViewedPreset is { } viewed)
                        genusCharacter = genusCharacter with { Pets = genusCharacter.Pets with
                            { Value = genusValue with { SelectedGenusPanel = viewed } } };
                    var genusSource = genusCharacter is null ? null : GenusInsightProjection.Create(genusCharacter);
                    facts.Add(("presentationServiceAvailable", Existing<GenusInsightStateService>() is not null));
                    facts.Add(("sharedSourceAvailable", sharedGenus is not null));
                    facts.Add(("sharedSourceFresh", sharedGenus?.Domain.IsFresh));
                    facts.Add(("sharedSourceStatus", sharedGenus is null ? null : EnumValue(sharedGenus.Domain.Status)));
                    var genusChecks = Existing<GenusMenuObservationService>()?.Health;
                    facts.Add(("menuChecks", genusChecks?.Checks)); facts.Add(("menuChecksFound", genusChecks?.Found));
                    facts.Add(("menuGlyphsWithoutWheel", genusChecks?.GlyphsWithoutWheel));
                    facts.Add(("menuLastFoundStage", genusChecks?.LastFoundStage));
                    facts.Add(("menuBridgedFrames", genusChecks?.Bridged)); facts.Add(("menuSelectionsLost", genusChecks?.Lost));
                    facts.Add(("menuLastLostPart", genusChecks?.LastLostStage));
                    facts.Add(("rollsShownAtOnce", genusChecks?.RollsAtOnce)); facts.Add(("rollsAfterNewPicture", genusChecks?.RollsAfterPicture));
                    facts.Add(("dockedToGameList", settings.GenusInsightOverlayDocked)); facts.Add(("wishColumnEnabled", settings.GenusInsightOverlayWishes)); facts.Add(("menuUiScale", genusChecks?.UiScale));
                    facts.Add(("menuWindowWidth", genusChecks?.Width)); facts.Add(("menuWindowHeight", genusChecks?.Height));
                    return GenusInsightOverlaySnapshot(enabled, runtime, genusSource, genusMenu, DateTimeOffset.UtcNow, facts);
                case "boss":
                    var bosses = Existing<BossRushService>()?.OverlaySpawns;
                    facts.Add(("upcomingBossRows", bosses?.Count)); facts.Add(("cachedBossRows", bosses?.Count(boss => boss.Cached)));
                    break;
                case "leveling":
                    facts.Add(("activeLevelingRoute", Existing<MapTargetsService>()?.ActiveLevelingRouteId is not null));
                    facts.Add(("progressionEnabled", settings.ProgressionEnabled));
                    break;
                case "alerts":
                    facts.Add(("catalogTimers", Existing<AlertsService>()?.EventTimers.Count));
                    facts.Add(("explicitTimerSelection", settings.TimerOverlayTimerIds?.Length));
                    break;
                case "notifications":
                    var alerts = Existing<AlertsService>()?.Items;
                    facts.Add(("enabledReminders", alerts?.Count(alert => alert.Enabled)));
                    facts.Add(("soundReminders", alerts?.Count(alert => alert.Enabled && alert.PlaySound)));
                    break;
                case "event-timeline":
                    facts.Add(("catalogTimers", Existing<AlertsService>()?.EventTimers.Count));
                    facts.Add(("bossTimers", Existing<BossRushService>()?.Schedule.Count));
                    facts.Add(("hours", settings.EventTimelineHours));
                    break;
                case "map":
                    facts.Add(("mapFound", Existing<MapTrackingService>()?.Found));
                    facts.Add(("positionAvailable", Existing<MapTrackingService>()?.Position is not null));
                    facts.Add(("showRoutes", settings.ShowRoutesInGame));
                    break;
                case "merchant":
                    var merchant = Existing<MerchantService>();
                    var offers = merchant?.Snapshot;
                    facts.Add(("serviceAvailable", merchant is not null));
                    facts.Add(("hasOfferSnapshot", offers is not null));
                    facts.Add(("petRowCount", merchant?.Rows.Count));
                    facts.Add(("offers", offers?.Offers.Count));
                    facts.Add(("lastOfferAtUtc", offers?.At.ToUniversalTime()));
                    facts.Add(("shopOpen", Existing<MerchantShopPresence>()?.IsOpen));
                    // Read already collected anonymous state; never create a Form or start a source.
                    merchantHealth = (Existing<MerchantOverlayHealth>() ?? MerchantOverlayForm.Health).Snapshot();
                    break;
                case "daevanion":
                    var daevanion = Existing<DaevanionService>();
                    var boardObservation = daevanion?.Snapshot;
                    daevanionSourceCurrent = daevanion is null ? null
                        : boardObservation is not null && daevanion.CanPresent(boardObservation);
                    // A publication can replace the reference during its guard. As in the UI,
                    // retry current evidence once rather than report a stale local reference.
                    if (daevanionSourceCurrent == false && daevanion?.Snapshot is { } replacement
                        && !ReferenceEquals(boardObservation, replacement))
                    {
                        boardObservation = replacement;
                        daevanionSourceCurrent = daevanion.CanPresent(replacement);
                    }
                    facts.Add(("boardObservationAvailable", boardObservation is not null));
                    facts.Add(("boardSourceCurrent", daevanionSourceCurrent));
                    facts.Add(("boardRecognitionStatus", daevanion?.Status));
                    DaevanionRecognitionDiagnosticFacts.Append(facts, daevanion?.RecognitionDiagnostics);
                    DaevanionPresentationDiagnosticFacts.Append(facts, daevanion?.AnimationDiagnostics);
                    facts.Add(("boardSourceStatus", Existing<CharacterCombatStateService>() is { } character ? EnumValue(character.Snapshot.ActivatedBoards.Status) : null));
                    break;
            }
            if (merchantHealth is not null)
                return MerchantOverlaySnapshot(enabled, runtime, merchantHealth, DateTimeOffset.UtcNow, facts);
            var status = !enabled ? DiagnosticStatus.Disabled : runtime is null ? DiagnosticStatus.Waiting
                : runtime.Disposed ? DiagnosticStatus.Error : age > 5000 ? DiagnosticStatus.Warning : DiagnosticStatus.Healthy;
            if (overlayId == "daevanion" && status == DiagnosticStatus.Healthy
                && (daevanionSourceCurrent != true || settings.DaevanionNodeContentVisible && runtime?.Visible != true))
                status = DiagnosticStatus.Waiting;
            return Result(status, facts.ToArray());
        }
    }
}
