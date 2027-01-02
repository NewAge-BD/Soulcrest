using System.Collections.Immutable;
using Soulcrest.App.Network;
using Soulcrest.App.Services;

namespace Soulcrest.App.Combat;

/// <summary>
/// Decides whether a new snapshot changes anything the Stat Overview shows or calculates with: gear, level, titles, wings, boards, skills or a stat itself.
/// In combat the game reports the character many times a second, mostly with the same values; only a real change may trigger a new calculation.
/// </summary>
internal static class CharacterStatChange
{
    public static bool Same(CharacterCombatSnapshot? left, CharacterCombatSnapshot? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        // Untouched domains keep their value object, so nearly all of these comparisons end at the reference.
        return left.ProfileId == right.ProfileId && left.ClassId == right.ClassId && left.CharacterLevel == right.CharacterLevel
            && left.CurrentCombatScore == right.CurrentCombatScore && left.IsFresh == right.IsFresh && left.Generation == right.Generation
            && left.NativeStats.Source == right.NativeStats.Source && Same(left.NativeStats, right.NativeStats, SameEntries)
            && Same(left.HpMaximum, right.HpMaximum, Equals) && Same(left.MpMaximum, right.MpMaximum, Equals)
            && left.SkillStatus == right.SkillStatus && SameEntries(left.Skills, right.Skills)
            && Same(left.Equipment, right.Equipment, (a, b) => a.Items.SequenceEqual(b.Items))
            && Same(left.Titles, right.Titles, (a, b) => SameIds(a.OwnedTitleIds, b.OwnedTitleIds) && SameEntries(a.EquippedByCategory, b.EquippedByCategory))
            && Same(left.TitleOwnership, right.TitleOwnership, SameIds)
            && Same(left.WingOwnership, right.WingOwnership, (a, b) => SameEntries(a.Wings, b.Wings))
            && Same(left.EquippedWing, right.EquippedWing, Equals)
            && Same(left.NativePoints, right.NativePoints, (a, b) => SameEntries(a.Used, b.Used))
            && Same(left.ActivatedBoards, right.ActivatedBoards, (a, b) => ReferenceEquals(a.Boards, b.Boards)
                || a.Boards.Count == b.Boards.Count && a.Boards.All(board => b.Boards.TryGetValue(board.Key, out var nodes) && SameIds(board.Value, nodes)));
    }

    /// <summary>The page names the minute of the last observation, so that one may not fall behind.</summary>
    public static bool SameMinute(DateTimeOffset? left, DateTimeOffset? right) => left?.UtcTicks / TimeSpan.TicksPerMinute == right?.UtcTicks / TimeSpan.TicksPerMinute;

    public static bool Same(ProfileTitleSnapshot? left, ProfileTitleSnapshot? right) => ReferenceEquals(left, right)
        || left is not null && right is not null && left.ProfileId == right.ProfileId && SameIds(left.OwnedTitleIds, right.OwnedTitleIds);

    public static bool Same(ProfileWingSnapshot? left, ProfileWingSnapshot? right) => ReferenceEquals(left, right)
        || left is not null && right is not null && left.ProfileId == right.ProfileId && SameEntries(left.Wings, right.Wings);

    public static bool Same(GenusInsightSnapshot left, GenusInsightSnapshot right) => ReferenceEquals(left, right)
        || left.AppliedEffectsStatus == right.AppliedEffectsStatus && left.AppliedEffects.SequenceEqual(right.AppliedEffects);

    public static bool Same(CombatPetsSnapshot left, CombatPetsSnapshot right) => ReferenceEquals(left, right) || left.OwnedEffects.SequenceEqual(right.OwnedEffects);

    public static bool Same(PantheonSnapshot left, PantheonSnapshot right) => ReferenceEquals(left, right)
        || left.AreEffectsKnown == right.AreEffectsKnown && left.Slots.Select(slot => slot.DecorId).SequenceEqual(right.Slots.Select(slot => slot.DecorId));

    /// <summary>Everything the Pantheon tab shows; its combat score only follows the placement.</summary>
    public static bool SameShown(PantheonSnapshot left, PantheonSnapshot right) => ReferenceEquals(left, right)
        || Same(left, right) && left.ProfileId == right.ProfileId && left.SourceKind == right.SourceKind && SameMinute(left.ObservedAt, right.ObservedAt)
            && left.IsOwnershipKnown == right.IsOwnershipKnown && left.OwnedIds.SetEquals(right.OwnedIds)
            && left.Slots.SequenceEqual(right.Slots) && left.EquippedEffects.SequenceEqual(right.EquippedEffects);

    private static bool Same<T>(NetworkCombatDomain<T> left, NetworkCombatDomain<T> right, Func<T, T, bool> same) where T : class =>
        left.Status == right.Status && left.IsFresh == right.IsFresh
        && (ReferenceEquals(left.Value, right.Value) || left.Value is { } a && right.Value is { } b && same(a, b));

    private static bool SameIds(ImmutableHashSet<int> left, ImmutableHashSet<int> right) => ReferenceEquals(left, right) || left.SetEquals(right);

    private static bool SameEntries<TKey, TValue>(ImmutableDictionary<TKey, TValue> left, ImmutableDictionary<TKey, TValue> right) where TKey : notnull =>
        ReferenceEquals(left, right) || left.Count == right.Count
            && left.All(entry => right.TryGetValue(entry.Key, out var value) && EqualityComparer<TValue>.Default.Equals(entry.Value, value));
}
