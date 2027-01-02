using System.Collections.Immutable;
using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace Soulcrest.App.Services;

internal enum LifeskillEventKind { Started, Harvested, Position, Gap, Completed, Interrupted, Failed }

/// <summary>One line of an old gathering journal, without network identities, socket keys or targets.</summary>
internal sealed record LifeskillSessionEvent
{
    public int SchemaVersion { get; init; } = 1;
    public long Sequence { get; init; }
    public LifeskillEventKind Kind { get; init; }
    public DateTimeOffset At { get; init; }
    public DateOnly? FarmDay { get; init; }
    public TimeSpan Elapsed { get; init; }
    public LootTrackerCharacterSnapshot? Character { get; init; }
    public ImmutableArray<LootTrackerLoot> Items { get; init; } = [];
    public string? MapId { get; init; }
    public string? MapName { get; init; }
    public double? X { get; init; }
    public double? Y { get; init; }
    public LootTrackerGatherVisit? GatherVisit { get; init; }
    public int? GatherableId { get; init; }
    public bool StartsMovementSegment { get; init; }
}

/// <summary>The summary holds more values; only these decide whether it belongs to the journal.</summary>
internal sealed record LifeskillCheckpoint(int SchemaVersion, string SessionId, long ThroughSequence);

internal sealed record LifeskillStoreRead(IReadOnlyList<LootTrackerSession> Sessions,
    IReadOnlyList<string> Issues)
{
    public bool CleanupPending { get; init; }
}

/// <summary>
/// Reads and deletes the gathering sessions that versions before the unified session wrote: one journal and a
/// small checkpoint per directory. Journal records are authoritative and never added to checkpoint totals.
/// </summary>
public sealed class LifeskillSessionStore
{
    internal const int MaximumRecordBytes = 256 * 1024;
    internal const long MaximumSessionRecords = 1_000_000;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly SessionFolders _folders;

    public LifeskillSessionStore(string root) : this(root, null, null) { }

    internal LifeskillSessionStore(string root, Action<string, string>? move, Action<string>? delete) => _folders = new(root, move, delete);

    internal bool Delete(string id) => _folders.Delete(id);

