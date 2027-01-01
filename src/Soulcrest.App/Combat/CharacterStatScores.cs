using Soulcrest.App.Services;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Combat;

/// <summary>
/// Combat score each value gives now: the score with it minus the score without it. Attack and defence multiply their percentages, so the
/// shares overlap and do not add up. Values of passive skills and of Arcana set effects never count. The unassigned part of a percentage is a temporary effect and does
/// not count either, but only once every source that can give the value is known.
/// </summary>
public sealed class CharacterStatScores
{
    private static readonly CombatScoreFormula Formula = CombatScoreFormula.Default;
    private static readonly Dictionary<string, string> CurveIds = new(StringComparer.Ordinal)
    {
        ["Might"] = "STR", ["Dexterity"] = "DEX", ["Intelligence"] = "INT", ["Constitution"] = "CON", ["Precision"] = "AGI", ["Willpower"] = "WIS"
    };
    private const int MaximumCurveLevel = 1000;
    private static readonly HashSet<string> Curves = CombatEffectCatalog.Default.PrimaryStatCurves.Select(curve => curve.PrimaryStatId).ToHashSet(StringComparer.Ordinal);
    private readonly Dictionary<string, decimal> _stats;
    // Current main stats and god attributes by curve.
    private readonly Dictionary<string, int> _levels;
    private readonly CharacterStatSources _sources;
    // Percentages whose unassigned part still counts, because a source of them is missing.
    private readonly HashSet<string> _openRests;

    private CharacterStatScores(Dictionary<string, decimal> stats, Dictionary<string, int> levels, CharacterStatSources sources, HashSet<string> openRests) =>
        (_stats, _levels, _sources, _openRests) = (stats, levels, sources, openRests);

    /// <summary>Everything the scores were calculated from.</summary>
    public CharacterStatSources Sources => _sources;

    /// <summary>The raw values that count.</summary>
    public IReadOnlyDictionary<string, decimal> Counted => _stats;

