using Soulcrest.App.OverlayEditorKit;

namespace Soulcrest.App.Services;

/// <summary>
/// What the game is doing right now, for the visibility rules of all overlays: whether it is in front, where the character is and what
/// covers the normal view. Only here is decided who answers: an area confirmed by the network before the picture, and running player
/// tracking before the shared menu check. The fixed overlays and the windows of the editor read an unknown answer differently, so each
/// kind gets its own projection of the same facts.
/// </summary>
internal sealed class GameSituation(SettingsService settings, WorldContextService world, MapTrackingService map, GameViewService view,
    Func<IReadOnlyList<OverlayInstance>> editorWindows)
{
    /// <summary>The game window as last observed; null without one.</summary>
    public Rectangle? Window { get; private set; }
    public bool InForeground { get; private set; }

    private bool BackgroundAllowed => settings.Current.OverlayShowMode == "always";
    // Without location facts the network cannot confirm an area; then the picture counts as with the network tracking off.
    private bool NetworkAnswers => settings.Current.LootTrackingEnabled && world.HasLocationFacts;

    /// <summary>Called often by the host. Looks at the game's picture only while an overlay needs it and player tracking is off.</summary>
    /// <param name="mayLook">False until the overlays have started.</param>
    public void Observe(Rectangle? window, bool inForeground, bool mayLook)
    {
        (Window, InForeground) = (window, inForeground);
        view.Update(window, mayLook && !map.Running && RulesNeedView(), inForeground || BackgroundAllowed);
    }

    /// <summary>For the fixed overlays: an unknown view hides nothing.</summary>
    public OverlayContext ForOverlays()
    {
        var (network, area) = (NetworkAnswers, world.Snapshot);
        var confirmed = network ? EffectiveFeaturePolicy.ConfirmedInstance(area) : null;
        var inInstance = confirmed ?? (!network && map.InInstance);
        return (!map.Running && view.Current is { } seen ? OverlayContext.FromMenuCheck(seen, inInstance, confirmed)
            : new OverlayContext(map.Running, map.Found, map.WorldMapOpen, map.EscMenuOpen, inInstance, confirmed))
            with
            {
                VisualObservationSuspended = EffectiveFeaturePolicy.TrackingMode(network, area) == MapTrackingMode.NetworkSuspended,
                FullWindowOpen = map.FullWindowOpen,
            };
    }

    /// <summary>For the windows of the overlay editor: an unknown answer stays unknown, their rules decide about it.</summary>
    public OverlayEditorLiveContext ForEditorWindows() => new(Window is not null, InForeground, BackgroundAllowed,
        OverlayEditorLivePolicy.Area(NetworkAnswers, world.Snapshot), map.OverlayVisualContext.With(view.Current));

    private bool RulesNeedView() => OverlayVisibilityPolicy.NeedsView(settings.Current)
        || editorWindows().Any(window => OverlayEditorLivePolicy.NeedsView(window.Settings));
}
