using System.Buffers;
using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Soulcrest.App.Services;

internal sealed record FarmLootStoreRead(IReadOnlyList<LootTrackerSession> Sessions, IReadOnlyList<string> Issues)
{
    public bool CleanupPending { get; init; }
}

/// <summary>
/// Reads and deletes the grind, dungeon and Abyss sessions that versions before the unified session wrote.
/// The last complete journal record owns the totals; the small checkpoint is only checked, never added.
/// </summary>
public sealed class FarmLootSessionStore
{
    internal const int MaximumRecordBytes = 1024 * 1024;
    internal const long MaximumSessionBytes = 128L * 1024 * 1024;
    internal const long MaximumSessionRecords = 1_000_000;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Options = new()
    {
        MaxDepth = 32, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        TypeInfoResolver = JsonRetiredFields.Tolerate<LootTrackerLoot>("MarketValue"),
    };
    private readonly SessionFolders _folders;
    private readonly object _gate = new();

    public FarmLootSessionStore(string root) : this(root, null, null) { }

    internal FarmLootSessionStore(string root, Action<string, string>? move, Action<string>? delete)
    {
        _folders = new(root, move, delete);
    }

    internal FarmLootStoreRead Read()
    {
        lock (_gate)
        {
            SafeStorage.Check(_folders.Root);
            if (!Directory.Exists(_folders.Root)) return new([], []);
            var cleanupPending = _folders.CleanUp();
            var sessions = new List<LootTrackerSession>(); var issues = new List<string>();
            foreach (var directory in _folders.All())
            {
                var id = Path.GetFileName(directory);
                Cursor? cursor = null; var damaged = false;
                try
                {
                    SafeStorage.Check(directory);
                    cursor = ReadJournal(id, directory, issues, out damaged);
                    if (cursor is not null) damaged |= CheckCheckpoint(id, directory, cursor.Sequence, issues);
                }
                catch (Exception error) when (IsStorageError(error))
                { damaged = true; issues.Add("unreadable-farm-session"); }
                if (cursor is not null)
                {
                    var session = Recover(cursor.Snapshot);
                    sessions.Add(session with { CoverageLimited = session.CoverageLimited || damaged });
                }
            }
            return new(sessions.OrderByDescending(session => session.StartedAt).ThenBy(session => session.Id, StringComparer.Ordinal).ToArray(),
                issues.Distinct(StringComparer.Ordinal).ToArray()) { CleanupPending = cleanupPending };
        }
    }

    internal bool Delete(string id) { lock (_gate) return _folders.Delete(id); }

