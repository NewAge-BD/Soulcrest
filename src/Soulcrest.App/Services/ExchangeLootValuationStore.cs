using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Soulcrest.App.Services;

/// <summary>Atomic sidecars with immutable receipt identity/models and permanent deletion tombstones.</summary>
public sealed class ExchangeLootValuationStore
{
    private const long MaximumBytes = 16L * 1024 * 1024;
    private const int MaximumEntries = 32_768;
    private readonly string _root;
    private readonly object _gate = new();
    private readonly HashSet<string> _blocked = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FileModel> _files = new(StringComparer.Ordinal);
    private readonly SettledReceiptsFile _settledFile;
    /// <summary>The receipt files as they were read at the start; one that was written since has none.</summary>
    private readonly Dictionary<string, FileStamp> _stamps = new(StringComparer.Ordinal);
    private ImmutableDictionary<string, SettledReceipts> _settled = ImmutableDictionary.Create<string, SettledReceipts>(StringComparer.Ordinal);
    /// <summary>What the overview contains for the next start; <see cref="_settled"/> is what this start took from it.</summary>
    private readonly Dictionary<string, SettledReceipts> _overview = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reopened = new(StringComparer.Ordinal);
    private bool _rootIssue, _overviewChanged;
    private static readonly JsonSerializerOptions Options = new()
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };

    private sealed record FileModel(int SchemaVersion, string SessionId, bool Deleted,
        ImmutableArray<ExchangeLootValuationEntry> Entries);

    public ExchangeLootValuationStore(string? root = null)
    {
        _root = Path.GetFullPath(root ?? Path.Combine(AppPaths.DataDirectory, "loot-tracker", "market-valuations"));
        SafeStorage.Check(_root);
        _settledFile = new(Path.Combine(_root, "settled-values-v1.json"));
    }

    public bool HasIssues { get { lock (_gate) return _rootIssue || _blocked.Count > 0; } }
    public bool IsBlocked(string sessionId) { lock (_gate) return _rootIssue || _blocked.Contains(sessionId); }

    /// <summary>
    /// The value of a session whose receipts were therefore not read at the start. It stays available after <see cref="Reopen"/>,
    /// because the receipts count only once they are published; in between the session would seem to have no value.
    /// </summary>
    internal SettledReceipts? Settled(string sessionId) => Volatile.Read(ref _settled).GetValueOrDefault(sessionId) is { Market: not null } settled ? settled : null;
    internal (int Sessions, int Receipts, int Unknown) CountSettled()
    {
        var counts = (Sessions: 0, Receipts: 0, Unknown: 0);
        lock (_gate)
            foreach (var row in _settled.Values)
                if (row.Market is not null && !_reopened.Contains(row.SessionId))
                    counts = (counts.Sessions + 1, counts.Receipts + row.Receipts, counts.Unknown + row.Unknown);
        return counts;
    }

    /// <summary>Sessions with a drop whose usual price is known now.</summary>
    internal string[] AwaitingAnyOf(Func<AwaitedPrice, bool> known)
    { lock (_gate) return [.. _settled.Values.Where(row => !_reopened.Contains(row.SessionId) && row.Awaited.Any(known)).Select(row => row.SessionId)]; }

    /// <summary>The receipts of a session that was settled until now; empty if they are already in use.</summary>
    internal ExchangeLootValuationEntry[] Reopen(string sessionId)
    { lock (_gate) return Settled(sessionId) is not null && _reopened.Add(sessionId) ? Read(sessionId) : []; }

    /// <summary>The receipts of one session, in the order of the published ones.</summary>
    internal ExchangeLootValuationEntry[] Read(string sessionId)
    { lock (_gate) return Load(sessionId) is { } file ? [.. file.Entries.OrderBy(entry => entry.FactId, StringComparer.Ordinal).ThenBy(entry => entry.ItemId)] : []; }

    /// <summary>Remembers the values of sessions, so that the next start need not read their receipts.</summary>
    internal void KeepSettled(IEnumerable<(LootTrackerSession Session, ExchangeLootValuationEntry[] Receipts, AwaitedPrice[] Awaited, LootSessionMarketValue Value)> sessions)
    {
        lock (_gate)
        {
            if (_rootIssue) return;
            var known = _overview.Count;
            foreach (var (session, receipts, awaited, value) in sessions)
                if (_stamps.TryGetValue(session.Id, out var stamp) && !_blocked.Contains(session.Id))
                    _overview[session.Id] = new(session.Id, stamp, SettledReceipts.LootOf(session), receipts.Length,
                        receipts.Count(receipt => receipt.Status == ExchangeLootValueStatus.Unknown), awaited, value);
            foreach (var file in _files.Values)
                if (file.Deleted && _stamps.TryGetValue(file.SessionId, out var stamp)) _overview[file.SessionId] = new(file.SessionId, stamp, "", 0, 0, [], null);
            if (_overview.Count != known || _overviewChanged) WriteOverview();
        }
    }

    /// <summary>After the last of several deletions: nothing of a deleted session stays in the overview.</summary>
    internal void FinishDeletions()
    { lock (_gate) if (_overviewChanged) WriteOverview(); }
    private void WriteOverview() { _settledFile.Write(_overview.Values); _overviewChanged = false; }

    public ImmutableArray<ExchangeLootValuationEntry> ReadAll() => Read(overview: null);

    /// <summary>Only the receipts whose session has no remembered value; the others are <see cref="Settled"/>.</summary>
    internal ImmutableArray<ExchangeLootValuationEntry> ReadOpen() => Read(_settledFile.Read());

    private ImmutableArray<ExchangeLootValuationEntry> Read(IReadOnlyDictionary<string, SettledReceipts>? overview)
    {
        lock (_gate)
        {
            try
            {
                SafeStorage.Check(_root);
                if (Directory.Exists(_root))
                {
                    var settled = _settled.ToBuilder();
                    // The listing already contains size and time, so an unchanged file is not even opened.
                    foreach (var file in new DirectoryInfo(_root).EnumerateFiles("*.json"))
                    {
                        var id = Path.GetFileNameWithoutExtension(file.Name);
                        if (!ValidId(id) || _files.ContainsKey(id)) continue;
                        var stamp = FileStamp.Of(file); _stamps[id] = stamp;
                        if (overview?.GetValueOrDefault(id) is { } row && row.Stamp == stamp && (file.Attributes & FileAttributes.ReparsePoint) == 0) settled[id] = _overview[id] = row;
                        else Load(id);
                    }
                    Volatile.Write(ref _settled, settled.ToImmutable());
                    _overviewChanged |= overview is not null && overview.Count != settled.Count;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            { _rootIssue = true; }
            if (_rootIssue) return [];
            return _files.Values.Where(f => !f.Deleted && !_blocked.Contains(f.SessionId))
                .SelectMany(f => f.Entries).ToImmutableArray();
        }
    }

    public bool IsDeleted(string sessionId)
    { lock (_gate) return Load(sessionId)?.Deleted == true; }

    public bool Put(ExchangeLootValuationEntry entry)
    {
        ValidateEntry(entry);
        lock (_gate)
        {
            var prior = Load(entry.SessionId);
            if (_rootIssue || _blocked.Contains(entry.SessionId) || prior?.Deleted == true) return false;
            var rows = prior?.Entries ?? [];
            var index = -1;
            for (var i = 0; i < rows.Length; i++) if (rows[i].Key == entry.Key) { index = i; break; }
            if (index >= 0)
            {
                var existing = rows[index];
                if (existing == entry) return true;
                // The comparison with the usual price is added once; nothing else of a frozen receipt ever changes.
                var addsCheck = existing.CheckedUnitPrice is null && entry.CheckedUnitPrice is not null
                    && existing == entry with { CheckedUnitPrice = null };
                if (!addsCheck && (existing.Status != ExchangeLootValueStatus.Pending || !SameReceipt(existing, entry)))
                    throw new InvalidDataException("A frozen external market receipt cannot be rewritten.");
                rows = rows.SetItem(index, entry);
            }
            else
            {
                if (entry.Status is not (ExchangeLootValueStatus.Pending or ExchangeLootValueStatus.Unknown))
                    throw new InvalidDataException("An external valuation requires its persisted receipt first.");
                if (rows.Length >= MaximumEntries) { _blocked.Add(entry.SessionId); return false; }
                rows = rows.Add(entry);
            }
            return Save(new(1, entry.SessionId, false, rows));
        }
    }

    public void Tombstone(string sessionId)
    {
        if (!ValidId(sessionId)) throw new InvalidDataException("Invalid market session id.");
        lock (_gate)
        {
            Load(sessionId);
            if (_rootIssue || _blocked.Contains(sessionId)) return; // Preserve corrupt evidence, still write-protected.
            Save(new(1, sessionId, true, []));
        }
    }

    private FileModel? Load(string id)
    {
        if (!ValidId(id)) throw new InvalidDataException("Invalid market session id.");
        if (_files.TryGetValue(id, out var known)) return known;
        if (_blocked.Contains(id)) return null;
        var path = Path.Combine(_root, id + ".json");
        try
        {
            SafeStorage.Check(path);
            if (!File.Exists(path)) return null;
            if (new FileInfo(path).Length > MaximumBytes) throw new InvalidDataException("Oversized market sidecar.");
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { MaxDepth = 16 });
            CheckDuplicateProperties(doc.RootElement);
            var model = doc.RootElement.Deserialize<FileModel>(Options) ?? throw new InvalidDataException("Empty market sidecar.");
            if (model.SchemaVersion != 1 || model.SessionId != id || model.Entries.IsDefault
                || model.Entries.Length > MaximumEntries || model.Deleted && !model.Entries.IsEmpty)
                throw new InvalidDataException("Invalid market sidecar header.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in model.Entries)
            { ValidateEntry(row); if (row.SessionId != id || !keys.Add(row.Key)) throw new InvalidDataException("Duplicate market receipt."); }
            _files[id] = model; return model;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException or OverflowException)
        { _blocked.Add(id); return null; }
    }

    private bool Save(FileModel model)
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(model, Options);
            if (bytes.LongLength > MaximumBytes) throw new InvalidDataException("Oversized market sidecar.");
            SafeStorage.Write(Path.Combine(_root, model.SessionId + ".json"), bytes);
            _files[model.SessionId] = model; _stamps.Remove(model.SessionId);
            _overviewChanged |= _overview.Remove(model.SessionId);
            if (model.Deleted) Volatile.Write(ref _settled, _settled.Remove(model.SessionId));
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        { _blocked.Add(model.SessionId); _files.Remove(model.SessionId); return false; }
    }

    private static bool SameReceipt(ExchangeLootValuationEntry a, ExchangeLootValuationEntry b) =>
        a.SessionId == b.SessionId && a.ProfileId == b.ProfileId && a.FactId == b.FactId
        && a.ItemId == b.ItemId && a.Quantity == b.Quantity && a.DroppedAt == b.DroppedAt
        && a.Model == b.Model && a.Source == b.Source;

    internal static void ValidateEntry(ExchangeLootValuationEntry row)
    {
        if (row is null || !ValidId(row.SessionId) || !ValidId(row.ProfileId) || !ValidId(row.FactId)
            || row.ItemId <= 0 || row.Quantity <= 0 || row.DroppedAt == default || row.Model is null
            || !row.Model.HasValidFees || row.Source != ExchangeLootValuationEntry.Provider || !Enum.IsDefined(row.Status)
            || row.Model.ServerId <= 0 || !Text(row.Model.Region, 80) || !Text(row.Model.Faction, 80)
            || !Text(row.ServerName, 200) || !Text(row.UnknownReason, 100))
            throw new InvalidDataException("Invalid external market receipt.");
        if (row.Status == ExchangeLootValueStatus.Pending && !row.Model.HasServerSelection)
            throw new InvalidDataException("A pending market receipt needs its captured server context.");
        if (row.Status is ExchangeLootValueStatus.Estimated or ExchangeLootValueStatus.ReferenceOnly)
        {
            if (!row.Model.HasServerSelection || row.UnitPrice is not > 0 || row.GrossKina is null or < 0
                || row.Listings is not > 0 || row.SourceCapturedAt is null || row.SourceCapturedAt == default
                || row.FetchedAt is null || row.ValuedAt is null || row.ValuedAt < row.DroppedAt
                || row.CheckedUnitPrice <= 0 || row.CheckedUnitPrice > row.UnitPrice
                || row.UnknownReason is not null || row.NextAttemptAt is not null)
                throw new InvalidDataException("Invalid external market price proof.");
            var historicalQuote = new ExchangeMarketQuote(row.Model.ServerId!.Value, row.ItemId,
                row.UnitPrice.Value, row.Listings.Value, row.SourceCapturedAt.Value, row.FetchedAt.Value);
            if (!ExchangeMarketCache.IsUsable(historicalQuote, row.ValuedAt.Value)
                || row.ValuedAt.Value - row.DroppedAt > TimeSpan.FromMinutes(10))
                throw new InvalidDataException("External price proof was not usable at its recorded valuation time.");
            if (row.GrossKina != checked((long)decimal.Floor(row.UnitPrice.Value * row.Quantity))
                || row.NetKina != row.Model.Net(row.UnitPrice.Value, row.Quantity))
                throw new InvalidDataException("Invalid external market estimate arithmetic.");
        }
        else if (row.UnitPrice is not null || row.GrossKina is not null || row.NetKina is not null
            || row.SourceCapturedAt is not null || row.FetchedAt is not null || row.ValuedAt is not null
            || row.Listings is not null || row.ServerName is not null || row.CheckedUnitPrice is not null)
            throw new InvalidDataException("An unknown market receipt cannot contain a price.");
    }

    private static bool ValidId(string id) => Guid.TryParseExact(id, "N", out var guid) && guid != Guid.Empty;
    private static bool Text(string? value, int maximum) => value is null || value.Length <= maximum && !value.Any(char.IsControl);
    private static void CheckDuplicateProperties(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in node.EnumerateObject())
            { if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate market sidecar property."); CheckDuplicateProperties(property.Value); }
        }
        else if (node.ValueKind == JsonValueKind.Array) foreach (var child in node.EnumerateArray()) CheckDuplicateProperties(child);
    }
}