    internal LifeskillStoreRead Read()
    {
        SafeStorage.Check(_folders.Root);
        if (!Directory.Exists(_folders.Root)) return new([], []);
        var cleanupPending = _folders.CleanUp();
        var sessions = new List<LootTrackerSession>();
        var issues = new List<string>();
        foreach (var directory in _folders.All())
        {
            var id = Path.GetFileName(directory);
            var state = new LifeskillSessionState(id);
            var damaged = false;
            try
            {
                SafeStorage.Check(directory);
                var journal = Path.Combine(directory, "events-0001.jsonl");
                if (File.Exists(journal) && (File.GetAttributes(journal) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Reparse journal rejected.");
                if (!File.Exists(journal)) continue;
                damaged |= ReadJournal(journal, state, issues);
                var checkpoint = Path.Combine(directory, "summary-v1.json");
                if (File.Exists(checkpoint))
                {
                    var saved = new FileInfo(checkpoint).Length > 64 * 1024 ? null
                        : JsonSerializer.Deserialize<LifeskillCheckpoint>(File.ReadAllText(checkpoint));
                    if (saved is null || saved.SchemaVersion is not (1 or 2 or 3 or 4) || saved.SchemaVersion != state.SchemaVersion || saved.SessionId != id || saved.ThroughSequence > state.Sequence)
                    { damaged = true; issues.Add("invalid-session-checkpoint"); }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException or InvalidDataException)
            { damaged = true; issues.Add("unreadable-session-journal"); }
            if (state.Started && state.HasAttempts)
                sessions.Add(state.Recover() with { CoverageLimited = state.CoverageLimited || damaged });
        }
        return new(sessions.OrderByDescending(session => session.StartedAt).ToArray(), issues.Distinct(StringComparer.Ordinal).ToArray())
            { CleanupPending = cleanupPending };
    }

    private static bool ReadJournal(string path, LifeskillSessionState state, ICollection<string> issues)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
            bufferSize: 8192, FileOptions.SequentialScan);
        var buffer = new byte[8192];
        var line = new ArrayBufferWriter<byte>();
        long records = 0;
        int count;
        while ((count = stream.Read(buffer)) > 0)
        {
            var offset = 0;
            while (offset < count)
            {
                var rest = buffer.AsSpan(offset, count - offset);
                var newline = rest.IndexOf((byte)'\n');
                var length = newline < 0 ? rest.Length : newline;
                if (line.WrittenCount + length > MaximumRecordBytes)
                { issues.Add("journal-record-size-limit"); return true; }
                line.Write(rest[..length]);
                offset += length;
                if (newline < 0) continue;
                offset++;
                if (++records > MaximumSessionRecords)
                { issues.Add("journal-record-count-limit"); return true; }
                // Decode only a completed line. Invalid UTF-8 in an unfinished tail cannot destroy
                // already processed lines, even when they share this read buffer.
                var entry = JsonSerializer.Deserialize<LifeskillSessionEvent>(Utf8.GetString(line.WrittenSpan));
                if (entry is null || !state.TryApply(entry))
                { issues.Add("invalid-journal-record"); return true; }
                line.Clear();
            }
        }
        if (line.WrittenCount == 0) return false;
        issues.Add("incomplete-journal-tail");
        return true;
    }

}

/// <summary>Rebuilds one session from its journal lines; contains no source logic.</summary>
internal sealed class LifeskillSessionState(string id)
{
    private readonly Dictionary<string, LootTrackerLoot> _loot = new(StringComparer.Ordinal);
    private readonly List<(string MapId, string MapName, List<LootTrackerRoutePoint> Points)> _segments = [];
    private bool _break = true;
    private readonly List<LootTrackerTimelineEvent> _timeline = [];
    private TimeSpan _lastMovementElapsed;
    private bool _movementBreak = true;
    private readonly List<LootTrackerGatherVisit> _gatherVisits = [];
    private readonly HashSet<string> _visitIds = new(StringComparer.Ordinal);
    private int _routeSection;
    private LootTrackerCharacterSnapshot? _character;
    private DateTimeOffset _startedAt;
    private DateOnly _farmDay;
    private DateTimeOffset? _lastLootAt, _lastAttemptAt;
    private TimeSpan _lastAttemptElapsed;
    private LootTrackerSessionStatus _status = LootTrackerSessionStatus.Live;
    private long _harvestCount, _itemCount;
    private long? _failedHarvestCount;
    private string _location = "";

    public long Sequence { get; private set; }
    public bool Started { get; private set; }
    public bool CoverageLimited { get; private set; }
    public int SchemaVersion { get; private set; }
    public bool HasAttempts => _harvestCount > 0 || _failedHarvestCount > 0;

