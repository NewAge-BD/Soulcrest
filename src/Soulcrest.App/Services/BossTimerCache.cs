using System.Text.Json;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

/// <summary>
/// Last observed boss lists per game server and map, without transient connection data. The server number comes
/// from the own character; lists seen while it is unknown are kept as server 0, count together with those of the last
/// confirmed server and move to the one confirmed next (<see cref="Select"/>).
/// The protocol exposes no channel, so a restored list never confirms a spawn.
/// </summary>
public sealed class BossTimerCache(string path, TimeProvider? time = null)
{
    private static readonly TimeSpan MaximumAge = TimeSpan.FromHours(24);
    private readonly object _gate = new();
    private readonly string _path = Path.GetFullPath(path);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private CacheDocument? _document;
    private const int Unassigned = 0;

    /// <summary>The server whose lists <see cref="Load"/> and <see cref="LoadAll"/> return; 0 = not identified yet.</summary>
    public int Server { get { lock (_gate) return Read().Server; } }

    /// <summary>
    /// Makes the lists of the confirmed server current. Lists seen before the server was known move to it: the character
    /// that saw them is the one just confirmed, unless it was switched in between. The newest list per map wins.
    /// </summary>
    public void Select(int server)
    {
        if (server <= 0) return;
        lock (_gate)
        {
            var current = Read();
            if (current.Server == server && current.Others?.ContainsKey(Unassigned) != true) return;
            var next = SwitchTo(current, server);
            if (next.Others?.ContainsKey(Unassigned) == true)
            {
                next.Maps = Known(next).ToDictionary(record => record.MapId);
                next.Others.Remove(Unassigned);
                next.LatestMap = next.Maps.MaxBy(pair => pair.Value.ObservedAtUtc).Key;
            }
            // Current even when saving fails: another server's lists must never stand in for this one's.
            _document = next;
            // A server without any list has nothing to save yet; the file keeps the previous one as current.
            if (next.Maps.Count > 0) Store(next);
        }
    }

    /// <summary>Lists of the current server and the unassigned ones, the newest per map.</summary>
    private static IEnumerable<CacheRecord> Known(CacheDocument document) =>
        document.Maps.Values.Concat(document.Others?.GetValueOrDefault(Unassigned)?.Maps.Values ?? Enumerable.Empty<CacheRecord>())
            .GroupBy(record => record.MapId).Select(maps => maps.MaxBy(record => record.ObservedAtUtc)!);

    private static CacheDocument SwitchTo(CacheDocument document, int server)
    {
        var others = new Dictionary<int, CacheServer>(document.Others ?? []);
        if (document.Maps.Count > 0) others[document.Server] = new() { LatestMap = document.LatestMap, Maps = document.Maps };
        others.Remove(server, out var found);
        return new() { Server = server, LatestMap = found?.LatestMap ?? 0, Maps = new(found?.Maps ?? []), Others = others };
    }

    /// <summary>Restores the last selected map, extrapolating its saved server-time anchor by wall time.</summary>
    public BossRushSnapshot? Load()
    {
        lock (_gate)
        {
            var document = Read();
            var unassigned = document.Others?.GetValueOrDefault(Unassigned);
            var saved = new[] { document.Maps.GetValueOrDefault(document.LatestMap), unassigned?.Maps.GetValueOrDefault(unassigned.LatestMap) }
                .OfType<CacheRecord>().MaxBy(record => record.ObservedAtUtc);
            return saved is null ? null : Restore(saved, _time.GetUtcNow());
        }
    }

