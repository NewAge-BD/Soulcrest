using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Combat;

/// <summary>
/// The fixed values of a worn piece split into its base, its enchant levels and its stars. Each part is rated on top of the ones before it
/// while everything else stays worn, so the three parts add up to the fixed values and a level shows exactly what the step to it brings.
/// </summary>
public static class GearLevels
{
    // Client values the item window does not show either.
    private static readonly HashSet<string> Hidden = ["DecreaseWeaponBlock", "MaxWeaponBlock", "DecreaseShieldBlock", "MaxShieldBlock"];

    public enum Kind { Base, Enchant, Star }
    public sealed record Value(string Name, string Text, CombatScoreShare? Share);
    /// <summary>The step to one level; <paramref name="Number"/> counts stars on their own.</summary>
    public sealed record Step(int Level, int Number, bool Reached, string Text, CombatScoreShare? Share);
    /// <summary><paramref name="Reached"/> of <paramref name="StepCount"/> are done; the base has no steps.</summary>
    public sealed record Part(Kind Kind, int Reached, int StepCount, CombatScoreShare? Share, IReadOnlyList<Value> Values)
    {
        internal Lazy<IReadOnlyList<Step>> LazySteps { private get; init; } = new([]);
        /// <summary>Rated on first use: every step is a calculation of its own, and most lists stay closed.</summary>
        public IReadOnlyList<Step> Steps => LazySteps.Value;
    }

    // What one step gives is fixed per item and the same for every character; only its combat score depends on the worn values.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int ItemId, int Level, string Language), ((string Stat, int Raw)[] Gain, string Text)> Gains = new();
    private static ((string Stat, int Raw)[] Gain, string Text) GainOf(int itemId, int level) => Gains.GetOrAdd((itemId, level, UiText.Language), key =>
    {
        var gain = Between(GearStats.Default.Fixed(key.ItemId, key.Level - 1)!, GearStats.Default.Fixed(key.ItemId, key.Level)!);
        return (gain, string.Join(", ", Shown(gain).Select(row => $"{row.Name} +{row.Text}")));
    });

    /// <summary>Empty when the item or its level is not in the client table. Without scores only the values are filled.</summary>
    public static IReadOnlyList<Part> Of(CharacterEquipmentItem item, CharacterStatScores? scores)
    {
        int level = item.Detail.EnchantLevel;
        if (GearStats.Default.Steps(item.ItemId) is not { } steps || GearStats.Default.Fixed(item) is not { } worn) return [];
        var parts = new List<Part> { Create(Kind.Base, -1, 0, 0, 0) };
        if (steps.Enchant > 0) parts.Add(Create(Kind.Enchant, 0, Math.Min(level, steps.Enchant), 1, steps.Enchant));
        if (steps.Stars > 0) parts.Add(Create(Kind.Star, steps.Enchant, Math.Max(level, steps.Enchant), steps.Enchant + 1, steps.Enchant + steps.Stars));
        return parts;

        IReadOnlyDictionary<string, int> At(int at) => at < 0 ? new Dictionary<string, int>() : at == level ? worn : GearStats.Default.Fixed(item.ItemId, at)!;

        Part Create(Kind kind, int from, int to, int first, int last)
        {
            var values = Between(At(from), At(to));
            var above = Between(At(to), worn);
            return new(kind, to - Math.Max(from, 0), kind == Kind.Base ? 0 : last - first + 1, Rate(values, above, kind == Kind.Base),
                [.. Shown(values).Select(row => new Value(row.Name, (kind == Kind.Base ? "" : "+") + row.Text, Rate(row.Raw, above, kind == Kind.Base)))])
            {
                LazySteps = new(() => kind == Kind.Base ? [] : [.. Enumerable.Range(first, last - first + 1).Select(at =>
                {
                    var (gain, text) = GainOf(item.ItemId, at);
                    return new Step(at, at - first + 1, at <= level, text, Rate(gain, Between(At(at), worn)));
                })])
            };
        }

        // What these values give while nothing of the levels above them is there.
        // The appearance collection and what a weapon scores beyond its displayed attack only follow the base, never the enchantment.
        CombatScoreShare? Rate((string Stat, int Raw)[] values, (string Stat, int Raw)[] above, bool isBase = false)
        {
            if (scores is null) return null;
            (string, decimal)[] top = !isBase ? [] : [.. scores.Sources.OnTop(item.ItemId, level, item.Detail.EquipSlot)
                .Where(extra => values.Any(value => value.Stat == (extra.StatId == CombatScoreFormula.WeaponBonus ? "WeaponMinDamage" : extra.StatId)))];
            return scores.Adding([.. Raw(values), .. top], [.. Raw([.. values, .. above]), .. top]);
        }
    }

    private static IEnumerable<(string, decimal)> Raw(IEnumerable<(string Stat, int Raw)> values) => values.Select(value => (value.Stat, (decimal)value.Raw));

    private static (string Stat, int Raw)[] Between(IReadOnlyDictionary<string, int> from, IReadOnlyDictionary<string, int> to) =>
        [.. to.Select(stat => (stat.Key, stat.Value - from.GetValueOrDefault(stat.Key))).Where(stat => stat.Item2 != 0)];

    /// <summary>The lines of the item window: minimum and maximum attack are one value.</summary>
    private static IEnumerable<(string Name, string Text, (string Stat, int Raw)[] Raw)> Shown((string Stat, int Raw)[] values)
    {
        var minimum = values.FirstOrDefault(value => value.Stat == "WeaponMinDamage");
        foreach (var value in values.Where(value => !Hidden.Contains(value.Stat) && value.Stat != "WeaponMinDamage").OrderBy(value => Order(value.Stat)))
        {
            var attack = value.Stat == "WeaponDamage" && minimum.Raw != 0;
            yield return (Name(value.Stat), attack && minimum.Raw != value.Raw ? $"{minimum.Raw}–{value.Raw}" : Text(value.Stat, value.Raw), attack ? [minimum, value] : [value]);
        }
    }

    private static int Order(string stat) => stat switch
    {
        "WeaponDamage" or "WeaponFixingDamage" or "ArmorDefense" => 0, "WeaponAccuracy" or "HPMax" or "ArmorEvasion" => 1, "Critical" => 2, "Block" => 3, _ => 4
    };

    private static string Name(string stat) => stat switch
    {
        "WeaponDamage" or "WeaponFixingDamage" => UiText.T("Angriff"),
        "ArmorDefense" => CombatScoreCalculatorPresentation.StatName("Defense"),
        "WeaponAccuracy" => CombatScoreCalculatorPresentation.StatName("Accuracy"),
        "ArmorEvasion" => CombatScoreCalculatorPresentation.StatName("Evasion"),
        _ => CombatScoreCalculatorPresentation.StatName(stat).TrimEnd(' ', '+')
    };

    private static string Text(string stat, int raw) => CombatEffectCatalog.Default.GetStat(stat) is { } known
        ? (raw / known.RawDivisor).ToString("0.##", CombatScoreShareText.Culture) + (known.Unit == CombatStatUnit.Percent ? "%" : "") : raw.ToString();
}