    private static Cursor? ReadJournal(string id, string directory, ICollection<string> issues, out bool damaged)
    {
        damaged = false;
        var path = Path.Combine(directory, "events-0001.jsonl"); SafeStorage.Check(path);
        if (!File.Exists(path)) return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 8192, FileOptions.SequentialScan);
        var buffer = new byte[8192]; var line = new ArrayBufferWriter<byte>();
        Cursor? result = null; long consumed = 0; int count;
        try
        {
            while ((count = stream.Read(buffer)) > 0)
            {
                var offset = 0;
                while (offset < count)
                {
                    var rest = buffer.AsSpan(offset, count - offset); var newline = rest.IndexOf((byte)'\n');
                    var length = newline < 0 ? rest.Length : newline;
                    if (line.WrittenCount + length + 1 > MaximumRecordBytes)
                    { issues.Add("farm-journal-record-size-limit"); damaged = true; return result; }
                    line.Write(rest[..length]); offset += length;
                    if (newline < 0) continue;
                    offset++; consumed += line.WrittenCount + 1L;
                    if (consumed > MaximumSessionBytes || (result?.Sequence ?? 0) >= MaximumSessionRecords)
                    { issues.Add("farm-journal-session-limit"); damaged = true; return result; }
                    using var json = JsonDocument.Parse(Utf8.GetString(line.WrittenSpan), new JsonDocumentOptions { MaxDepth = 32 });
                    RejectDuplicateProperties(json.RootElement);
                    var entry = json.RootElement.Deserialize<JournalEntry>(Options);
                    if (entry is null || entry.SchemaVersion is not (1 or 2 or 3 or 4 or 5) || entry.Sequence != (result?.Sequence ?? 0) + 1
                        || entry.Snapshot is null || entry.Snapshot.Id != id)
                        throw new InvalidDataException("Invalid journal record identity or sequence.");
                    var snapshot = entry.Snapshot;
                    if (snapshot.Kind == LootTrackerSessionKind.Abyss && entry.SchemaVersion is not (3 or 4 or 5)
                        || snapshot.Kind != LootTrackerSessionKind.Abyss && entry.SchemaVersion == 4
                        || result?.SchemaVersion == 4 && entry.SchemaVersion is not (4 or 5)
                        || result?.SchemaVersion == 5 && entry.SchemaVersion != 5)
                        throw new InvalidDataException("Abyss residence requires its versioned journal contract.");
                    if (entry.SchemaVersion == 5)
                    {
                        if (snapshot.TimelineVersion != 1 || snapshot.TimelineEvents.IsDefault || !snapshot.TimelineEvents.IsEmpty
                            || entry.TimelineEventDelta is not { IsDefault: false } timeline)
                            throw new InvalidDataException("Missing or duplicated exact timeline delta.");
                        snapshot = snapshot with { TimelineEvents = (result?.Snapshot.TimelineEvents ?? []).AddRange(timeline) };
                    }
                    else if (entry.TimelineEventDelta is not null || snapshot.TimelineVersion != 0 || !snapshot.TimelineEvents.IsDefaultOrEmpty)
                        throw new InvalidDataException("Legacy journals cannot contain exact timeline facts.");
                    if (entry.SchemaVersion == 4 || entry.SchemaVersion == 5 && snapshot.Kind == LootTrackerSessionKind.Abyss)
                    {
                        if (snapshot.CombatEvents.IsDefault || !snapshot.CombatEvents.IsEmpty
                            || snapshot.GatherVisits.IsDefault || !snapshot.GatherVisits.IsEmpty
                            || entry.CombatEventDelta is not { IsDefault: false } combat
                            || entry.HarvestVisitDelta is not { IsDefault: false } harvest)
                            throw new InvalidDataException("Missing or duplicated Abyss marker delta.");
                        snapshot = snapshot with
                        {
                            CombatEvents = (result?.Snapshot.CombatEvents ?? []).AddRange(combat),
                            GatherVisits = (result?.Snapshot.GatherVisits ?? []).AddRange(harvest)
                        };
                    }
                    else if (entry.CombatEventDelta is not null || entry.HarvestVisitDelta is not null
                        || !snapshot.CombatEvents.IsDefaultOrEmpty || !snapshot.GatherVisits.IsDefaultOrEmpty)
                        throw new InvalidDataException("Legacy journals cannot contain Abyss markers.");
                    if (entry.SchemaVersion == 1)
                    { if (entry.RouteDelta is not null) throw new InvalidDataException("Unexpected legacy route delta."); }
                    else
                    {
                        if (snapshot.RouteSegments.IsDefault || !snapshot.RouteSegments.IsEmpty || entry.RouteDelta is not { } delta)
                            throw new InvalidDataException("Missing or duplicated farm route data.");
                        snapshot = snapshot with { RouteSegments = ApplyRouteChange(result?.Snapshot, snapshot, delta) };
                    }
                    ValidateSnapshot(snapshot);
                    if (result is not null) ValidateTransition(result.Snapshot, snapshot);
                    result = new(entry.Sequence, snapshot) { SchemaVersion = entry.SchemaVersion }; line.Clear();
                }
            }
            if (line.WrittenCount > 0) { issues.Add("incomplete-farm-journal-tail"); damaged = true; }
        }
        catch (Exception error) when (IsStorageError(error))
        { issues.Add("invalid-farm-journal-record"); damaged = true; }
        return result;
    }

    private static bool CheckCheckpoint(string id, string directory, long sequence, ICollection<string> issues)
    {
        var path = Path.Combine(directory, "summary-v1.json"); SafeStorage.Check(path);
        if (!File.Exists(path)) return false;
        try
        {
            if (new FileInfo(path).Length > 64 * 1024) throw new InvalidDataException("Checkpoint is too large.");
            using var json = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { MaxDepth = 16 });
            RejectDuplicateProperties(json.RootElement);
            var checkpoint = json.RootElement.Deserialize<Checkpoint>();
            if (checkpoint is null || checkpoint.SchemaVersion is not (1 or 2) || checkpoint.SessionId != id
                || checkpoint.ThroughSequence < 1 || checkpoint.ThroughSequence > sequence)
                throw new InvalidDataException("Invalid checkpoint.");
            return false;
        }
        catch (Exception error) when (IsStorageError(error)) { issues.Add("invalid-farm-session-checkpoint"); return true; }
    }

    private static LootTrackerSession Recover(LootTrackerSession session)
    {
        if (session.Status != LootTrackerSessionStatus.Live) return session;
        var end = (session.Kind == LootTrackerSessionKind.Abyss ? session.LastPresenceAt : session.LastLootAt)
            ?? session.StartedAt;
        var elapsed = session.Elapsed <= end - session.StartedAt ? session.Elapsed : end - session.StartedAt;
        var routes = TrimRoute(session, end, elapsed);
        return session with { Status = LootTrackerSessionStatus.Interrupted, EndedAt = end, Elapsed = elapsed, RouteSegments = routes,
            CombatEvents = session.CombatEvents.Where(item => item.At <= end && item.Elapsed <= elapsed).ToImmutableArray(),
            GatherVisits = session.GatherVisits.Where(item => item.At <= end).ToImmutableArray(),
            TimelineEvents = session.TimelineEvents.Where(item => item.At <= end && item.Elapsed <= elapsed).ToImmutableArray() };
    }

    private static ImmutableArray<LootTrackerRouteSegment> TrimRoute(LootTrackerSession session, DateTimeOffset end, TimeSpan elapsed) =>
        session.RouteSegments.Select(segment => segment with
        { Points = segment.Points.Where(point => (point.At is null || point.At <= end)
            && (point.Elapsed is null || point.Elapsed <= elapsed)).ToImmutableArray() })
        .Where(segment => !segment.Points.IsEmpty).ToImmutableArray();

    private static ImmutableArray<LootTrackerRouteSegment> ApplyRouteChange(LootTrackerSession? previous,
        LootTrackerSession next, RouteDelta delta)
    {
        if (delta.LastSegmentPoints.IsDefault || delta.Segments.IsDefault || delta.ExistingSegments < 0)
            throw new InvalidDataException("Invalid route delta.");
        var before = previous?.RouteSegments ?? [];
        if (delta.Replace)
        {
            if (delta.ExistingSegments != 0 || !delta.LastSegmentPoints.IsEmpty || previous is null
                || next.Status == LootTrackerSessionStatus.Live || next.EndedAt is not { } end
                || !SameRoute(delta.Segments, TrimRoute(previous, end, next.Elapsed)))
                throw new InvalidDataException("Invalid route truncation.");
            return delta.Segments;
        }
        if (delta.ExistingSegments != before.Length || before.IsEmpty && !delta.LastSegmentPoints.IsEmpty)
            throw new InvalidDataException("Route delta does not match its prefix.");
        var result = before.ToBuilder();
        if (!delta.LastSegmentPoints.IsEmpty)
            result[^1] = result[^1] with { Points = result[^1].Points.AddRange(delta.LastSegmentPoints) };
        result.AddRange(delta.Segments);
        return result.ToImmutable();
    }

    private static bool SameRoute(ImmutableArray<LootTrackerRouteSegment> left, ImmutableArray<LootTrackerRouteSegment> right) =>
        left.Length == right.Length && left.Zip(right).All(pair => pair.First is not null && pair.Second is not null
            && pair.First.MapId == pair.Second.MapId && pair.First.MapName == pair.Second.MapName
            && !pair.First.Points.IsDefault && !pair.Second.Points.IsDefault && pair.First.Points.SequenceEqual(pair.Second.Points));

    private static void ValidateSnapshot(LootTrackerSession session)
    {
        if (!ValidId(session.Id) || session.Kind is not (LootTrackerSessionKind.Grind or LootTrackerSessionKind.Dungeon or LootTrackerSessionKind.Abyss)
            || !Enum.IsDefined(session.Status) || !Enum.IsDefined(session.Mode)
            || (session.Mode != LootTrackerSessionMode.Normal && session.Kind != LootTrackerSessionKind.Grind)
            || session.StartedAt == default || session.Elapsed < TimeSpan.Zero
            || (session.FarmDay is { } farmDay && farmDay != LootFarmDay.Get(session.StartedAt))
            || session.EndedAt < session.StartedAt || session.LastLootAt < session.StartedAt
            || session.LastPresenceAt < session.StartedAt
            || (session.EndedAt is { } end && session.LastLootAt > end)
            || (session.EndedAt is { } presenceEnd && session.LastPresenceAt > presenceEnd)
            || (session.Kind == LootTrackerSessionKind.Abyss && (session.LastPresenceAt is null || session.LastLootAt > session.LastPresenceAt))
            || (session.Status == LootTrackerSessionStatus.Live ? session.EndedAt is not null : session.EndedAt is null))
            throw new InvalidDataException("Invalid farm session metadata.");
        if (session.Character is not { } character || !Guid.TryParse(character.ProfileId, out var profile) || profile == Guid.Empty
            || character.CombatScore < 0 || character.GearScore < 0 || !Text(character.Name, 256, optional: true)
            || !Text(session.Location, 1024, optional: true) || !Text(session.DungeonName, 1024, optional: true)
            || session.CombatScore < 0 || session.KinaBound < 0 || session.KinaUnbound < 0 || session.MonsterCount < 0
            || session.ItemCount < 0 || session.SoulCount < 0 || session.HarvestCount < 0 || session.FailedHarvestCount < 0
            || session.AbyssPoints < 0 || session.RankPointsGained < 0 || session.RankPointsLost < 0
            || (session.Kind != LootTrackerSessionKind.Abyss && (session.LastPresenceAt is not null
                || session.AbyssPoints is not null || session.RankPointsGained is not null || session.RankPointsLost is not null))
            || session.Loot.IsDefault || session.Mobs.IsDefault || session.RouteSegments.IsDefault || session.MinuteIncome.IsDefault
            || session.ResourceNodes.IsDefault || session.GatherVisits.IsDefault || session.FarmRoutePoints.IsDefault || session.CombatEvents.IsDefault
            || session.TimelineEvents.IsDefault || session.TimelineVersion is < 0 or > 1
            || session.TimelineVersion == 0 && !session.TimelineEvents.IsEmpty
            || !session.ResourceNodes.IsEmpty || !session.FarmRoutePoints.IsEmpty || session.FarmRouteVersion != 0
            || session.Kind != LootTrackerSessionKind.Abyss && (!session.GatherVisits.IsEmpty || !session.CombatEvents.IsEmpty))
            throw new InvalidDataException("Invalid farm session values or local profile.");
        foreach (var item in session.Loot)
            if (item is null || !Text(item.Id, 256) || !Text(item.Name, 1024) || !Text(item.MobId, 256, true)
                || !Enum.IsDefined(item.Kind) || item.Quantity < 0)
                throw new InvalidDataException("Invalid session loot.");
        foreach (var mob in session.Mobs)
            if (mob is null || !Text(mob.Id, 256) || !Text(mob.Name, 1024) || mob.Count < 0) throw new InvalidDataException("Invalid session monster.");
        foreach (var segment in session.RouteSegments)
        {
            if (segment is null || !Text(segment.MapId, 256) || !Text(segment.MapName, 1024, true) || segment.Points.IsDefault)
                throw new InvalidDataException("Invalid session route.");
            foreach (var point in segment.Points)
                if (point is null || !double.IsFinite(point.X) || !double.IsFinite(point.Y) || point.X < 0 || point.Y < 0
                    || point.At < session.StartedAt || point.Elapsed < TimeSpan.Zero
                    || session.Status != LootTrackerSessionStatus.Live && (point.At > session.EndedAt || point.Elapsed > session.Elapsed))
                    throw new InvalidDataException("Invalid route point.");
        }
        var markerIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var combat in session.CombatEvents)
            if (combat is null || !ValidId(combat.Id) || !markerIds.Add(combat.Id)
                || combat.Kind is not (LootTrackerCombatKind.Kill or LootTrackerCombatKind.Death) || combat.IsEstimated
                || combat.At == default || combat.At < session.StartedAt || combat.At > session.LastPresenceAt
                || combat.Elapsed < TimeSpan.Zero || combat.Elapsed > session.Elapsed
                || combat.OpponentClassId is not null && LootTrackerTimelineFacts.ClassId(combat.OpponentClassId) != combat.OpponentClassId
                || combat.OpponentAbyssRankGrade is < 1 or > 19
                || session.TimelineVersion == 0 && (combat.OpponentClassId is not null || combat.OpponentAbyssRankGrade is not null)
                || session.EndedAt is { } combatEnd && combat.At > combatEnd
                || combat.Position is { } position && (!Text(position.MapId, 256) || !Text(position.MapName, 1024, true)
                    || !FinitePosition(position.X, position.Y) || position.ObservedAt == default || position.ObservedAt > combat.At
                    || combat.At - position.ObservedAt > TimeSpan.FromSeconds(2)))
                throw new InvalidDataException("Invalid own combat marker.");
        foreach (var visit in session.GatherVisits)
            if (visit is null || !ValidId(visit.Id) || !markerIds.Add(visit.Id) || visit.Section < 0 || !visit.Succeeded
                || !Text(visit.MapId, 256) || !Text(visit.MapName, 1024, true) || !Text(visit.Name, 1024)
                || visit.At == default || visit.At < session.StartedAt || visit.At > session.LastPresenceAt
                || session.EndedAt is { } harvestEnd && visit.At > harvestEnd
                || visit.MapSize <= 0 || !FinitePosition(visit.X, visit.Y) || !FinitePosition(visit.OriginalX, visit.OriginalY)
                || visit.X > visit.MapSize || visit.Y > visit.MapSize || visit.OriginalX > visit.MapSize || visit.OriginalY > visit.MapSize
                || visit.GatherableId is <= 0 || !Text(visit.CatalogNodeId, 256, true)
                || visit.CatalogNodeId is not null && visit.GatherableId is null)
                throw new InvalidDataException("Invalid Abyss harvesting marker.");
        ValidateTimeline(session);
        foreach (var bin in session.MinuteIncome)
            if (bin is null || bin.Minute < 0 || bin.KinaBound < 0 || bin.KinaUnbound < 0
                || bin.AbyssPoints < 0 || bin.RankPointsGained < 0 || bin.RankPointsLost < 0
                || (session.Kind != LootTrackerSessionKind.Abyss && (bin.AbyssPoints is not null
                    || bin.RankPointsGained is not null || bin.RankPointsLost is not null)))
                throw new InvalidDataException("Invalid income bin.");
    }

    private static void ValidateTimeline(LootTrackerSession session)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in session.TimelineEvents)
        {
            if (row is null || !ValidId(row.Id) || !ids.Add(row.Id) || !Enum.IsDefined(row.Kind)
                || row.At == default || row.At < session.StartedAt || row.Elapsed < TimeSpan.Zero || row.Elapsed > session.Elapsed
                || row.At > (session.Kind == LootTrackerSessionKind.Abyss ? session.LastPresenceAt : session.LastLootAt)
                || session.EndedAt is { } end && row.At > end || row.Loot.IsDefault || row.GatherableId is <= 0)
                throw new InvalidDataException("Invalid exact timeline fact.");
            if (row.Position is { } placement && (row.Kind != LootTrackerTimelineEventKind.Drop
                || !Text(placement.MapId, 256) || !Text(placement.MapName, 1024, true)
                || !FinitePosition(placement.X, placement.Y) || placement.ObservedAt == default || placement.ObservedAt > row.At
                || row.At - placement.ObservedAt > TimeSpan.FromSeconds(2)))
                throw new InvalidDataException("Invalid timeline drop placement.");
            foreach (var item in row.Loot)
                if (item is null || !Text(item.Id, 256) || !Text(item.Name, 1024) || item.MobId is not null
                    || !Enum.IsDefined(item.Kind) || item.Quantity <= 0)
                    throw new InvalidDataException("Invalid timeline reward.");
            var numeric = row.Kind is LootTrackerTimelineEventKind.AbyssPoints or LootTrackerTimelineEventKind.RankPoints
                or LootTrackerTimelineEventKind.KinaBound or LootTrackerTimelineEventKind.KinaUnbound;
            var reward = row.Kind is LootTrackerTimelineEventKind.Drop or LootTrackerTimelineEventKind.HarvestSuccess;
            if (numeric ? row.Amount is null or 0 or long.MinValue
                    || row.Kind != LootTrackerTimelineEventKind.RankPoints && row.Amount < 0 : row.Amount is not null)
                throw new InvalidDataException("Invalid timeline amount.");
            if (reward ? row.Loot.IsEmpty : !row.Loot.IsEmpty)
                throw new InvalidDataException("Invalid timeline reward kind.");
            if (row.Kind == LootTrackerTimelineEventKind.Availability
                ? row.Metric is null || !Enum.IsDefined(row.Metric.Value) || row.Available is null
                : row.Metric is not null || row.Available is not null)
                throw new InvalidDataException("Invalid timeline availability.");
            if (row.Kind == LootTrackerTimelineEventKind.PointsStageReached)
            {
                var from = AbyssRankCatalog.Default.Stages.FirstOrDefault(stage => stage.Id == row.FromStageId);
                var to = AbyssRankCatalog.Default.Stages.FirstOrDefault(stage => stage.Id == row.ToStageId);
                if (from is null || to is null || to.Threshold <= from.Threshold)
                    throw new InvalidDataException("Invalid confirmed point-stage transition.");
            }
            else if (row.FromStageId is not null || row.ToStageId is not null)
                throw new InvalidDataException("Unexpected timeline point stage.");
            if (row.GatherVisit is not null && (row.Kind != LootTrackerTimelineEventKind.HarvestSuccess
                    || !session.GatherVisits.Contains(row.GatherVisit))
                || row.GatherableId is not null && row.Kind != LootTrackerTimelineEventKind.HarvestSuccess)
                throw new InvalidDataException("Unexpected timeline gathering placement.");
            if (session.Kind != LootTrackerSessionKind.Abyss && (row.Kind is LootTrackerTimelineEventKind.AbyssPoints
                    or LootTrackerTimelineEventKind.RankPoints or LootTrackerTimelineEventKind.PointsStageReached
                    or LootTrackerTimelineEventKind.HarvestSuccess or LootTrackerTimelineEventKind.HarvestFailure
                || row.Metric is LootTrackerTimelineMetric.AbyssPoints or LootTrackerTimelineMetric.RankPoints))
                throw new InvalidDataException("Unexpected Abyss timeline fact in a farm session.");
            if (row.Kind == LootTrackerTimelineEventKind.HarvestFailure)
                throw new InvalidDataException("Abyss gathering persists only successful own rewards.");
        }
    }

    private static void ValidateTransition(LootTrackerSession previous, LootTrackerSession next)
    {
        if (previous.Status != LootTrackerSessionStatus.Live || previous.Kind != next.Kind || previous.StartedAt != next.StartedAt
            || previous.Character != next.Character || previous.Mode != next.Mode || previous.FarmDay != next.FarmDay
            || next.Elapsed < previous.Elapsed
            || (previous.LastPresenceAt is { } presence && (next.LastPresenceAt is null || next.LastPresenceAt < presence))
            || (previous.AbyssPoints is { } ap && (next.AbyssPoints is null || next.AbyssPoints < ap))
            || (previous.RankPointsGained is { } gained && (next.RankPointsGained is null || next.RankPointsGained < gained))
            || (previous.RankPointsLost is { } lost && (next.RankPointsLost is null || next.RankPointsLost < lost))
            || (previous.LastLootAt is { } last && (next.LastLootAt is null || next.LastLootAt < last)))
            throw new InvalidDataException("Farm session history cannot be rewritten or resumed after completion.");
        if (previous.TimelineVersion != next.TimelineVersion)
            throw new InvalidDataException("An aggregate-only session cannot acquire invented exact history.");
    }

    private static bool ValidId(string value) => SessionFolders.ValidId(value);
    private static bool Text(string? value, int maximum, bool optional = false) =>
        value is null ? optional : value.Length <= maximum && (optional || !string.IsNullOrWhiteSpace(value)) && !value.Any(char.IsControl);
    private static bool FinitePosition(double x, double y) => double.IsFinite(x) && double.IsFinite(y) && x >= 0 && y >= 0;
    private static bool IsStorageError(Exception error) => error is IOException or UnauthorizedAccessException or JsonException
        or DecoderFallbackException or InvalidDataException or ArgumentException or OverflowException;

    private static void RejectDuplicateProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            { if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate JSON property."); RejectDuplicateProperties(property.Value); }
        }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) RejectDuplicateProperties(item);
    }

    private sealed record JournalEntry(int SchemaVersion, long Sequence, LootTrackerSession Snapshot)
    {
        public RouteDelta? RouteDelta { get; init; }
        public ImmutableArray<LootTrackerCombatEvent>? CombatEventDelta { get; init; }
        public ImmutableArray<LootTrackerGatherVisit>? HarvestVisitDelta { get; init; }
        public ImmutableArray<LootTrackerTimelineEvent>? TimelineEventDelta { get; init; }
    }
    private sealed record RouteDelta(bool Replace, int ExistingSegments,
        ImmutableArray<LootTrackerRoutePoint> LastSegmentPoints, ImmutableArray<LootTrackerRouteSegment> Segments);
    private sealed record Cursor(long Sequence, LootTrackerSession Snapshot)
    {
        public int SchemaVersion { get; init; }
    }
    /// <summary>The summary holds more values; only these decide whether it belongs to the journal.</summary>
    private sealed record Checkpoint(int SchemaVersion, string SessionId, long ThroughSequence);
}
