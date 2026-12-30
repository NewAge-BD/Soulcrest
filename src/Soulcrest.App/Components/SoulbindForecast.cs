using System.Collections.Concurrent;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Components;

/// <summary>
/// What a soulbind would give in place of the one a slot holds now. A roll lands anywhere in the range of the client table, so both ends are
/// calculated. Null shares mean that no contribution is known.
/// </summary>
/// <param name="Amount">The range as text, such as "4.3–5%".</param>
/// <param name="Low">Combat score of the lowest roll on its own, <paramref name="High"/> of the highest.</param>
/// <param name="Loss">Combat score that the soulbind of the slot gives now; null without one.</param>
public sealed record SoulbindForecast(string Amount, CombatScoreShare Low, CombatScoreShare High, CombatScoreShare? Loss)
{
    // Ranges never change, so each item is put together only once.
    private static readonly ConcurrentDictionary<int, Dictionary<string, (string StatId, ushort Id, int Low, int High)>> Named = new();
    private double Now => Loss?.Value ?? 0;
    /// <summary>False when the soulbind of the slot has no known contribution, such as Intelligence. Then there is a score but no difference.</summary>
    public bool Comparable { get; init; } = true;
    /// <summary>1 when even the lowest roll gains, -1 when even the highest one loses, otherwise 0.</summary>
    public int Sign => !Comparable ? 0 : Math.Round(Low.Value - Now) > 0 ? 1 : Math.Round(High.Value - Now) < 0 ? -1 : 0;
    public string Css => Sign > 0 ? "gain" : Sign < 0 ? "loss" : "even";
    public double Middle => (Low.Value + High.Value) / 2 - Now;
    public string Score => CombatScoreShareText.Range(AboutZero(Low), AboutZero(High), false, CombatScoreShareText.IsRough(High));
    public string Difference => !Comparable ? Score : CombatScoreShareText.Range(Low.Value - Now, High.Value - Now, true,
        CombatScoreShareText.IsRough(High) || Loss is { } loss && CombatScoreShareText.IsRough(loss));

    // A negative share smaller than its uncertainty says nothing but "about zero".
    private static double AboutZero(CombatScoreShare share) => share.Value < 0 && share.Deviation >= -share.Value ? 0 : share.Value;

    /// <summary>Lowest and highest roll of a stat on an item; null when the item or the stat is not in the client table.</summary>
    public static (string StatId, ushort Id, int Low, int High)? RangeOf(int itemId, string stat) => Named.GetOrAdd(itemId, static id =>
        (GearStats.Default.Rolls(id) ?? new Dictionary<ushort, int[]>()).Where(row => CharacterStatScores.NameOf(row.Key) is not null)
            .ToDictionary(row => GearPresentation.Stat(row.Key), row => (CharacterStatScores.NameOf(row.Key)!, row.Key, row.Value[0], row.Value[1]), StringComparer.Ordinal))
        .TryGetValue(stat, out var range) ? range : null;

    /// <summary>Null when the range of the item, the level of the skill or a contribution is not known.</summary>
    public static SoulbindForecast? Of(CharacterStatScores scores, CharacterEquipmentItem item, GearPresentation.Roll? current, string target)
    {
        CombatScoreShare? loss = current is null ? null : scores.Roll(current);
        if (target is "" or "-") return null;
        var comparable = current is null || loss is not null;
        if (int.TryParse(target, out int skill))
        {
            // A skill soulbind gives one level.
            return scores.SkillLevel(skill) is { } level && CombatSkillShares.Between(skill, level, level + 1) is { } step ? new("Lv. +1", step, step, loss) { Comparable = comparable } : null;
        }
        if (RangeOf(item.ItemId, target) is not var (name, id, lowest, highest)) return null;
        // The soulbind that goes away no longer raises the new one.
        (string, decimal)[]? replaced = current is { Skill: 0 } && CharacterStatScores.NameOf(current.Stat) is { } old ? [(old, current.Raw)] : null;
        return scores.Adding([(name, lowest)], replaced) is { } low && scores.Adding([(name, highest)], replaced) is { } high
            ? new(GearPresentation.RangeText(id, lowest, highest), low, high, loss) { Comparable = comparable } : null;
    }
}

