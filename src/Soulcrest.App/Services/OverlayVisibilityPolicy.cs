namespace Soulcrest.App.Services;

public sealed record OverlayVisibilityRules(bool WorldMap = true, bool Menu = true,
    bool Instances = true, bool MissingMinimap = true);

public readonly record struct OverlayContext(bool TrackingRunning, bool MinimapFound,
    bool WorldMapOpen, bool EscMenuOpen, bool InInstance, bool? NetworkInInstance = null)
{
    // No observation is different from an observed missing minimap or open menu.
    public bool VisualObservationSuspended { get; init; }
    /// <summary>A full window of the game covers the minimap.</summary>
    public bool FullWindowOpen { get; init; }
    /// <summary>Player tracking is off and the shared menu check has seen the game instead.</summary>
    public bool MenuCheck { get; init; }

    internal static OverlayContext FromMenuCheck(GameView view, bool inInstance, bool? networkInInstance) =>
        new(false, !view.MinimapMissing, view.WorldMap, view.EscMenu || view.OtherWindow, inInstance, networkInInstance) { MenuCheck = true };
}

/// <summary>Independent, overlapping context permissions for each freely placed HUD.</summary>
public static class OverlayVisibilityPolicy
{
    public static OverlayVisibilityRules Get(AppSettings settings, string id) =>
        settings.OverlayVisibility?.GetValueOrDefault(id) ?? Initial(settings, id);

    public static void Set(AppSettings settings, string id, OverlayVisibilityRules rules) =>
        settings.OverlayVisibility = new(settings.OverlayVisibility ?? [], StringComparer.Ordinal) { [id] = rules };

    private static OverlayVisibilityRules Initial(AppSettings settings, string id) => id switch
    {
        "loot" or "leveling" or "achievements" => new(false, false, false, false),
        // User request 2026-10-20: boss spawns remain visible in all four contexts.
        "boss" or "notifications" or "genus-insight" => new(),
        "event-timeline" => new(true, !settings.EventTimelineFollowMinimap, true, !settings.EventTimelineFollowMinimap),
        "alerts" => new(settings.TimerOverlayShowWorldMap, settings.TimerOverlayShowMenu, settings.TimerOverlayShowInstances, true),
        _ => throw new ArgumentException("This overlay has no configurable HUD context policy.", nameof(id))
    };

    public static bool IsForegroundSuppressed(AppSettings settings, bool gameInForeground) =>
        settings.OverlayShowMode != "always" && !gameInForeground;

    internal static void Normalize(AppSettings settings)
    {
        var missing = OverlayRegistry.All.Where(item => item.CanPlace && settings.OverlayVisibility?.GetValueOrDefault(item.Id) is null).ToArray();
        if (missing.Length == 0) return;
        // Overlay threads read the current dictionary: replace it as a whole.
        var rules = new Dictionary<string, OverlayVisibilityRules>(settings.OverlayVisibility ?? [], StringComparer.Ordinal);
        foreach (var item in missing) rules[item.Id] = Get(settings, item.Id);
        settings.OverlayVisibility = rules;
    }

    /// <summary>A switched-on HUD hides over the world map, in menus or without a minimap, so somebody has to look.</summary>
    internal static bool NeedsView(AppSettings settings) => OverlayRegistry.All.Any(item => item.CanPlace
        && OverlayRegistry.IsEnabled(settings, item.Id) && Get(settings, item.Id) is not { WorldMap: true, Menu: true, MissingMinimap: true });

    public static bool IsSuppressed(AppSettings settings, string id, OverlayContext context) =>
        IsSuppressed(Get(settings, id), context);

    public static bool IsSuppressed(OverlayVisibilityRules rules, OverlayContext context)
    {
        if (!context.MenuCheck && (!context.TrackingRunning || context.VisualObservationSuspended))
            return context.NetworkInInstance == true && !rules.Instances;
        var inInstance = context.NetworkInInstance ?? context.InInstance;
        var missing = !context.MinimapFound && !context.WorldMapOpen;
        var menu = context.EscMenuOpen || missing && !inInstance;
        return context.WorldMapOpen && !rules.WorldMap
            || menu && !rules.Menu
            || inInstance && !rules.Instances
            || missing && !rules.MissingMinimap;
    }
}
