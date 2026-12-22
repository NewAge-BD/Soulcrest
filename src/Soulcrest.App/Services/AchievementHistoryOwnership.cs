using System.Collections.Immutable;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

/// <summary>
/// Finds saved milestones that belong to another character. Until 2026-12-22 a character switch could file the
/// new character's full list under the previous one. A complete list of the
/// confirmed character disproves every saved claim above its own reward step. All facts of one observation share
/// their owner: several disproved claims therefore also taint the unsupported completions of the same moment.
/// </summary>
internal static class AchievementHistoryOwnership
{
    /// <summary>A single lower reward step can be a correction of the own character, several at once cannot.</summary>
    internal const int ForeignClaims = 3;

    internal static ImmutableArray<AchievementMilestone> OwnOnly(ImmutableArray<AchievementMilestone> journal,
        CharacterAchievementState ownList, AchievementRuleEvaluator rules, bool completeList)
    {
        bool Disproved(AchievementMilestone item) => item is { Kind: AchievementMilestoneKind.RewardClaimed, FamilyId: { } family, StageId: { } stage }
            && rules.QualifiedPeriodId(family) == item.PeriodId
            && rules.ClaimFact(ownList, family, stage) == false;
        var disproved = journal.Where(Disproved).ToArray();
        var foreign = disproved.GroupBy(item => item.FirstObservedAt).Where(group => group.Count() >= ForeignClaims)
            .Select(group => group.Key).ToHashSet();
        // Only a complete list may correct a single saved claim; later changes keep the history.
        var single = completeList ? disproved.Select(item => item.Id).ToHashSet(StringComparer.Ordinal) : [];
        if (foreign.Count == 0 && single.Count == 0) return journal;
        // Without any history only the list itself speaks for a stage.
        var current = rules.Evaluate(ownList, AchievementDefinitionCatalog.Default.MetadataBuild, 1, 1);
        bool Supported(AchievementMilestone item)
        {
            if (item is not { FamilyId: { } family, StageId: { } stage }) return false;
            if (rules.ClaimFact(ownList, family, stage) == true) return true;
            var facts = current.Find(family)?.Find(stage);
            return item.Kind == AchievementMilestoneKind.Completed && (facts?.Completed == true || facts?.RequirementsMetNow == true);
        }
        return journal.Where(item => !single.Contains(item.Id)
            && (!foreign.Contains(item.FirstObservedAt) || Supported(item))).ToImmutableArray();
    }
}
