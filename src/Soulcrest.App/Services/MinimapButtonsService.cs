namespace Soulcrest.App.Services;

public enum MinimapTrackingState { Off, Searching, Found }

/// <summary>What the buttons on the minimap show. Equal states need no new picture.</summary>
public sealed record MinimapButtonsState(MinimapTrackingState Tracking, bool BossRush, bool RouteRunning);

/// <summary>One of the player's own saved routes in the menu of the pickaxe.</summary>
public sealed record MinimapRoute(string Id, string Name, string Color, int Stops, bool Running, bool Repeat);

/// <summary>
/// The three buttons on the in-game minimap (user request 2027-01-01): player tracking, Boss Rush with the settings of the
/// Map tab, and the player's own routes. It only operates the existing services; <see cref="Changed"/> follows visible changes.
/// </summary>
public sealed class MinimapButtonsService : IDisposable
{
    private readonly MapTrackingService _tracking;
    private readonly MapTargetsService _targets;
    private readonly TrackerService _network;
    private readonly SettingsService _settings;
    private readonly object _gate = new();
    private MinimapButtonsState _state;
    private bool _routeRunning;

    public MinimapButtonsService(MapTrackingService tracking, MapTargetsService targets, TrackerService network, SettingsService settings)
    {
        (_tracking, _targets, _network, _settings) = (tracking, targets, network, settings);
        _routeRunning = AnyOwnRouteRuns();
        _state = Read();
        tracking.Changed += Update;
        settings.Changed += Update;
        targets.Changed += TargetsChanged;
    }

    public event Action? Changed;

    public MinimapButtonsState State { get { lock (_gate) return _state; } }
    /// <summary>Reported by the window for the diagnosis only.</summary>
    public (bool Visible, bool MenuOpen) Window { get; internal set; }

    /// <summary>The routes listed under "My Routes" in the Map tab, in the same order.</summary>
    public IReadOnlyList<MinimapRoute> Routes()
    {
        var active = _targets.ActiveRoutes;
        return _targets.Routes.Where(IsOwn).Select(route => new MinimapRoute(route.Id, route.Name,
            route.Color ?? MapTargetsService.ColorOf(0), route.Stops.Count, active.Contains(route.Id), route.Repeat)).ToArray();
    }

    /// <summary>
    /// Off also ends the picture analysis of the minimap, the expensive part on weak computers; a loot recording does not
    /// keep it alive. A tracking that ended on an error is shown as off, so the click starts it again.
    /// </summary>
    public void ToggleTracking()
    {
        if (_tracking.Running) _tracking.Stop();
        else _tracking.Start();
    }

    /// <summary>The same switch as in the Map tab; all its options stay as they are.</summary>
    public void ToggleBossRush()
    {
        var enabled = !_settings.Current.BossRushEnabled;
        _settings.Update(s => s.BossRushEnabled = enabled);
        if (enabled && !_network.Running) _network.Start();
    }

    /// <summary>
    /// Starts an own route on repeat, or ends it: no repeat and no marks. Only one own route runs at a time, and a route
    /// needs the player's position, so starting one switches the tracking on.
    /// </summary>
    public void ToggleRoute(string id)
    {
        var routes = Routes();
        if (routes.FirstOrDefault(route => route.Id == id) is not { Stops: > 0 } chosen) return;
        foreach (var running in routes.Where(route => route.Running)) End(running);
        if (chosen.Running) return;
        if (!chosen.Repeat) _targets.SetRouteRepeat(id, true);
        _targets.StartRoute(id);
        if (!_tracking.Running) _tracking.Start();
    }

    private void End(MinimapRoute route)
    {
        if (route.Repeat) _targets.SetRouteRepeat(route.Id, false);
        _targets.StopRoute(route.Id);
    }

    private static bool IsOwn(SavedRoute route) => route.Category is null;

    private bool AnyOwnRouteRuns()
    {
        var active = _targets.ActiveRoutes;
        return active.Count > 0 && _targets.Routes.Any(route => IsOwn(route) && active.Contains(route.Id));
    }

    private MinimapButtonsState Read() => new(
        !_settings.Current.MapTrackingActive || !_tracking.Running ? MinimapTrackingState.Off
            : _tracking.Found ? MinimapTrackingState.Found : MinimapTrackingState.Searching,
        _settings.Current.BossRushEnabled, _routeRunning);

    // Names, colours and the number of routes matter only to an open menu, which asks for them itself.
    private void TargetsChanged()
    {
        var running = AnyOwnRouteRuns();
        lock (_gate) _routeRunning = running;
        Update();
        RoutesChanged?.Invoke();
    }

    /// <summary>Routes or marks changed; only an open menu listens.</summary>
    internal event Action? RoutesChanged;

    private void Update()
    {
        lock (_gate)
        {
            var next = Read();
            if (next == _state) return;
            _state = next;
        }
        SafeEvent.Raise(Changed, "Minimap-Knöpfe");
    }

    public void Dispose()
    {
        _tracking.Changed -= Update;
        _settings.Changed -= Update;
        _targets.Changed -= TargetsChanged;
    }
}
