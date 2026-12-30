namespace Soulcrest.App.Services;

public static partial class DiagnosticContributors
{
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

    private sealed class MapReader(IServiceProvider services, string featureId) : Reader(services, featureId)
    {
        public static readonly Area<MapReader> Features = new((services, id) => new(services, id))
        {
            { "map", "Karte/Navigation", "Karte und Spieler-Tracking", reader => reader.Map(), "capture", "network" },
            { "navigation", "Karte/Navigation", "Ziele und Navigation", reader => reader.Navigation(), "map" },
            { "routes", "Karte/Navigation", "Routen und Leveling", reader => reader.Navigation(), "navigation" },
            { "map-leveling", "Karte/Navigation", "Leveling-Fortschritt", reader => reader.Navigation(), "routes" },
        };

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
            if (FeatureId == "navigation") return Result(DiagnosticStatus.Healthy,
                ("targetCount", targets.Targets.Count), ("visibleTargets", targets.VisibleTargets.Count),
                ("progressionTarget", targets.Progression is not null), ("bossTargets", targets.BossNavigationTargets.Count),
                ("positionAvailable", Existing<MapTrackingService>()?.Position is not null));
            var routes = targets.Routes;
            if (FeatureId == "map-leveling") return Result(targets.ActiveLevelingRouteId is null ? DiagnosticStatus.Waiting : DiagnosticStatus.Healthy,
                ("savedLevelingRoutes", routes.Count(route => route.IsLeveling)), ("activeLevelingRoute", targets.ActiveLevelingRouteId is not null),
                ("progressionEnabled", Settings?.ProgressionEnabled));
            return Result(DiagnosticStatus.Healthy, ("savedRoutes", routes.Count), ("activeRoutes", targets.ActiveRoutes.Count),
                ("savedStops", routes.Sum(route => route.Stops.Count)), ("levelingRoutes", routes.Count(route => route.IsLeveling)));
        }

        private DiagnosticResult ResourceMapLinks()
        {
            if (Existing<ResourceMapSources>() is not { } sources || Settings is not { } settings) return Missing();
            var service = Existing<ResourceMapService>();
            return ResourceMapLinksState(sources, settings, service is not null, service?.Pending is not null, DateTimeOffset.UtcNow);
        }
    }
}
