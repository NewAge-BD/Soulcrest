namespace Soulcrest.App.Overlay;

public enum AbyssKillFeedKind { Kill = 0, Death = 1, Assist = 2 }

/// <summary>A qualified own PvP result. Opponent names are transient display data and must never be journaled.</summary>
public sealed record AbyssKillFeedEntry(DateTimeOffset At, AbyssKillFeedKind Kind, string? OpponentName = null,
    long? RankPointDelta = null)
{
    public bool IsEstimated { get; init; }
    public long Generation { get; init; }
    public long Sequence { get; init; }
    /// <summary>Explicit earned AP for this result; null means not attributed, not zero.</summary>
    public long? AbyssPointGain { get; init; }
    public string? OpponentClassId { get; init; }
    /// <summary>Explicit opponent game rank grade (1..19), never the own points tier.</summary>
    public int? OpponentAbyssRankGrade { get; init; }
}

/// <summary>Own absolute rank points. A points tier is not the game's population-based class rank.</summary>
public sealed record AbyssRankOverlaySnapshot(long? RankPoints, bool CharacterBound = false, bool Confirmed = false)
{
    public static AbyssRankOverlaySnapshot Empty { get; } = new(RankPoints: null);
    /// <summary>Current own binding is confirmed inside the Abyss; cached rank data alone never shows the HUD.</summary>
    public bool WorldContextVisible { get; init; }
    public string? ProfileId { get; init; }
    public long? BindingGeneration { get; init; }
    /// <summary>The accepted source sequence of this rank fact; unrelated AP/UI updates do not advance it.</summary>
    public long RankObservationSequence { get; init; }
    public DateTimeOffset? RankPointsObservedAt { get; init; }
    public bool RankTrackingActive { get; init; }
    /// <summary>The Open World session with own gains is recorded but not shown yet: no HUD, only the rank sound follows it.</summary>
    public bool RankSoundBeforeSession { get; init; }
    /// <summary>RAM-only epoch changes across invalidation, including boundaries hidden by UI event coalescing.</summary>
    public long RankContinuityRevision { get; init; }
    public string? SessionId { get; init; }
    public bool SessionActive { get; init; }
    /// <summary>Observed gains minus losses in the matching current Abyss session; null is unknown.</summary>
    public long? SessionNetRankPoints { get; init; }
    public double? SessionRankPointsPerHour { get; init; }
    /// <summary>Cumulative farm total of the bound character against the weekly rising limit, independent of the area.</summary>
    public AbyssPointLimitSnapshot? PointLimit { get; init; }
    public IReadOnlyList<AbyssKillFeedEntry> KillFeed { get; init; } = [];
    public bool KillFeedEnabled { get; init; } = true;
    public bool ShowKills { get; init; } = true;
    public bool ShowDeaths { get; init; }
    public bool ShowAssists { get; init; } = true;
}

/// <param name="Farmed">Null is unknown; a saved total is not <paramref name="Confirmed"/>.</param>
/// <param name="SessionShare">The part of the total farmed in the running session; null is unknown.</param>
public sealed record AbyssPointLimitSnapshot(string ProfileId, long? Farmed, bool Confirmed, DateTimeOffset? ObservedAt, long Limit,
    long? SessionShare = null);

public interface IAbyssRankOverlaySource
{
    AbyssRankOverlaySnapshot Snapshot { get; }
    event Action? Changed;
}
