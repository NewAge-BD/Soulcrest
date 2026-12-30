using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Soulcrest.App.Capture;
using Soulcrest.App.Network;
using Soulcrest.App.Overlay;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.Core.GenusInsight;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

/// <summary>
/// Anonymous projections of existing host state. The supplied provider must only return already
/// constructed instances (DiagnosticServiceRegistry); diagnosis must never resolve the live DI container.
/// No contributor starts a source, refreshes a store or serializes a production snapshot.
/// </summary>
public static class DiagnosticContributors
{
    internal static DiagnosticResult CraftingStockState(CraftingStockSnapshot snapshot, DateTimeOffset now)
    {
        ImmutableArray<NetworkStockScope> scopes = snapshot.Scopes.IsDefault ? [] : snapshot.Scopes;
        var status = snapshot.StorageError is not null ? DiagnosticStatus.Error
            : !snapshot.Available ? DiagnosticStatus.Waiting
            : snapshot.IsFresh && snapshot.IsComplete ? DiagnosticStatus.Healthy : DiagnosticStatus.Warning;
        return AnonymousState("crafting-stock", status, now,
            ("profileBound", snapshot.Available), ("fresh", snapshot.IsFresh), ("complete", snapshot.IsComplete),
            ("effectiveItemKinds", snapshot.EffectiveItems.Count), ("observedItemKinds", snapshot.ObservedItems.Count),
            ("observedMinimumItemKinds", snapshot.ObservedMinimumItems.Count), ("manualItemKinds", snapshot.ManualItems.Count),
            ("manualOverrideItemKinds", snapshot.EffectiveItems.Count(row => row.Value.Origin == StockOrigin.ManualOverride)),
            ("legacyManualItemKinds", snapshot.EffectiveItems.Count(row => row.Value.Origin == StockOrigin.LegacyManual)),
            ("freshItemKinds", snapshot.EffectiveItems.Count(row => row.Value.Freshness == StockFreshness.Fresh)),
            ("historicalItemKinds", snapshot.EffectiveItems.Count(row => row.Value.Freshness == StockFreshness.Historical)),
            ("scopeCount", scopes.Length), ("knownScopeCount", scopes.Count(scope => scope.Completeness is StockCompleteness.Partial or StockCompleteness.Complete)),
            ("completeScopeCount", scopes.Count(scope => scope.Completeness == StockCompleteness.Complete)),
            ("bagScopeKnown", scopes.Any(scope => scope.Scope == StockScope.Bag && scope.Completeness is StockCompleteness.Partial or StockCompleteness.Complete)),
            ("characterStorageScopeKnown", scopes.Any(scope => scope.Scope == StockScope.CharacterStorage && scope.Completeness is StockCompleteness.Partial or StockCompleteness.Complete)),
            ("serverStorageScopeKnown", scopes.Any(scope => scope.Scope == StockScope.ServerStorage && scope.Completeness is StockCompleteness.Partial or StockCompleteness.Complete)),
            ("storageError", snapshot.StorageError is not null));
    }

    internal static DiagnosticResult ResourceMapLinksState(ResourceMapSources sources, AppSettings settings,
        bool serviceAvailable, bool dialogOpen, DateTimeOffset now)
    {
        var defaults = settings.ResourceMapDefaultSelection;
        return AnonymousState("resource-map-links", sources.UnavailableMaps.Length > 0 ? DiagnosticStatus.Warning
            : sources.ItemCount == 0 ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy, now,
            ("serviceAvailable", serviceAvailable), ("sourceItemKinds", sources.ItemCount),
            ("unavailableMapCount", sources.UnavailableMaps.Length),
            ("defaultWorldmap", defaults.Worldmap), ("defaultMinimap", defaults.Minimap), ("defaultSoulcrest", defaults.Soulcrest),
            ("dontShowAgain", settings.ResourceMapDontShowAgain), ("targetedItemKinds", settings.TargetedResourceMapItems.Length),
            ("dialogOpen", dialogOpen));
    }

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

