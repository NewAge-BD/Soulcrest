using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Soulcrest.App.Services;

/// <summary>One item over all deleted sessions. Market-Kina is null while no drop of it ever had a price.</summary>
public sealed record LootLifetimeItem(string Id, string Name, long Quantity)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? MarketKina { get; init; }
}

/// <summary>
/// User request 2027-01-02: the Kina of all deleted sessions that began on one local calendar day, for the period filter of
/// the loot tab. Market-Kina is split by gear switch, because single items of a day are not kept.
/// </summary>
public sealed record LootLifetimeDay(DateOnly Day, long Sessions)
{
    private static readonly LootTabFilter WithoutBlue = new() { LegendGear = false }, WithoutGreen = new() { RareGear = false };

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? KinaUnbound { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? KinaBound { get; init; }
    /// <summary>Everything that no gear switch leaves out.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? MarketKina { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? BlueGearMarketKina { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? GreenGearMarketKina { get; init; }

    public static DateOnly Of(DateTimeOffset at) => DateOnly.FromDateTime(at.LocalDateTime);

    internal static LootLifetimeDay Of(LootTrackerSession session, LootSessionMarketValue? market)
    {
        long? other = null, blue = null, green = null;
        foreach (var item in LootTrackerPresentation.OrderedItems(session.Loot))
        {
            var value = market?.Items.GetValueOrDefault(item.Id)?.NetKina;
            if (!WithoutBlue.Counts(item)) blue = LootTrackerPresentation.AddKnown(blue, value);
            else if (!WithoutGreen.Counts(item)) green = LootTrackerPresentation.AddKnown(green, value);
            else other = LootTrackerPresentation.AddKnown(other, value);
        }
        return new(Of(session.StartedAt), 1)
        {
            KinaUnbound = session.KinaUnbound, KinaBound = session.KinaBound, MarketKina = other, BlueGearMarketKina = blue, GreenGearMarketKina = green
        };
    }

    public long? Market(LootTabFilter filter) => LootTrackerPresentation.AddKnown(MarketKina,
        LootTrackerPresentation.AddKnown(filter.LegendGear ? BlueGearMarketKina : null, filter.RareGear ? GreenGearMarketKina : null));

    internal LootLifetimeDay Add(LootLifetimeDay other) => this with
    {
        Sessions = LootTrackerPresentation.AddKnown(Sessions, other.Sessions) ?? 0,
        KinaUnbound = LootTrackerPresentation.AddKnown(KinaUnbound, other.KinaUnbound), KinaBound = LootTrackerPresentation.AddKnown(KinaBound, other.KinaBound),
        MarketKina = LootTrackerPresentation.AddKnown(MarketKina, other.MarketKina),
        BlueGearMarketKina = LootTrackerPresentation.AddKnown(BlueGearMarketKina, other.BlueGearMarketKina),
        GreenGearMarketKina = LootTrackerPresentation.AddKnown(GreenGearMarketKina, other.GreenGearMarketKina)
    };

    internal bool IsValid => Sessions > 0 && KinaUnbound is null or >= 0 && KinaBound is null or >= 0 && MarketKina is null or >= 0
        && BlueGearMarketKina is null or >= 0 && GreenGearMarketKina is null or >= 0;
}

/// <summary>
/// User request 2027-01-01: what the sessions brought that the automatic cleanup has deleted since. Only these sums
/// survive a deletion, no session, time of day, place or character. Items are kept by ID, so the loot tab can still leave out gear.
/// </summary>
public sealed record LootLifetimeTotals
{
    public static LootLifetimeTotals Empty { get; } = new();

    public long Sessions { get; init; }
    public long Items { get; init; }
    public long SessionsWithoutItemCount { get; init; }
    public long SessionsWithoutKina { get; init; }
    public long? KinaUnbound { get; init; }
    public long? KinaBound { get; init; }
    public long? AbyssPoints { get; init; }
    public ImmutableArray<LootLifetimeItem> Loot { get; init; } = [];
    /// <summary>In ascending order. Sessions deleted before 2027-01-02 belong to no day.</summary>
    public ImmutableArray<LootLifetimeDay> Days { get; init; } = [];
    [JsonIgnore] public long SessionsWithoutDay => Math.Max(0, Sessions - Days.Aggregate(0L, (sum, day) => Sum(sum, day.Sessions)));

    /// <summary>The contribution of one session; <paramref name="market"/> is its estimate at the time of deletion.</summary>
    public static LootLifetimeTotals Of(LootTrackerSession session, LootSessionMarketValue? market = null)
    {
        var loot = LootTrackerPresentation.OrderedItems(session.Loot)
            .Select(item => new LootLifetimeItem(item.Id, item.Name, item.Quantity) { MarketKina = market?.Items.GetValueOrDefault(item.Id)?.NetKina })
            .ToImmutableArray();
        var kina = loot.Aggregate(LootTrackerPresentation.KnownKina(session), (sum, item) => LootTrackerPresentation.AddKnown(sum, item.MarketKina));
        return new()
        {
            Sessions = 1, Items = Math.Max(0, session.ItemCount ?? 0), SessionsWithoutItemCount = session.ItemCount is null ? 1 : 0,
            SessionsWithoutKina = kina is null ? 1 : 0, KinaUnbound = session.KinaUnbound, KinaBound = session.KinaBound,
            AbyssPoints = session.AbyssPoints, Loot = loot, Days = [LootLifetimeDay.Of(session, market)]
        };
    }

