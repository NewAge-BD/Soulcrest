using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Components;

/// <summary>Combat score of the titles of one character. The missing titles stay limited to the estimated collection.</summary>
public sealed class CombatTitleScores(CharacterStatScores scores, CombatTitleDisplayCatalog catalog, IReadOnlySet<int>? owned,
    CombatTitleRosterEstimateResult? roster, IReadOnlyDictionary<byte, int>? worn)
{
    /// <summary>Titles that an achievement rewards.</summary>
    private static readonly Lazy<IReadOnlySet<int>> FromAchievements = new(() => CombatTitleUnlockCatalog.Default.Titles.Values
        .Where(title => title.Routes.Any(route => route.Kind == "AchievementRewardItem")).Select(title => title.Id).ToHashSet());

    public bool IsOwned(int id) => owned?.Contains(id) == true;

    /// <summary>The permanent bonus: what an owned title gives, otherwise what it would add.</summary>
    public CombatScoreShare? OwnedBonus(int id) => catalog.Find(id)?.OwnedEffects is not { } effects ? null
        : IsOwned(id) ? scores.Removing(effects) : scores.Adding(effects);

    /// <summary>What the title gives while worn, always compared with an empty slot, so titles of one slot can be compared.</summary>
    public CombatScoreShare? WornBonus(int id)
    {
        if (catalog.Find(id) is not { EquippedEffects: { } effects } title) return null;
        var slot = CombatTitlesPresentation.EffectSlots.FirstOrDefault(slot => slot.Category == title.EquipCategory);
        return scores.Adding(effects, slot is not null && worn?.TryGetValue(slot.Key, out var current) == true ? catalog.Find(current)?.EquippedEffects : null);
    }

    public CombatScoreShare? Total(CombatTitlePassiveKey key, decimal? value, bool missing)
    {
        CombatTitleDisplayEffect[] effect = [new(key.StatId, "", "", value, key.Unit)];
        return missing ? scores.Adding(effect) : scores.Removing(effect);
    }

    public IReadOnlyList<CombatScoreSummaryItem> Summary(bool achievements = false)
    {
        IEnumerable<CombatTitleDisplayEffect> Bonuses(IEnumerable<int> ids) => ids.SelectMany(id => catalog.Find(id)?.OwnedEffects ?? []);
        string[] Notes(IReadOnlySet<int> ids, string count, Func<IEnumerable<int>, CombatScoreShare?> share, bool gain)
        {
            var rewarded = ids.Where(FromAchievements.Value.Contains).ToArray();
            return achievements ? [UiText.F(count, ids.Count), UiText.F("davon {0} aus Erfolgen: {1}", rewarded.Length, CombatScoreShareText.Text(share(rewarded), gain))] : [UiText.F(count, ids.Count)];
        }
        var wornIds = worn?.Values.Where(id => id > 0).ToArray();
        CombatScoreShare? Owned(IEnumerable<int> ids) => scores.Removing(Bonuses(ids));
        CombatScoreShare? Missing(IEnumerable<int> ids) => scores.Adding(Bonuses(ids));
        return
        [
            new("equipped", UiText.T("Ausgerüstete Titel"), wornIds is null ? null : scores.Removing(wornIds.SelectMany(id => catalog.Find(id)?.EquippedEffects ?? [])), false,
                wornIds is null ? UiText.T("Noch nicht erkannt. Einmal mit diesem Charakter einloggen.") : UiText.F("{0} ausgerüstet", wornIds.Length)),
            new("owned", UiText.T("Besitzboni vorhandener Titel"), owned is null ? null : Owned(owned), false,
                owned is null ? [UiText.T("Besitz noch nicht bestätigt")] : Notes(owned, "{0} Titel", Owned, false)),
            new("missing", UiText.T("Besitzboni fehlender Titel"), roster is null ? null : Missing(roster.MissingIds), true,
                roster is null ? [UiText.T("Umfang der Sammlung noch unbekannt")] : Notes(roster.MissingIds, "{0} Titel (geschätzt)", Missing, true))
        ];
    }

    /// <summary>Worn titles by slot: the live ones, otherwise those saved with the shown values.</summary>
    internal static System.Collections.Immutable.ImmutableDictionary<byte, int>? Worn(CharacterCombatSnapshot snapshot, CharacterStatScores? scores) =>
        CombatSourceCategoryPresentation.IsCurrent(snapshot, snapshot.Titles) ? snapshot.Titles.Value!.EquippedByCategory
            : scores is null ? null : CharacterStatSources.Known(scores.Sources.Snapshot.Titles)?.EquippedByCategory;

    /// <summary>For pages that do not keep the title ownership themselves.</summary>
    public static CombatTitleScores? Create(CharacterStatScores? scores, CharacterCombatSnapshot snapshot, ProfileTitleSnapshot? saved, CombatTitleDisplayCatalog catalog)
    {
        if (scores is null) return null;
        var live = CombatSourceCategoryPresentation.IsCurrent(snapshot, snapshot.TitleOwnership);
        var complete = live && snapshot.TitleOwnership.Status == NetworkCombatSourceStatus.Complete;
        var history = !complete && saved is not null && (string.IsNullOrWhiteSpace(snapshot.ProfileId) || snapshot.ProfileId == saved.ProfileId) ? saved.OwnedTitleIds : null;
        var owned = history ?? (live ? snapshot.TitleOwnership.Value : null);
        var estimator = CombatTitleRosterEstimate.Default;
        var roster = owned is not null && estimator.MetadataBuild == catalog.MetadataBuild ? estimator.Estimate(owned, complete || history is not null) : null;
        return new(scores, catalog, owned, roster is { IsEstimated: true } && roster.MissingIds.All(id => catalog.Find(id) is not null) ? roster : null,
            Worn(snapshot, scores));
    }
}