    /// <summary>All valid observed maps remain available as provisional history, even after their timers elapsed.</summary>
    public IReadOnlyList<BossRushSnapshot> LoadAll()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            return Known(Read()).OrderBy(record => record.MapId).Select(record => Restore(record, now))
                .OfType<BossRushSnapshot>().ToArray();
        }
    }

    private static BossRushSnapshot? Restore(CacheRecord saved, DateTimeOffset now)
    {
        var elapsed = now - saved.SavedAtUtc;
        var age = now - saved.ObservedAtUtc;
        // A backwards system clock cannot safely advance the server clock. Observation age alone
        // does not erase a once captured list or turn an elapsed timer into a confirmed new spawn.
        if (elapsed < TimeSpan.Zero || age < TimeSpan.Zero) return null;
        var serverNow = saved.ServerUnixMs + (long)elapsed.TotalMilliseconds;
        if (!ValidTime(serverNow)) return null;
        return new(saved.MapId, saved.Bosses.ToArray(), serverNow, age, Cached: true);
    }

    /// <summary>Writes the first list, a changed list, or a changed map selection; identical refreshes do not write.</summary>
    /// <param name="server">The confirmed server, 0 while it is unknown; without a value the current one.
    /// An unknown server never replaces the last confirmed one or its lists.</param>
    public bool Save(BossRushSnapshot snapshot, int? server = null)
    {
        if (snapshot.Cached || !ValidSnapshot(snapshot)) return false;
        lock (_gate)
        {
            var current = Read();
            // Beside a confirmed server with lists the unassigned ones have their own place. Without any the file has
            // no confirmed server yet.
            var beside = server == Unassigned && current.Server != Unassigned && current.Maps.Count > 0;
            if (!beside && server is { } own && own != current.Server) current = SwitchTo(current, own);
            var target = beside ? current.Others?.GetValueOrDefault(Unassigned) ?? new() : new() { LatestMap = current.LatestMap, Maps = current.Maps };
            var bosses = snapshot.Bosses.OrderBy(b => b.SpawnId).ToArray();
            if (target.LatestMap == snapshot.MapId && target.Maps.TryGetValue(snapshot.MapId, out var previous)
                && previous.Bosses.OrderBy(b => b.SpawnId).SequenceEqual(bosses)) return false;
            var now = _time.GetUtcNow();
            var observed = now - snapshot.Age;
            if (!ValidTime(now.ToUnixTimeMilliseconds()) || !ValidTime(observed.ToUnixTimeMilliseconds())) return false;
            var maps = new Dictionary<int, CacheRecord>(target.Maps)
            {
                [snapshot.MapId] = new()
                {
                    MapId = snapshot.MapId,
                    Bosses = bosses,
                    ServerUnixMs = snapshot.ServerUnixMs,
                    SavedAtUtc = now,
                    ObservedAtUtc = observed
                }
            };
            return Store(beside
                ? new()
                {
                    Server = current.Server, LatestMap = current.LatestMap, Maps = current.Maps,
                    Others = new(current.Others ?? []) { [Unassigned] = new() { LatestMap = snapshot.MapId, Maps = maps } }
                }
                : new() { Server = current.Server, LatestMap = snapshot.MapId, Maps = maps, Others = current.Others });
        }
    }

    private bool Store(CacheDocument next)
    {
        try
        {
            JsonFile.Save(_path, next);
            _document = next;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogFile.Error("Boss timer cache save", error);
            return false;
        }
    }

    private CacheDocument Read()
    {
        if (_document is not null) return _document;
        try
        {
            if (File.Exists(_path))
            {
                using var stream = File.OpenRead(_path);
                var document = JsonSerializer.Deserialize<CacheDocument>(stream);
                if (document is null || document.Version != 1 || document.Server < 0 || !ValidMaps(document.LatestMap, document.Maps)
                    || document.Others is { } others && (others.Count > 128 || others.ContainsKey(document.Server)
                        || others.Any(pair => pair.Key < 0 || pair.Value is null || !ValidMaps(pair.Value.LatestMap, pair.Value.Maps))))
                    throw new InvalidDataException("Invalid boss timer cache.");
                return _document = document;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            // Preserve the unreadable file. A subsequent real list can atomically replace it.
            LogFile.Error("Boss timer cache load", error);
        }
        return _document = new();
    }

    private static bool ValidSnapshot(BossRushSnapshot snapshot) => snapshot.MapId > 0
        && ValidBosses(snapshot.Bosses) && ValidTime(snapshot.ServerUnixMs)
        && snapshot.Age >= TimeSpan.Zero && snapshot.Age <= MaximumAge;

    private static bool ValidMaps(int latest, Dictionary<int, CacheRecord>? maps) => maps is { Count: >= 1 and <= 128 }
        && maps.ContainsKey(latest) && maps.All(pair => ValidRecord(pair.Key, pair.Value));

    private static bool ValidRecord(int map, CacheRecord? record) => record is not null
        && map > 0 && map == record.MapId && ValidBosses(record.Bosses) && ValidTime(record.ServerUnixMs)
        && ValidTime(record.SavedAtUtc.ToUnixTimeMilliseconds()) && ValidTime(record.ObservedAtUtc.ToUnixTimeMilliseconds())
        && record.ObservedAtUtc <= record.SavedAtUtc && record.SavedAtUtc - record.ObservedAtUtc <= MaximumAge;

    private static bool ValidBosses(IReadOnlyList<BossSpawn>? bosses) => bosses is { Count: >= 1 and <= 128 }
        && bosses.All(b => b is not null && b.SpawnId > 0
            && (b.SpawnUnixMs is { } at ? ValidTime(at) : !b.Spawned))
        && bosses.Select(b => b.SpawnId).Distinct().Count() == bosses.Count;

    private static bool ValidTime(long unixMs) => unixMs is >= 1577836800000 and < 4102444800000; // 2020–2100

    private sealed class CacheDocument
    {
        public CacheDocument() { }
        public int Version { get; set; } = 1;
        /// <summary>Files of earlier versions have no server; their lists go to the next confirmed one.</summary>
        public int Server { get; set; }
        public int LatestMap { get; set; }
        public Dictionary<int, CacheRecord> Maps { get; set; } = [];
        public Dictionary<int, CacheServer>? Others { get; set; }
    }

    private sealed class CacheServer
    {
        public CacheServer() { }
        public int LatestMap { get; set; }
        public Dictionary<int, CacheRecord> Maps { get; set; } = [];
    }

    private sealed class CacheRecord
    {
        public CacheRecord() { }
        public int MapId { get; set; }
        public BossSpawn[] Bosses { get; set; } = [];
        public long ServerUnixMs { get; set; }
        public DateTimeOffset SavedAtUtc { get; set; }
        public DateTimeOffset ObservedAtUtc { get; set; }
    }
}