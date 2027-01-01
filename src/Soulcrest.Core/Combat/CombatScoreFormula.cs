using System.Collections.Frozen;
using System.Text.Json;

namespace Soulcrest.Core.Combat;

/// <summary>An estimated share of the combat score with one standard deviation of the fitted weights.</summary>
public readonly record struct CombatScoreShare(double Value, double Deviation);

/// <summary>
/// The fitted combat score formula: attack and defence multiply their percentages, all other values count on their own. The weights are
/// fitted to own measurements, not read from the game, so every result is an estimate. Values are raw (percent = 1/100 %) by stat name.
/// </summary>
public sealed class CombatScoreFormula
{
    private static readonly Lazy<CombatScoreFormula> Embedded = new(Load);
    // Final values that are raised by an own percentage: flat stats and the ratio.
    private static readonly FrozenDictionary<string, (string[] Flat, string Ratio)> Finals = new Dictionary<string, (string[], string)>
    {
        ["Accuracy"] = (["Accuracy", "WeaponAccuracy"], "AccuracyRatio"), ["Evasion"] = (["Evasion", "ArmorEvasion"], "EvasionRatio"),
        ["Critical"] = (["Critical"], "CriticalRatio"), ["CriticalResist"] = (["CriticalResist"], "CriticalResistRatio"),
        ["Block"] = (["Block"], "BlockRatio"), ["HPMax"] = (["HPMax"], "MaxHPRatio"), ["MPMax"] = (["MPMax"], "MaxMPRatio")
    }.ToFrozenDictionary(StringComparer.Ordinal);
    private static readonly FrozenSet<string> Percentages = new[] { "PerfectResist", "HardHitResist", "AdditionalHitResistRate", "IgnoreIronWall",
        "IgnoreRestoration", "Restoration", "MoveSpeed", "AmplifyHpHealGet", "HpHealRate", "HpPotionRate", "BattleSPRegen" }.ToFrozenSet(StringComparer.Ordinal);

    // One weight for the percentages against all four families; the points against a family count nothing.
    private const string Genus = "Genus";
    private static readonly string[] Families = ["Intellect", "Feral", "Nature", "Trans"];

    // Measured with single titles, rolls and gear: one point of attack of gear counts whole, one of titles, boards and stones a little less and one of
    // PvE attack clearly less, each also in front of every percentage.
    private const decimal FlatAttackShare = 0.96m, PvEAttackShare = 0.725m;

    /// <summary>What the worn weapon scores beyond its displayed attack, see <see cref="WeaponScoreBonus"/>. The game does not transmit it.</summary>
    public const string WeaponBonus = "WeaponBonus";

    private readonly FrozenDictionary<ushort, string> _names;
    private readonly string[] _terms;
    private readonly double[] _weights;
    private readonly double[][] _covariance;

    public static CombatScoreFormula Default => Embedded.Value;

    private CombatScoreFormula(Document document)
    {
        if (document.Schema != 1 || document.Terms.Length != document.Weights.Length || document.Covariance.Length != document.Terms.Length
            || document.Covariance.Where((row, index) => row.Length != index + 1).Any()) throw new InvalidDataException("Invalid combat score model.");
        _names = document.Stats.ToFrozenDictionary(stat => stat.Value, stat => stat.Key);
        (_terms, _weights, _covariance) = (document.Terms, document.Weights, document.Covariance);
    }

    /// <summary>The name of a stat the formula rates, including those it rates zero; null when the contribution of this stat is not known.</summary>
    public string? NameOf(ushort nativeId) => _names.GetValueOrDefault(nativeId);

    /// <summary>Whether the formula rates a stat of this name, if only with zero.</summary>
    public bool Uses(string statId) => statId == WeaponBonus || _names.Values.Contains(statId);

    /// <summary>Score of all values together, without the skill table.</summary>
    public double Score(IReadOnlyDictionary<string, decimal> stats) => _terms.Select((term, index) => _weights[index] * Term(term, stats)).Sum();

    /// <summary>What <paramref name="after"/> scores more than <paramref name="before"/>.</summary>
    public CombatScoreShare Difference(IReadOnlyDictionary<string, decimal> before, IReadOnlyDictionary<string, decimal> after)
    {
        var changed = _terms.Select((term, index) => (index, Change: Term(term, after) - Term(term, before))).Where(row => row.Change != 0).ToArray();
        double variance = 0;
        foreach (var (i, a) in changed)
            foreach (var (j, b) in changed) variance += a * b * _covariance[Math.Max(i, j)][Math.Min(i, j)];
        return new(changed.Sum(row => _weights[row.index] * row.Change), Math.Sqrt(Math.Max(variance, 0)));
    }

    private static double Term(string term, IReadOnlyDictionary<string, decimal> stats)
    {
        decimal Get(string name) => name.StartsWith(Genus, StringComparison.Ordinal)
            ? Families.Sum(family => stats.GetValueOrDefault(family + name[Genus.Length..])) : stats.GetValueOrDefault(name);
        static decimal Raise(decimal value, decimal ratio) => decimal.Floor(value * (10000 + ratio) / 10000);
        decimal Attack() => (Get("WeaponFixingDamage") + (Get("WeaponDamage") + Get("WeaponMinDamage")) / 2 + FlatAttackShare * Get("FixingDamage")
                + (stats.TryGetValue(WeaponBonus, out var bonus) ? bonus : Get("WeaponMinDamage") * WeaponScoreBonus.Unknown)) * (10000 + Get("DamageRatio")) / 10000
            + PvEAttackShare * Get("PvEAddDamage");
        decimal Defence() => Raise(Get("Defense") + Get("ArmorDefense"), Get("DefenseRatio"));
        if (term.IndexOf('*') is > 0 and var split)
            return (double)((term.StartsWith("Attack", StringComparison.Ordinal) ? Attack() : Defence()) * Get(term[(split + 1)..]) / 100);
        if (Finals.TryGetValue(term, out var final)) return (double)Raise(final.Flat.Sum(Get), Get(final.Ratio));
        return (double)(term switch
        {
            "const" => 1,
            "Attack" => Attack(),
            "Defence" => Defence(),
            "CoolTimeDecrease" => (Get("CoolTimeDecrease") - Get("CoolTimeIncrease")) / 100,
            "MPUseDecrease" => (Get("MPUseDecrease") - Get("MPUseIncrease")) / 100,
            "SPMax" => Get("SPMax") / 100,
            "FPMax" => Get("FPMax") / 10000,
            _ => Percentages.Contains(term) ? Get(term) / 100 : Get(term)
        });
    }

    private static CombatScoreFormula Load()
    {
        using var stream = typeof(CombatScoreFormula).Assembly.GetManifestResourceStream("Soulcrest.CombatScoreModel.json")
            ?? throw new InvalidDataException("Missing embedded combat score model.");
        return new(JsonSerializer.Deserialize<Document>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidDataException("Invalid combat score model."));
    }

    private sealed record Document(int Schema, Dictionary<string, ushort> Stats, string[] Terms, double[] Weights, double[][] Covariance);
}
