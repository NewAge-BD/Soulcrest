using System.Diagnostics;
using Soulcrest.Ocr.MapTracking;

namespace Soulcrest.App.Services;

/// <summary>
/// Releases map references nobody searched for a while (user request 2026-12-22): one map holds up to
/// ~250 MB, and a single look at the world map or the pet window loads all of them.
/// </summary>
public sealed partial class MapTrackingService
{
    /// <summary>Long enough for looking back and forth between maps; reloading from the cache is short.</summary>
    internal TimeSpan UnusedMapLimit { get; set; } = TimeSpan.FromMinutes(3);
    internal readonly Dictionary<string, long> _mapUsedAt = []; // Stopwatch timestamps; under _gate

    /// <summary>Maps whose references are in memory (diagnosis).</summary>
    public int LoadedMapCount
    {
        get { lock (_gate) return _coarse.Keys.Union(_fine.Keys).Count(); }
    }

    private void MarkMapUsed(string mapId)
    {
        lock (_gate) _mapUsedAt[mapId] = Stopwatch.GetTimestamp();
    }

    /// <summary>
    /// Only the tracking loop calls this, and only while no detection runs: a detection uses its locator
    /// outside the lock. The visual fallback keeps every map, because it recognizes a map change by
    /// searching all loaded references.
    /// </summary>
    internal int ReleaseUnusedMaps()
    {
        if (UsesVisualFallback) return 0;
        var released = new List<MapLocator>();
        var maps = 0;
        lock (_gate)
        {
            var now = Stopwatch.GetTimestamp();
            foreach (var id in _coarse.Keys.Union(_fine.Keys).ToArray())
            {
                if (id == _currentMap || id == _worldContext?.Snapshot.SoulcrestMapId || _worldMapOpen && id == _worldMapId)
                {
                    _mapUsedAt[id] = now; // the limit starts when the player leaves the map
                    continue;
                }
                if (Stopwatch.GetElapsedTime(_mapUsedAt.TryAdd(id, now) ? now : _mapUsedAt[id], now) < UnusedMapLimit) continue;
                // World and coarse locator share one reference: a map goes as a whole.
                foreach (var locators in new[] { _world, _coarse, _fine })
                    if (locators.Remove(id, out var locator)) released.Add(locator);
                _mapUsedAt.Remove(id);
                maps++;
            }
        }
        foreach (var locator in released) locator.Dispose();
        foreach (var reference in released.Select(locator => locator.Reference).Distinct()) reference.Dispose();
        // The descriptors also live in large managed arrays, which only a full collection returns.
        if (maps > 0) GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
        return maps;
    }

    /// <summary>
    /// Waits for the next network context. A long stay (dungeon) releases the unused maps, also when
    /// context messages keep restarting the wait; it still neither captures nor searches anything.
    /// </summary>
    private async Task WaitSuspendedAsync(Task? detecting, CancellationToken token)
    {
        if (detecting is null or { IsCompleted: true }) ReleaseUnusedMaps();
        var change = WaitForContextChangeAsync(token, suspended: true);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        var elapsed = Task.Delay(UnusedMapLimit, limit.Token);
        if (await Task.WhenAny(change, elapsed) == elapsed && !token.IsCancellationRequested && detecting is null or { IsCompleted: true })
            ReleaseUnusedMaps();
        limit.Cancel();
        await change;
    }
}