    private static DiagnosticResult AnonymousState(string id, DiagnosticStatus status, DateTimeOffset now,
        params (string Key, object? Value)[] facts) => new(id, status, now.ToUniversalTime(), status switch
        {
            DiagnosticStatus.Healthy => "Zustand verfügbar, keine Auffälligkeit erkannt.",
            DiagnosticStatus.Warning => "Unvollständige oder veraltete Daten; Details prüfen.",
            DiagnosticStatus.Error => "Ein Fehler wurde erkannt; Details prüfen.",
            DiagnosticStatus.Disabled => "Diese Funktion ist ausgeschaltet.",
            _ => "Die Funktion wartet auf passende Daten."
        }, new ReadOnlyDictionary<string, object?>(facts.ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal)));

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
        facts["viewedPresetKnown"] = presetKnown;
        facts["liveDisplayAllowed"] = allowed;
        facts["slots"] = board?.Slots.Count;
        facts["confirmedSlots"] = confirmed;
        for (byte rank = 1; rank <= GenusInsightOverlaySpectrum.RankCount; rank++)
        {
            facts[$"spectrum{GenusInsightPresentation.RankName(rank)}Slots"] =
                board?.Slots.Count(slot => slot.IsCurrent && new GenusInsightOverlaySpectrum(slot).Interval(rank) is not null);
        }
        return new("overlay-genus-insight", status, now.ToUniversalTime(), status switch
        {
            DiagnosticStatus.Healthy => "Zustand verfügbar, keine Auffälligkeit erkannt.",
            DiagnosticStatus.Warning => "Unvollständige oder veraltete Daten; Details prüfen.",
            DiagnosticStatus.Error => "Ein Fehler wurde erkannt; Details prüfen.",
            DiagnosticStatus.Disabled => "Diese Funktion ist ausgeschaltet.",
            _ => "Die Funktion wartet auf passende Daten."
        }, new ReadOnlyDictionary<string, object?>(facts));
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
        return new("overlay-merchant", status, now.ToUniversalTime(), status switch
        {
            DiagnosticStatus.Healthy => "Zustand verfügbar, keine Auffälligkeit erkannt.",
            DiagnosticStatus.Warning => "Unvollständige oder veraltete Daten; Details prüfen.",
            DiagnosticStatus.Error => "Ein Fehler wurde erkannt; Details prüfen.",
            DiagnosticStatus.Disabled => "Diese Funktion ist ausgeschaltet.",
            _ => "Die Funktion wartet auf passende Daten."
        }, new ReadOnlyDictionary<string, object?>(facts));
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

    /// <summary>A total from history that is still loading or damaged is not a healthy one.</summary>
    internal static DiagnosticStatus LootTotalsStatus(LootTrackerSnapshot snapshot, bool statusIsError) =>
        statusIsError ? DiagnosticStatus.Error : snapshot.At is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy;

    internal static DiagnosticResult LootSessionSnapshot(LootTrackerSnapshot snapshot, bool sourceAvailable,
        bool statusError, long? itemThreshold, long automaticallyDeleted, bool cleanupIncomplete, DateTimeOffset now,
        bool? trackingEnabled, bool? waitingForWorldContext = null, LootRecordingFaultSnapshot? recordingFault = null)
    {
        var sessions = snapshot.Sessions;
        var age = snapshot.At is { } observed ? now - observed : (TimeSpan?)null;
        var fresh = age is { } elapsed ? elapsed >= TimeSpan.Zero && elapsed <= TimeSpan.FromSeconds(5) : (bool?)null;
        var status = statusError || cleanupIncomplete || recordingFault is not null ? DiagnosticStatus.Error
            : trackingEnabled == false ? DiagnosticStatus.Disabled
            : trackingEnabled is null || !sourceAvailable || fresh != true || itemThreshold is null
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
                ["idlePauseSeconds"] = LootTrackerPresentation.IdlePauseSeconds,
                ["idleCloseSeconds"] = LootTrackerPresentation.IdleCloseSeconds,
                ["smallSessionItemThreshold"] = itemThreshold is { } threshold ? LootTrackerSessionSize.NormalizeItemThreshold(threshold) : null,
                ["automaticSmallSessionDeletionEnabled"] = itemThreshold is { } configured ? configured > 0 : null,
                ["automaticallyDeletedSmallSessions"] = Math.Max(0, automaticallyDeleted),
                ["smallSessionCleanupIncomplete"] = cleanupIncomplete,
                ["abyssSessionsExcludedFromIdleAndAutomaticDeletion"] = true,
                ["observedAtUtc"] = snapshot.At?.ToUniversalTime(),
                ["recordingFaultPresent"] = recordingFault is not null,
                ["recordingFaultAtUtc"] = recordingFault?.At.ToUniversalTime(),
                ["recordingFaultStage"] = recordingFault?.Stage.ToString(),
                ["recordingFaultKind"] = recordingFault?.Kind.ToString(),
                ["recordingFaultExceptionType"] = recordingFault?.ExceptionType,
                ["recordingFaultHResult"] = recordingFault?.HResult
            }));
    }

    internal static DiagnosticResult CaptureSnapshot(GameCaptureService.CaptureDiagnostics capture,
        bool? mapTrackingEnabled, bool? borderSuppressed, DateTimeOffset now, bool? borderSuppressionSupported = null,
        string? borderPermission = null)
    {
        var stage = DiagnosticSupportProbe.CaptureStage(capture.Stage);
        var method = DiagnosticSupportProbe.CaptureMethod(capture.Method);
        var color = DiagnosticSupportProbe.CaptureColor(capture);
        DateTimeOffset? since = capture.StageSince == default ? null : new DateTimeOffset(capture.StageSince.ToUniversalTime());
        var elapsed = since is { } started ? Math.Max(0, (now - started).TotalMilliseconds) : (double?)null;
        var stalled = stage != "ready" && elapsed > 5000;
        DateTimeOffset? lastAt = capture.LastFrameAt is { } last ? new DateTimeOffset(last.ToUniversalTime()) : null;
        var frameAge = lastAt is { } at ? (now - at).TotalMilliseconds : (double?)null;
        var fresh = frameAge is >= 0 and < 5000;
        var status = mapTrackingEnabled == false && capture.Grabs == 0 ? DiagnosticStatus.Disabled
            : stalled || capture.LastProblem is not null || stage == "unknown" || method == "unknown" ? DiagnosticStatus.Warning
            : fresh ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting;
        // Only implementation-owned permission values may reach an exported report.
        var permission = borderPermission is "unsupported" or "DeniedBySystem" or "NotDeclaredByApp" or "DeniedByUser"
            or "UserPromptRequired" or "Allowed" ? borderPermission : null;
        return new("capture", status, now.ToUniversalTime(), stalled
            ? "Die Bildaufnahme wartet länger als fünf Sekunden auf die Verarbeitung."
            : status switch
            {
                DiagnosticStatus.Warning => "Unvollständige oder veraltete Daten; Details prüfen.",
                DiagnosticStatus.Disabled => "Diese Funktion ist ausgeschaltet.",
                DiagnosticStatus.Healthy => "Zustand verfügbar, keine Auffälligkeit erkannt.",
                _ => "Die Funktion wartet auf passende Daten."
            }, new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>
            {
                ["method"] = method, ["windowCapture"] = method == "wgc-window", ["stage"] = stage,
                ["stageSinceUtc"] = since, ["stageElapsedMs"] = elapsed, ["stageStalled"] = stalled,
                ["framesArrived"] = capture.FramesArrived, ["lastFrameAtUtc"] = lastAt, ["fresh"] = fresh,
                ["grabs"] = capture.Grabs, ["gdiFallbacks"] = capture.GdiFallbacks, ["busyFrames"] = capture.BusyFrames,
                ["problemReported"] = capture.LastProblem is not null, ["regionConfigured"] = capture.Bounds is not null,
                ["captureWidth"] = capture.Bounds?.Width, ["captureHeight"] = capture.Bounds?.Height,
                ["colorMode"] = color.Mode, ["sdrWhiteNits"] = color.SdrWhiteNits,
                ["borderSuppressed"] = borderSuppressed, ["borderSuppressionSupported"] = borderSuppressionSupported,
                ["borderPermission"] = permission
            }));
    }

    public static IReadOnlyList<IDiagnosticContributor> Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return DiagnosticFeatureCatalog.All.Select(feature => feature.Group).Distinct(StringComparer.Ordinal)
            .Select(group => (IDiagnosticContributor)new GroupContributor(services, group)).ToArray();
    }

    private sealed class GroupContributor(IServiceProvider services, string group) : IDiagnosticContributor
    {
        public IReadOnlySet<string> FeatureIds { get; } = DiagnosticFeatureCatalog.All
            .Where(feature => feature.Group == group).Select(feature => feature.Id).ToHashSet(StringComparer.Ordinal);

        public DiagnosticResult Collect(string featureId)
        {
            if (!FeatureIds.Contains(featureId)) throw new ArgumentException("Unknown diagnostic feature.", nameof(featureId));
            return new Reader(services, featureId).Collect();
        }
    }

    private sealed class Reader(IServiceProvider services, string id)
    {
        private T? Existing<T>() where T : class => services.GetService(typeof(T)) as T;
        private AppSettings? Settings => Existing<SettingsService>()?.Current;

        private DiagnosticResult Result(DiagnosticStatus status, params (string Key, object? Value)[] facts) =>
            new(id, status, DateTimeOffset.UtcNow, status switch
            {
                DiagnosticStatus.Healthy => "Zustand verfügbar, keine Auffälligkeit erkannt.",
                DiagnosticStatus.Warning => "Unvollständige oder veraltete Daten; Details prüfen.",
                DiagnosticStatus.Error => "Ein Fehler wurde erkannt; Details prüfen.",
                DiagnosticStatus.Disabled => "Diese Funktion ist ausgeschaltet.",
                DiagnosticStatus.Waiting => "Die Funktion wartet auf passende Daten.",
                _ => "Für diese Funktion ist noch kein laufender Dienst verfügbar."
            }, new ReadOnlyDictionary<string, object?>(facts.ToDictionary(fact => fact.Key,
                fact => fact.Value is double number && !double.IsFinite(number) ? null : fact.Value, StringComparer.Ordinal)));

        private DiagnosticResult Missing() => Result(DiagnosticStatus.Unavailable, ("serviceAvailable", false));
        private static string EnumValue<T>(T value) where T : struct, Enum => Enum.IsDefined(value) ? value.ToString() : "Unknown";
        private static string Language(string? value) => value is "en" or "de" or "auto" or "" ? value : "other";
        private static DiagnosticStatus DomainStatus<T>(NetworkCombatDomain<T> domain) where T : class => domain.Status switch
        {
            NetworkCombatSourceStatus.Conflict => DiagnosticStatus.Error,
            NetworkCombatSourceStatus.Stale or NetworkCombatSourceStatus.Partial => DiagnosticStatus.Warning,
            NetworkCombatSourceStatus.Complete when domain.IsFresh && domain.Value is not null => DiagnosticStatus.Healthy,
            _ => DiagnosticStatus.Waiting
        };
        private DiagnosticResult Domain<T>(NetworkCombatDomain<T> domain, params (string, object?)[] facts) where T : class =>
            Result(DomainStatus(domain), [("sourceStatus", EnumValue(domain.Status)), ("fresh", domain.IsFresh),
                ("hasValue", domain.Value is not null), ("observedAtUtc", domain.ObservedAt?.ToUniversalTime()), .. facts]);

        public DiagnosticResult Collect() => id switch
        {
            "system" => System(), "settings-storage" => Storage(), "ui" => Ui(), "app-themes" => AppThemes(), "updates" => Updates(),
            "network" => Network(), "capture" => Capture(),
            "map" => Map(), "navigation" or "routes" or "map-leveling" => Navigation(),
            "pets" => Pets(), "dungeon-pets" => DungeonPets(), "exploration" => Exploration(), "merchant" => Merchant(),
            "boss-rush" => Bosses(), "alerts" => Alerts(),
            "loot-market" => Market(), "loot-alerts" => DropAlerts(),
            "loot-killfeed" => KillFeed(), "loot-abyss" => Abyss(),
            "loot-pve" or "loot-lifeskill" or "loot-sessions" or "loot-statistics" => Loot(),
            "combat-arcana" or "combat-skill-planner" => Existing<ArcanaDraft>() is not { } draft ? Missing() : draft.Health is { } health
                ? Result(health.Valid ? DiagnosticStatus.Healthy : DiagnosticStatus.Warning,
                    ("cards", health.Cards), ("skills", health.Skills), ("skillTexts", Soulcrest.Core.Combat.SkillInfoCatalog.Default.Described), ("goals", health.Goals), ("elapsedMs", health.ElapsedMs),
                    ("manualClass", draft.Selection.Length > 0), ("automaticSkillSlots", draft.HasAutomaticSlots), ("panelOverlay", draft.PanelOverlayEnabled),
                    ("liveGearMode", draft.UseLiveGear), ("liveGearKnown", draft.LiveGear is not null), ("liveCalculated", draft.LiveSolution is not null), ("liveIncomplete", draft.LiveProblem is not null),
                    ("liveGearSkills", draft.LiveGear?.Gear.Count), ("ownedArcanaCards", draft.LiveGear?.Cards.Count(c => !c.Unread)), ("unreadWornCards", draft.LiveGear?.Cards.Count(c => c.Unread)), ("allOwnedCardsKnown", draft.LiveGear?.AllCards), ("ownLiveTargets", draft.HasLiveInputs), ("freedLiveSlots", draft.LiveGear?.FreeSlots), ("remainingLiveCards", draft.LiveRemaining.Sum(c => c.Value.Length)), ("chosenLiveCards", Enum.GetValues<Soulcrest.Core.Combat.ArcanaCard>().Count(c => draft.LiveCard(c) is not null)), ("liveCardLevelsKnown", draft.LiveGear?.Cards.Count(c => c.Enchant is not null)), ("chosenLiveSets", Enum.GetValues<Soulcrest.Core.Combat.ArcanaCard>().Count(c => draft.LiveSet(c) is not null)), ("limitedLiveSkills", draft.LiveLimits.Count), ("plannedRerolls", draft.LiveSolution?.Rerolls.Values.Sum(p => p.Count)),
                    ("panelStage", draft.PanelHealth?.Stage), ("panelReads", draft.PanelHealth?.Reads),
                    ("panelRows", draft.PanelHealth?.Rows), ("panelLevelsRead", draft.PanelHealth?.Levels),
                    ("panelMisses", draft.PanelHealth?.Misses), ("panelWidth", draft.PanelHealth?.Width),
                    ("panelHeight", draft.PanelHealth?.Height),
                    ("targetBuildShown", draft.ShowTargetBuild), ("wornSetsDetected", Enum.GetValues<Soulcrest.Core.Combat.ArcanaCard>().Count(card => draft.WornSet(card) != null)), ("arcanaSetsKnown", draft.OwnLoadouts?.Sets.Count), ("activeArcanaSet", draft.OwnLoadouts?.Active), ("shownArcanaSet", draft.ShownLoadout),
                    ("heldSoulbinds", draft.Build.Held?.Values.Sum(h => h?.Count(id => id > 0) ?? 0) ?? 0), ("wornCards", draft.Match?.Cards), ("wornSkillsKept", draft.Match?.Kept), ("wornSkillsCompared", draft.Match?.Lines),
                    ("ownPlan", draft.PresetProfile is not null), ("presets", draft.Presets.Count), ("enteredCooldowns", draft.Cooldowns.Count), ("ownCooldownReduction", draft.CooldownReduction is not null), ("stigmaSkills", Soulcrest.Core.Combat.StigmaCatalog.Default.Skills.Count),
                    ("ownStigmaLevels", draft.OwnStigma?.Count), ("ownStigmaShards", draft.OwnStigmaShards), ("stigmaTargets", draft.StigmaTargets.Count), ("stigmaShards", draft.StigmaShards), ("presetChanged", draft.PresetChanged))
                : Result(DiagnosticStatus.Waiting, ("calculated", false)),
            "character" => Character(), "combat-skills" => Skills(),
            "crafting-calculator" or "crafting-dependency-map" => Crafting(),
            "item-name-colors" => ItemNameColors(),
            "combat-board-planner" => BoardPlanner(),
            "combat-top-gear" => TopGear(),
            "combat-daevanion" => Daevanion(), "combat-genus-insight" => Genus(),
            "combat-genus-favorites" => GenusInsightFavoriteDiagnostics.Capture(Existing<GenusInsightFavoriteService>(), DateTimeOffset.UtcNow),
            "combat-achievements" => Achievements(), "combat-pantheon" => Pantheon(),
            "combat-pantheon-planner" => PantheonPlanner(),
            "combat-stat-overview" or "combat-wings" or "combat-gear" or "combat-pets" or "combat-titles" => Combat(),
            "overlay-editor" => Editor(), "overlay-hotkeys" => Hotkeys(),
            _ when id.StartsWith("widget-", StringComparison.Ordinal) => Widget(),
            _ when id.StartsWith("overlay-", StringComparison.Ordinal) => Overlay(),
            _ => throw new InvalidOperationException("Diagnostic feature has no implementation.")
        };

        private DiagnosticResult AppThemes()
        {
            var settings = Existing<SettingsService>();
            if (settings is null) return Missing();
            var runtime = Existing<AppThemeRuntime>()?.Snapshot;
            var selected = AppThemeDefinition.NormalizeId(settings.Current.AppTheme);
            var status = settings.AppThemeSaveError is not null || runtime?.NativeError is not null || runtime?.WebError is not null
                ? DiagnosticStatus.Error
                : runtime is not null && runtime.RequestedId == selected && runtime.NativeAppliedId == selected && runtime.WebAppliedId == selected
                    ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting;
            return Result(status, ("selectedThemeId", selected), ("requestedThemeId", runtime?.RequestedId),
                ("nativeAppliedThemeId", runtime?.NativeAppliedId), ("webAppliedThemeId", runtime?.WebAppliedId),
                ("applicationObservedAtUtc", runtime?.AppliedAtUtc), ("saveError", settings.AppThemeSaveError),
                ("nativeError", runtime?.NativeError), ("webError", runtime?.WebError),
                ("customTitleBarColorsSupported", OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)), ("mainWindowOnly", true));
        }

        private DiagnosticResult ItemNameColors()
        {
            if (Existing<SettingsService>() is null) return Missing();
            var items = ItemNamePresentation.ItemCount;
            var grades = ItemNamePresentation.GradeCount;
            return Result(items > 0 && grades == 7 ? DiagnosticStatus.Healthy : DiagnosticStatus.Warning,
                ("presentationSchema", 1), ("knownItems", items), ("knownGrades", grades),
                ("unknownItemsStayNeutral", true), ("changesBusinessRarity", false),
                ("paletteAvailable", grades == 7));
        }

        private DiagnosticResult Crafting()
        {
            var service = Existing<CraftingCalculatorService>();
            if (service is null) return Missing();
            var state = service.Snapshot;
            var proficiency = Existing<CraftingProficiencyStateService>();
            var source = proficiency?.Snapshot;
            var result = state.Result;
            var transfer = state.SelectedRecipeId is { } recipeId && service.Catalog.FindRecipe(recipeId) is { } recipe
                && Soulcrest.Core.Crafting.TransferCraftingRules.IsTransfer(service.Catalog, recipe);
            var dependencyMap = transfer ? null : CraftingDependencyMapProjection.Build(service.Catalog, state);
            var priceTradeability = service.NeededItems(state).Select(id => service.Catalog.FindItem(id)?.IsTradable).ToArray();
            var oldestPrice = state.BuyPrices.Values.Concat(state.SellPrices.Values)
                .Where(row => row.IsMarket)
                .Select(row => row.ObservedAt).Min();
            var priceAge = oldestPrice is { } pricedAt ? DateTimeOffset.UtcNow - pricedAt : (TimeSpan?)null;
            var status = state.IsError || proficiency?.StorageError is not null || state.ScenarioStorage.Error is not null ? DiagnosticStatus.Error
                : !service.Active || state.Busy || state.SelectedRecipeId is null || state.ObservedLevels.Count == 0 && state.SimulatedLevels.Count == 0
                    ? DiagnosticStatus.Waiting
                : state.PriceRefreshFailure is not null ? DiagnosticStatus.Warning
                : result?.Status == Soulcrest.Core.Crafting.CraftingPlanStatus.Complete && state.ProficiencyFresh
                    && priceAge is { } quoteAge && quoteAge >= TimeSpan.Zero && quoteAge <= ExchangeMarketCache.FetchTtl
                    && state.CalculatedAt is { } at && DateTimeOffset.UtcNow - at is { TotalSeconds: >= 0 and <= 60 } ? DiagnosticStatus.Healthy
                : DiagnosticStatus.Warning;
            // Planning may be healthy while the requested observed crafting progress still has no qualified source.
            if (id == "crafting-dependency-map" && status == DiagnosticStatus.Healthy) status = DiagnosticStatus.Warning;
            return Result(status, ("metadataBuild", service.Catalog.MetadataBuild), ("recipeCount", service.Catalog.Recipes.Length),
                ("qualifiedRecipeCount", service.Catalog.Recipes.Count(row => row.MechanicsQualified)),
                ("itemCount", service.Catalog.Items.Length), ("npcOfferCount", service.Catalog.NpcOffers.Length),
                ("profession", state.Profession), ("recipeSelected", state.SelectedRecipeId is not null),
                ("settingsFaction", string.IsNullOrWhiteSpace(state.Faction) ? null : CraftingCalculatorPresentation.Faction(state.Faction)),
                ("selectedRecipeFaction", state.SelectedRecipeId is { } factionRecipe && service.Catalog.FindRecipe(factionRecipe) is { } factionDefinition
                    ? CraftingCalculatorPresentation.Faction(factionDefinition.Faction) : null),
                ("factionCompatibleRootCount", service.Catalog.Recipes.Count(row => !service.Catalog.IsComboRecipe(row.Id)
                    && CraftingCalculatorPresentation.MatchesFaction(row.Faction, state.Faction))),
                ("calculationMode", transfer ? "transfer-costs-only" : "market-profit"),
                ("planPresentation", transfer ? "transfer-tree" : "dependency-map"),
                ("dependencyMapItems", dependencyMap?.Nodes.Length),
                ("dependencyMapEdges", dependencyMap?.Nodes.Sum(node => node.DependencyItemIds.Length)),
                ("dependencyMapTruncated", dependencyMap?.Truncated),
                ("dependencyQuantitiesKnown", dependencyMap?.QuantitiesKnown),
                ("stockCoverageSource", "manual-scenario"),
                ("stockCoveredItemKinds", dependencyMap?.Nodes.Count(node => node.IsComplete)),
                ("craftEventSourceAvailable", false), ("observedCraftLossSourceAvailable", false),
                ("transferEquipmentType", transfer ? state.Subcategory : null),
                ("transferRootCount", service.Catalog.Recipes.Count(row => !service.Catalog.IsComboRecipe(row.Id)
                    && Soulcrest.Core.Crafting.TransferCraftingRules.IsTransfer(service.Catalog, row))),
                ("transferGuaranteeSource", transfer ? Soulcrest.Core.Crafting.TransferCraftingRules.PolicyGuaranteeSource : null),
                ("ownedItemKinds", state.OwnedItems.Count),
                ("ownedEquipmentKinds", state.OwnedItems.Count(row => Soulcrest.Core.Crafting.TransferCraftingRules.IsEquipment(service.Catalog, row.Key))),
                ("targetMode", CraftingCalculatorPresentation.IsComboEquipmentTarget(service.Catalog, state.SelectedRecipeId) ? "exact-combo-output" : "starting-recipe-attempts"), ("targetAttempts", state.TargetAttempts),
                ("exactComboTarget", CraftingCalculatorPresentation.IsComboEquipmentTarget(service.Catalog, state.SelectedRecipeId)),
                ("referenceSimulation", !state.ReferenceLevels.IsEmpty), ("referenceProfessionCount", state.ReferenceLevels.Count),
                ("simulationSamples", state.SimulationSamples),
                ("requiredProfessionCount", state.RequiredProficiencyLevels.Count),
                ("scenarioStorageAvailable", state.ScenarioStorage.Available), ("scenarioStorageReadOnly", state.ScenarioStorage.IsReadOnly),
                ("scenarioStorageDirty", state.ScenarioStorage.IsDirty), ("scenarioStorageSavedAtUtc", state.ScenarioStorage.SavedAt),
                ("scenarioStorageError", state.ScenarioStorage.Error),
                ("proficiencySourceAvailable", source is not null), ("proficiencyFresh", state.ProficiencyFresh),
                ("usingSavedProficiency", state.UsingSavedProficiency), ("observedProfessionCount", state.ObservedLevels.Count),
                ("simulatedProfessionCount", state.SimulatedLevels.Count), ("proficiencyObservedAtUtc", state.ProficiencyObservedAt?.ToUniversalTime()),
                ("marketKnown", state.ServerName is not null), ("buyPriceCount", state.BuyPrices.Count),
                ("marketEligibleItemCount", priceTradeability.Count(tradable => tradable == true)),
                ("excludedNonTradableItemCount", priceTradeability.Count(tradable => tradable == false)),
                ("unknownTradeabilityItemCount", priceTradeability.Count(tradable => tradable is null)),
                ("salePriceCount", state.SellPrices.Count), ("busy", state.Busy),
                ("retainingResultDuringRefresh", state.Busy && state.Result is not null),
                ("averageFallbackPriceCount", state.BuyPrices.Values.Concat(state.SellPrices.Values)
                    .Where(row => row.Source == Soulcrest.Core.Crafting.CraftingPriceSource.ExchangeAverage).Select(row => row.ItemId).Distinct().Count()),
                ("priceRefreshFailureStage", state.PriceRefreshFailure?.Stage.ToString()),
                ("priceRefreshFailureKind", state.PriceRefreshFailure?.Kind.ToString()),
                ("priceRefreshHttpStatus", state.PriceRefreshFailure?.HttpStatus),
                ("priceRefreshRetryAtUtc", state.PriceRefreshFailure?.RetryAt?.ToUniversalTime()),
                ("calculationFailureStage", state.CalculationFailure?.Stage.ToString()),
                ("calculationFailureKind", state.CalculationFailure?.Kind.ToString()),
                ("requiredPriceCount", state.RequiredPriceCount), ("oldestPriceObservedAtUtc", oldestPrice?.ToUniversalTime()),
                ("oldestPriceAgeSeconds", priceAge?.TotalSeconds),
                ("active", service.Active), ("calculatedAtUtc", state.CalculatedAt?.ToUniversalTime()),
                ("calculationStatus", result?.Status.ToString()), ("calculationIssueCount", result?.Issues.Length),
                ("completedSimulationCount", result?.Samples), ("hasExpectedCost", result?.ExpectedCost is not null),
                ("hasP90Budget", result?.P90Cost is not null), ("hasProfit", result?.ExpectedProfit is not null),
                ("hasExactTargetOutput", result?.TargetOutput is not null),
                ("expectedOutputKinds", result?.Outputs.Length),
                ("expectedOutputQuantity", result?.Outputs.Sum(row => row.ExpectedQuantity)),
                ("hasExpectedNetRevenue", result?.ExpectedNetRevenue is not null));
        }

        private DiagnosticResult CraftingStock() => Existing<CraftingStockService>() is { } stock
            ? CraftingStockState(stock.Snapshot, DateTimeOffset.UtcNow) : Missing();

        private DiagnosticResult ResourceMapLinks()
        {
            if (Existing<ResourceMapSources>() is not { } sources || Settings is not { } settings) return Missing();
            var service = Existing<ResourceMapService>();
            return ResourceMapLinksState(sources, settings, service is not null, service?.Pending is not null, DateTimeOffset.UtcNow);
        }

        private DiagnosticResult System()
        {
            var support = DiagnosticSupportProbe.SystemFacts();
            var webViewInstalled = support.First(fact => fact.Key == "webView2RuntimeInstalled").Value as bool?;
            var monitorAvailable = support.First(fact => fact.Key == "monitorProbeAvailable").Value as bool?;
            return Result(webViewInstalled == false ? DiagnosticStatus.Error
                : webViewInstalled is null || monitorAvailable != true ? DiagnosticStatus.Warning : DiagnosticStatus.Healthy, [
                ("windowsMajor", Environment.OSVersion.Version.Major), ("windowsBuild", Environment.OSVersion.Version.Build),
                ("process64Bit", Environment.Is64BitProcess), ("processorCount", Environment.ProcessorCount),
                ("managedMemoryBytes", GC.GetTotalMemory(false)), ("settingsAvailable", Settings is not null), .. support]);
        }

        private DiagnosticResult Storage()
        {
            if (Settings is not { } settings) return Missing();
            // Existence only: no user-file contents, absolute paths or write probes enter diagnosis.
            return Result(DiagnosticStatus.Waiting, ("dataDirectoryExists", Directory.Exists(AppPaths.DataDirectory)),
                ("settingsFileExists", File.Exists(AppPaths.SettingsFile)), ("logsDirectoryExists", Directory.Exists(AppPaths.LogsDirectory)),
                ("networkPreference", settings.LootTrackingEnabled), ("mapTrackingPreference", settings.MapTrackingActive),
                ("onlineMarketPreference", settings.OnlineMarketPricesEnabled));
        }

        private DiagnosticResult Ui()
        {
            if (Settings is not { } settings) return Missing();
            var stalls = UiResponsiveness.Recent;
            var ui = Existing<UiState>();
            return Result(stalls.Any(stall => stall.At > DateTime.Now.AddMinutes(-5) && stall.Duration.TotalSeconds > 2)
                ? DiagnosticStatus.Warning : ui is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("uiLanguage", Language(settings.UiLanguage)), ("nameLanguage", Language(settings.NameLanguage)),
                ("tutorialCompleted", settings.TutorialDone), ("tutorialOpen", ui?.TutorialOpen),
                ("mapRegionConfigured", settings.MapRegion is not null), ("recentStalls", stalls.Count),
                ("mainWindowVisible", Existing<MainWindowVisibility>()?.IsVisible),
                ("deferredPageUpdates", Existing<MainWindowVisibility>()?.Deferred),
                ("gameWindowSearches", Soulcrest.App.Capture.MonitorCapture.GameWindowSearches),
                ("longestStallMs", stalls.Count == 0 ? null : stalls.Max(stall => stall.Duration.TotalMilliseconds)),
                ("mapDataAvailable", Existing<ProgressService>()?.MapDataDirectory is not null));
        }

        private DiagnosticResult Updates()
        {
            if (Existing<UpdateService>() is not { } updates) return Missing();
            return Result(updates.State == UpdateState.Failed ? DiagnosticStatus.Error
                : updates.State == UpdateState.Idle ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("state", EnumValue(updates.State)), ("checkedAtUtc", updates.CheckedAt?.ToUniversalTime()),
                ("availableVersions", updates.Available.Count), ("automaticCheck", Settings?.CheckUpdatesOnStart), ("testBuild", AppPaths.IsTestBuild));
        }

        private DiagnosticResult Network()
        {
            if (Existing<NetworkLootService>() is not { } network) return Missing();
            var progress = network.ProgressDiagnostics;
            var routes = network.RouteDiagnostics;
            var sockets = network.GameSocketDiagnostics;
            var receptionWithoutDecodedMessages = network.Running && network.Packets > 0 && network.Messages == 0;
            var result = Result(Settings?.LootTrackingEnabled == false ? DiagnosticStatus.Disabled
                : network.StatusIsError ? DiagnosticStatus.Error
                : !network.Running || network.Packets == 0 ? DiagnosticStatus.Waiting
                : receptionWithoutDecodedMessages ? DiagnosticStatus.Warning : DiagnosticStatus.Healthy,
                ("enabled", Settings?.LootTrackingEnabled), ("running", network.Running),
                ("npcapInstalled", NetworkLootService.NpcapInstalled), ("packets", network.Packets),
                ("messages", network.Messages), ("framingResyncs", network.Resyncs),
                ("receptionWithoutDecodedMessages", receptionWithoutDecodedMessages),
                ("identityBound", progress.IdentityBound), ("identityBindings", progress.IdentityBindings),
                ("contextResets", progress.ContextResets), ("rejectedMessages", progress.RejectedProgressMessages),
                ("pendingMessages", progress.PendingMessages), ("pendingBytes", progress.PendingBytes),
                ("pendingOverflow", progress.PendingOverflow), ("unboundSoulMessages", progress.UnboundSoulMessages),
                ("routeCandidates", routes.Candidates), ("routeSwitches", routes.Switches), ("routeConfirmed", routes.Confirmed),
                ("routeKind", network.RouteKind), ("gameTcp4", sockets?.Tcp4), ("gameTcp4NonWeb", sockets?.Tcp4NonWeb),
                ("gameLoopback", sockets?.Loopback), ("gameTcp6", sockets?.Tcp6), ("gameTcp6NonWeb", sockets?.Tcp6NonWeb),
                ("gameUdp", sockets?.Udp),
                ("lastResetReason", progress.LastResetReason),
                ("lastRejectedOpcode", progress.LastRejectedOpcode is { } opcode ? opcode.ToString("X4") : null));
            return result.Status == DiagnosticStatus.Warning && receptionWithoutDecodedMessages
                ? result with { Summary = "Pakete werden empfangen, aber noch keine Nachrichten dekodiert. Prüfe Verbindungszuordnung und Nachrichtenrahmen." }
                : result;
        }

        private DiagnosticResult Capture()
        {
            if (Existing<GameCaptureService>() is not { } service) return Missing();
            var permission = DiagnosticSupportProbe.BorderPermission();
            return CaptureSnapshot(service.Diagnostics, Settings?.MapTrackingActive, service.BorderSuppressed,
                DateTimeOffset.UtcNow, permission.Supported, permission.Permission);
        }

        private DiagnosticResult Map()
        {
            if (Existing<MapTrackingService>() is not { } map) return Missing();
            var world = Existing<WorldContextService>()?.Snapshot;
            return Result(Settings?.MapTrackingActive == false ? DiagnosticStatus.Disabled
                : map.StatusIsError ? DiagnosticStatus.Error : map.Found ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting,
                ("running", map.Running), ("found", map.Found), ("paused", map.Paused), ("fps", map.Fps),
                ("mode", EnumValue(map.Mode)), ("regionConfigured", map.Region is not null),
                ("previewAvailable", map.PreviewDataUrl is not null), ("positionAvailable", map.Position is not null),
                ("worldMapOpen", map.WorldMapOpen), ("escMenuOpen", map.EscMenuOpen), ("loadedMaps", map.LoadedMapCount),
                ("worldStatus", world is null ? null : EnumValue(world.Status)),
                ("worldKind", world is null ? null : EnumValue(world.Kind)),
                ("worldObservedAtUtc", world?.ObservedAt?.ToUniversalTime()));
        }

        private DiagnosticResult Navigation()
        {
            if (Existing<MapTargetsService>() is not { } targets) return Missing();
            if (id == "navigation") return Result(DiagnosticStatus.Healthy,
                ("targetCount", targets.Targets.Count), ("visibleTargets", targets.VisibleTargets.Count),
                ("progressionTarget", targets.Progression is not null), ("bossTargets", targets.BossNavigationTargets.Count),
                ("positionAvailable", Existing<MapTrackingService>()?.Position is not null));
            var routes = targets.Routes;
            if (id == "map-leveling") return Result(targets.ActiveLevelingRouteId is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("savedLevelingRoutes", routes.Count(route => route.IsLeveling)), ("activeLevelingRoute", targets.ActiveLevelingRouteId is not null),
                ("progressionEnabled", Settings?.ProgressionEnabled));
            return Result(DiagnosticStatus.Healthy, ("savedRoutes", routes.Count), ("activeRoutes", targets.ActiveRoutes.Count),
                ("savedStops", routes.Sum(route => route.Stops.Count)), ("levelingRoutes", routes.Count(route => route.IsLeveling)));
        }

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
                ("confirmedSpawns", rows.Count(row => row.Spawned)), ("navigationRows", bosses.NavigationSchedule.Count),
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

        private DiagnosticResult Loot()
        {
            if (Existing<UnifiedLootTrackerService>() is not { } tracker) return Missing();
            var snapshot = tracker.Snapshot;
            var sessions = snapshot.Sessions;
            var fault = tracker.RecordingFault;
            var items = id != "loot-statistics" ? [] : LootTrackerPresentation.OrderedItems(
                sessions.Where(session => !session.Loot.IsDefaultOrEmpty).SelectMany(session => session.Loot));
            if (id == "loot-statistics") return Result(LootTotalsStatus(snapshot, tracker.StatusIsError),
                ("sessions", sessions.Length), ("totalItems", LootTrackerPresentation.ItemTotals(sessions).Items),
                ("sessionsWithUnknownItems", LootTrackerPresentation.ItemTotals(sessions).Unknown), ("sessionsWithUnknownKina", LootTrackerPresentation.KinaTotals(sessions).Unknown),
                ("totalKina", LootTrackerPresentation.KinaTotals(sessions).Total), ("distinctItems", items.Length),
                ("itemsWithoutIcon", items.Count(item => MonsterLootIconCatalog.Default.DropAsset(item.Id) is null)),
                ("timelineEvents", sessions.Sum(session => session.TimelineEvents.Length)),
                ("minuteBins", sessions.Sum(session => session.MinuteIncome.Length)),
                ("routeSegments", sessions.Sum(session => session.RouteSegments.Length)),
                ("limitedCoverageSessions", sessions.Count(session => session.CoverageLimited)), ("observedAtUtc", snapshot.At?.ToUniversalTime()));
            if (id == "loot-sessions") return LootSessionSnapshot(snapshot, tracker.SourceAvailable,
                tracker.StatusIsError, Existing<SettingsService>()?.GetLootTrackerSmallSessionItemThreshold(),
                tracker.AutomaticallyDeletedSmallSessionCount, tracker.SmallSessionCleanupIncomplete, DateTimeOffset.UtcNow,
                Settings?.LootTrackingEnabled, tracker.OverlayState.WaitingForWorldContext, fault);
            var enabled = id == "loot-pve" ? Settings?.MonsterLootTrackingEnabled : Settings?.LifeskillTrackingEnabled;
            return Result(enabled == false ? DiagnosticStatus.Disabled : tracker.StatusIsError ? DiagnosticStatus.Error
                : tracker.SourceAvailable ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting,
                ("enabled", enabled), ("sourceAvailable", tracker.SourceAvailable),
                ("waitingForWorldContext", tracker.OverlayState.WaitingForWorldContext), ("sessions", sessions.Length),
                ("dailyKinaConfirmed", id == "loot-pve" ? tracker.DailyMonsterKinaConfirmed : null),
                ("dailyKinaCurrency", id == "loot-pve" ? "bound" : null),
                ("sessionsWithActivity", id == "loot-pve" ? sessions.Count(session => session.MonsterCount > 0)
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
                ("capKnown", snapshot.Cap is not null), ("remainingBudgetKnown", snapshot.Remaining is not null),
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
                ("estimated", snapshot?.Entries.Count(entry => entry.Status == ExchangeLootValueStatus.Estimated)),
                ("referenceOnly", snapshot?.Entries.Count(entry => entry.Status == ExchangeLootValueStatus.ReferenceOnly)),
                ("unknown", snapshot?.Entries.Count(entry => entry.Status == ExchangeLootValueStatus.Unknown)),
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
                ("liveMarketUnclassifiedRows", liveMarket?.UnclassifiedRows),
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

        private DiagnosticResult Character()
        {
            if (Existing<CharacterCombatStateService>() is not { } character) return Missing();
            var snapshot = character.Snapshot;
            return Result(snapshot.IsFresh ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting,
                ("fresh", snapshot.IsFresh), ("profileBound", snapshot.ProfileId is not null),
                ("classKnown", snapshot.ClassId is not null), ("levelKnown", snapshot.CharacterLevel is not null),
                ("combatScoreKnown", snapshot.CurrentCombatScore is not null), ("missingRequirements", snapshot.MissingRequirements.Count),
                ("observedAtUtc", snapshot.ObservedAt?.ToUniversalTime()));
        }

        /// <summary>The collection tabs show a combat score only with a complete live or saved value list.</summary>
        private static bool ScoreAvailable(CharacterCombatStateService character) => character.StatOverview.Snapshot.NativeStats is
            { Value.Count: > 0, Status: Soulcrest.App.Network.NetworkCombatSourceStatus.Complete or Soulcrest.App.Network.NetworkCombatSourceStatus.Stale };

        private static int ValuesWithNamedOrigin(CharacterCombatSnapshot snapshot)
        {
            var rows = snapshot.DisplayStats.Rows.ToDictionary(row => row.Id, StringComparer.Ordinal);
            var sources = Components.CharacterStatSources.Create(snapshot, GearHistory.Current(snapshot) ? GearHistory.Equipped(snapshot) : [], null, null, GenusInsightSnapshot.Empty);
            return rows.Values.Count(row => Soulcrest.Core.Combat.CharacterStatBreakdown.Create(row, rows, Soulcrest.Core.Combat.CombatEffectCatalog.Default, sources.For) is { } parts
                && parts.Increases.Concat(parts.Flat.SelectMany(part => part.Origins)).Any(part => part.Kind is not null || part.AttributeId is not null));
        }

        private DiagnosticResult Combat()
        {
            if (Existing<CharacterCombatStateService>() is not { } character) return Missing();
            var snapshot = character.Snapshot;
            return id switch
            {
                "combat-stat-overview" => Domain(snapshot.NativeStats, ("nativeStatCount", snapshot.NativeStats.Value?.Count),
                    // Only sources of this snapshot: Pets, Pantheon and Genus Insight have their own diagnosis.
                    ("valuesWithNamedOrigin", ValuesWithNamedOrigin(snapshot)),
                    ("sourceKindsWithTab", Enum.GetValues<Soulcrest.Core.Combat.CharacterStatSourceKind>().Count(kind => Components.CombatWorkspaceCatalog.SectionOf(kind) is not null)),
                    ("displayRuleCount", Soulcrest.Core.Combat.CharacterDisplayStatProjection.Rules.Count),
                    ("tableInferredRuleCount", Soulcrest.Core.Combat.CharacterDisplayStatProjection.Rules.Count(rule =>
                        rule.Qualification == Soulcrest.Core.Combat.CharacterDisplayStatQualification.TableInferred)),
                    ("tableInferredValues", snapshot.DisplayStats.Rows.Count(row => row.Value is not null
                        && row.Status == Soulcrest.Core.Combat.CombatKnowledgeStatus.Complete
                        && row.Qualification == Soulcrest.Core.Combat.CharacterDisplayStatQualification.TableInferred)),
                    ("omittedZeroValues", snapshot.DisplayStats.Rows.Count(row => row.Value is not null
                        && row.Inputs.Any(input => input.IsOmittedZero))),
                    ("combatScoreInputs", snapshot.NativeStats.Value?.Keys.Count(key => Soulcrest.Core.Combat.CombatScoreFormula.Default.NameOf(key) is not null)),
                    ("attributeValues", snapshot.DisplayStats.Rows.Count(row => row.Value is not null && Components.CharacterStatScores.CurveOf(row.Id) is not null)),
                    ("arcanaCardsObserved", snapshot.Equipment.Value?.Items.Count(item => item.Detail.EquipSlot >= Components.CharacterStatSources.FirstArcanaSlot)),
                    ("pantheonEffectsKnown", Existing<PantheonStateService>()?.Snapshot.AreEffectsKnown),
                    ("savedStatProfiles", Existing<ExplorationService>()?.SavedStatProfiles),
                    ("savedStatSourceProfiles", Existing<ExplorationService>()?.SavedSourceProfiles),
                    ("savedStatStorageError", Existing<ExplorationService>()?.StatStorageError),
                    ("hpMaximumKnown", snapshot.HpMaximum.Value is not null), ("mpMaximumKnown", snapshot.MpMaximum.Value is not null),
                    ("evaluationAvailable", snapshot.Breakdown is not null), ("missingRequirements", snapshot.MissingRequirements.Count)),
                "combat-wings" => Domain(snapshot.WingOwnership, ("ownedWings", snapshot.WingOwnership.Value?.Wings.Count),
                    ("catalogueWings", Components.CombatWingDisplayCatalog.Default.Count),
                    ("combatScoreAvailable", ScoreAvailable(character)),
                    ("ownedWingsMissingInCatalogue", snapshot.WingOwnership.Value?.Wings.Keys.Count(id => Components.CombatWingDisplayCatalog.Default.Find(id) is null)),
                    ("equipmentStatus", EnumValue(snapshot.EquippedWing.Status)), ("equipmentFresh", snapshot.EquippedWing.IsFresh),
                    ("shopWingsHidden", Settings?.HideShopWings),
                    ("wingSort", Components.CombatWingsPresentation.SortKey(Settings?.WingSort)),
                    ("wingsWithOrigin", Components.CombatWingOriginCatalog.Default.Wings.Values.Count(wing => wing.Routes.Count > 0)),
                    ("priceStatus", Existing<CombatWingPriceService>()?.Snapshot.Status.ToString()),
                    ("pricedMaterials", Existing<CombatWingPriceService>()?.Snapshot.Quotes.Count),
                    ("priceMaterials", CombatWingPriceService.MarketItems.Length)),
                "combat-gear" => Domain(snapshot.Equipment, ("equipmentItems", snapshot.Equipment.Value?.Items.Length),
                    ("combatScoreAvailable", ScoreAvailable(character)),
                    ("piecesWithoutBaseValues", snapshot.Equipment.Value?.Items.Count(item => item.Detail.EquipSlot is > 0 and < 41 && Soulcrest.Core.Combat.GearStats.Default.Fixed(item) is null)),
                    ("piecesWithoutRollRanges", snapshot.Equipment.Value?.Items.Count(item => item.Detail.EquipSlot is > 0 and < 41 && Soulcrest.Core.Combat.GearStats.Default.Rolls(item.ItemId) is null)),
                    ("piecesWithoutEnhancementLevels", snapshot.Equipment.Value?.Items.Count(item => item.Detail.EquipSlot is > 0 and < 41 && Soulcrest.Core.Combat.GearStats.Default.Steps(item.ItemId) is null)),
                    ("manaStonesWithoutValue", snapshot.Equipment.Value?.Items.Where(item => item.Detail.EquipSlot is > 0 and < 41).SelectMany(item => item.Detail.Magicstones).Count(stone => stone.ItemId != 0 && Components.GearPresentation.StoneValue(stone)[0] == '◆')),
                    ("plannedPieces", Existing<ArcanaDraft>()?.Build.Gear.Count),
                    ("plannedTargets", Existing<ArcanaDraft>()?.Build.Gear.Values.Sum(gear => gear.All.Count(line => line != "-"))),
                    ("philosopherSlotsActivated", Existing<ArcanaDraft>()?.Build.Gear.Values.Count(gear => gear.Philosopher is not (null or "-"))),
                    ("wornPhilosopherRolls", snapshot.Equipment.Value?.Items.Count(Components.GearPresentation.HasPhilosopher)),
                    ("unidentifiedItems", snapshot.Equipment.Value is { } worn
                        ? Components.GearPresentation.UnidentifiedItems(worn.Items) : null),
                    ("unknownRollStats", snapshot.Equipment.Value is { } equipment
                        ? Components.GearPresentation.UnknownStats(equipment.Items.Select(item => item.Detail)) : null),
                    ("soulbindOverlay", Existing<ArcanaDraft>()?.SoulbindOverlayEnabled), ("soulbindStage", Existing<ArcanaDraft>()?.SoulbindHealth?.Stage),
                    ("soulbindShown", Existing<ArcanaDraft>()?.SoulbindHealth?.Reads), ("soulbindMisses", Existing<ArcanaDraft>()?.SoulbindHealth?.Misses),
                    ("soulbindRows", Existing<ArcanaDraft>()?.SoulbindHealth?.Rows), ("soulbindWidth", Existing<ArcanaDraft>()?.SoulbindHealth?.Width),
                    ("soulbindHeight", Existing<ArcanaDraft>()?.SoulbindHealth?.Height),
                    ("abnormalStatus", EnumValue(snapshot.Abnormals.Status)), ("abnormalsFresh", snapshot.Abnormals.IsFresh)),
                "combat-pets" => Domain(snapshot.Pets, ("combatScoreAvailable", ScoreAvailable(character)), ("collectionAvailable", Existing<ProgressService>() is not null)),
                "combat-titles" => Domain(snapshot.Titles, ("ownedTitles", snapshot.TitleOwnership.Value?.Count),
                    ("catalogueTitles", Components.CombatTitleDisplayCatalog.Default.Count),
                    ("combatScoreAvailable", ScoreAvailable(character)),
                    ("ownedTitlesMissingInCatalogue", snapshot.TitleOwnership.Value?.Count(id => Components.CombatTitleDisplayCatalog.Default.Find(id) is null)),
                    ("ownershipStatus", EnumValue(snapshot.TitleOwnership.Status)), ("equippedCategories", snapshot.Titles.Value?.EquippedByCategory.Count)),
                _ => throw new InvalidOperationException("Unexpected combat feature.")
            };
        }

        private DiagnosticResult Skills()
        {
            if (Existing<OwnSkillStateService>() is not { } source) return Missing();
            var snapshot = source.Snapshot;
            return Result(!snapshot.IsKnown ? DiagnosticStatus.Waiting : snapshot.IsFresh ? DiagnosticStatus.Healthy : DiagnosticStatus.Warning,
                ("known", snapshot.IsKnown), ("fresh", snapshot.IsFresh), ("skillCount", snapshot.Skills.Count),
                ("ownProfileBound", snapshot.ProfileId is not null), ("observedAtUtc", snapshot.ObservedAt?.ToUniversalTime()));
        }

        private DiagnosticResult TopGear()
        {
            if (Existing<ArcanaDraft>() is not { } draft) return Missing();
            // No class was opened yet, so there is no plan to read either.
            if (draft.ClassId.Length == 0) return Result(DiagnosticStatus.Waiting, ("classes", Soulcrest.Core.Combat.TopGearCatalog.Default.Classes.Count));
            var top = draft.TopGear;
            var pieces = Soulcrest.Core.Combat.SkillGear.Active.Concat(Soulcrest.Core.Combat.SkillGear.Passive).ToArray();
            int offered = pieces.Count(piece => Soulcrest.Core.Combat.TopGearCatalog.Default.Worn(draft.ClassId, piece).Count > 0);
            return Result(top is not null && offered == pieces.Length ? DiagnosticStatus.Healthy : DiagnosticStatus.Warning,
                ("classes", Soulcrest.Core.Combat.TopGearCatalog.Default.Classes.Count), ("available", top is not null),
                ("players", top?.Players), ("read", top?.Read.ToString("yyyy-MM-dd", global::System.Globalization.CultureInfo.InvariantCulture)),
                ("piecesWithItems", offered), ("plannedPieces", draft.Build.Gear.Count), ("applied", draft.TopGearApplied),
                ("checking", draft.Checking), ("problem", draft.Problem is not null));
        }

        private DiagnosticResult BoardPlanner()
        {
            if (Existing<DaevanionBoardPlanner>() is not { } planner) return Missing();
            var states = DaevanionBoardPlanner.GroupIds.Select(planner.State).ToArray();
            // Routes only exist while somebody uses the planner; a diagnosis never starts one.
            bool calculated = states.Any(s => s.Plan is not null);
            return Result(planner.StorageError || states.Any(s => s.Failed) ? DiagnosticStatus.Warning
                    : !calculated || states.Any(s => s.Busy) ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                [("storageError", planner.StorageError), ("liveBoardShown", planner.Live), ("ownLiveBoard", planner.HasLiveBoard), ("liveGearMissing", planner.GearMissing), ("waitingLiveRoutes", planner.WaitingLiveRoutes), ("distributionTargets", Existing<DaevanionDistributionService>()?.Targets),
                 ("distributionStorageError", Existing<DaevanionDistributionService>()?.StorageError),
                 ("nodeScoresMeasured", Existing<DaevanionNodeScoreService>()?.Measured), ("nodeScoresStorageError", Existing<DaevanionNodeScoreService>()?.StorageError),
                 ("ownBoardsFresh", Existing<CharacterCombatStateService>()?.Snapshot.ActivatedBoards.IsFresh), ("ownBoardsSource", Existing<CharacterCombatStateService>()?.Snapshot.ActivatedBoards.Source),
                 ("rememberedBoardCharacters", Existing<DaevanionBoardMemory>()?.Characters), ("boardMemoryStorageError", Existing<DaevanionBoardMemory>()?.StorageError), ("overlayVisible", planner.OverlayVisible), ("guideVisible", planner.GuideVisible), ("statTargets", planner.Targets), ("skillNodeTargets", planner.SkillTargets), ("manualRoutes", planner.ManualRoutes),
                 .. states.Where(s => s.Group.Id.Length > 0).SelectMany(s => new (string, object?)[]
                 {
                     (s.Group.Id + "Boards", s.Group.Boards.Count), (s.Group.Id + "PointsKnown", s.Points.HasValue),
                     (s.Group.Id + "Cost", s.Plan?.Cost), (s.Group.Id + "MissingPoints", s.Missing),
                     (s.Group.Id + "SkillsReached", s.Plan?.SkillsReached), (s.Group.Id + "Maxima", s.Maxima.Count),
                     (s.Group.Id + "Busy", s.Busy), (s.Group.Id + "Failed", s.Failed)
                 })]);
        }

        private DiagnosticResult Daevanion()
        {
            var source = Existing<CharacterCombatStateService>();
            var plan = Existing<DaevanionPlanService>();
            if (source is null && plan is null) return Missing();
            var snapshot = source?.Snapshot;
            var planning = plan?.Snapshot;
            return Result(planning?.IsBusy == true ? DiagnosticStatus.Waiting : snapshot is null ? DiagnosticStatus.Unavailable
                : DomainStatus(snapshot.ActivatedBoards), ("boardSourceStatus", snapshot is null ? null : EnumValue(snapshot.ActivatedBoards.Status)),
                ("knownBoards", snapshot?.ActivatedBoards.Value?.Boards.Count), ("pointPools", snapshot?.PointPools.Count),
                ("plannerAvailable", plan is not null), ("plannerBusy", planning?.IsBusy), ("canCalculate", planning?.CanCalculate),
                ("missingRequirements", planning?.MissingRequirements.Count), ("savedPlans", planning?.Routes.Count),
                ("manualMeasurements", planning?.Measurements.Count), ("boardObservationAvailable", Existing<DaevanionService>()?.Snapshot is not null));
        }

        private DiagnosticResult Genus()
        {
            if (Existing<CharacterCombatStateService>() is not { } source) return Missing();
            // The presentation service's Snapshot evaluates and changes preset authority. Diagnose
            // the immutable producer and menu observations without entering that state machine.
            var ownCharacter = source.Snapshot;
            var shared = Existing<INetworkGenusInsightSource>()?.GenusInsightSnapshot;
            var character = GenusInsightStateService.ForGenusSource(ownCharacter, shared);
            var menu = Existing<GenusMenuObservationService>()?.Snapshot;
            if (character.Pets.Value is { } pets && menu?.ViewedPreset is { } viewed)
                character = character with { Pets = character.Pets with { Value = pets with { SelectedGenusPanel = viewed } } };
            var snapshot = GenusInsightProjection.Create(character);
            if (!snapshot.IsCurrent && source.SavedGenusInsight is { } saved) snapshot = GenusInsightProjection.CreateSaved(saved);
            return Result(snapshot.IsCurrent ? DomainStatus(character.Pets) : snapshot.IsHistorical ? DiagnosticStatus.Warning : DiagnosticStatus.Waiting,
                ("current", snapshot.IsCurrent), ("historical", snapshot.IsHistorical), ("boards", snapshot.Boards.Count),
                ("slots", snapshot.Boards.Sum(board => board.Slots.Count)), ("appliedEffects", snapshot.AppliedEffects.Count),
                ("catalogStats", GenusInsightCatalog.Default.Stats.Count),
                ("boundCatalogStats", GenusInsightNativeBindings.Stats.Count),
                ("unboundCatalogStats", GenusInsightCatalog.Default.Stats.Count - GenusInsightNativeBindings.Stats.Count),
                ("rangeQualifiedRolls", snapshot.Boards.Sum(board => board.Slots.Count(slot => slot.RollFraction is not null))),
                ("effectsStatus", EnumValue(snapshot.AppliedEffectsStatus)), ("menuVisible", menu?.MenuVisible),
                ("observedPresetKnown", snapshot.Preset is not null), ("viewedPresetKnown", menu?.ViewedPreset is not null),
                ("presentationServiceAvailable", Existing<GenusInsightStateService>() is not null),
                ("combatPetSourceStatus", EnumValue(ownCharacter.Pets.Status)),
                ("sharedSourceAvailable", shared is not null), ("sharedSourceFresh", shared?.Domain.IsFresh),
                ("sharedSourceStatus", shared is null ? null : EnumValue(shared.Domain.Status)),
                ("observedAtUtc", snapshot.ObservedAt?.ToUniversalTime()));
        }

        private DiagnosticResult Achievements()
        {
            if (Existing<AchievementStateService>() is not { } source) return Missing();
            var snapshot = source.CurrentOwnSnapshot;
            var tracker = Existing<AchievementTrackerService>()?.Snapshot;
            return Result(snapshot.State.Issues.Length > 0 || snapshot.State.HistoryGap ? DiagnosticStatus.Warning
                : snapshot.IsLive ? DiagnosticStatus.Healthy : snapshot.IsHistorical ? DiagnosticStatus.Warning : DiagnosticStatus.Waiting,
                ("live", snapshot.IsLive), ("historical", snapshot.IsHistorical), ("hasProgressEvidence", snapshot.HasProgressEvidence),
                ("observedFamilies", snapshot.State.ObservedFamilyIds.Count),
                ("contradictoryFamilies", snapshot.State.Progress.Families.Values.Count(family => family.Status == Soulcrest.Core.Combat.CombatKnowledgeStatus.Conflict)),
                ("foreignHistoryFacts", snapshot.State.ForeignMilestones),
                ("catalogueFamilies", Components.CombatAchievementDisplayCatalog.Default.Achievements.Count),
                ("observedFamiliesMissingInCatalogue", snapshot.State.ObservedFamilyIds.Count(id => Components.CombatAchievementDisplayCatalog.Default.Find(id) is null)), ("observedCounters", snapshot.State.ObservedValues.Count),
                ("historyGap", snapshot.State.HistoryGap), ("saving", snapshot.State.Saving), ("issues", snapshot.State.Issues.Length),
                ("checkpointWrites", source.StorageActivity.Writes), ("fullHistoryReads", source.StorageActivity.FullReads),
                ("trackerRows", tracker?.Rows.Length), ("trackerLive", tracker?.IsLive),
                ("observedAtUtc", snapshot.State.ObservedAt?.ToUniversalTime()));
        }

        private DiagnosticResult PantheonPlanner()
        {
            if (Existing<PantheonPlanService>() is not { } planner) return Missing();
            // The plan only exists after somebody opened the calculator; a diagnosis never starts one.
            var health = planner.Health;
            return Result(planner.StorageError || planner.Failed || health?.Reachable == false ? DiagnosticStatus.Warning
                    : health is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("storageError", planner.StorageError), ("solverFailed", planner.Failed), ("goalsReachable", health?.Reachable), ("goals", health?.Goals),
                ("availableDecorations", health?.Pool), ("chosenDecorations", health?.Chosen), ("ownedOnly", health?.OwnedOnly),
                ("elapsedMs", health?.ElapsedMs), ("combatScoreAvailable", Existing<CharacterCombatStateService>() is { } character ? ScoreAvailable(character) : null));
        }

        private DiagnosticResult Pantheon()
        {
            // PantheonStateService.Snapshot calls Refresh and may persist profiles. Read the producer only.
            if (Existing<NetworkLootService>() is not { } source) return Missing();
            var snapshot = source.PantheonSnapshot;
            // One placed decoration without catalogue facts hides the effects and the combat score of all places.
            var missing = snapshot.Decorations.Value?.Decorations.Where(pair => Soulcrest.Core.Pantheon.PantheonCatalog.Default.Find(pair.Key) is null)
                .OrderBy(pair => pair.Key).ToArray();
            var result = Domain(snapshot.Decorations, ("sourceRunning", source.Running),
                ("ownBound", snapshot.Character is not null), ("decorations", snapshot.Decorations.Value?.Decorations.Count),
                ("catalogueDecorations", Soulcrest.Core.Pantheon.PantheonCatalog.Default.Items.Count),
                ("ownedDecorationsMissingInCatalogue", missing?.Length), ("placedDecorationsMissingInCatalogue", missing?.Count(pair => pair.Value != 0)),
                ("missingDecorationIds", missing is null ? null : string.Join(',', missing.Take(20).Select(pair => pair.Key))),
                ("presentationServiceAvailable", Existing<PantheonStateService>() is not null));
            return result.Status == DiagnosticStatus.Healthy && missing is { Length: > 0 }
                ? Result(DiagnosticStatus.Warning, [.. result.Facts.Select(fact => (fact.Key, fact.Value))]) : result;
        }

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
            var kind = id[7..];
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

        private DiagnosticResult Overlay()
        {
            if (Settings is not { } settings) return Missing();
            var overlayId = id[8..];
            var enabled = OverlayRegistry.IsEnabled(settings, overlayId);
            var facts = new List<(string, object?)> { ("enabled", enabled), ("includedInRecordings", settings.OverlaysInRecordings) };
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
