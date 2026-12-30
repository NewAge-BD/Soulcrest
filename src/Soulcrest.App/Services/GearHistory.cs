using Soulcrest.App.Network;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

public sealed record CharacterGearHistory(string ClassId, DateTimeOffset ObservedAt, CharacterEquipmentItem[] Items)
{
    /// <summary>Worn cards; null in profiles saved before 2026-12-22, a missing card was not readable.</summary>
    public Dictionary<ArcanaCard, ArcanaLine[]>? Arcana { get; init; }
    /// <summary>Set of each worn card; null in profiles saved before the sets were read.</summary>
    public Dictionary<ArcanaCard, string>? ArcanaSets { get; init; }
    /// <summary>All three Arcana sets; null until one login listed them.</summary>
    public ArcanaLoadouts? ArcanaLoadouts { get; init; }
    /// <summary>All readable owned cards; null in profiles saved before 2026-12-25.</summary>
    public OwnedArcanaCard[]? OwnedArcana { get; init; }
}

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
                !GearStorageError && ReferenceEquals(_lastGearEvidence, state.Equipment) && ReferenceEquals(_lastArcanaPresetEvidence, state.ArcanaPresets) &&
                _lastGear.Owner == owner.Id && ReferenceEquals(_lastGear.Saved, owner.Gear)) return;
            GearReads++;
            var items = GearHistory.Equipped(state);
            var arcana = EquippedArcana.Read(state.ClassId, state.Equipment.Value!.Items);
            var sets = EquippedArcana.ReadSets(state.Equipment.Value!.Items);
            var loadouts = ReadLoadouts(state, owner.Gear, arcana, sets);
            var cards = EquippedArcana.ReadOwned(state.ClassId, state.Equipment.Value!);
            _lastGearEvidence = state.Equipment;
            _lastArcanaPresetEvidence = state.ArcanaPresets;
            _lastGear = (owner.Id, owner.Gear);
            // A switch is reported about 50 ms before its cards. Keep the saved state until both agree.
            if (loadouts is { Active: null } && state.ArcanaPresets is { IsFresh: true, ObservedAt: { } changed } && changed > at) return;
            if (!GearStorageError && owner.Gear is { Items: {} previous } && previous.SequenceEqual(items) &&
                owner.Gear.Arcana != null && EquippedArcana.Same(owner.Gear.Arcana, arcana) &&
                owner.Gear.ArcanaSets is { } known && known.Count == sets.Count && !known.Except(sets).Any() &&
                OwnedArcanaCard.Same(owner.Gear.OwnedArcana, cards) &&
                ArcanaLoadouts.Same(owner.Gear.ArcanaLoadouts, loadouts)) return;
            owner.Gear = new(state.ClassId!, at, items) { Arcana = arcana, ArcanaSets = sets, ArcanaLoadouts = loadouts, OwnedArcana = cards };
            _lastGear = (owner.Id, owner.Gear);
            try { Persist(); GearStorageError = false; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                GearStorageError = true;
                LogFile.Error("Ausrüstung im Charakterprofil nicht gespeichert", ex);
            }
        }
    }

    /// <summary>Without a current list the saved sets stay, but only unchanged worn cards still prove the active one.</summary>
    private static ArcanaLoadouts? ReadLoadouts(CharacterCombatSnapshot state, CharacterGearHistory? saved,
        Dictionary<ArcanaCard, ArcanaLine[]> arcana, Dictionary<ArcanaCard, string> sets)
    {
        if (state.ArcanaPresets is { IsFresh: true, Value: { } presets })
            return EquippedArcana.ReadLoadouts(state.ClassId, presets, state.Equipment.Value!);
        if (saved?.ArcanaLoadouts is not { } kept || saved.ClassId != state.ClassId) return null;
        return EquippedArcana.Same(saved.Arcana, arcana) && saved.ArcanaSets is { } known && known.Count == sets.Count &&
            !known.Except(sets).Any() ? kept : kept with { Active = null };
    }

    // The profile as the last evidence left it. Its own time stays older when a login brings nothing new.
    private (string? Owner, CharacterGearHistory? Saved) _lastGear;
    /// <summary>For the test that rules out needless work.</summary>
    internal int GearReads { get; private set; }
    private NetworkCombatDomain<CharacterEquipmentState>? _lastGearEvidence;
    private NetworkCombatDomain<CharacterArcanaPresets>? _lastArcanaPresetEvidence;
    internal CharacterGearHistory? SavedGear(string profileId)
    {
        lock (_gate) return _state.Characters.SingleOrDefault(c => c.Id == profileId)?.Gear;
    }

    internal IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? WornArcana(string profileId, string classId) =>
        SavedGear(profileId) is { Arcana.Count: > 0 } gear && gear.ClassId == classId ? gear.Arcana : null;

    internal IReadOnlyDictionary<ArcanaCard, string>? WornArcanaSets(string profileId, string classId) =>
        SavedGear(profileId) is { } gear && gear.ClassId == classId ? gear.ArcanaSets : null;

    internal ArcanaLoadouts? SavedArcanaLoadouts(string profileId, string classId) =>
        SavedGear(profileId) is { } gear && gear.ClassId == classId ? gear.ArcanaLoadouts : null;

    /// <summary>Skill levels of the worn gear and the owned cards; null while the gear of this character is unknown.</summary>
    internal LiveEquipment? OwnLiveEquipment(string profileId, string classId)
    {
        if (SavedGear(profileId) is not { Items: { } items } gear || gear.ClassId != classId ||
            items.Length == 0 && gear.Arcana is not { Count: > 0 } || !GearHistory.Compatible(classId, items)) return null;
        var bonuses = items.SelectMany(item => item.Detail.SubSkills.Concat(item.Detail.SoulAdditionalSubSkills)
            .Select(bonus => (Active: SkillGear.Active.Contains(Components.GearPresentation.Piece(item.Detail.EquipSlot)), bonus.SkillId, Level: (int)bonus.Level))).ToArray();
        // The enhancement list repeats the skills of SubSkills. All own pieces carried level 0 there, so it is never a further soulbind.
        var levels = bonuses.Select(b => (b.SkillId, b.Level))
            .Concat(items.SelectMany(item => item.Detail.AdditionalSubSkills.Select(extra => (extra.SkillId, Level: (int)extra.Level))));
        // Older profiles only know the cards of the worn set and of the three Arcana sets.
        var cards = gear.OwnedArcana ?? (gear.Arcana ?? []).Select(c => new OwnedArcanaCard(c.Key, gear.ArcanaSets?.GetValueOrDefault(c.Key), c.Value, true))
            .Concat((gear.ArcanaLoadouts?.Sets.Values ?? Enumerable.Empty<ArcanaLoadout>()).SelectMany(set => set.Cards
                .Where(c => gear.Arcana?.GetValueOrDefault(c.Key) is not { } worn || !worn.SequenceEqual(c.Value))
                .Select(c => new OwnedArcanaCard(c.Key, set.Sets.GetValueOrDefault(c.Key), c.Value, false))))
            // The worn set holds more cards than were readable, so a missing one is worn but unknown.
            .Concat(gear.ArcanaLoadouts is { Active: { } active } known && known.Sets.GetValueOrDefault(active) is { } wornSet && wornSet.Occupied > wornSet.Cards.Count
                ? Enum.GetValues<ArcanaCard>().Where(card => !wornSet.Cards.ContainsKey(card)).Select(card => new OwnedArcanaCard(card, null, [], true)) : []).ToArray();
        return new(levels.GroupBy(b => b.SkillId).ToDictionary(g => g.Key, g => g.Sum(b => b.Level)), cards,
            bonuses.Count(b => b.Active), bonuses.Count(b => !b.Active), gear.OwnedArcana != null, gear.ObservedAt)
        {
            Pieces = [.. items.Select(item => new LivePiece(Components.GearPresentation.Piece(item.Detail.EquipSlot), item.ItemId, [.. Components.GearPresentation.LiveSlots(item).Select(s => s.Slot)]))
                .Where(piece => SkillGear.Active.Contains(piece.Key) || SkillGear.Passive.Contains(piece.Key)).OrderBy(piece => piece.Key, StringComparer.Ordinal)]
        };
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
