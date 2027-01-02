using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>
/// Writes the grind, dungeon and Abyss journals that versions before the unified session left behind.
/// It checks nothing, so a test can also store a history the app has to refuse.
/// </summary>
internal sealed class OldFarmJournal(string root)
{
    private static readonly JsonSerializerOptions Options = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    private readonly Dictionary<string, (long Sequence, LootTrackerSession Session)> _written = new(StringComparer.Ordinal);

    public string Path(string id) => System.IO.Path.Combine(root, id, "events-0001.jsonl");
    public string Checkpoint(string id) => System.IO.Path.Combine(root, id, "summary-v1.json");

    public void Append(LootTrackerSession session)
    {
        var known = _written.TryGetValue(session.Id, out var last);
        var before = known ? last.Session : null;
        var sequence = last.Sequence + 1;
        var abyss = session.Kind == LootTrackerSessionKind.Abyss;
        var record = new Dictionary<string, object>
        {
            ["SchemaVersion"] = session.TimelineVersion == 1 ? 5 : abyss ? 4 : 2, ["Sequence"] = sequence,
            ["Snapshot"] = session with { RouteSegments = [], CombatEvents = [], GatherVisits = [], TimelineEvents = [] },
            ["RouteDelta"] = Route(before?.RouteSegments ?? [], session.RouteSegments),
        };
        if (abyss || !session.CombatEvents.IsEmpty) record["CombatEventDelta"] = Added(before?.CombatEvents, session.CombatEvents);
        if (abyss || !session.GatherVisits.IsEmpty) record["HarvestVisitDelta"] = Added(before?.GatherVisits, session.GatherVisits);
        if (session.TimelineVersion == 1) record["TimelineEventDelta"] = Added(before?.TimelineEvents, session.TimelineEvents);
        Directory.CreateDirectory(System.IO.Path.Combine(root, session.Id));
        // An endless number has no JSON name; an overflowing one reads back as the same value.
        File.AppendAllText(Path(session.Id), JsonSerializer.Serialize(record, Options).Replace("\"Infinity\"", "1E999", StringComparison.Ordinal) + "\n");
        File.WriteAllText(Checkpoint(session.Id), JsonSerializer.Serialize(new { SchemaVersion = abyss ? 2 : 1, SessionId = session.Id,
            ThroughSequence = sequence, session.Status, session.StartedAt, session.KinaUnbound }));
        _written[session.Id] = (sequence, session);
    }

    /// <summary>Stores the states in order; the app must stop before the last one and keep everything up to there.</summary>
    public static void AssertLastRefused(params LootTrackerSession[] states)
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "soulcrest-old-journal-" + Guid.NewGuid().ToString("N"));
        try
        {
            var journal = new OldFarmJournal(folder);
            foreach (var state in states[..^1]) journal.Append(state);
            var accepted = new FarmLootSessionStore(folder).Read();
            Assert.Empty(accepted.Issues);
            journal.Append(states[^1]);
            var read = new FarmLootSessionStore(folder).Read();
            Assert.Contains("invalid-farm-journal-record", read.Issues);
            Assert.Equal(JsonSerializer.Serialize(accepted.Sessions.Select(session => session with { CoverageLimited = true })),
                JsonSerializer.Serialize(read.Sessions));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    private static T[] Added<T>(ImmutableArray<T>? before, ImmutableArray<T> after) => after.Skip(before?.Length ?? 0).ToArray();

    private static object Route(ImmutableArray<LootTrackerRouteSegment> before, ImmutableArray<LootTrackerRouteSegment> after)
    {
        var extends = before.Length <= after.Length && before.Select((segment, index) => segment.MapId == after[index].MapId
            && segment.Points.SequenceEqual(after[index].Points.Take(segment.Points.Length))
            && (index == before.Length - 1 || segment.Points.Length == after[index].Points.Length)).All(same => same);
        return extends
            ? new { Replace = false, ExistingSegments = before.Length,
                LastSegmentPoints = before.IsEmpty ? [] : after[before.Length - 1].Points.Skip(before[^1].Points.Length).ToArray(),
                Segments = after.Skip(before.Length).ToArray() }
            : new { Replace = true, ExistingSegments = 0, LastSegmentPoints = Array.Empty<LootTrackerRoutePoint>(), Segments = after.ToArray() };
    }
}
