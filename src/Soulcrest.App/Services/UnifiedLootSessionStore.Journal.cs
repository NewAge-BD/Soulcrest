using System.Buffers;
using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Soulcrest.App.Services;

/// <summary>
/// Reads sessions recorded until 2027-01-01. Each save appended the whole session to a journal; together with the unused
/// position tracks a history grew beyond one gigabyte. A journal is read once in full, checked against its own facts and
/// followed by the small final state, which is read from then on. The journal itself stays: release 0.29.0 uses the same data
/// folder and knows only this format. Nothing writes it any more.
/// </summary>
public sealed partial class UnifiedLootSessionStore
{
    internal const int MaximumRecordBytes = 1024 * 1024;
    internal const long MaximumSessionBytes = 128L * 1024 * 1024;
    internal const long MaximumSessionRecords = 1_000_000;
    private const string JournalFile = "events-0001.jsonl";
    private const string CheckpointFile = "summary-v1.json";
    /// <summary>The track of the removed replay, which release 0.29.0 does not read either.</summary>
    private const string PositionsFile = "positions-v1.bin";
    private static readonly JsonSerializerOptions JournalOptions = new()
    {
        MaxDepth = 32, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        // Both builds share one data folder; only one of them knows this always empty field.
        TypeInfoResolver = JsonRetiredFields.Tolerate<LootTrackerLoot>("MarketValue")
    };

    /// <summary>
    /// Writes the final state and reads it back. After any failure the journal alone counts; the next start tries again.
    /// </summary>
    private bool TryConvert(string id, string directory, LootTrackerSession session)
    {
        var path = Path.Combine(directory, StateFile);
        try
        {
            var state = CompleteLine(session);
            _write(path, 0, state);
            if (!CompleteLine(ReadState(id, path, out _)).AsSpan().SequenceEqual(state))
                throw new InvalidDataException("The saved session differs from its journal.");
        }
        catch (Exception error) when (IsStorageError(error)) { Remove(path); return false; }
        Remove(Path.Combine(directory, PositionsFile));
        return true;
    }

    /// <summary>A file that is still open is removed at a later start.</summary>
    private static void Remove(string path)
    {
        try { if (File.Exists(path)) { ValidateLocalPath(path); File.Delete(path); } }
        catch (Exception error) when (IsStorageError(error)) { }
    }

    /// <summary>
    /// The store validated every record in full before committing it. Repeating that for the complete session after
    /// each record made reading quadratic (minutes for long sessions, 2026-12-25). The deltas are therefore joined
    /// first and the final state is validated in full; any doubt repeats the strict record-by-record reading, which
    /// alone decides about the last valid prefix of a damaged journal.
    /// </summary>
    private static Cursor? ReadJournal(string id, string directory, ICollection<string> issues, out bool damaged,
        CancellationToken cancellation = default)
    {
        var found = new List<string>();
        try
        {
            var joined = ReadJournal(id, directory, found, out damaged, strict: false, cancellation);
            foreach (var issue in found) issues.Add(issue);
            return joined;
        }
        catch (Exception error) when (IsStorageError(error))
        { return ReadJournal(id, directory, issues, out damaged, strict: true, cancellation); }
    }

