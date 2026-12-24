using System.Globalization;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.Core.Combat;

/// <summary>
/// One measured raw-linear combat-score weight. <see cref="Coefficient"/> is the midpoint of the interval that
/// every own controlled contrast allows; <see cref="Lower"/>/<see cref="Upper"/> keep the interval itself.
/// Points stats are weighted per point, Percent stats per 1 %.
/// </summary>
public sealed record CombatScoreWeight(string StatId, CombatStatUnit Unit, decimal Coefficient, decimal Lower, decimal Upper);

/// <summary>
/// Conditional intervals for a raw-linear working model (research 2026-11-09; scope audit 2026-11-12).
/// Flat and percentage components have separate weights under a fixed remainder and common rounding hypothesis.
/// Feasibility does not identify the native formula; source-specific factors and missing contributions remain open.
/// Only stats with an own controlled contrast are listed; every other stat stays unknown. Coefficients are interval
/// midpoints, not exact native constants. See docs/COMBAT_SCORE_API_RESEARCH_2026-11-12.md.
/// </summary>
public static class CombatScoreWeights
{
    public const string Version = "own-measured-raw-linear-2026-11-09";

    public static IReadOnlyList<CombatScoreWeight> Stats { get; } = Array.AsReadOnly(new CombatScoreWeight[]
    {
        new("AdditionalHitResistRate", CombatStatUnit.Percent, 30m, 29.2857m, 30.7143m),
        new("AmplifyBackAttack", CombatStatUnit.Percent, 101.25m, 100.625m, 101.875m),
        new("Critical", CombatStatUnit.Points, 7m, 6.8m, 7.2m),
        new("Defense", CombatStatUnit.Points, 0.26667m, 0.23333m, 0.3m),
        new("HPMax", CombatStatUnit.Points, 0.195m, 0.19m, 0.2m),
        new("HpPotionRegen", CombatStatUnit.Points, 0.605m, 0.575m, 0.635m),
        new("MaxHPRatio", CombatStatUnit.Percent, 31.1111m, 28.3333m, 33.8889m),
        new("MaxMPRatio", CombatStatUnit.Percent, 9m, 8.5m, 9.5m),
        new("MPMax", CombatStatUnit.Points, 0.26m, 0.24m, 0.28m),
    });

    public static CombatScoreWeight? Get(string statId) => Stats.FirstOrDefault(weight => weight.StatId == statId);

    // CP for the step L-1 -> L, measured on own skill ladders (Divine Aura 11-20, Earth's Retribution 3-12 incl. the
    // Original x Daevanion matrix, Heal Block 4-10). Equal CP was observed for two total-11 source configurations,
    // with different original investments and board points. This does not isolate source parity; gear/arcana parity
    // remains untested. Applying the same curve to their totals is a model assumption, not a native source rule.
    private static readonly IReadOnlyDictionary<int, int> ActiveSteps = new Dictionary<int, int>
    {
        [3] = 100, [4] = 100, [5] = 100, [6] = 100, [7] = 100, [8] = 100, [9] = 100, [10] = 100, [11] = 100,
        [12] = 500, [13] = 100, [14] = 100, [15] = 100, [16] = 900, [17] = 200, [18] = 200, [19] = 200, [20] = 1000
    };
    private static readonly IReadOnlyDictionary<int, int> PassiveSteps = new Dictionary<int, int>
    {
        [5] = 100, [6] = 100, [7] = 100, [8] = 100, [9] = 100, [10] = 100
    };

    // User table 2026-12-22 for single steps beyond the own ladders. It leaves gaps, so it never extends SkillScore.
    private static readonly IReadOnlyDictionary<(DaevanionSkillKind Kind, int Level), int> SingleSteps =
        new Dictionary<(DaevanionSkillKind, int), int>
        {
            [(DaevanionSkillKind.Active, 21)] = 200, [(DaevanionSkillKind.Passive, 11)] = 100,
            [(DaevanionSkillKind.Passive, 15)] = 200, [(DaevanionSkillKind.Passive, 16)] = 200,
            [(DaevanionSkillKind.Passive, 20)] = 200, [(DaevanionSkillKind.Passive, 21)] = 300
        };

    /// <summary>Combat score of the single step to <paramref name="level"/>; null when nobody confirmed that step.</summary>
    public static int? SkillStep(DaevanionSkillKind kind, int level) =>
        (kind == DaevanionSkillKind.Active ? ActiveSteps : PassiveSteps).TryGetValue(level, out var measured) ? measured
            : SingleSteps.TryGetValue((kind, level), out var single) ? single : null;

    /// <summary>Sum of all steps above <paramref name="from"/> up to <paramref name="to"/>; null when one of them is unknown.</summary>
    public static int? SkillSteps(DaevanionSkillKind kind, int from, int to)
    {
        int total = 0;
        for (int level = from + 1; level <= to; level++)
        {
            if (SkillStep(kind, level) is not { } step) return null;
            total += step;
        }
        return total;
    }

