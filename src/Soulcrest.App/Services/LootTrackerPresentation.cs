using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Soulcrest.App.Services;

public enum LootTrackerSessionKind { Grind, Dungeon, Lifeskill, Abyss, Mixed = 4 }
public enum LootTrackerActivityOrigin { Pve, Lifeskill, Abyss }
public enum LootTrackerSessionStatus { Live, Completed, Interrupted }
public enum LootTrackerSessionMode { Normal, LimitedKina }
public enum LootTrackerLootKind { Item, Soul }
public enum LootTrackerCombatKind { Kill = 0, Death = 1, Assist = 2 }

/// <summary>Item total over saved and deleted sessions; Unknown counts sessions whose item amount was never confirmed.</summary>
public sealed record LootTrackerItemTotals(long Items, int Sessions, long Unknown)
{
    /// <summary>Sessions the automatic cleanup removed; their items are part of the total.</summary>
    public long DeletedSessions { get; init; }
}

/// <summary>Known Kina gains over saved and deleted sessions; Unknown counts sessions without any confirmed Kina value.</summary>
public sealed record LootTrackerKinaTotals(long? Unbound, long? Bound, long Unknown)
{
    public long? Total => LootTrackerPresentation.AddKnown(Unbound, Bound);
    /// <summary>The estimated market share already contained in Unbound.</summary>
    public long? Market { get; init; }
}

/// <summary>
/// Read-only presentation contract. It neither starts a capture nor creates sessions from pet totals.
/// Empty means that no loot-tracker session has been supplied, not a confirmed zero-income session.
/// </summary>
public sealed record LootTrackerSnapshot(ImmutableArray<LootTrackerSession> Sessions, DateTimeOffset? At)
{
    public static LootTrackerSnapshot Empty { get; } = new([], null);
    /// <summary>The recorded session before it appears. Prices and the rank sound follow it at once; lists and overlays ignore it.</summary>
    public LootTrackerSession? NotShownYet { get; init; }
    /// <summary>Sums of the sessions the automatic cleanup has deleted; never part of <see cref="Sessions"/>.</summary>
    public LootLifetimeTotals Deleted { get; init; } = LootLifetimeTotals.Empty;
}

/// <summary>
/// Frozen character values at session start. ProfileId is the existing local exploration profile
/// GUID, never a network character/server/entity identifier. Missing values stay unknown.
/// </summary>
public sealed record LootTrackerCharacterSnapshot(string? ProfileId, string? Name,
    long? CombatScore = null, int? GearScore = null);

