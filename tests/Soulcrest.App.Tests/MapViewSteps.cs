using System.Text.RegularExpressions;
using Soulcrest.App.Services;

namespace Soulcrest.App.Tests;

/// <summary>What a user does on the map page, and the player tracking it reacts to.</summary>
internal static class MapViewSteps
{
    public static Task<string> ChooseMap(this RenderedView view, string map) => view.Change(".mapselect", map);

    public static async Task<string> ShownMap(this RenderedView view) =>
        Regex.Match(await view.Html(), "<option value=\"([^\"]+)\" selected").Groups[1].Value;

    /// <summary>The button text also holds the arrow and the marker count, so it is read from the page first.</summary>
    public static async Task<string> ToggleLegendGroup(this RenderedView view, string group)
    {
        var button = Regex.Matches(await view.Html(), "<button type=\"button\" class=\"legend-name\"[^>]*>(.*?)</button>", RegexOptions.Singleline)
            .Single(match => match.Value.Contains("<span class=\"name\">" + group + "</span>", StringComparison.Ordinal));
        return await view.Click("button.legend-name", Regex.Replace(button.Groups[1].Value, "<[^>]+>", "").Trim());
    }

    /// <summary>A position as the image matching reports it; the real source needs the running game.</summary>
    public static void Observe(this MapTrackingService tracking, string map, DateTimeOffset? at = null, bool running = true, bool found = true)
    {
        var seen = at ?? DateTimeOffset.UtcNow;
        var generation = tracking.ContextGeneration;
        Set(tracking, nameof(MapTrackingService.Running), running);
        Set(tracking, nameof(MapTrackingService.Found), found);
        Set(tracking, nameof(MapTrackingService.Position), new PlayerPosition(map, 100, 200, seen) { ContextGeneration = generation });
        // While the player looks at the world map, that stays the detected map.
        if (!tracking.WorldMapOpen) Set(tracking, nameof(MapTrackingService.DetectedMap), new DetectedMapContext(map, false, seen) { ContextGeneration = generation });
        Announce(tracking);
    }

    /// <summary>The player opens the world map of the game and looks at this map there.</summary>
    public static void OpenWorldMap(this MapTrackingService tracking, string map)
    {
        tracking._worldMapOpen = true;
        Set(tracking, nameof(MapTrackingService.DetectedMap), new DetectedMapContext(map, true, DateTimeOffset.UtcNow) { ContextGeneration = tracking.ContextGeneration });
        Announce(tracking);
    }

    // Any public change notifies the subscribers; the marker anchor has no other effect here.
    private static void Announce(MapTrackingService tracking) => tracking.SetAnchor(0.5, 0.5);
    private static void Set(MapTrackingService tracking, string name, object value) => typeof(MapTrackingService).GetProperty(name)!.SetValue(tracking, value);
}
