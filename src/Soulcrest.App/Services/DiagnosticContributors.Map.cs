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
            { "minimap-layout", "Karte/Navigation", "Minimap-Position und UI-Größe", reader => reader.MinimapLayout(), "system" },
            { "minimap-buttons", "Karte/Navigation", "Knöpfe auf der Minimap", reader => reader.MinimapButtons(), "minimap-layout", "map", "routes", "game-windows" },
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

        private DiagnosticResult MinimapLayout()
        {
            if (Existing<GameHudService>() is not { } hud) return Missing();
            var place = hud.Minimap;
            return Result(place.Area is null ? DiagnosticStatus.Waiting
                : hud.MinimapHidden || !hud.FileRead && place.Source != MinimapSource.Manual ? DiagnosticStatus.Warning : DiagnosticStatus.Healthy,
                ("gameSettingsRead", hud.FileRead), ("gameSettingsFile", EnumValue(hud.FileState)), ("gameSettingsChosen", hud.ChosenFile is not null),
                ("uiSizeStep", hud.UiSizeStep), ("uiScale", hud.UiScale),
                ("charactersWithMinimap", hud.KnownCharacters), ("currentCharacterKnown", hud.GameKnowsCharacter),
                ("source", EnumValue(place.Source)), ("hiddenInGame", hud.MinimapHidden),
                ("areaX", place.Area?.X), ("areaY", place.Area?.Y), ("areaWidth", place.Area?.Width), ("areaHeight", place.Area?.Height),
                ("ownPlayerPoint", place.AnchorX != .5 || place.AnchorY != .5));
        }

        private DiagnosticResult MinimapButtons()
        {
            if (Existing<MinimapButtonsService>() is not { } buttons || Settings is not { } settings) return Missing();
            var (state, window, hud, progression) = (buttons.State, buttons.Window, Existing<GameHudService>(), buttons.Progression);
            return Result(!settings.MinimapButtonsEnabled ? DiagnosticStatus.Disabled : window.Visible ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting,
                ("visible", window.Visible), ("routeMenuOpen", window.RouteMenu), ("progressionMenuOpen", window.ProgressionMenu), ("tracking", EnumValue(state.Tracking)),
                ("trackingWanted", settings.MapTrackingActive), ("bossRush", state.BossRush), ("ownRouteRunning", state.RouteRunning),
                ("progression", state.Progression), ("progressionTargets", progression.Count(ProgressionGroup.Target)),
                ("progressionGenera", progression.Count(ProgressionGroup.Genus)), ("progressionGoal", ProgressionMode.GoalOf(settings)),
                ("progressionHighestDensity", settings.ProgressionPetsHighestDensity),
                ("progressionTargetKnown", Existing<MapTargetsService>() is { } targets ? targets.Progression is not null : null),
                ("ownRoutes", buttons.Routes().Count), ("minimapKnown", hud?.Minimap.Area is not null), ("uiSizeKnown", hud?.UiScale is not null),
                ("gameWindowOverMinimap", Existing<MapTrackingService>()?.FullWindowOpen), ("gameMenuOpen", buttons.GameMenuOpen));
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