/// <summary>
/// Observed session values supplied by a future tracking source. Unknown balances and combat score
/// stay null; route segments must be separated at position gaps and map boundaries by that source.
/// </summary>
public sealed record LootTrackerSession
{
    public string Id { get; init; } = "";
    public LootTrackerSessionKind Kind { get; init; }
    /// <summary>One records a single shared session with explicit fact origins; zero preserves legacy sessions.</summary>
    public int UnifiedVersion { get; init; }
    public LootTrackerSessionStatus Status { get; init; }
    /// <summary>A live outside session retains its identity while its productive clock is paused.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsPaused { get; init; }
    /// <summary>Frozen at start; old journals without the field retain Normal.</summary>
    public LootTrackerSessionMode Mode { get; init; }
    /// <summary>The 07:00 UTC farm day; legacy sessions derive this from StartedAt.</summary>
    public DateOnly? FarmDay { get; init; }
    public string Location { get; init; } = "";
    /// <summary>Nearest named map label rather than proven area containment.</summary>
    public bool LocationApproximate { get; init; }
    public string? DungeonName { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? EndedAt { get; init; }
    public DateTimeOffset? LastLootAt { get; init; }
    /// <summary>Abyss residence heartbeat; recovery must not discard a quiet observed stay.</summary>
    public DateTimeOffset? LastPresenceAt { get; init; }
    public TimeSpan Elapsed { get; init; }
    public LootTrackerCharacterSnapshot? Character { get; init; }
    /// <summary>Legacy presentation value, used only when no character start snapshot exists.</summary>
    public long? CombatScore { get; init; }
    public long? KinaBound { get; init; }
    public long? KinaUnbound { get; init; }
    public long? MonsterCount { get; init; }
    public long? ItemCount { get; init; }
    public long? HarvestCount { get; init; }
    public long? FailedHarvestCount { get; init; }
    public long? SoulCount { get; init; }
    /// <summary>Canonical earned AP, separate from the spendable wallet and cumulative cap usage.</summary>
    public long? AbyssPoints { get; init; }
    public long? RankPointsGained { get; init; }
    public long? RankPointsLost { get; init; }
    public bool CoverageLimited { get; init; }
    public ImmutableArray<LootTrackerLoot> Loot { get; init; } = [];
    public ImmutableArray<LootTrackerMob> Mobs { get; init; } = [];
    public ImmutableArray<LootTrackerRouteSegment> RouteSegments { get; init; } = [];
    /// <summary>Own combat observations with explicit estimated-assist provenance. Historical observations are never reconstructed.</summary>
    public ImmutableArray<LootTrackerCombatEvent> CombatEvents { get; init; } = [];
    public ImmutableArray<LootTrackerResourceVisit> ResourceNodes { get; init; } = [];
    /// <summary>Version 1 is a growing gathering-point route; zero retains the legacy travelled path.</summary>
    public int FarmRouteVersion { get; init; }
    public ImmutableArray<LootTrackerGatherVisit> GatherVisits { get; init; } = [];
    public ImmutableArray<LootTrackerFarmRoutePoint> FarmRoutePoints { get; init; } = [];
    public ImmutableArray<LootTrackerIncomeBin> MinuteIncome { get; init; } = [];
    /// <summary>One records exact local timeline facts; zero preserves the aggregate legacy contract.</summary>
    public int TimelineVersion { get; init; }
    public ImmutableArray<LootTrackerTimelineEvent> TimelineEvents { get; init; } = [];
}

/// <summary>Actual observed session loot. A null MobId explicitly leaves the drop source unassigned.</summary>
public sealed record LootTrackerLoot(string Id, string Name, LootTrackerLootKind Kind, long Quantity,
    string? MobId = null)
{
}

/// <summary>Only source-confirmed own monster counts may populate this row.</summary>
public sealed record LootTrackerMob(string Id, string Name, long Count);

/// <summary>An empty point list preserves a known map without inventing a travelled path.</summary>
public sealed record LootTrackerRouteSegment(string MapId, string MapName,
    ImmutableArray<LootTrackerRoutePoint> Points)
{
    /// <summary>A productive-clock pause is a deliberate break, never an estimated walking connection.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StartsAfterPause { get; init; }
}

public sealed record LootTrackerRoutePoint(double X, double Y, DateTimeOffset? At = null, TimeSpan? Elapsed = null);

/// <summary>A fresh visual position on a canonical local map, never a native entity/object identity.</summary>
public sealed record LootTrackerCombatPosition(string MapId, string MapName, double X, double Y,
    DateTimeOffset ObservedAt);

/// <summary>A persistent own result without opponent names or native keys. An absent position stays unplaced.</summary>
public sealed record LootTrackerCombatEvent(string Id, LootTrackerCombatKind Kind, DateTimeOffset At,
    TimeSpan Elapsed, LootTrackerCombatPosition? Position = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LootTrackerActivityOrigin? Origin { get; init; }
    /// <summary>Own damage participation inferred at another player's kill; never an explicit server assist credit.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsEstimated { get; init; }
    /// <summary>Anonymous, validated class frozen at the outcome; never an opponent identity.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OpponentClassId { get; init; }
    /// <summary>Explicit actual opponent grade, never a stage inferred from own rank points.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? OpponentAbyssRankGrade { get; init; }
}

/// <summary>
/// A source-confirmed resource-node visit in encounter order, bound to an existing route point.
/// X/Y are catalogue-node coordinates; the referenced player position may differ.
/// The source must qualify a fresh position and an unambiguous catalogue node; this read model
/// does not infer visits, harvesting success, or resources from proximity. Repeated visits are valid.
/// </summary>
public sealed record LootTrackerResourceVisit(string NodeId, string Name, string MapId, string MapName,
    double X, double Y, int SegmentIndex, int PointIndex, DateTimeOffset? At = null);

/// <summary>An observed elapsed-minute bin; missing minutes and null values are not zero income.</summary>
public sealed record LootTrackerIncomeBin(int Minute, long? KinaBound, long? KinaUnbound)
{
    public long? AbyssPoints { get; init; }
    public long? RankPointsGained { get; init; }
    public long? RankPointsLost { get; init; }
}

/// <summary>Pure UI projection; no source, session engine, persistence, or timer is activated here.</summary>
public static class LootTrackerPresentation
{
    /// <summary>A session counts from its first gain, but appears only after this time, so a single find opens no window.</summary>
    public const int SessionStartSeconds = 10;
    public const int IdlePauseSeconds = 20;
    public const int IdleCloseSeconds = 120;

    // The existing item-grade order applies to both detail rows and the overlay's grouped rows.
    internal static IOrderedEnumerable<T> OrderDrops<T>(IEnumerable<T> rows, Func<T, LootItemRarity> rarity,
        Func<T, long> quantity, Func<T, string> name, Func<T, string> id) => rows
        .OrderByDescending(row => { var grade = rarity(row); return Enum.IsDefined(grade) ? (int)grade : (int)LootItemRarity.Unknown; })
        .ThenByDescending(quantity)
        .ThenBy(name, StringComparer.Ordinal)
        .ThenBy(id, StringComparer.Ordinal);