/// <summary>
/// Keeps forecasts of one view. Rows are calculated once per state of the character. The lists hold hundreds of entries, so only the one the
/// user points at gets numbers, and they stay as they are while it may be open.
/// </summary>
internal sealed class SoulbindForecasts
{
    private readonly Dictionary<(CharacterEquipmentItem, GearPresentation.Roll?, string), SoulbindForecast?> _rows = [];
    // Combat score of one raw unit of a stat, rough but enough to sort by; one calculation per stat instead of one per piece and stat.
    private readonly Dictionary<string, double> _units = new(StringComparer.Ordinal);
    private readonly HashSet<int> _ordered = [];
    private CharacterStatScores? _scores;
    // An open list covers the rows below it, and the browser still reports the pointer over those. The list in use is therefore kept apart
    // from the one the pointer is over; otherwise it would lose its numbers as soon as the pointer moves into it.
    private Numbered? _used, _pointed;

    private sealed record Numbered(string List, CharacterStatScores? Scores)
    {
        public Dictionary<(CharacterEquipmentItem, GearPresentation.Roll?, string), SoulbindForecast?> Choices { get; } = [];
    }

    /// <summary>For the test that rules out needless work.</summary>
    internal int Calculations { get; private set; }

    /// <summary>The pointer is over a list, so its numbers are ready before it opens.</summary>
    public void Point(string list, CharacterStatScores? scores)
    {
        if (_used?.List == list) _used = _pointed = With(list, scores);
        else _pointed = With(list, scores);
    }

    /// <summary>A list has the focus and may be open. It keeps its numbers until another list gets the focus.</summary>
    public void Use(string list, CharacterStatScores? scores) => _used = With(list, scores);

    private Numbered With(string list, CharacterStatScores? scores) =>
        Find(list) is { } known && ReferenceEquals(known.Scores, scores) ? known : new(list, scores);

    private Numbered? Find(string list) => _used?.List == list ? _used : _pointed?.List == list ? _pointed : null;

    public SoulbindForecast? Row(CharacterStatScores? scores, CharacterEquipmentItem? item, GearPresentation.Roll? current, string target)
    {
        if (!ReferenceEquals(_scores, scores)) { _rows.Clear(); _scores = scores; }
        return Cached(_rows, scores, item, current, target);
    }

    /// <summary>
    /// The stats of a list, most combat score first. The order of an item never changes afterwards: a browser keeps the chosen entry by its
    /// place, so an open list must not be sorted again.
    /// </summary>
    public IEnumerable<string> Order(CharacterStatScores? scores, CharacterEquipmentItem? item, IEnumerable<string> stats)
    {
        if (item is null || !Ordered(scores, item)) return stats;
        return stats.OrderByDescending(stat =>
        {
            if (SoulbindForecast.RangeOf(item.ItemId, stat) is not var (name, _, low, high)) return double.NegativeInfinity;
            var middle = (low + high) / 2;
            if (!_units.TryGetValue(stat, out var unit))
            {
                if (scores is null) return double.NegativeInfinity;
                Calculations++;
                _units[stat] = unit = scores.Adding([(name, middle)]) is { } share ? share.Value / middle : double.NegativeInfinity;
            }
            return unit * middle;
        });
    }

    /// <summary>Part of the key of a list, which has to be built anew when its order becomes known.</summary>
    public bool Ordered(CharacterStatScores? scores, CharacterEquipmentItem? item) => item is not null && (scores is null ? _ordered.Contains(item.ItemId) : _ordered.Add(item.ItemId) || true);

    /// <summary>The numbers of an entry in a list that is pointed at or in use; none for the soulbind the slot holds, see <see cref="Held"/>.</summary>
    public SoulbindForecast? Choice(string list, CharacterEquipmentItem? item, GearPresentation.Roll? current, string target) =>
        Find(list) is not { } numbered || current?.Target == target ? null : Cached(numbered.Choices, numbered.Scores, item, current, target);

    /// <summary>Value and combat score of the entry that the slot holds now; null for other entries and lists without numbers.</summary>
    public string? Held(string list, GearPresentation.Roll? current, string target) =>
        current?.Target == target && Find(list)?.Scores is { } scores ? $"{current.Value} · {CombatScoreShareText.Text(scores.Roll(current))}" : null;

    private SoulbindForecast? Cached(Dictionary<(CharacterEquipmentItem, GearPresentation.Roll?, string), SoulbindForecast?> cache,
        CharacterStatScores? scores, CharacterEquipmentItem? item, GearPresentation.Roll? current, string target)
    {
        if (scores is null || item is null) return null;
        if (cache.TryGetValue((item, current, target), out var known)) return known;
        Calculations++;
        return cache[(item, current, target)] = SoulbindForecast.Of(scores, item, current, target);
    }
}
