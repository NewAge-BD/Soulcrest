namespace Soulcrest.App.Network;

/// <summary>
/// Chooses between several possible ways to the game server (local relay, network adapters). A route is kept while one of
/// its open connections has delivered readable game messages. Until then a new game connection on another route is followed
/// at once, and without one the routes take turns. The first route gets more time: a quiet game is no proof against it.
/// </summary>
internal sealed class CaptureRouteSelector
{
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    internal static readonly TimeSpan AlternativePatience = TimeSpan.FromSeconds(10);
    private readonly object _gate = new();
    private HashSet<(string Device, string Stream)> _seen = [];
    private string? _device;
    private DateTimeOffset _since;
    private bool _confirmed;
    private int _candidates;
    private long _switches;

    internal (int Candidates, long Switches, bool Confirmed) Diagnostics
    {
        get { lock (_gate) return (_candidates, _switches, _confirmed); }
    }

    /// <summary>
    /// The route to read now. <paramref name="readable"/> tells whether an open connection of that route has delivered
    /// game messages on its device.
    /// </summary>
    internal CaptureTarget? Choose(IReadOnlyList<CaptureTarget> candidates, Func<CaptureTarget, bool> readable, DateTimeOffset now)
    {
        lock (_gate)
        {
            _candidates = candidates.Count;
            var previous = _seen;
            _seen = candidates.SelectMany(GameConnections).ToHashSet();
            var index = IndexOf(candidates);
            if (index < 0)
            {
                _device = null;
                _confirmed = false;
                if (candidates.Count == 0) return null;
                return Use(candidates[0], now);
            }
            _confirmed = readable(candidates[index]);
            if (now < _since || _confirmed || candidates.Count == 1) _since = now;
            if (_confirmed) return candidates[index];
            for (var i = 0; i < candidates.Count; i++)
            {
                if (GameConnections(candidates[i]).All(previous.Contains)) continue;
                if (i == index) break;
                _switches++;
                return Use(candidates[i], now);
            }
            if (now - _since < (index == 0 ? Patience : AlternativePatience)) return candidates[index];
            _switches++;
            return Use(candidates[(index + 1) % candidates.Count], now);
        }
    }

    /// <summary>The current route in a newer snapshot, without ever switching.</summary>
    internal CaptureTarget? Current(IReadOnlyList<CaptureTarget> candidates)
    {
        lock (_gate) return IndexOf(candidates) is >= 0 and var index ? candidates[index] : null;
    }

    /// <summary>Web connections come and go all the time and never announce the game server.</summary>
    private static IEnumerable<(string Device, string Stream)> GameConnections(CaptureTarget target) =>
        (target.Connections ?? new HashSet<CaptureConnection>()).Where(connection => !GameSockets.IsWeb(connection.RemotePort))
            .Select(connection => (target.Device, connection.StreamKey));

    private CaptureTarget Use(CaptureTarget target, DateTimeOffset now)
    {
        _device = target.Device;
        _since = now;
        _confirmed = false;
        return target;
    }

    private int IndexOf(IReadOnlyList<CaptureTarget> candidates)
    {
        for (var i = 0; i < candidates.Count; i++)
            if (string.Equals(candidates[i].Device, _device, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}