    /// <summary>
    /// Copies a local profile and separately observed own scores into immutable session metadata.
    /// Subsequent profile renames, character switches and equipment changes do not update this value.
    /// </summary>
    public static LootTrackerCharacterSnapshot CaptureCharacter(CharacterExploration character,
        long? combatScore = null, int? gearScore = null)
    {
        ArgumentNullException.ThrowIfNull(character);
        return new(ProfileId(character.Id), NonEmpty(character.Name),
            combatScore is >= 0 ? combatScore : null, gearScore is >= 0 ? gearScore : null);
    }

    public static string? CharacterName(LootTrackerSession session) => NonEmpty(session.Character?.Name);

    public static string? CharacterProfileId(LootTrackerSession session) => ProfileId(session.Character?.ProfileId);

    /// <summary>All farmed items of the saved sessions (user request 2026-12-25); souls and currencies are no items.</summary>
    public static LootTrackerItemTotals ItemTotals(IReadOnlyCollection<LootTrackerSession> sessions) =>
        new(sessions.Sum(session => Math.Max(0, session.ItemCount ?? 0)), sessions.Count, sessions.Count(session => session.ItemCount is null));

    /// <summary>Kina gains of the saved sessions; a kind that no session confirmed stays unknown.</summary>
    public static LootTrackerKinaTotals KinaTotals(IReadOnlyCollection<LootTrackerSession> sessions) =>
        new(sessions.Aggregate((long?)null, (sum, session) => AddKnown(sum, session.KinaUnbound)),
            sessions.Aggregate((long?)null, (sum, session) => AddKnown(sum, session.KinaBound)),
            sessions.Count(session => KnownKina(session) is null));

    /// <summary>Sum of the confirmed kinds of Kina. One missing kind does not hide the other; both missing stay unknown.</summary>
    public static long? KnownKina(LootTrackerSession session) => AddKnown(session.KinaUnbound, session.KinaBound);

    /// <summary>Negative values are no income; an impossible sum stops at the largest number instead of failing.</summary>
    internal static long? AddKnown(long? left, long? right) => (left is >= 0 ? left : null, right is >= 0 ? right : null) switch
    {
        ({ } a, { } b) => a > long.MaxValue - b ? long.MaxValue : a + b,
        (null, var only) => only,
        (var only, null) => only
    };

    /// <summary>Items only, one row per exact item, in the order of the loot overlay.</summary>
    public static LootTrackerLoot[] OrderedItems(IEnumerable<LootTrackerLoot> loot) => [.. OrderDrops(
        (loot is ImmutableArray<LootTrackerLoot> { IsDefault: true } ? [] : loot)
            .Where(row => row.Kind == LootTrackerLootKind.Item && row.Quantity > 0).GroupBy(row => row.Id)
            .Select(group => group.First() with { Quantity = group.Aggregate(0L, (sum, row) => AddKnown(sum, row.Quantity)!.Value) }),
        row => MonsterLootItemCatalog.Default.DropRarity(row.Id), row => row.Quantity, row => row.Name, row => row.Id)];

    public static string? SessionName(LootTrackerSession session)
    {
        if (session.Kind == LootTrackerSessionKind.Dungeon)
            return NonEmpty(session.DungeonName) ?? NonEmpty(session.Location);
        if (session.Kind == LootTrackerSessionKind.Lifeskill)
            return NonEmpty(session.Location);

        var location = NonEmpty(session.Location);
        var mob = session.Mobs.IsDefaultOrEmpty ? null : session.Mobs
            .Where(row => row.Count > 0 && !string.IsNullOrWhiteSpace(row.Name))
            .OrderByDescending(row => row.Count)
            .ThenBy(row => row.Name, StringComparer.Ordinal)
            .Select(row => row.Name.Trim())
            .FirstOrDefault();
        return (location, mob) switch
        {
            (not null, not null) => location,
            (not null, null) => location,
            (null, not null) => mob,
            _ => null,
        };
    }

    public static double? PerHour(long? amount, TimeSpan elapsed) =>
        amount is >= 0 && elapsed > TimeSpan.Zero ? amount.Value / elapsed.TotalHours : null;

    /// <summary>Unlike an income, the net amount of a session can be negative.</summary>
    public static double? NetPerHour(long? amount, TimeSpan elapsed) =>
        amount is { } known && elapsed > TimeSpan.Zero ? known / elapsed.TotalHours : null;

    public static long? NetRankPoints(LootTrackerSession session) =>
        session.RankPointsGained is >= 0 and var gained && session.RankPointsLost is >= 0 and var lost
            ? gained - lost : null;

    private static string? ProfileId(string? value) => Guid.TryParse(value, out var id) ? id.ToString("N") : null;

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