    private static Cursor? ReadJournal(string id, string directory, ICollection<string> issues, out bool damaged, bool strict,
        CancellationToken cancellation)
    {
        damaged = false;
        var path = Path.Combine(directory, JournalFile); ValidateLocalPath(path);
        if (!File.Exists(path)) return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 8192, FileOptions.SequentialScan);
        var buffer = new byte[8192]; var line = new ArrayBufferWriter<byte>();
        Cursor? result = null; long consumed = 0; int count;
        var joined = strict ? null : new JoinedDeltas();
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
                    { issues.Add("unified-journal-record-size-limit"); damaged = true; return Complete(result, joined); }
                    line.Write(rest[..length]); offset += length;
                    if (newline < 0) continue;
                    cancellation.ThrowIfCancellationRequested();
                    offset++; consumed += line.WrittenCount + 1L;
                    if (consumed > MaximumSessionBytes || (result?.Sequence ?? 0) >= MaximumSessionRecords)
                    { issues.Add("unified-journal-session-limit"); damaged = true; return Complete(result, joined); }
                    using var json = JsonDocument.Parse(Utf8.GetString(line.WrittenSpan), new JsonDocumentOptions { MaxDepth = 32 });
                    RejectDuplicateProperties(json.RootElement);
                    var entry = json.RootElement.Deserialize<JournalEntry>(JournalOptions);
                    if (entry is null || entry.SchemaVersion != 1 || entry.Sequence != (result?.Sequence ?? 0) + 1
                        || entry.Snapshot is null || entry.Snapshot.Id != id)
                        throw new InvalidDataException("Invalid unified journal identity, schema or sequence.");
                    var snapshot = entry.Snapshot;
                    if (snapshot.TimelineEvents.IsDefault || !snapshot.TimelineEvents.IsEmpty
                        || snapshot.CombatEvents.IsDefault || !snapshot.CombatEvents.IsEmpty
                        || snapshot.GatherVisits.IsDefault || !snapshot.GatherVisits.IsEmpty
                        || snapshot.RouteSegments.IsDefault || !snapshot.RouteSegments.IsEmpty
                        || entry.TimelineEventDelta is not { IsDefault: false } timeline
                        || entry.CombatEventDelta is not { IsDefault: false } combat
                        || entry.HarvestVisitDelta is not { IsDefault: false } harvest
                        || entry.RouteDelta is not { } delta)
                        throw new InvalidDataException("Missing or duplicated unified session delta.");
                    if (entry.MinuteIncomeDelta is { } income)
                    {
                        if (income.IsDefault || snapshot.MinuteIncome.IsDefault || !snapshot.MinuteIncome.IsEmpty)
                            throw new InvalidDataException("Missing or duplicated unified income delta.");
                        snapshot = snapshot with { MinuteIncome = ApplyIncomeChange(result?.Snapshot.MinuteIncome ?? [], income) };
                    }
                    if (joined is not null)
                    {
                        // Header, loot and transition of every record; the joined facts follow in Complete.
                        ValidateRecord(snapshot);
                        if (result is not null) ValidateTransition(result.Snapshot, snapshot);
                        joined.Add(result?.Snapshot, snapshot, timeline, combat, harvest, delta);
                        result = new(entry.Sequence, consumed, snapshot) { SchemaVersion = entry.SchemaVersion }; line.Clear();
                        continue;
                    }
                    snapshot = snapshot with
                    {
                        TimelineEvents = (result?.Snapshot.TimelineEvents ?? []).AddRange(timeline),
                        CombatEvents = (result?.Snapshot.CombatEvents ?? []).AddRange(combat),
                        GatherVisits = (result?.Snapshot.GatherVisits ?? []).AddRange(harvest)
                    };
                    // Live legacy tail trims depend on the fully reconstructed nonproductive facts.
                    snapshot = snapshot with { RouteSegments = ApplyRouteChange(result?.Snapshot, snapshot, delta) };
                    ValidateSnapshot(snapshot);
                    if (result is not null) ValidateTransition(result.Snapshot, snapshot);
                    result = new(entry.Sequence, consumed, snapshot) { SchemaVersion = entry.SchemaVersion }; line.Clear();
                }
            }
            if (line.WrittenCount > 0) { issues.Add("incomplete-unified-journal-tail"); damaged = true; }
        }
        catch (Exception error) when (strict && IsStorageError(error))
        { issues.Add("invalid-unified-journal-record"); damaged = true; }
        return Complete(result, joined);
    }

    private static Cursor? Complete(Cursor? result, JoinedDeltas? joined)
    {
        if (result is null || joined is null) return result;
        var snapshot = joined.ApplyTo(result.Snapshot);
        ValidateSnapshot(snapshot);
        return result with { Snapshot = snapshot };
    }

    /// <summary>Collects the append-only deltas of one journal without copying the facts already read.</summary>
    private sealed class JoinedDeltas
    {
        private readonly ImmutableArray<LootTrackerTimelineEvent>.Builder _timeline = ImmutableArray.CreateBuilder<LootTrackerTimelineEvent>();
        private readonly ImmutableArray<LootTrackerCombatEvent>.Builder _combat = ImmutableArray.CreateBuilder<LootTrackerCombatEvent>();
        private readonly ImmutableArray<LootTrackerGatherVisit>.Builder _harvest = ImmutableArray.CreateBuilder<LootTrackerGatherVisit>();
        private readonly List<LootTrackerRouteSegment> _segments = [];
        /// <summary>Points of the last segment, the only one that still grows.</summary>
        private readonly ImmutableArray<LootTrackerRoutePoint>.Builder _points = ImmutableArray.CreateBuilder<LootTrackerRoutePoint>();

        public void Add(LootTrackerSession? previous, LootTrackerSession next, ImmutableArray<LootTrackerTimelineEvent> timeline,
            ImmutableArray<LootTrackerCombatEvent> combat, ImmutableArray<LootTrackerGatherVisit> harvest, RouteDelta route)
        {
            // A shortened route is only valid against both complete states.
            var before = route.Replace && previous is not null ? ApplyTo(previous) : null;
            _timeline.AddRange(timeline); _combat.AddRange(combat); _harvest.AddRange(harvest);
            if (route.Replace)
            {
                SetRoute(ApplyRouteChange(before, ApplyTo(next), route));
                return;
            }
            if (route.LastSegmentPoints.IsDefault || route.Segments.IsDefault || route.ExistingSegments != _segments.Count
                || _segments.Count == 0 && !route.LastSegmentPoints.IsEmpty)
                throw new InvalidDataException("Route delta does not match its prefix.");
            _points.AddRange(route.LastSegmentPoints);
            foreach (var segment in route.Segments) AddSegment(segment);
        }

        public LootTrackerSession ApplyTo(LootTrackerSession session)
        {
            CloseSegment();
            return session with { TimelineEvents = _timeline.ToImmutable(), CombatEvents = _combat.ToImmutable(),
                GatherVisits = _harvest.ToImmutable(), RouteSegments = [.. _segments] };
        }

        private void SetRoute(ImmutableArray<LootTrackerRouteSegment> route)
        {
            _segments.Clear(); _points.Clear();
            foreach (var segment in route) AddSegment(segment);
        }

        private void AddSegment(LootTrackerRouteSegment segment)
        {
            if (segment is null || segment.Points.IsDefault) throw new InvalidDataException("Invalid session route.");
            CloseSegment();
            _segments.Add(segment); _points.Clear(); _points.AddRange(segment.Points);
        }

        private void CloseSegment()
        {
            if (_segments.Count > 0 && _segments[^1].Points.Length != _points.Count)
                _segments[^1] = _segments[^1] with { Points = _points.ToImmutable() };
        }
    }

    private static bool CheckCheckpoint(string id, string directory, long sequence, ICollection<string> issues)
    {
        var path = Path.Combine(directory, CheckpointFile); ValidateLocalPath(path);
        if (!File.Exists(path)) return false;
        try
        {
            if (new FileInfo(path).Length > 64 * 1024) throw new InvalidDataException("Checkpoint is too large.");
            using var json = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { MaxDepth = 16 });
            RejectDuplicateProperties(json.RootElement);
            var checkpoint = json.RootElement.Deserialize<Checkpoint>(JournalOptions);
            if (checkpoint is null || checkpoint.SchemaVersion != 1 || checkpoint.SessionId != id
                || checkpoint.ThroughSequence < 1 || checkpoint.ThroughSequence > sequence)
                throw new InvalidDataException("Invalid checkpoint.");
            return false;
        }
        catch (Exception error) when (IsStorageError(error)) { issues.Add("invalid-unified-session-checkpoint"); return true; }
    }

    private static ImmutableArray<LootTrackerRouteSegment> ApplyRouteChange(LootTrackerSession? previous,
        LootTrackerSession next, RouteDelta delta)
    {
        if (delta.LastSegmentPoints.IsDefault || delta.Segments.IsDefault || delta.ExistingSegments < 0)
            throw new InvalidDataException("Invalid route delta.");
        var before = previous?.RouteSegments ?? [];
        if (delta.Replace)
        {
            if (delta.ExistingSegments != 0 || !delta.LastSegmentPoints.IsEmpty || previous is null
                || RouteTrimEnd(previous, next) is not { } end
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
            && pair.First.StartsAfterPause == pair.Second.StartsAfterPause
            && !pair.First.Points.IsDefault && !pair.Second.Points.IsDefault && pair.First.Points.SequenceEqual(pair.Second.Points));

    private static DateTimeOffset? RouteTrimEnd(LootTrackerSession previous, LootTrackerSession next)
    {
        if (next.Status != LootTrackerSessionStatus.Live) return next.EndedAt;
        // Compatibility for already committed pre-fix jitter tails. A running productive event
        // cannot rewrite a route: only an exact pause/nonproductive cutoff is permitted.
        if (previous.Kind != LootTrackerSessionKind.Mixed || next.Kind != LootTrackerSessionKind.Mixed
            || previous.Status != LootTrackerSessionStatus.Live || next.Elapsed != previous.Elapsed
            || previous.IsPaused && !next.IsPaused || next.LastLootAt is not { } end
            || previous.TimelineEvents.IsDefault || next.TimelineEvents.IsDefault
            || previous.Loot.IsDefault || next.Loot.IsDefault || previous.CombatEvents.IsDefault || next.CombatEvents.IsDefault
            || next.LastLootAt < previous.LastLootAt || next.TimelineEvents.Length < previous.TimelineEvents.Length
            || !previous.TimelineEvents.SequenceEqual(next.TimelineEvents.Take(previous.TimelineEvents.Length))
            || !previous.Loot.SequenceEqual(next.Loot) || !previous.CombatEvents.SequenceEqual(next.CombatEvents)
            || previous.ItemCount != next.ItemCount || previous.SoulCount != next.SoulCount
            || previous.HarvestCount != next.HarvestCount || previous.MonsterCount != next.MonsterCount
            || previous.KinaBound != next.KinaBound || previous.KinaUnbound != next.KinaUnbound
            || previous.AbyssPoints != next.AbyssPoints || previous.RankPointsGained != next.RankPointsGained)
            return null;
        var facts = next.TimelineEvents.Skip(previous.TimelineEvents.Length).ToArray();
        if (facts.Any(row => row is null || row.Kind is not (LootTrackerTimelineEventKind.HarvestFailure or LootTrackerTimelineEventKind.Availability)
                && !(row.Kind == LootTrackerTimelineEventKind.RankPoints && row.Amount < 0))) return null;
        var pause = !previous.IsPaused && next.IsPaused && next.LastLootAt == previous.LastLootAt;
        var nonproductive = facts.Any(row => row.Kind == LootTrackerTimelineEventKind.HarvestFailure
            || row.Kind == LootTrackerTimelineEventKind.RankPoints && row.Amount < 0);
        return pause || nonproductive ? end : null;
    }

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

    private static ImmutableArray<LootTrackerIncomeBin> ApplyIncomeChange(
        ImmutableArray<LootTrackerIncomeBin> previous, ImmutableArray<LootTrackerIncomeBin> change)
    {
        var bins = previous.ToBuilder();
        foreach (var bin in change)
        {
            if (bin is null) throw new InvalidDataException("Invalid income bin.");
            var index = -1;
            for (var i = 0; i < bins.Count; i++) if (bins[i].Minute == bin.Minute) { index = i; break; }
            if (index < 0) bins.Add(bin); else bins[index] = bin;
        }
        return bins.ToImmutable();
    }

    private sealed record JournalEntry(int SchemaVersion, long Sequence, LootTrackerSession Snapshot)
    {
        public RouteDelta? RouteDelta { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ImmutableArray<LootTrackerIncomeBin>? MinuteIncomeDelta { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ImmutableArray<LootTrackerCombatEvent>? CombatEventDelta { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ImmutableArray<LootTrackerGatherVisit>? HarvestVisitDelta { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ImmutableArray<LootTrackerTimelineEvent>? TimelineEventDelta { get; init; }
    }
    private sealed record RouteDelta(bool Replace, int ExistingSegments,
        ImmutableArray<LootTrackerRoutePoint> LastSegmentPoints, ImmutableArray<LootTrackerRouteSegment> Segments);
    private sealed record Cursor(long Sequence, long Bytes, LootTrackerSession Snapshot)
    {
        public int SchemaVersion { get; init; }
    }
    private sealed record Checkpoint(int SchemaVersion, string SessionId, long ThroughSequence,
        LootTrackerSessionStatus Status, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, DateTimeOffset? LastLootAt,
        TimeSpan Elapsed, LootTrackerCharacterSnapshot? Character, string Location, long? KinaBound, long? KinaUnbound,
        long? MonsterCount, long? ItemCount, long? SoulCount, bool CoverageLimited)
    {
        public LootTrackerSessionMode Mode { get; init; }
        public bool IsPaused { get; init; }
        public DateOnly? FarmDay { get; init; }
        public bool LocationApproximate { get; init; }
        public DateTimeOffset? LastPresenceAt { get; init; }
        public long? AbyssPoints { get; init; }
        public long? RankPointsGained { get; init; }
        public long? RankPointsLost { get; init; }
    }
}
