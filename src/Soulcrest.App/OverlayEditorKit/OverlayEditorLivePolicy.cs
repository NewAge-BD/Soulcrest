using Soulcrest.App.Services;

namespace Soulcrest.App.OverlayEditorKit;

public sealed record OverlayEditorLiveContext(bool GameAvailable, bool GameForeground, bool AllowBackground,
    OverlayTriggerArea? Area, MapVisualContextSnapshot Visual);

/// <summary>Window visibility adds filters to the existing qualified presentation; it never authorizes a source.</summary>
public static class OverlayEditorLivePolicy
{
    public static bool IsVisible(OverlaySettings settings, OverlaySnapshot snapshot, OverlayEditorLiveContext context)
    {
        var result = IsVisibleCore(settings, snapshot, context);
        OverlayEditorLiveDiagnostics.Policy(settings, snapshot, context, result);
        return result;
    }

    private static bool IsVisibleCore(OverlaySettings settings, OverlaySnapshot snapshot, OverlayEditorLiveContext context)
    {
        if (!settings.Enabled || (!context.AllowBackground && !context.GameForeground)) return false;
        if (GenusInsightOverlayContent.Dedicated(settings) && !GenusInsightOverlayContent.Available(snapshot.GenusInsight)) return false;
        var observations = new OverlayTriggerContextSnapshot(context.Area, context.GameForeground,
            snapshot.TrackingAvailable ? snapshot.SessionActive : null,
            context.Visual.WorldMap, context.Visual.EscMenu, context.Visual.MinimapMissing);
        return OverlayTriggerPolicy.Matches(AppliedRules(settings, context.Visual), observations);
    }

    /// <summary>
    /// With the player tracking off, the shared menu check supplies map, menu and minimap. Where it has no answer (no picture,
    /// unknown UI size), no exclusion can rest on it, as for the other HUDs: otherwise the switch would also hide the loot
    /// windows. A required map or menu stays unmet; nothing about the screen is assumed.
    /// </summary>
    internal static OverlayTriggerRules? AppliedRules(OverlaySettings settings, MapVisualContextSnapshot visual)
    {
        static OverlayTriggerRequirement Observable(OverlayTriggerRequirement rule, bool? observed) =>
            rule == OverlayTriggerRequirement.Excluded && observed is null ? OverlayTriggerRequirement.Any : rule;
        return settings.EffectiveTriggerRules is { } rules && visual.TrackingOff
            ? rules with { WorldMap = Observable(rules.WorldMap, visual.WorldMap), EscMenu = Observable(rules.EscMenu, visual.EscMenu),
                MinimapMissing = Observable(rules.MinimapMissing, visual.MinimapMissing) }
            : settings.EffectiveTriggerRules;
    }

    /// <summary>A switched-on window has a condition for world map, ESC menu or minimap, so somebody has to look.</summary>
    internal static bool NeedsView(OverlaySettings settings) => settings.Enabled && settings.EffectiveTriggerRules is { } rules
        && (rules.WorldMap != OverlayTriggerRequirement.Any || rules.EscMenu != OverlayTriggerRequirement.Any || rules.MinimapMissing != OverlayTriggerRequirement.Any);

    public static OverlayTriggerArea? Area(bool networkEnabled, WorldContextSnapshot world) =>
        !networkEnabled || world.Status != WorldContextStatus.Confirmed ? null : world.Kind switch
        {
            WorldContextKind.OpenWorld => OverlayTriggerArea.OpenWorld,
            WorldContextKind.Instance when world.Category == "Abyss" => OverlayTriggerArea.Abyss,
            WorldContextKind.Instance => OverlayTriggerArea.Instances,
            _ => null,
        };
}
