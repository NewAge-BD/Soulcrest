using Soulcrest.App.Network;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

public sealed record CharacterGearHistory(string ClassId, DateTimeOffset ObservedAt, CharacterEquipmentItem[] Items);

public sealed partial class ExplorationService
{
    internal bool GearStorageError { get; private set; }

    internal void ApplyNetworkGear(OwnCharacterContext expected, CharacterCombatSnapshot state)
    {
        if (state.Generation != expected.Generation || state.ClassId != expected.Identity.ClassId ||
            state.Equipment.Source is not ("own-observed-equipped-inventory" or "own-equipped-inventory-update") ||
            state.Equipment.ObservedAt is not {} at || !GearHistory.Current(state)) return;
        lock (_gate)
        {
            if (_networkContext is not { } current || current.Generation != expected.Generation ||
                expected.Generation <= _invalidatedGeneration || current.Identity != expected.Identity ||
                _state.Characters.SingleOrDefault(c => c.Id == _networkCharacter) is not {} owner ||
                owner.Id != state.ProfileId || owner.NetworkCharacterId != current.CharacterId ||
                owner.ServerId != current.ServerId || owner.Gear?.ObservedAt > at ||
                !GearStorageError && ReferenceEquals(_lastGearEvidence, state.Equipment) && owner.Gear?.ObservedAt == at) return;
            var items = GearHistory.Equipped(state);
            _lastGearEvidence = state.Equipment;
            if (!GearStorageError && owner.Gear is { Items: {} previous } && previous.SequenceEqual(items)) return;
            owner.Gear = new(state.ClassId!, at, items);
            try { Persist(); GearStorageError = false; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                GearStorageError = true;
                LogFile.Error("Ausrüstung im Charakterprofil nicht gespeichert", ex);
            }
        }
    }

    private NetworkCombatDomain<CharacterEquipmentState>? _lastGearEvidence;
    internal CharacterGearHistory? SavedGear(string profileId)
    {
        lock (_gate) return _state.Characters.SingleOrDefault(c => c.Id == profileId)?.Gear;
    }
}

internal static class GearHistory
{
    // Equipment class is a veto, never an identity or a lookup key.
    // Weapon family is stable across item tiers, including weapons outside the planner catalogue.
    private static readonly Dictionary<int, string> WeaponJobs = SkillGear.Items.Where(x => x.Type == "weapon")
        .SelectMany(x => x.Ids.Select(id => (Family: id / 100000 % 100, x.Job)))
        .Distinct().ToDictionary(x => x.Family, x => x.Job);

    internal static bool Compatible(string? job, IEnumerable<CharacterEquipmentItem> items)
    {
        if (string.IsNullOrEmpty(job)) return false;
        var seen = new HashSet<byte>();
        foreach (var item in items)
        {
            if (item.Detail.EquipSlot is 0 or >= 41) continue;
            if (!seen.Add(item.Detail.EquipSlot)) return false;
            if (item.Detail.EquipSlot == 1 && item.ItemId is >= 100000000 and < 115000000 &&
                WeaponJobs.TryGetValue(item.ItemId / 100000 % 100, out var weaponJob) && weaponJob != job) return false;
            foreach (var bonus in item.Detail.SubSkills.Concat(item.Detail.SoulAdditionalSubSkills))
                if (DaevanionCatalog.Default.GetSkill(bonus.SkillId) is {} skill && skill.ClassId != job) return false;
        }
        return true;
    }

    internal static bool Current(CharacterCombatSnapshot state) =>
        state.IsFresh && !string.IsNullOrWhiteSpace(state.ProfileId) && state.Equipment.IsFresh &&
        state.Equipment.Status is NetworkCombatSourceStatus.Partial or NetworkCombatSourceStatus.Complete &&
        state.Equipment.Value is {} value && Compatible(state.ClassId, value.Items);

    internal static CharacterEquipmentItem[] Equipped(CharacterCombatSnapshot state) =>
        state.Equipment.Value!.Items.Where(i => i.Detail.EquipSlot is > 0 and < 41)
            .Select(i => i with { InstanceKey = 0 }).OrderBy(i => i.Detail.EquipSlot).ToArray();
}
