using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Soulcrest.App.Services;

/// <summary>
/// The file of a session. Its first line is a complete state. While the session runs, each save adds one line with only what
/// changed: the dropped item with its new quantity and the new totals (user decision 2027-01-01). All values are absolute, so
/// no line can count anything twice. The end of the session replaces the file by one complete line.
/// </summary>
public sealed partial class UnifiedLootSessionStore
{
    internal const string StateFile = "session-v2.jsonl";
    internal const int MaximumStateBytes = 1024 * 1024;
    /// <summary>A long session starts again with a complete line at this size, so its file stays small while it runs.</summary>
    internal const int MaximumRunningBytes = 64 * 1024;
    private const int StateSchema = 2;
    private static readonly JsonSerializerOptions StateOptions = new()
    {
        // An unknown value stays absent while a confirmed zero of a nullable total is written.
        MaxDepth = 16, AllowDuplicateProperties = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
    };
    private static readonly JsonDocumentOptions LineOptions = new() { MaxDepth = 16, AllowDuplicateProperties = false };

    private sealed record SavedState(int SchemaVersion, LootTrackerSession Session);
    /// <summary>The last confirmed save: the session with all its facts, its saved values and the length of its file.</summary>
    private sealed record SavedSession(LootTrackerSession Session, JsonObject Values, long Length);

    /// <summary>
    /// What stays of a session: totals and items without the single facts behind them. Values per hour follow from the totals
    /// and the duration, market values from the separate receipts.
    /// </summary>
    internal static LootTrackerSession FinalState(LootTrackerSession session) => session with
    { TimelineVersion = 0, TimelineEvents = [], CombatEvents = [], GatherVisits = [], RouteSegments = [], MinuteIncome = [] };

    private static SavedState State(LootTrackerSession session) => new(StateSchema,
        // Uninitialized lists are left out of the file and read as empty ones.
        session with { TimelineVersion = 0, TimelineEvents = default, CombatEvents = default, GatherVisits = default,
            RouteSegments = default, MinuteIncome = default, ResourceNodes = default, FarmRoutePoints = default });

    private static byte[] CompleteLine(LootTrackerSession session) => [.. JsonSerializer.SerializeToUtf8Bytes(State(session), StateOptions), (byte)'\n'];
    private static JsonObject Values(LootTrackerSession session) => JsonSerializer.SerializeToNode(State(session).Session, StateOptions)!.AsObject();

    /// <summary>Writes only what changed since the last save, or the complete state at the start, at the end and for a full file.</summary>
    private SavedSession Write(string path, LootTrackerSession session, SavedSession? previous)
    {
        var values = Values(session);
        if (previous is not null && session.Status == LootTrackerSessionStatus.Live)
        {
            var changes = Changes(previous.Values, values);
            if (changes.Count == 0) return previous with { Session = session };
            byte[] line = [.. Utf8.GetBytes(changes.ToJsonString()), (byte)'\n'];
            if (previous.Length + line.Length <= MaximumRunningBytes)
            {
                _write(path, previous.Length, line);
                return new(session, values, previous.Length + line.Length);
            }
        }
        var complete = CompleteLine(session);
        if (complete.Length > MaximumStateBytes) throw new InvalidDataException("Session is too large.");
        _write(path, 0, complete);
        return new(session, values, complete.Length);
    }

    /// <summary>Changed values by name, null for one that is gone, and of a list only its changed or added rows by position.</summary>
    private static JsonObject Changes(JsonObject before, JsonObject after)
    {
        var changes = new JsonObject();
        foreach (var (name, value) in after)
        {
            if (before.TryGetPropertyValue(name, out var old) && JsonNode.DeepEquals(old, value)) continue;
            if (old is not JsonArray oldRows || value is not JsonArray rows || rows.Count < oldRows.Count) { changes[name] = value!.DeepClone(); continue; }
            var changed = new JsonObject();
            for (var index = 0; index < rows.Count; index++)
                if (index >= oldRows.Count || !JsonNode.DeepEquals(oldRows[index], rows[index]))
                    changed[index.ToString(CultureInfo.InvariantCulture)] = rows[index]!.DeepClone();
            changes[name] = changed;
        }
        foreach (var (name, _) in before) if (!after.ContainsKey(name)) changes[name] = null;
        return changes;
    }

