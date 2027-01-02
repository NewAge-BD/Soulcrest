using System.Collections.ObjectModel;
using Soulcrest.App.Capture;
using Soulcrest.App.Network;

namespace Soulcrest.App.Services;

public static partial class DiagnosticContributors
{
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
            : Summary(status), new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>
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

    private sealed class SystemReader(IServiceProvider services, string featureId) : Reader(services, featureId)
    {
        public static readonly Area<SystemReader> Features = new((services, id) => new(services, id))
        {
            { "system", "App/Grundlagen", "System und Einstellungen", reader => reader.System() },
            { "settings-storage", "App/Grundlagen", "Einstellungen und Speicherung", reader => reader.Storage(), "system" },
            { "ui", "App/Grundlagen", "Oberfläche, Setup und Sprache", reader => reader.Ui(), "system" },
            { "app-themes", "App/Grundlagen", "App-Themes", reader => reader.AppThemes(), "ui", "settings-storage" },
            { "item-name-colors", "App/Grundlagen", "Itemnamen und Qualitätsfarben", reader => reader.ItemNameColors(), "ui" },
            { "updates", "App/Grundlagen", "Updates", reader => reader.Updates(), "system" },
            { "network", "App/Grundlagen", "Netzwerk-Tracking", reader => reader.Network(), "system" },
            { "capture", "App/Grundlagen", "Bildaufnahme", reader => reader.Capture(), "system" },
            { "game-windows", "App/Grundlagen", "Erkennung offener Spielfenster", reader => reader.GameWindows(), "capture", "minimap-layout" },
        };

        private DiagnosticResult GameWindows()
        {
            if (Existing<GameMenuWatch>() is not { } menus) return Missing();
            var health = menus.Health;
            var rules = Existing<GameViewService>();
            var view = rules?.Current;
            return Result(health.Open is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("looks", health.Looks), ("answersShared", health.Shared), ("looksWithoutPicture", health.WithoutPicture),
                ("windowOpen", health.Open), ("uiSizeKnown", health.SizeKnown),
                ("lastMilliseconds", health.LastMilliseconds), ("maximumMilliseconds", health.MaximumMilliseconds),
                // Answers for the visibility rules; they exist only while player tracking is off.
                ("visibilityChecks", rules?.Checks), ("visibilityKnown", view is not null), ("visibilityWorldMap", view?.WorldMap),
                ("visibilityEscMenu", view?.EscMenu), ("visibilityMinimapMissing", view?.MinimapMissing),
                ("visibilityHudHidden", view?.HudHidden));
        }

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
            var routes = network.Capture.RouteDiagnostics;
            var sockets = network.Capture.GameSocketDiagnostics;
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
                ("routeKind", network.Capture.RouteKind), ("gameTcp4", sockets?.Tcp4), ("gameTcp4NonWeb", sockets?.Tcp4NonWeb),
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
    }
}
