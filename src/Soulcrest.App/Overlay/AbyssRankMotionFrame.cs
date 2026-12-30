using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>Where a rank change currently stands. It never changes confirmed tracking values.</summary>
public sealed record AbyssRankMotionFrame(int MotionFromStageIndex, int MotionToStageIndex, long TotalPoints);

/// <summary>Stateless timing of a rank change along the catalog's actual points-stage order; the rank sound follows it.</summary>
public static class AbyssRankMotionTimeline
{
    // User feedback 2026-10-27: give the evolution itself more time and a softer landing.
    public const double MorphStartMs = 560;
    public const double FirstMorphDurationMs = 1400;
    public const double FollowingMorphDurationMs = 280;
    public const double ReturnDurationMs = 460;

    public static double GetDurationMs(long fromPoints, long toPoints, bool reduced = false) =>
        Steps(fromPoints, toPoints) == 0 ? 0 : GetCommitMs(fromPoints, toPoints, reduced) + (reduced ? 120 : 220);

    public static double GetMorphStartMs(long fromPoints, long toPoints, bool reduced = false) =>
        reduced ? 0 : toPoints < fromPoints ? 600 : MorphStartMs;

    public static double GetMorphCommitMs(long fromPoints, long toPoints, int completedSteps, bool reduced = false)
    {
        var steps = Steps(fromPoints, toPoints);
        if (steps == 0) return 0;
        completedSteps = Math.Clamp(completedSteps, 1, steps);
        return reduced ? (steps == 1 ? 600 : MorphStepDuration(fromPoints, toPoints) * completedSteps)
            : GetMorphStartMs(fromPoints, toPoints) + MorphStepDuration(fromPoints, toPoints) * completedSteps;
    }

    public static double GetReturnStartMs(long fromPoints, long toPoints, bool reduced = false) =>
        GetMorphCommitMs(fromPoints, toPoints, Math.Max(1, Steps(fromPoints, toPoints)), reduced);

    public static double GetCommitMs(long fromPoints, long toPoints, bool reduced = false) =>
        Steps(fromPoints, toPoints) == 0 ? 0 : reduced ? GetReturnStartMs(fromPoints, toPoints, true) : GetReturnStartMs(fromPoints, toPoints) + ReturnDurationMs;

    /// <summary>The neighbouring stages in progress at this time; equal before the start and after the end.</summary>
    internal static (int From, int To) StagesAt(long fromPoints, long toPoints, double elapsedMs, bool reduced = false)
    {
        var from = StageIndex(fromPoints);
        var to = StageIndex(toPoints);
        var steps = Math.Abs(to - from);
        if (steps == 0 || elapsedMs >= GetDurationMs(fromPoints, toPoints, reduced)) return (to, to);
        if (elapsedMs <= 0) return (from, from);
        var step = 0;
        while (step < steps - 1 && elapsedMs >= GetMorphCommitMs(fromPoints, toPoints, step + 1, reduced)) step++;
        var direction = Math.Sign(to - from);
        return (from + step * direction, from + (step + 1) * direction);
    }

    /// <summary>How far the outbound trip has come (0 to 1). A trip that turns back needs time in proportion.</summary>
    internal static double DepartureProgress(long fromPoints, long toPoints, double elapsedMs)
    {
        var leavesAt = toPoints > fromPoints ? 140 : 120;
        var progress = Math.Clamp((elapsedMs - leavesAt) / (GetMorphStartMs(fromPoints, toPoints) - leavesAt), 0, 1);
        return progress * progress * progress * (progress * (progress * 6 - 15) + 10);
    }

    internal static int StageIndex(long points)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(points);
        var stages = AbyssRankCatalog.Default.Stages;
        for (var index = stages.Count - 1; index >= 0; index--) if (points >= stages[index].Threshold) return index;
        return 0;
    }

    private static int Steps(long fromPoints, long toPoints) => Math.Abs(StageIndex(toPoints) - StageIndex(fromPoints));
    private static double MorphStepDuration(long fromPoints, long toPoints) => Steps(fromPoints, toPoints) switch
    {
        0 => 0,
        1 => toPoints < fromPoints ? 1500 : FirstMorphDurationMs,
        2 => 650,
        3 => 500,
        _ => FollowingMorphDurationMs
    };
}