    public LootLifetimeTotals Add(LootLifetimeTotals other)
    {
        var loot = Loot.ToDictionary(item => item.Id, StringComparer.Ordinal);
        foreach (var item in other.Loot)
            loot[item.Id] = loot.TryGetValue(item.Id, out var known)
                ? known with { Quantity = Sum(known.Quantity, item.Quantity), MarketKina = LootTrackerPresentation.AddKnown(known.MarketKina, item.MarketKina) }
                : item;
        var days = Days.ToDictionary(day => day.Day);
        foreach (var day in other.Days) days[day.Day] = days.TryGetValue(day.Day, out var known) ? known.Add(day) : day;
        return new()
        {
            Sessions = Sum(Sessions, other.Sessions), Items = Sum(Items, other.Items),
            SessionsWithoutItemCount = Sum(SessionsWithoutItemCount, other.SessionsWithoutItemCount),
            SessionsWithoutKina = Sum(SessionsWithoutKina, other.SessionsWithoutKina),
            KinaUnbound = LootTrackerPresentation.AddKnown(KinaUnbound, other.KinaUnbound),
            KinaBound = LootTrackerPresentation.AddKnown(KinaBound, other.KinaBound),
            AbyssPoints = LootTrackerPresentation.AddKnown(AbyssPoints, other.AbyssPoints),
            Loot = [.. loot.Values.OrderBy(item => item.Id, StringComparer.Ordinal)], Days = [.. days.Values.OrderBy(day => day.Day)]
        };
    }

    internal bool IsValid => Sessions >= 0 && Items >= 0 && SessionsWithoutItemCount >= 0 && SessionsWithoutKina >= 0
        && KinaUnbound is null or >= 0 && KinaBound is null or >= 0 && AbyssPoints is null or >= 0 && !Loot.IsDefault
        && Loot.All(item => item is { Quantity: > 0, MarketKina: null or >= 0 } && !string.IsNullOrWhiteSpace(item.Id) && !string.IsNullOrWhiteSpace(item.Name))
        && Loot.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() == Loot.Length
        && !Days.IsDefault && Days.All(day => day is { IsValid: true }) && Days.Select(day => day.Day).Distinct().Count() == Days.Length
        && Days.Aggregate(0L, (sum, day) => Sum(sum, day.Sessions)) <= Sessions;

    private static long Sum(long left, long right) => LootTrackerPresentation.AddKnown(left, right) ?? 0;
}

/// <summary>
/// Keeps the sums of deleted sessions so that a crash can neither lose nor repeat one: the contribution is noted before the
/// session is deleted and only becomes part of the total once the session is gone. An unreadable file is never replaced;
/// without it nothing may be deleted. Used by the session worker only.
/// </summary>
public sealed class LootLifetimeStore(string path)
{
    private sealed record Noted(string SessionId, LootLifetimeTotals Contribution);
    private sealed record FileModel(int SchemaVersion, LootLifetimeTotals Totals, Noted? Pending);
    private static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };
    private Noted? _pending;
    private bool _behind;

    public LootLifetimeTotals Totals { get; private set; } = LootLifetimeTotals.Empty;
    public bool Ready { get; private set; }

    /// <summary>A contribution noted before a crash counts only when its session is really gone.</summary>
    public void Open(Func<string, bool> stillSaved)
    {
        if (!File.Exists(path)) { Ready = true; return; }
        FileModel? model;
        try { model = JsonSerializer.Deserialize<FileModel>(File.ReadAllBytes(path), Options); }
        catch (JsonException error) { throw new InvalidDataException("Unreadable loot totals.", error); }
        if (model is not { SchemaVersion: 1, Totals.IsValid: true } || model.Pending is { } noted
            && (string.IsNullOrWhiteSpace(noted.SessionId) || noted.Contribution is not { IsValid: true }))
            throw new InvalidDataException("Invalid loot totals.");
        Totals = model.Pending is { } open && !stillSaved(open.SessionId) ? model.Totals.Add(open.Contribution) : model.Totals;
        _behind = model.Pending is not null;
        Ready = true;
    }

    public void Note(string sessionId, LootLifetimeTotals contribution)
    {
        if (!Ready) throw new InvalidOperationException("Loot totals are unavailable.");
        var noted = new Noted(sessionId, contribution);
        JsonFile.SaveDurably(path, new FileModel(1, Totals, noted));
        _pending = noted; _behind = true;
    }

    /// <summary>The session is deleted. The file already holds everything needed to count it after a crash.</summary>
    public void Count()
    {
        if (_pending is { } noted) Totals = Totals.Add(noted.Contribution);
        _pending = null;
    }

    /// <summary>The session could not be deleted and still counts as a saved one.</summary>
    public void Discard() => _pending = null;

    /// <summary>Writes the plain total after the last deletion of a cleanup.</summary>
    public void Settle()
    {
        if (!_behind || !Ready) return;
        JsonFile.SaveDurably(path, new FileModel(1, Totals, null));
        _behind = false;
    }
}