    // Community table for the steps nobody measured here (2026-12-22). It equals every known passive step; of the active
    // ones it misses level 12 (100 instead of the measured 500). So it stays an estimate: never part of SkillStep, SkillScore or the optimizer.
    private static int? EstimatedStep(DaevanionSkillKind kind, int level) => (kind, level) switch
    {
        (DaevanionSkillKind.Active, 2) or (DaevanionSkillKind.Passive, >= 2 and <= 14) => 100,
        (DaevanionSkillKind.Active, 24) => 1000,
        (DaevanionSkillKind.Active, >= 21 and <= 26) or (DaevanionSkillKind.Passive, >= 15 and <= 20) => 200,
        (DaevanionSkillKind.Passive, >= 21 and <= 26) => 300,
        _ => null
    };

    /// <summary>Like <see cref="SkillStep"/>, with the community value where no own one exists.</summary>
    public static (int Score, bool Estimated)? SkillStepOrEstimate(DaevanionSkillKind kind, int level) =>
        SkillStep(kind, level) is { } known ? (known, false) : EstimatedStep(kind, level) is { } estimate ? (estimate, true) : null;

    /// <summary>Sum above <paramref name="from"/> up to <paramref name="to"/>, estimated as soon as one step is.</summary>
    public static (int Score, bool Estimated)? SkillStepsOrEstimate(DaevanionSkillKind kind, int from, int to)
    {
        int total = 0;
        bool estimated = false;
        for (int level = from + 1; level <= to; level++)
        {
            if (SkillStepOrEstimate(kind, level) is not { } step) return null;
            total += step.Score;
            estimated |= step.Estimated;
        }
        return (total, estimated);
    }

    /// <summary>
    /// Everything a skill adds above level 1, whose own worth is unknown. Always has a value: beyond the last known step it
    /// is the sum up to there and not <c>Complete</c>. Only for display, never for the optimizer.
    /// </summary>
    public static (int Score, bool Estimated, bool Complete) SkillTotal(DaevanionSkillKind kind, int level)
    {
        int total = 0;
        bool estimated = false;
        for (int step = 2; step <= level; step++)
        {
            if (SkillStepOrEstimate(kind, step) is not { } known) return (total, estimated, false);
            total += known.Score;
            estimated |= known.Estimated;
        }
        return (total, estimated, true);
    }

    // Single purchases of one Cleric in the Season 2 client (2026-12-23), without the clear outliers. The game multiplies
    // the node by the character's percentages and rounds, so equal nodes differ. Only for display, never for the optimizer.
    private static readonly IReadOnlyDictionary<(string Stat, string Amount), (long Min, long Max)> MeasuredNodes =
        new Dictionary<(string, string), (long, long)>
        {
            [("Critical", "5")] = (35, 42), [("CriticalResist", "5")] = (5, 5), [("Defense", "30")] = (12, 27),
            [("FixingDamage", "3")] = (68, 109), [("HPMax", "100")] = (20, 21), [("MPMax", "50")] = (13, 14),
            [("CombatSpeed", "1.5")] = (640, 640), [("CoolTimeDecrease", "1.5")] = (450, 538),
            [("AmplifyAllDamage", "1.5")] = (425, 430), [("DecreaseDamage", "1.5")] = (282, 288),
            [("AmplifyCriticalDamage", "1.5")] = (198, 198), [("AdditionalHitRate", "1.5")] = (177, 177)
        };

    /// <summary>
    /// Range one stat node adds: own purchases of the same node first, then the own measured weight intervals. Null when one
    /// of its stats has neither.
    /// </summary>
    public static (long Min, long Max)? NodeEstimate(DaevanionNode node)
    {
        decimal low = 0, high = 0;
        if (node.Effects.Count == 0) return null;
        if (node.Effects is [{ StatId: { } only } single] && MeasuredNodes.TryGetValue((only, single.Amount), out var measured)) return measured;
        foreach (var effect in node.Effects)
        {
            if (effect.StatId is not { } id || !decimal.TryParse(effect.Amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || Get(id) is not { } weight
                || weight.Unit == CombatStatUnit.Percent != effect.DisplayAmount.En.EndsWith('%')) return null;
            low += amount * weight.Lower;
            high += amount * weight.Upper;
        }
        return ((long)Math.Round(low, MidpointRounding.AwayFromZero), (long)Math.Round(high, MidpointRounding.AwayFromZero));
    }

    /// <summary>Lowest level whose relative skill score is defined (0 at this level).</summary>
    public static int ReferenceLevel(DaevanionSkillKind kind) => kind switch
    {
        DaevanionSkillKind.Active => 2,
        DaevanionSkillKind.Passive => 4,
        _ => throw new ArgumentException("Unknown skill kind.")
    };

    /// <summary>
    /// Relative skill score: the sum of the measured steps from the reference level up to <paramref name="level"/>.
    /// The absolute score at the reference level is unknown, so only differences are exact. Levels outside the
    /// measured range return null.
    /// </summary>
    public static int? SkillScore(DaevanionSkillKind kind, int level)
    {
        var steps = kind switch
        {
            DaevanionSkillKind.Active => ActiveSteps,
            DaevanionSkillKind.Passive => PassiveSteps,
            _ => throw new ArgumentException("Unknown skill kind.")
        };
        var reference = ReferenceLevel(kind);
        if (level < reference) return null;
        var total = 0;
        for (var step = reference + 1; step <= level; step++)
        {
            if (!steps.TryGetValue(step, out var value)) return null;
            total += value;
        }
        return total;
    }
}
