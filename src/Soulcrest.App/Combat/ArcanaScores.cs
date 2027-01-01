using Soulcrest.App.Services;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Combat;

/// <summary>
/// Combat score of the Arcana cards in view: the worn set, another own set or the planned cards. Each card is compared with an empty slot;
/// the worn card of that slot is taken off first. Set effects have no proven contribution and are not included.
/// </summary>
public sealed class ArcanaScores(CharacterStatScores scores, ArcanaDraft draft, bool worn, LiveSkillSolution? live = null)
{
    private const int FirstSlot = 41;
    private readonly IReadOnlyDictionary<ArcanaCard, ArcanaLine[]> _cards = live?.Cards.ToDictionary(card => card.Key, card => card.Value.Lines)
        ?? (worn ? draft.Equipped : draft.Plan.Cards);

    /// <summary>All cards of the target plan, or the best own cards of the plan for Live Gear.</summary>
    public static CombatScoreShare? Total(CharacterStatScores scores, ArcanaDraft draft, bool live) => live && (draft.LiveResult is null || draft.HasUnreadCards) ? null
        : new ArcanaScores(scores, draft, false, live ? draft.LiveResult : null).Summary("")[0].Share;

    private ArcanaSet? Set(ArcanaCard card) => live is not null ? ArcanaSet.For(card).FirstOrDefault(set => set.Id == live.Cards.GetValueOrDefault(card)?.Set)
        : worn ? draft.EquippedSet(card) : draft.SelectedSet(card);
    /// <summary>A card worn now gives what the game reports; every other one counts with its set at +5.</summary>
    private IEnumerable<(string, decimal)> Gives(ArcanaCard card) => live?.Cards.GetValueOrDefault(card)?.Worn == true ? Now(card) : Points(Set(card));
    private static IEnumerable<(string, decimal)> Points(ArcanaSet? set) => set is null ? []
        : new[] { set.Stat, set.SecondStat }.OfType<string>().Select(stat => (stat, (decimal)set.PointsPerStatAtPlusFive));

    /// <summary>God attributes the worn card of this slot gives now; the exact amounts when the card itself is known.</summary>
    private IEnumerable<(string, decimal)> Now(ArcanaCard card) =>
        CharacterStatSources.Known(scores.Sources.Snapshot.Equipment)?.Items.FirstOrDefault(item => item.Detail.EquipSlot == FirstSlot + (int)card) is { } item
            ? item.Detail.ArcanaMainStats.Select(stat => (CharacterStatScores.NameOf(stat.StatType) ?? "", (decimal)stat.Value)) : Points(draft.WornSet(card));

    public CombatScoreShare? God(ArcanaCard card, string stat) => Set(card) is null ? null
        : scores.Adding(Points(Set(card)).Where(point => point.Item1 == stat), Now(card));

    /// <summary>The levels of one card count as the last ones of the skill with all cards in view.</summary>
    public CombatScoreShare? Skill(ArcanaLine line) => Without(line.SkillId) is not { } without ? null
        : CombatSkillShares.Last(line.SkillId, without + Levels(line.SkillId), line.Level);

    public CombatScoreShare? Card(ArcanaCard card) => Whole(Set(card) is null ? null : scores.Adding(Gives(card), Now(card)),
        _cards.GetValueOrDefault(card)?.Select(Skill));

    public IReadOnlyList<CombatScoreSummaryItem> Summary(string label)
    {
        var cards = Enum.GetValues<ArcanaCard>().Where(card => Set(card) is not null || _cards.ContainsKey(card)).ToArray();
        var god = cards.Length == 0 || cards.Any(card => Set(card) is null) ? null : scores.Adding(cards.SelectMany(Gives), Enum.GetValues<ArcanaCard>().SelectMany(Now));
        var skills = _cards.Values.SelectMany(lines => lines).Select(line => line.SkillId).Distinct()
            .Select(id => Without(id) is { } without ? CombatSkillShares.Between(id, without, without + Levels(id)) : null).ToArray();
        return
        [
            new("all", UiText.T("Alle Arcana-Karten"), Whole(god, skills), false, label, UiText.T("ohne Set-Effekte")),
            new("god", UiText.T("Gottheitsattribute der Karten"), god, false),
            new("skills", UiText.T("Skill-Level der Karten"), Whole(new(0, 0), skills), false,
                _cards.Values.SelectMany(lines => lines).GroupBy(line => line.SkillId).Any(group => group.Count() > 1) ? [UiText.T("Steht ein Skill auf mehreren Karten, zählt jede Karte für sich als die letzte.")] : [])
        ];
    }

    private static CombatScoreShare? Whole(CombatScoreShare? god, IEnumerable<CombatScoreShare?>? skills)
    {
        var rows = skills?.ToArray();
        return god is null || rows is null || rows.Length == 0 || rows.Any(row => row is null) ? null : CombatSkillShares.Sum([god, .. rows]);
    }

    private int Levels(int skill) => _cards.Values.SelectMany(lines => lines).Where(line => line.SkillId == skill).Sum(line => line.Level);
    private int? Without(int skill) => scores.SkillLevel(skill) is { } total && scores.Sources.Snapshot.Skills[skill].AdditionalLevels is { } added ? total - added.Arcana : null;
}
