using Soulcrest.Core.Combat;
using Soulcrest.Core.Pantheon;

namespace Soulcrest.App.Combat;

/// <summary>
/// Combat score of Pantheon decorations and their God Stats on one character. Most decorations give the same points as others, so
/// every combination is calculated once.
/// </summary>
/// <param name="placed">The decorations count already: their share is what would be missing without them. Otherwise it is what they would add.</param>
public sealed class PantheonScores(CharacterStatScores scores, bool placed)
{
    private readonly Dictionary<string, CombatScoreShare?> _kept = new(StringComparer.Ordinal);

    public bool Placed => placed;

    public CombatScoreShare? Of(IReadOnlyCollection<PantheonGodEffect> effects)
    {
        var key = string.Join('|', effects.Select(effect => $"{effect.StatId}{effect.Amount}"));
        if (_kept.TryGetValue(key, out var share)) return share;
        var points = effects.Select(effect => (effect.StatId, (decimal)effect.Amount));
        return _kept[key] = placed ? scores.Removing(points) : scores.Adding(points);
    }

    public CombatScoreShare? Of(string stat, int points) => Of([new(stat, points)]);

    /// <summary>One transmitted value behind a God Stat, in raw units.</summary>
    /// <param name="gain">It would come on top, although the other points count already.</param>
    public CombatScoreShare? OfValue(string statId, decimal raw, bool gain = false) => placed && !gain ? scores.Removing([(statId, raw)]) : scores.Adding([(statId, raw)]);

    /// <summary>The difference between two placements in points, without what stays the same.</summary>
    public static (string StatId, decimal Points)[] Net(IReadOnlyDictionary<string, int> totals, IReadOnlyList<PantheonGodEffect> worn) =>
        [.. totals.Select(total => (total.Key, Points: (decimal)total.Value)).Concat(worn.Select(effect => (effect.StatId, Points: -(decimal)effect.Amount)))
            .GroupBy(effect => effect.Item1, effect => effect.Points).Select(group => (group.Key, group.Sum())).Where(effect => effect.Item2 != 0)];
}

/// <summary>One of the seventeen places with what lies on it.</summary>
/// <param name="Known">False while the placement was not read; an empty known place has no item.</param>
/// <param name="Changed">The planned decoration is not placed in the game yet.</param>
public sealed record PantheonPlace(PantheonDecorSlot Slot, bool Known, PantheonDecor? Item, bool Changed = false)
{
    public static IReadOnlyList<PantheonPlace> Worn(Services.PantheonSnapshot snapshot) => [.. PantheonCatalog.Default.Slots.Select(slot =>
        snapshot.Slots.SingleOrDefault(row => row.SlotId == slot.Id && row.Category == slot.Category) is { IsKnown: true } place
            ? new PantheonPlace(slot, true, place.DecorId is > 0 and var id ? PantheonCatalog.Default.Find(id) : null) : new(slot, false, null))];

    /// <summary>A placed decoration keeps its place; the other ones fill the free places of their kind.</summary>
    public static IReadOnlyList<PantheonPlace> Planned(IReadOnlyList<PantheonDecor> items, Services.PantheonSnapshot snapshot)
    {
        var worn = Worn(snapshot).Where(place => place.Item is not null).ToDictionary(place => place.Slot.Id, place => place.Item!.Id);
        var kept = worn.Where(place => items.Any(item => item.Id == place.Value)).ToDictionary();
        var added = items.Where(item => !kept.ContainsValue(item.Id)).ToList();
        return [.. PantheonCatalog.Default.Slots.Select(slot =>
        {
            if (kept.TryGetValue(slot.Id, out var id)) return new PantheonPlace(slot, true, items.First(item => item.Id == id));
            var next = added.Find(item => item.Category == slot.Category);
            if (next is not null) added.Remove(next);
            return new(slot, true, next, next is not null && worn.Count > 0);
        })];
    }
}