    private bool CanApply(LifeskillSessionEvent entry)
    {
        if (entry.SchemaVersion is not (1 or 2 or 3 or 4) || Started && entry.SchemaVersion != SchemaVersion
            || !Enum.IsDefined(entry.Kind) || entry.Sequence != Sequence + 1
            || entry.Elapsed < TimeSpan.Zero || (Started && _status != LootTrackerSessionStatus.Live)) return false;
        if (!Started)
            return entry.Kind == LifeskillEventKind.Started && entry.Character is { } character
                && entry.At != default && (entry.FarmDay is null || entry.FarmDay == LootFarmDay.Get(entry.At))
                && Guid.TryParse(character.ProfileId, out _) && !string.IsNullOrWhiteSpace(character.Name);
        if (entry.Kind == LifeskillEventKind.Started) return false;
        if (entry.FarmDay is not null) return false;
        if (entry.GatherVisit is { } visit && (SchemaVersion < 3
            || entry.Kind is not (LifeskillEventKind.Harvested or LifeskillEventKind.Failed)
            || !ValidVisit(visit, entry))) return false;
        if (entry.GatherableId is not null && (SchemaVersion < 4 || entry.GatherableId <= 0
            || entry.Kind is not (LifeskillEventKind.Harvested or LifeskillEventKind.Failed))) return false;
        switch (entry.Kind)
        {
            case LifeskillEventKind.Harvested:
                if (entry.Items.IsDefaultOrEmpty || entry.Elapsed < _lastAttemptElapsed
                    || entry.Items.Any(item => item is null || item.Kind != LootTrackerLootKind.Item || item.Quantity <= 0 || string.IsNullOrWhiteSpace(item.Id))) return false;
                long amount = 0;
                try
                {
                    foreach (var item in entry.Items) amount = checked(amount + item.Quantity);
                    _ = checked(_itemCount + amount);
                    _ = checked(_harvestCount + 1);
                    foreach (var group in entry.Items.GroupBy(item => item.Id))
                    {
                        long added = 0;
                        foreach (var item in group) added = checked(added + item.Quantity);
                        _ = checked((_loot.GetValueOrDefault(group.Key)?.Quantity ?? 0) + added);
                    }
                }
                catch (OverflowException) { return false; }
                return true;
            case LifeskillEventKind.Failed:
                return SchemaVersion >= 2 && entry.Items.IsDefaultOrEmpty
                    && entry.Elapsed >= _lastAttemptElapsed && _failedHarvestCount < long.MaxValue;
            case LifeskillEventKind.Position:
                return (SchemaVersion < 3 || SchemaVersion >= 4 && entry.Elapsed >= _lastMovementElapsed)
                    && !string.IsNullOrWhiteSpace(entry.MapId) && entry.X is { } x && entry.Y is { } y
                    && double.IsFinite(x) && double.IsFinite(y) && x >= 0 && y >= 0;
            default:
                return true;
        }
    }

    public bool TryApply(LifeskillSessionEvent entry)
    {
        if (!CanApply(entry)) return false;
        if (!Started)
        {
            _character = entry.Character;
            _startedAt = entry.At;
            _farmDay = entry.FarmDay ?? LootFarmDay.Get(entry.At);
            SchemaVersion = entry.SchemaVersion;
            _failedHarvestCount = SchemaVersion >= 2 ? 0 : null;
            Started = true;
        }
        if (entry.GatherVisit is { } visit)
        {
            _gatherVisits.Add(visit); _visitIds.Add(visit.Id); _break = false;
            if (_location.Length == 0) _location = visit.MapName;
        }
        if (entry.Kind is LifeskillEventKind.Harvested or LifeskillEventKind.Failed)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{id}:{entry.Sequence}"));
            _timeline.Add(new(new Guid(hash.AsSpan(0, 16)).ToString("N"),
                entry.Kind == LifeskillEventKind.Harvested ? LootTrackerTimelineEventKind.HarvestSuccess : LootTrackerTimelineEventKind.HarvestFailure,
                entry.At, entry.Elapsed) { Loot = entry.Items, GatherVisit = entry.GatherVisit, GatherableId = entry.GatherableId ?? entry.GatherVisit?.GatherableId });
        }
        switch (entry.Kind)
        {
            case LifeskillEventKind.Harvested:
                var amount = entry.Items.Sum(item => item.Quantity);
                foreach (var item in entry.Items)
                    _loot[item.Id] = item with { Quantity = (_loot.GetValueOrDefault(item.Id)?.Quantity ?? 0) + item.Quantity, MobId = null };
                _itemCount += amount;
                _harvestCount++;
                _lastLootAt = entry.At;
                _lastAttemptAt = entry.At;
                _lastAttemptElapsed = entry.Elapsed;
                break;
            case LifeskillEventKind.Failed:
                _failedHarvestCount++;
                _lastAttemptAt = entry.At;
                _lastAttemptElapsed = entry.Elapsed;
                break;
            case LifeskillEventKind.Position:
                if ((SchemaVersion >= 4 ? entry.StartsMovementSegment || _movementBreak : _break)
                    || _segments.Count == 0 || _segments[^1].MapId != entry.MapId)
                    _segments.Add((entry.MapId!, entry.MapName ?? entry.MapId!, []));
                if (SchemaVersion < 4) _break = false;
                _segments[^1].Points.Add(new(entry.X!.Value, entry.Y!.Value, entry.At, entry.Elapsed));
                _lastMovementElapsed = entry.Elapsed; _movementBreak = false;
                if (_location.Length == 0) _location = entry.MapName ?? entry.MapId!;
                break;
            case LifeskillEventKind.Gap:
                if (!_break && _gatherVisits.Count > 0) _routeSection++;
                _break = true; _movementBreak = true;
                CoverageLimited = true;
                break;
            case LifeskillEventKind.Completed:
            case LifeskillEventKind.Interrupted:
                _status = entry.Kind == LifeskillEventKind.Completed ? LootTrackerSessionStatus.Completed : LootTrackerSessionStatus.Interrupted;
                break;
        }
        Sequence = entry.Sequence;
        return true;
    }