    /// <summary>Null without a complete list of the character's values.</summary>
    public static CharacterStatScores? Create(CharacterCombatSnapshot snapshot, IReadOnlyDictionary<string, CharacterDisplayStatRow> rows, CharacterStatSources sources)
    {
        if (snapshot.NativeStats is not { Value: { Count: > 0 } values, Status: Network.NetworkCombatSourceStatus.Complete or Network.NetworkCombatSourceStatus.Stale }) return null;
        var stats = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var (id, value) in values)
            if (Formula.NameOf(id) is { } name) stats[name] = value;
        var open = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows.Values)
        {
            if (Percentage(row) is not { } name || !stats.ContainsKey(name)) continue;
            if (CharacterStatBreakdown.Create(row, rows, CombatEffectCatalog.Default, sources.For) is not { } parts)
            {
                // No source gives anything although all of them were read: the whole percentage is a temporary effect.
                if (sources.AreSourcesKnown(name) && IsPlainPercentage(row) && stats[name] > 0 && CharacterStatBreakdown.InHundredths(name, CombatEffectCatalog.Default)
                    && !sources.For(name, row.Inputs[0].NativeId).Any()) stats[name] = 0;
                continue;
            }
            if (parts.Increases.Where(IsRest).Sum(part => part.Percent) is not (> 0 and var rest)) continue;
            if (sources.AreSourcesKnown(name)) stats[name] -= 100 * rest;
            else open.Add(name);
        }
        foreach (var name in stats.Keys.ToArray())
            stats[name] -= (sources.Passives(name).Sum(passive => passive.Value) + sources.SetEffect(name)) * (CharacterStatBreakdown.InHundredths(name, CombatEffectCatalog.Default) ? 100 : 1);
        // Always set, so that a comparison with another weapon starts from the same value the score was calculated with.
        stats[CombatScoreFormula.WeaponBonus] = sources.WeaponBonus ?? stats.GetValueOrDefault("WeaponMinDamage") * WeaponScoreBonus.Unknown;
        var levels = rows.Values.Where(row => row.Value is { } value && value >= 0 && value <= MaximumCurveLevel && value == decimal.Truncate(value) && Curves.Contains(CurveIds.GetValueOrDefault(row.Id, row.Id)))
            .ToDictionary(row => CurveIds.GetValueOrDefault(row.Id, row.Id), row => (int)row.Value!.Value, StringComparer.Ordinal);
        return new(stats, levels, sources, open);
    }

    public static CharacterStatScores? Create(CharacterCombatSnapshot snapshot, CharacterStatSources sources) =>
        Create(snapshot, snapshot.DisplayStats.Rows.ToDictionary(row => row.Id, StringComparer.Ordinal), sources);

    /// <summary>What the character's own bonuses give now; zero without any bonus, null when none of them has a known contribution.</summary>
    public CombatScoreShare? Removing(IEnumerable<CombatTitleDisplayEffect> effects) => Amounts(effects) is { } amounts ? Removing(amounts) : null;

    /// <summary>What further bonuses would add, optionally in place of the worn ones.</summary>
    public CombatScoreShare? Adding(IEnumerable<CombatTitleDisplayEffect> effects, IEnumerable<CombatTitleDisplayEffect>? replaced = null) =>
        Amounts(effects) is { } amounts ? Adding(amounts, replaced?.Select(Raw)) : null;

    /// <summary>What changes when other bonuses take the place of the worn ones; null when the amounts of any side are unknown.
    /// Values that were read with other bonuses than the worn ones are first corrected to the worn ones.</summary>
    public CombatScoreShare? Replacing(IEnumerable<CombatTitleDisplayEffect> effects, IEnumerable<CombatTitleDisplayEffect> worn, IEnumerable<CombatTitleDisplayEffect>? included = null)
    {
        if (Amounts(effects) is not { } gained || Amounts(worn) is not { } lost) return null;
        if (included is null) return Adding(Net(gained, lost));
        return Amounts(included) is { } old ? Adding(Net(gained, lost), Net(old, lost)) : null;
        static IEnumerable<(string StatId, decimal Raw)> Net((string StatId, decimal Raw)[] with, (string StatId, decimal Raw)[] without) =>
            with.Concat(without.Select(amount => (amount.StatId, -amount.Raw)));
    }

    /// <summary>Null when bonuses are listed but none of their amounts is known; that is not the same as no bonus.</summary>
    private static (string StatId, decimal Raw)[]? Amounts(IEnumerable<CombatTitleDisplayEffect> effects)
    {
        var listed = effects.ToArray();
        return listed.Length > 0 && listed.All(effect => effect.Value is null || effect.Unit is not ("Percent" or "Points")) ? null : [.. listed.Select(Raw)];
    }

    /// <summary>The same with raw transmitted amounts; main stats and god attributes work through their curves.</summary>
    public CombatScoreShare? Removing(IEnumerable<(string StatId, decimal Raw)> amounts) =>
        Shift((_stats, _levels), amounts, -1) is { } without ? Formula.Difference(without.Stats, _stats) : null;

    public CombatScoreShare? Adding(IEnumerable<(string StatId, decimal Raw)> amounts, IEnumerable<(string StatId, decimal Raw)>? replaced = null)
    {
        var start = replaced is null ? (_stats, _levels) : Shift((_stats, _levels), replaced, -1) ?? (_stats, _levels);
        return Shift(start, amounts, 1) is { } with ? Formula.Difference(start.Item1, with.Stats) : null;
    }

    /// <summary>
    /// The same character with other pieces worn. Skill levels stay as they are, because the plan decides about the skills of new pieces.
    /// </summary>
    public CharacterStatScores Wearing(IEnumerable<(string StatId, decimal Raw)> net) =>
        Shift((_stats, _levels), net, 1) is { } next ? new(next.Stats, next.Levels, _sources, _openRests) : this;

    /// <summary>What the worn bonuses give once the net difference to other ones is applied; always the sum of the worn share and the difference.</summary>
    public CombatScoreShare? Exchanged(IEnumerable<(string StatId, decimal Raw)> worn, IEnumerable<(string StatId, decimal Raw)> net)
    {
        var (without, with) = (Shift((_stats, _levels), worn, -1), Shift((_stats, _levels), net, 1));
        return without is null && with is null ? null : Formula.Difference((without ?? (_stats, _levels)).Stats, (with ?? (_stats, _levels)).Stats);
    }

    /// <summary>Percentages, stamina, its regeneration in combat and flight power are transmitted in hundredths. An unknown amount or unit is zero and adds nothing.</summary>
    public static (string StatId, decimal Raw) Raw(CombatTitleDisplayEffect effect) => (effect.StatId, effect.Value is not { } value ? 0 : effect.Unit switch
    {
        "Percent" => value * 100, "Points" => CharacterStatBreakdown.InHundredths(effect.StatId, CombatEffectCatalog.Default) ? value * 100 : value, _ => 0
    });

    /// <summary>The name under which the formula or a curve knows a transmitted stat; null when neither does.</summary>
    public static string? NameOf(ushort nativeId) => nativeId switch
    {
        1 => "STR", 2 => "DEX", 3 => "INT", 4 => "CON", 5 => "AGI", 6 => "WIS", 7 => "Justice", 8 => "Freedom", 9 => "Illusion", 10 => "Life",
        11 => "Time", 13 => "Destruction", 14 => "Death", 15 => "Wisdom", 16 => "Destiny", 17 => "Space", _ => Formula.NameOf(nativeId)
    };

    /// <summary>The name of the curve behind a main stat or god attribute row; null for every other value.</summary>
    public static string? CurveOf(string rowId) => CurveIds.GetValueOrDefault(rowId, rowId) is var id && Curves.Contains(id) ? id : null;

    private static (Dictionary<string, decimal> Stats, Dictionary<string, int> Levels)? Shift((Dictionary<string, decimal> Stats, Dictionary<string, int> Levels) from,
        IEnumerable<(string StatId, decimal Raw)> amounts, int sign)
    {
        var (stats, levels) = (new Dictionary<string, decimal>(from.Stats, StringComparer.Ordinal), new Dictionary<string, int>(from.Levels, StringComparer.Ordinal));
        amounts = amounts.Where(amount => amount.Raw != 0).ToArray();
        // Nothing to change is a known zero.
        var known = !amounts.Any();
        // The game lists lower mana costs as an own bonus but transmits only the increase.
        amounts = amounts.Select(amount => amount.StatId == "MPUseDecrease" ? ("MPUseIncrease", -amount.Raw) : amount);
        foreach (var group in amounts.GroupBy(amount => CurveIds.GetValueOrDefault(amount.StatId, amount.StatId), amount => amount.Raw, StringComparer.Ordinal))
        {
            var sum = sign * group.Sum();
            if (Curves.Contains(group.Key))
            {
                // Without the current level the position on the curve is unknown.
                if (!levels.TryGetValue(group.Key, out var level)) continue;
                var next = (int)Math.Clamp(level + sum, 0, MaximumCurveLevel);
                foreach (var (point, factor) in new[] { (level, -1), (next, 1) })
                    foreach (var effect in CombatEffectCatalog.Default.GetPrimaryLevel(group.Key, point)?.Effects ?? [])
                    {
                        stats[effect.StatId] = stats.GetValueOrDefault(effect.StatId) + factor * effect.RawValue;
                        known |= Formula.Uses(effect.StatId);
                    }
                levels[group.Key] = next;
            }
            else if (Formula.Uses(group.Key))
            {
                stats[group.Key] = stats.GetValueOrDefault(group.Key) + sum;
                known = true;
            }
        }
        return known ? (stats, levels) : null;
    }

    public static bool Counts(CharacterStatIncreasePart part) =>
        part.Kind is not (CharacterStatSourceKind.PassiveSkill or CharacterStatSourceKind.ArcanaSet) && (part.AttributeId is not null || part.Kind is not null || part.Percent < 0);

    private static bool IsRest(CharacterStatIncreasePart part) => part.AttributeId is null && part.Kind is null && part.Percent > 0;

    /// <summary>The unassigned part of this value counts, because one of its possible sources is not known.</summary>
    public bool CountsRest(CharacterDisplayStatRow row) => Percentage(row) is { } name && _openRests.Contains(name);

    /// <summary>The whole displayed value; null when no contribution of it is known.</summary>
    public CombatScoreShare? Of(CharacterDisplayStatRow row)
    {
        if (row.Value is not { } value) return null;
        var curveId = CurveIds.GetValueOrDefault(row.Id, row.Id);
        if (CombatEffectCatalog.Default.PrimaryStatCurves.Any(curve => curve.PrimaryStatId == curveId))
        {
            if (value != decimal.Truncate(value)) return null;
            if (value == 0) return new(0, 0);
            if (CombatEffectCatalog.Default.GetPrimaryLevel(curveId, (int)value) is not { } level || !level.Effects.Any(effect => Formula.Uses(effect.StatId))) return null;
            var without = Copy();
            foreach (var effect in level.Effects) without[effect.StatId] = without.GetValueOrDefault(effect.StatId) - effect.RawValue;
            return Formula.Difference(without, _stats);
        }
        // A value of zero gives nothing, whatever its weight is.
        if (value == 0 && row.Inputs.Count > 0 && row.Inputs.All(input => input.RawValue is null or 0)) return new(0, 0);
        var names = row.Inputs.Where(input => input.Role == CharacterDisplayInputRole.Flat).Select(input => Formula.NameOf(input.NativeId)).ToArray();
        return names.Length == 0 || names.Any(name => name is null) ? null : Without(names!);
    }

    /// <summary>One flat part such as the minimum attack.</summary>
    public CombatScoreShare Of(CharacterStatFlatPart part) => Without([part.StatId]);

    /// <summary>All flat parts together, without any percentage on them.</summary>
    public CombatScoreShare? OfBase(CharacterDisplayStatRow row)
    {
        if (Percentage(row) is not { } ratio) return null;
        var without = Copy();
        without[ratio] = 0;
        var nothing = new Dictionary<string, decimal>(without, StringComparer.Ordinal);
        foreach (var input in row.Inputs.Where(input => input.Role == CharacterDisplayInputRole.Flat))
            if (Formula.NameOf(input.NativeId) is { } name) Remove(nothing, name);
        return Formula.Difference(nothing, without);
    }

    /// <summary>One percentage part; null when the part does not count or its stat has no known contribution.</summary>
    public CombatScoreShare? Of(CharacterDisplayStatRow row, CharacterStatIncreasePart part)
    {
        if (!Counts(part) && !(IsRest(part) && CountsRest(row))) return null;
        if (part.Raw.Count > 0) return Removing(part.Raw.Concat(part.Raw.Where(amount => amount.StatId == "WeaponMinDamage").Select(amount => (CombatScoreFormula.WeaponBonus, BonusOf(part.Kind, amount.Raw)))));
        if (Percentage(row) is not { } name) return null;
        var without = Copy();
        without[name] = without.GetValueOrDefault(name) - part.Percent * 100;
        return Formula.Difference(without, _stats);
    }

    /// <summary>The unenchanted attack brings the bonus of the weapon: what the collection raised gets its share, the weapon itself the rest. While the
    /// weapon is not known, the bonus is an estimate by minimum attack and is split the same way.</summary>
    private decimal BonusOf(CharacterStatSourceKind? kind, decimal minimum)
    {
        var bonus = _stats.GetValueOrDefault(CombatScoreFormula.WeaponBonus);
        if (_sources.CollectedWeaponBonus is not { } collected) return _stats.GetValueOrDefault("WeaponMinDamage") is not 0 and var all ? bonus * minimum / all : 0;
        return kind switch { CharacterStatSourceKind.Collection => collected, CharacterStatSourceKind.Gear => bonus - collected, _ => 0 };
    }

    private static string? Percentage(CharacterDisplayStatRow row)
    {
        var input = row.Inputs.FirstOrDefault(input => input.Role == CharacterDisplayInputRole.IncreaseBasisPoints)
            ?? (IsPlainPercentage(row) ? row.Inputs[0] : null);
        return input is null ? null : Formula.NameOf(input.NativeId);
    }

    /// <summary>The value is one transmitted percentage without a base.</summary>
    private static bool IsPlainPercentage(CharacterDisplayStatRow row) =>
        row.Unit == CombatStatUnit.Percent && row.Inputs is [{ Role: CharacterDisplayInputRole.Flat }];

    private CombatScoreShare Without(IEnumerable<string> names)
    {
        var without = Copy();
        foreach (var name in names) Remove(without, name);
        return Formula.Difference(without, _stats);
    }
    /// <summary>The minimum attack stands for the weapon itself, so what the weapon scores in addition goes with it.</summary>
    private static void Remove(Dictionary<string, decimal> stats, string name)
    {
        stats[name] = 0;
        if (name == "WeaponMinDamage" && stats.ContainsKey(CombatScoreFormula.WeaponBonus)) stats[CombatScoreFormula.WeaponBonus] = 0;
    }
    private Dictionary<string, decimal> Copy() => new(_stats, StringComparer.Ordinal);
}
