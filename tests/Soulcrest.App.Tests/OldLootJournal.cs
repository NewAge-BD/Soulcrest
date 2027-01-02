using System.Collections.Immutable;
using System.Text.Json;
using Soulcrest.App.Services;

namespace Soulcrest.App.Tests;

/// <summary>
/// Writes sessions the way the app did until 2027-01-01: every save appended the whole session and the new facts to
/// events-0001.jsonl and replaced summary-v1.json. Only the tests still need this to check reading and converting.
/// </summary>
internal sealed class OldLootJournal(string root)
{
    private readonly Dictionary<string, (long Sequence, LootTrackerSession Session)> _written = [];

    internal string Journal(string id) => Path.Combine(root, id, "events-0001.jsonl");
    internal string Checkpoint(string id) => Path.Combine(root, id, "summary-v1.json");
    internal string Positions(string id) => Path.Combine(root, id, "positions-v1.bin");

    internal void Append(LootTrackerSession session, bool checkpoint = true)
    {
        _written.TryGetValue(session.Id, out var before);
        var sequence = before.Sequence + 1;
        var known = before.Session;
        var (replace, points, segments) = Route(known?.RouteSegments ?? [], session.RouteSegments);
        var bins = known?.MinuteIncome ?? [];
        Directory.CreateDirectory(Path.Combine(root, session.Id));
        File.AppendAllText(Journal(session.Id), JsonSerializer.Serialize(new
        {
            SchemaVersion = 1, Sequence = sequence,
            Snapshot = session with { RouteSegments = [], CombatEvents = [], GatherVisits = [], TimelineEvents = [], MinuteIncome = [] },
            RouteDelta = new { Replace = replace, ExistingSegments = replace ? 0 : known?.RouteSegments.Length ?? 0,
                LastSegmentPoints = points, Segments = segments },
            MinuteIncomeDelta = session.MinuteIncome.Where((bin, index) => index >= bins.Length || bins[index] != bin).ToImmutableArray(),
            CombatEventDelta = session.CombatEvents.Skip(known?.CombatEvents.Length ?? 0).ToImmutableArray(),
            HarvestVisitDelta = session.GatherVisits.Skip(known?.GatherVisits.Length ?? 0).ToImmutableArray(),
            TimelineEventDelta = session.TimelineEvents.Skip(known?.TimelineEvents.Length ?? 0).ToImmutableArray()
        }) + "\n");
        if (checkpoint) File.WriteAllText(Checkpoint(session.Id), JsonSerializer.Serialize(new
        {
            SchemaVersion = 1, SessionId = session.Id, ThroughSequence = sequence, session.Status, session.StartedAt, session.EndedAt,
            session.LastLootAt, session.Elapsed, session.Character, session.Location, session.KinaBound, session.KinaUnbound,
            session.MonsterCount, session.ItemCount, session.SoulCount, session.CoverageLimited, session.Mode, session.IsPaused,
            session.FarmDay, session.LocationApproximate, session.LastPresenceAt, session.AbyssPoints, session.RankPointsGained, session.RankPointsLost
        }));
        _written[session.Id] = (sequence, session);
    }

    private static (bool Replace, ImmutableArray<LootTrackerRoutePoint> Points, ImmutableArray<LootTrackerRouteSegment> Segments) Route(
        ImmutableArray<LootTrackerRouteSegment> before, ImmutableArray<LootTrackerRouteSegment> after)
    {
        var grows = before.Length <= after.Length && before.Select((segment, index) => segment.MapId == after[index].MapId
            && segment.Points.SequenceEqual(after[index].Points.Take(segment.Points.Length))).All(same => same);
        return !grows ? (true, [], after) : (false, before.IsEmpty ? [] : [.. after[before.Length - 1].Points.Skip(before[^1].Points.Length)],
            [.. after.Skip(before.Length)]);
    }
}

internal static class SavedLootSession
{
    /// <summary>The saved session has every total and item of the recorded one; only the clock of a running session may differ.</summary>
    internal static void AssertTotals(LootTrackerSession recorded, LootTrackerSession saved)
    {
        Xunit.Assert.Empty(saved.TimelineEvents);
        Xunit.Assert.Equal(JsonSerializer.Serialize(UnifiedLootSessionStore.FinalState(recorded) with
        { Status = saved.Status, IsPaused = saved.IsPaused, EndedAt = saved.EndedAt, Elapsed = saved.Elapsed, LastPresenceAt = saved.LastPresenceAt }),
            JsonSerializer.Serialize(saved));
    }
}