    private bool ValidVisit(LootTrackerGatherVisit visit, LifeskillSessionEvent entry) =>
        Guid.TryParseExact(visit.Id, "N", out _) && !_visitIds.Contains(visit.Id)
        && visit.Section == _routeSection && !string.IsNullOrWhiteSpace(visit.MapId)
        && !string.IsNullOrWhiteSpace(visit.MapName) && !string.IsNullOrWhiteSpace(visit.Name)
        && visit.MapSize > 0 && visit.At == entry.At
        && visit.Succeeded == (entry.Kind == LifeskillEventKind.Harvested)
        && (visit.GatherableId is null or > 0)
        && (visit.CatalogNodeId is null || !string.IsNullOrWhiteSpace(visit.CatalogNodeId) && visit.GatherableId is > 0)
        && ValidCoordinate(visit.OriginalX, visit.MapSize) && ValidCoordinate(visit.OriginalY, visit.MapSize)
        && ValidCoordinate(visit.X, visit.MapSize) && ValidCoordinate(visit.Y, visit.MapSize);

    private static bool ValidCoordinate(double value, int size) => double.IsFinite(value) && value >= 0 && value <= size;

    /// <summary>A journal without an end was interrupted; it counts up to its last attempt.</summary>
    public LootTrackerSession Recover() => new()
    {
        Id = id, Kind = LootTrackerSessionKind.Lifeskill,
        Status = _status == LootTrackerSessionStatus.Live ? LootTrackerSessionStatus.Interrupted : _status,
        StartedAt = _startedAt, EndedAt = _lastAttemptAt, LastLootAt = _lastLootAt, FarmDay = _farmDay,
        Elapsed = _lastAttemptElapsed, Character = _character, Location = _location,
        HarvestCount = _harvestCount, FailedHarvestCount = _failedHarvestCount, ItemCount = _itemCount, CoverageLimited = CoverageLimited,
        FarmRouteVersion = SchemaVersion >= 3 ? 1 : 0,
        GatherVisits = _gatherVisits.ToImmutableArray(),
        FarmRoutePoints = LifeskillFarmRouteBuilder.Build(_gatherVisits),
        Loot = _loot.Values.OrderBy(item => item.Id, StringComparer.Ordinal).ToImmutableArray(),
        RouteSegments = _segments.Select(segment => new LootTrackerRouteSegment(segment.MapId, segment.MapName,
            segment.Points.Where(point => point.Elapsed is { } at && at <= _lastAttemptElapsed).ToImmutableArray()))
            .Where(segment => !segment.Points.IsEmpty).ToImmutableArray(),
        TimelineVersion = 1,
        TimelineEvents = _timeline.ToImmutableArray(),
    };
}
