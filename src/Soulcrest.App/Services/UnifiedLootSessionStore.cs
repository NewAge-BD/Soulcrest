using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace Soulcrest.App.Services;

/// <summary>Old sessions whose final state was saved at this start, and those still read in the old format.</summary>
public sealed record LootHistoryStorage(int Converted, int OldFormat);

internal sealed record UnifiedLootStoreRead(IReadOnlyList<LootTrackerSession> Sessions, IReadOnlyList<string> Issues)
{
    public bool CleanupPending { get; init; }
    /// <summary>Old journals whose final state was saved during this reading.</summary>
    public int Converted { get; init; }
    /// <summary>Sessions still read from their journal because it is damaged or its final state could not be saved yet.</summary>
    public int OldFormat { get; init; }
    /// <summary>Sessions of which only a valid beginning or an uncertain state could be read.</summary>
    public IReadOnlySet<string> Damaged { get; init; } = new HashSet<string>();
}

/// <summary>
/// One small file per session with its final state: place, character, time, totals and items (user decision 2027-01-01).
/// A save of a running session adds only what changed; a crash leaves either the previous or the new state.
/// Single facts of a running session are checked here against its totals and stay in memory; they are not saved.
/// Only local profile GUIDs and presentation values are persisted, never network identities.
/// </summary>
public sealed partial class UnifiedLootSessionStore
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly string _root;
    private readonly object _gate = new();
    private readonly Action<string, long, byte[]> _write;
    private readonly Action<string, string> _move;
    private readonly Action<string> _delete;
    /// <summary>Sessions saved by this instance, to check the next save against and to find what it changes.</summary>
    private readonly Dictionary<string, SavedSession> _saved = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deleted = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failedSaves = new(StringComparer.Ordinal);

    public UnifiedLootSessionStore(string root) : this(root, WriteDurably) { }

    internal UnifiedLootSessionStore(string root, Action<string, long, byte[]> write,
        Action<string, string>? move = null, Action<string>? delete = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(write);
        _root = Path.GetFullPath(root); _write = write;
        _move = move ?? Directory.Move; _delete = delete ?? (path => Directory.Delete(path, recursive: true));
        ValidateLocalPath(_root);
    }

    internal void Save(LootTrackerSession snapshot)
    {
        try { SaveCore(snapshot); }
        catch (Exception error) { LootRecordingFaults.Mark(error, LootRecordingFaultStage.SessionCheck); throw; }
    }

    private void SaveCore(LootTrackerSession snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ValidateSnapshot(snapshot);
        lock (_gate)
        {
            var directory = SessionDirectory(snapshot.Id);
            if (_deleted.Contains(snapshot.Id)) throw new InvalidOperationException("Session was deleted.");
            if (_failedSaves.Contains(snapshot.Id)) throw new IOException("An earlier save of this session failed.");
            var path = Path.Combine(directory, StateFile);
            if (_saved.TryGetValue(snapshot.Id, out var previous)) ValidateTransition(previous.Session, snapshot);
            else if (File.Exists(path) || File.Exists(Path.Combine(directory, JournalFile)))
                throw new InvalidDataException("A session read from disk cannot be continued.");
            Directory.CreateDirectory(directory); ValidateLocalPath(directory);
            try { _saved[snapshot.Id] = Write(path, snapshot, previous); }
            catch (Exception error)
            {
                _failedSaves.Add(snapshot.Id);
                LootRecordingFaults.Mark(error, LootRecordingFaultStage.SessionSave);
                throw;
            }
        }
    }

    internal bool IsSaved(string id) { lock (_gate) return ValidId(id) && Directory.Exists(SessionDirectory(id)); }

    /// <summary>Beside the session folders; files at this level are never read as a session.</summary>
    internal string LifetimePath => Path.Combine(_root, "deleted-sessions-v1.json");

    /// <summary>
    /// Reads the whole history. Sessions in the old format get their final state on the way, which happens once.
    /// Closing the app cancels the reading; a session is either converted completely or unchanged.
    /// </summary>
    internal UnifiedLootStoreRead Read(CancellationToken cancellation = default)
    {
        lock (_gate)
        {
            ValidateLocalPath(_root);
            if (!Directory.Exists(_root)) return new([], []);
            var cleanupPending = CleanupDeleted();
            var sessions = new List<LootTrackerSession>(); var issues = new List<string>();
            int converted = 0, oldFormat = 0; var uncertain = new HashSet<string>(StringComparer.Ordinal);
            foreach (var directory in Directory.EnumerateDirectories(_root).Order(StringComparer.Ordinal))
            {
                var id = Path.GetFileName(directory);
                if (!ValidId(id)) continue;
                cancellation.ThrowIfCancellationRequested();
                LootTrackerSession? session = null; var damaged = false;
                try
                {
                    RejectLink(directory); // The root above it was checked in full once.
                    var path = Path.Combine(directory, StateFile);
                    var hasJournal = File.Exists(Path.Combine(directory, JournalFile));
                    if (File.Exists(path))
                    {
                        // A kept journal still holds everything if the state that followed it cannot be read.
                        try { session = ReadState(id, path, out damaged); Remove(Path.Combine(directory, PositionsFile)); }
                        catch (Exception error) when (hasJournal && IsStorageError(error)) { }
                        if (damaged) issues.Add("damaged-unified-session");
                    }
                    if (session is null && hasJournal && ReadJournal(id, directory, issues, out damaged, cancellation) is { } cursor)
                    {
                        damaged |= CheckCheckpoint(id, directory, cursor.Sequence, issues);
                        session = FinalState(cursor.Snapshot);
                        // A damaged journal is the only evidence of what is missing, so it stays as it is.
                        if (!damaged && TryConvert(id, directory, session)) converted++;
                        else oldFormat++;
                    }
                }
                catch (Exception error) when (IsStorageError(error))
                { damaged = true; issues.Add("unreadable-unified-session"); }
                if (session is null) continue;
                if (damaged) uncertain.Add(id);
                session = Recover(session);
                sessions.Add(session with { CoverageLimited = session.CoverageLimited || damaged });
            }
            return new(sessions.OrderByDescending(session => session.StartedAt).ThenBy(session => session.Id, StringComparer.Ordinal).ToArray(),
                issues.Distinct(StringComparer.Ordinal).ToArray())
                { CleanupPending = cleanupPending, Converted = converted, OldFormat = oldFormat, Damaged = uncertain };
        }
    }

    /// <summary>Rename commits deletion; cleanup failures leave an ignored tombstone, never a visible session.</summary>
    internal bool Delete(string id)
    {
        lock (_gate)
        {
            var directory = SessionDirectory(id);
            if (!Directory.Exists(directory)) { _deleted.Add(id); _saved.Remove(id); return false; }
            ValidateTree(directory);
            var tombstone = Path.Combine(_root, ".deleted-" + Guid.NewGuid().ToString("N"));
            ValidateLocalPath(tombstone);
            _move(directory, tombstone);
            _deleted.Add(id); _saved.Remove(id); _failedSaves.Remove(id);
            try { ValidateTree(tombstone); _delete(tombstone); return false; }
            catch (Exception error) when (IsStorageError(error)) { return true; }
        }
    }

    private bool CleanupDeleted()
    {
        var pending = false;
        foreach (var directory in Directory.EnumerateDirectories(_root, ".deleted-*"))
        {
            if (!ValidId(Path.GetFileName(directory)[9..])) continue;
            try { ValidateTree(directory); _delete(directory); }
            catch (Exception error) when (IsStorageError(error)) { pending = true; }
        }
        return pending;
    }

    private static LootTrackerSession Recover(LootTrackerSession session)
    {
        if (session.Status != LootTrackerSessionStatus.Live) return session;
        var end = (session.Kind == LootTrackerSessionKind.Abyss ? session.LastPresenceAt : session.LastLootAt)
            ?? session.StartedAt;
        // Source timestamps and the monotonic receipt clock are independent. Their spans can
        // differ by ordinary processing jitter or clock adjustment. The last validated committed
        // transaction already owns the exact activity duration and its complete set of facts;
        // clipping facts by a UTC-derived duration would leave their aggregate income orphaned.
        return session with { Status = LootTrackerSessionStatus.Interrupted, IsPaused = false, EndedAt = end,
            RouteSegments = TrimRoute(session, end, session.Elapsed) };
    }

    internal static ImmutableArray<LootTrackerRouteSegment> TrimRoute(LootTrackerSession session, DateTimeOffset end, TimeSpan elapsed) =>
        session.RouteSegments.Select(segment => segment with
        { Points = segment.Points.Where(point => (point.At is null || point.At <= end)
            && (point.Elapsed is null || point.Elapsed <= elapsed)).ToImmutableArray() })
        .Where(segment => !segment.Points.IsEmpty).ToImmutableArray();

    private static ImmutableArray<T> Appended<T>(ImmutableArray<T> before, ImmutableArray<T> after)
    {
        if (before.IsDefault || after.IsDefault || after.Length < before.Length
            || !before.SequenceEqual(after.Take(before.Length)))
            throw new InvalidDataException("Recorded session markers cannot be rewritten.");
        return after.Skip(before.Length).ToImmutableArray();
    }

    private static void ValidateSnapshot(LootTrackerSession session)
    {
        ValidateRecord(session);
        ValidateFacts(session);
    }

    /// <summary>Metadata, totals, loot, monsters and minute income; a final state has no exact timeline (version 0).</summary>
    private static void ValidateRecord(LootTrackerSession session, int timelineVersion = 1)
    {
        if (!ValidId(session.Id) || session.Kind is not (LootTrackerSessionKind.Mixed or LootTrackerSessionKind.Abyss)
            || session.UnifiedVersion != 1 || session.TimelineVersion != timelineVersion
            || !Enum.IsDefined(session.Status) || !Enum.IsDefined(session.Mode)
            || session.IsPaused && (session.Kind != LootTrackerSessionKind.Mixed || session.Status != LootTrackerSessionStatus.Live)
            || (session.Mode != LootTrackerSessionMode.Normal && session.Kind != LootTrackerSessionKind.Mixed)
            || session.StartedAt == default || session.Elapsed < TimeSpan.Zero
            || (session.FarmDay is { } farmDay && farmDay != LootFarmDay.Get(session.StartedAt))
            || session.EndedAt < session.StartedAt || session.LastLootAt < session.StartedAt
            || session.LastPresenceAt < session.StartedAt
            || (session.EndedAt is { } end && session.LastLootAt > end)
            || (session.EndedAt is { } presenceEnd && session.LastPresenceAt > presenceEnd)
            || (session.Kind == LootTrackerSessionKind.Abyss && (session.LastPresenceAt is null || session.LastLootAt > session.LastPresenceAt))
            || (session.Status == LootTrackerSessionStatus.Live ? session.EndedAt is not null : session.EndedAt is null))
            throw new InvalidDataException("Invalid unified session metadata.");
        if (session.Character is not { } character || !Guid.TryParse(character.ProfileId, out var profile) || profile == Guid.Empty
            || character.CombatScore < 0 || character.GearScore < 0 || !Text(character.Name, 256, optional: true)
            || !Text(session.Location, 1024, optional: true) || !Text(session.DungeonName, 1024, optional: true)
            || session.CombatScore < 0 || session.KinaBound < 0 || session.KinaUnbound < 0 || session.MonsterCount < 0
            || session.ItemCount < 0 || session.SoulCount < 0 || session.HarvestCount < 0 || session.FailedHarvestCount < 0
            || session.AbyssPoints < 0 || session.RankPointsGained < 0 || session.RankPointsLost < 0
            || session.Kind != LootTrackerSessionKind.Abyss && session.LastPresenceAt is not null
            || session.Loot.IsDefault || session.Mobs.IsDefault || session.RouteSegments.IsDefault || session.MinuteIncome.IsDefault
            || session.ResourceNodes.IsDefault || session.GatherVisits.IsDefault || session.FarmRoutePoints.IsDefault || session.CombatEvents.IsDefault
            || session.TimelineEvents.IsDefault || session.TimelineVersion is < 0 or > 1
            || session.TimelineVersion == 0 && !session.TimelineEvents.IsEmpty
            || !session.ResourceNodes.IsEmpty || !session.FarmRoutePoints.IsEmpty || session.FarmRouteVersion != 0
            || session.Kind != LootTrackerSessionKind.Abyss && !session.CombatEvents.IsEmpty)
            throw new InvalidDataException("Invalid unified session values or local profile.");
        foreach (var item in session.Loot)
            if (item is null || !Text(item.Id, 256) || !Text(item.Name, 1024) || !Text(item.MobId, 256, true)
                || !Enum.IsDefined(item.Kind) || item.Quantity < 0)
                throw new InvalidDataException("Invalid session loot.");
        foreach (var mob in session.Mobs)
            if (mob is null || !Text(mob.Id, 256) || !Text(mob.Name, 1024) || mob.Count < 0) throw new InvalidDataException("Invalid session monster.");
        foreach (var bin in session.MinuteIncome)
            if (bin is null || bin.Minute < 0 || bin.KinaBound < 0 || bin.KinaUnbound < 0
                || bin.AbyssPoints < 0 || bin.RankPointsGained < 0 || bin.RankPointsLost < 0)
                throw new InvalidDataException("Invalid income bin.");
    }

    /// <summary>Route, combat, gathering and timeline facts and that the totals equal them.</summary>
    private static void ValidateFacts(LootTrackerSession session)
    {
        foreach (var segment in session.RouteSegments)
        {
            if (segment is null || !Text(segment.MapId, 256) || !Text(segment.MapName, 1024, true) || segment.Points.IsDefault
                || segment.StartsAfterPause && session.Kind == LootTrackerSessionKind.Abyss)
                throw new InvalidDataException("Invalid session route.");
            foreach (var point in segment.Points)
                if (point is null || !double.IsFinite(point.X) || !double.IsFinite(point.Y) || point.X < 0 || point.Y < 0
                    || point.At < session.StartedAt || point.Elapsed < TimeSpan.Zero
                    || session.Status != LootTrackerSessionStatus.Live && (point.At > session.EndedAt || point.Elapsed > session.Elapsed))
                    throw new InvalidDataException("Invalid route point.");
        }
        var markerIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var combat in session.CombatEvents)
            if (combat is null || !ValidId(combat.Id) || !markerIds.Add(combat.Id) || !Enum.IsDefined(combat.Kind)
                || combat.IsEstimated && combat.Kind != LootTrackerCombatKind.Assist
                || combat.Origin != LootTrackerActivityOrigin.Abyss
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
            if (visit is null || !ValidId(visit.Id) || !markerIds.Add(visit.Id) || visit.Section < 0
                || !Text(visit.MapId, 256) || !Text(visit.MapName, 1024, true) || !Text(visit.Name, 1024)
                || visit.At == default || visit.At < session.StartedAt || visit.At > (session.Kind == LootTrackerSessionKind.Abyss ? session.LastPresenceAt : session.LastLootAt)
                || session.EndedAt is { } harvestEnd && visit.At > harvestEnd
                || visit.MapSize <= 0 || !FinitePosition(visit.X, visit.Y) || !FinitePosition(visit.OriginalX, visit.OriginalY)
                || visit.X > visit.MapSize || visit.Y > visit.MapSize || visit.OriginalX > visit.MapSize || visit.OriginalY > visit.MapSize
                || visit.GatherableId is <= 0 || !Text(visit.CatalogNodeId, 256, true)
                || visit.CatalogNodeId is not null && visit.GatherableId is null)
                throw new InvalidDataException("Invalid Abyss harvesting marker.");
        ValidateTimeline(session);
        ValidateTotals(session);
    }

    private static void ValidateTimeline(LootTrackerSession session)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in session.TimelineEvents)
        {
            if (row is null || !ValidId(row.Id) || !ids.Add(row.Id) || !Enum.IsDefined(row.Kind)
                || row.Origin is null || !Enum.IsDefined(row.Origin.Value)
                || row.Origin != (row.Kind is LootTrackerTimelineEventKind.HarvestSuccess or LootTrackerTimelineEventKind.HarvestFailure
                    ? LootTrackerActivityOrigin.Lifeskill : session.Kind == LootTrackerSessionKind.Abyss
                        ? LootTrackerActivityOrigin.Abyss : LootTrackerActivityOrigin.Pve)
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
            if (!reward && !row.Loot.IsEmpty || row.Kind == LootTrackerTimelineEventKind.Drop && row.Loot.IsEmpty)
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
            if (row.GatherVisit is not null && (row.Kind is not (LootTrackerTimelineEventKind.HarvestSuccess or LootTrackerTimelineEventKind.HarvestFailure)
                    || row.GatherVisit.Succeeded != (row.Kind == LootTrackerTimelineEventKind.HarvestSuccess)
                    || !session.GatherVisits.Contains(row.GatherVisit))
                || row.GatherableId is not null && row.Kind is not (LootTrackerTimelineEventKind.HarvestSuccess or LootTrackerTimelineEventKind.HarvestFailure))
                throw new InvalidDataException("Unexpected timeline gathering placement.");
            if (session.Kind != LootTrackerSessionKind.Abyss && row.Kind == LootTrackerTimelineEventKind.PointsStageReached)
                throw new InvalidDataException("Unexpected Abyss point-stage fact in a farm session.");
        }
    }

    private static void ValidateTotals(LootTrackerSession session)
    {
        var rewards = session.TimelineEvents.SelectMany(row => row.Loot)
            .GroupBy(item => item.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (Kind: group.First().Kind,
                Quantity: group.Aggregate(0L, (sum, item) => checked(sum + item.Quantity))), StringComparer.Ordinal);
        if (session.Loot.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != session.Loot.Length
            || rewards.Count != session.Loot.Length
            || session.Loot.Any(item => !rewards.TryGetValue(item.Id, out var fact)
                || fact.Kind != item.Kind || fact.Quantity != item.Quantity))
            throw new InvalidDataException("Unified loot must equal its exact committed reward facts.");
        long Sum(LootTrackerTimelineEventKind kind) => session.TimelineEvents.Where(row => row.Kind == kind)
            .Aggregate(0L, (sum, row) => checked(sum + row.Amount!.Value));
        ValidateItemTotals(session);
        Equal(session.HarvestCount, session.TimelineEvents.LongCount(row => row.Kind == LootTrackerTimelineEventKind.HarvestSuccess));
        Equal(session.FailedHarvestCount, session.TimelineEvents.LongCount(row => row.Kind == LootTrackerTimelineEventKind.HarvestFailure));
        Equal(session.KinaBound, Sum(LootTrackerTimelineEventKind.KinaBound));
        Equal(session.KinaUnbound, Sum(LootTrackerTimelineEventKind.KinaUnbound));
        Equal(session.AbyssPoints, Sum(LootTrackerTimelineEventKind.AbyssPoints));
        var ranks = session.TimelineEvents.Where(row => row.Kind == LootTrackerTimelineEventKind.RankPoints);
        Equal(session.RankPointsGained, ranks.Where(row => row.Amount > 0).Aggregate(0L, (sum, row) => checked(sum + row.Amount!.Value)));
        Equal(session.RankPointsLost, ranks.Where(row => row.Amount < 0).Aggregate(0L, (sum, row) => checked(sum - row.Amount!.Value)));
        if (session.GatherVisits.Any(visit => session.TimelineEvents.Count(row => row.GatherVisit?.Id == visit.Id) != 1))
            throw new InvalidDataException("Each gathering placement requires exactly one own attempt fact.");
    }

    private static void ValidateItemTotals(LootTrackerSession session)
    {
        if (session.Loot.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != session.Loot.Length)
            throw new InvalidDataException("A session lists each item once.");
        long Sum(LootTrackerLootKind kind) => session.Loot.Where(item => item.Kind == kind).Aggregate(0L, (sum, item) => checked(sum + item.Quantity));
        Equal(session.ItemCount, Sum(LootTrackerLootKind.Item));
        Equal(session.SoulCount, Sum(LootTrackerLootKind.Soul));
    }

    private static void Equal(long? actual, long expected)
    {
        if (actual is { } known && known != expected || actual is null && expected != 0)
            throw new InvalidDataException("Unified totals must equal their committed facts.");
    }

    private static void ValidateTransition(LootTrackerSession previous, LootTrackerSession next)
    {
        if (previous.Status != LootTrackerSessionStatus.Live || previous.Kind != next.Kind || previous.StartedAt != next.StartedAt
            || previous.Character != next.Character || previous.UnifiedVersion != next.UnifiedVersion || previous.FarmDay != next.FarmDay
            || previous.Mode != next.Mode && !(previous.Kind == LootTrackerSessionKind.Mixed
                && previous.Mode == LootTrackerSessionMode.Normal && next.Mode == LootTrackerSessionMode.LimitedKina)
            || next.Elapsed < previous.Elapsed
            || (previous.LastPresenceAt is { } presence && (next.LastPresenceAt is null || next.LastPresenceAt < presence))
            || (previous.AbyssPoints is { } ap && (next.AbyssPoints is null || next.AbyssPoints < ap))
            || (previous.RankPointsGained is { } gained && (next.RankPointsGained is null || next.RankPointsGained < gained))
            || (previous.RankPointsLost is { } lost && (next.RankPointsLost is null || next.RankPointsLost < lost))
            || (previous.LastLootAt is { } last && (next.LastLootAt is null || next.LastLootAt < last)))
            throw new InvalidDataException("Farm session history cannot be rewritten or resumed after completion.");
        if (previous.TimelineVersion != next.TimelineVersion)
            throw new InvalidDataException("An aggregate-only session cannot acquire invented exact history.");
        Appended(previous.TimelineEvents, next.TimelineEvents);
        Appended(previous.CombatEvents, next.CombatEvents);
        Appended(previous.GatherVisits, next.GatherVisits);
    }

    private string SessionDirectory(string id)
    {
        if (!ValidId(id)) throw new InvalidDataException("Invalid local session GUID.");
        var path = Path.GetFullPath(Path.Combine(_root, id));
        if (!path.StartsWith(_root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Session escaped its storage root.");
        ValidateLocalPath(path); return path;
    }

    private static bool ValidId(string value) => Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty;
    private static bool Text(string? value, int maximum, bool optional = false) =>
        value is null ? optional : value.Length <= maximum && (optional || !string.IsNullOrWhiteSpace(value)) && !value.Any(char.IsControl);
    private static bool FinitePosition(double x, double y) => double.IsFinite(x) && double.IsFinite(y) && x >= 0 && y >= 0;
    private static bool IsStorageError(Exception error) => error is IOException or UnauthorizedAccessException or JsonException
        or DecoderFallbackException or InvalidDataException or ArgumentException or OverflowException;

    private static void ValidateLocalPath(string path)
    {
        var root = Path.GetPathRoot(path)!;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path[root.Length..].Contains(':') || new DriveInfo(root).DriveType == DriveType.Network)
            throw new InvalidDataException("Farm sessions must use local regular paths.");
        for (string? current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(current); }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { continue; }
            RejectLink(attributes);
        }
    }

    /// <summary>For an entry directly below a folder that <see cref="ValidateLocalPath"/> has just accepted.</summary>
    private static void RejectLink(string path) => RejectLink(File.GetAttributes(path));
    private static void RejectLink(FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Reparse points are not valid farm session storage.");
    }

    private static void ValidateTree(string directory)
    {
        ValidateLocalPath(directory);
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        { ValidateLocalPath(path); if (Directory.Exists(path)) ValidateTree(path); }
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        JsonFile.Retry(() =>
        {
            ValidateLocalPath(path);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                ValidateLocalPath(temp);
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { stream.Write(bytes); stream.Flush(flushToDisk: true); }
                ValidateLocalPath(path); ValidateLocalPath(temp); File.Move(temp, path, overwrite: true);
            }
            finally
            {
                try { ValidateLocalPath(temp); if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception error) when (IsStorageError(error)) { }
            }
        });
    }
}