    private static JsonObject Apply(JsonObject before, JsonObject changes)
    {
        var after = before.DeepClone().AsObject();
        foreach (var (name, value) in changes)
            if (value is null) after.Remove(name);
            else if (value is JsonObject changed && after[name] is JsonArray rows)
                foreach (var (position, row) in changed)
                {
                    if (!int.TryParse(position, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index > rows.Count || row is null)
                        throw new InvalidDataException("Invalid changed session row.");
                    if (index == rows.Count) rows.Add(row.DeepClone()); else rows[index] = row.DeepClone();
                }
            else after[name] = value.DeepClone();
        return after;
    }

    private static ReadOnlyMemory<byte> ReadContent(string path)
    {
        SafeStorage.CheckEntry(path);
        if (new FileInfo(path).Length > MaximumStateBytes) throw new InvalidDataException("Session is too large.");
        return File.ReadAllBytes(path);
    }

    /// <summary>Reads the last confirmed save; damaged means that a later line cannot be read or does not add up.</summary>
    private static LootTrackerSession ReadState(string id, ReadOnlyMemory<byte> bytes, out bool damaged)
    {
        damaged = false;
        // Without its line end a save was interrupted before it was confirmed, so the one before it counts.
        bytes = bytes[..(bytes.Span.LastIndexOf((byte)'\n') + 1)];
        var first = bytes.Span.IndexOf((byte)'\n');
        if (first < 0) throw new InvalidDataException("Session has no complete state.");
        if (first + 1 == bytes.Length) return CheckedState(id, JsonSerializer.Deserialize<SavedState>(bytes.Span[..first], StateOptions));
        // Checking only the result is enough for a sound file. Any doubt checks line by line and keeps the last state that adds up.
        try { return ReadLines(id, bytes, first, everyLine: false, out damaged); }
        catch (Exception error) when (IsStorageError(error)) { return ReadLines(id, bytes, first, everyLine: true, out damaged); }
    }

    private static LootTrackerSession ReadLines(string id, ReadOnlyMemory<byte> bytes, int first, bool everyLine, out bool damaged)
    {
        damaged = false;
        if (JsonNode.Parse(bytes.Span[..first], documentOptions: LineOptions) is not JsonObject state || state[nameof(SavedState.Session)] is not JsonObject values)
            throw new InvalidDataException("Session has no complete state.");
        LootTrackerSession Current()
        { state[nameof(SavedState.Session)] = values.DeepClone(); return CheckedState(id, state.Deserialize<SavedState>(StateOptions)); }
        var session = everyLine ? Current() : null;
        for (var rest = bytes[(first + 1)..]; !rest.IsEmpty && !damaged;)
        {
            var end = rest.Span.IndexOf((byte)'\n');
            try
            {
                values = Apply(values, JsonNode.Parse(rest.Span[..end], documentOptions: LineOptions) as JsonObject ?? throw new InvalidDataException("Invalid session line."));
                if (everyLine) session = Current();
            }
            catch (Exception error) when (IsStorageError(error)) { damaged = true; }
            rest = rest[(end + 1)..];
        }
        return session ?? Current();
    }

    private static LootTrackerSession CheckedState(string id, SavedState? saved)
    {
        if (saved is not { SchemaVersion: StateSchema, Session: { } session } || session.Id != id)
            throw new InvalidDataException("Invalid session identity or schema.");
        ValidateRecord(session, timelineVersion: 0);
        if (!session.TimelineEvents.IsEmpty || !session.CombatEvents.IsEmpty || !session.GatherVisits.IsEmpty
            || !session.RouteSegments.IsEmpty || !session.MinuteIncome.IsEmpty)
            throw new InvalidDataException("A final state has no single facts.");
        ValidateItemTotals(session);
        return session;
    }

    /// <summary>Position 0 replaces the whole file at once; any other is the end of the last confirmed save and adds a line there.</summary>
    internal static void WriteDurably(string path, long position, byte[] bytes)
    {
        if (position == 0) { JsonFile.Retry(() => SafeStorage.Write(path, bytes)); return; }
        JsonFile.Retry(() =>
        {
            SafeStorage.Check(path);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
            if (stream.Length < position) throw new InvalidDataException("The session file is shorter than its last save.");
            // Half a line of a failed attempt is not a save and must not stay in front of this one.
            stream.SetLength(position); stream.Position = position;
            stream.Write(bytes); stream.Flush(flushToDisk: true);
        });
    }
}
