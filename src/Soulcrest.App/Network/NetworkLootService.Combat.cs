using System.Collections.Immutable;
using Soulcrest.App.Services;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

public sealed partial class NetworkLootService
{
    private const int MaximumCombatEntryBytes = 2 * 1024 * 1024;
    // Load the small immutable transport policy once at construction, outside packet dispatch.
    private readonly CombatAchievementRewardScopes _achievementRewardScopes = CombatAchievementRewardScopes.Default;
    private NetworkCharacterCombatSnapshot _combatSnapshot = NetworkCharacterCombatSnapshot.Empty;
    private (long CharacterId, int ServerId)? _combatLastCharacter;
    private bool _combatOwnQualified;
    // User correction 2026-11-06: titles belong to the character. A RAM-only continuity witness may
    // survive a same-character entry, but never a character, capture or source-stream boundary.
    private string? _titleOwnershipStream;
    private (long CharacterId, int ServerId)? _titleOwnershipCharacter;
    private NetworkCombatDomain<ImmutableHashSet<int>>? _titleOwnershipWitness;
    private long _titleOwnershipCaptureGeneration = -1;
    private DateTimeOffset? _titleOwnershipTransitionStartedAt;
    private EntryCandidate? _titleOwnershipTransitionCandidate;
    private string? _titleOwnershipTransitionStream;
    private readonly record struct TitleOwnershipEntry(string Stream, long CharacterId, int? ServerId);
    public NetworkCharacterCombatSnapshot CombatSnapshot { get { lock (_gate) return _combatSnapshot; } }

    private static NetworkCombatDomain<T> Stale<T>(NetworkCombatDomain<T> value) where T : class =>
        value.Value is null ? value : value with { Status = NetworkCombatSourceStatus.Stale, IsFresh = false };
    private static NetworkCombatDomain<T> Conflict<T>(NetworkCombatDomain<T> value) where T : class =>
        value with { Status = NetworkCombatSourceStatus.Conflict, IsFresh = false };
    private static NetworkCombatDomain<T> Observed<T>(T value, DateTimeOffset at, long sequence, string source,
        NetworkCombatSourceStatus status = NetworkCombatSourceStatus.Complete) where T : class =>
        new(value, status, true, at, sequence, source);

    private NetworkCombatDomain<T> BindPending<T>(NetworkCombatDomain<T> pending, NetworkCombatDomain<T> fallback,
        DateTimeOffset entered) where T : class => pending.Status == NetworkCombatSourceStatus.Unknown ? fallback :
        pending.ObservedAt is { } at && at > entered ? Conflict(fallback) : pending with { Sequence = ++_progressSequence };

    // A login without 3620 can deliver 5611 while the previous Own is still bound.
    // A character switch without an entry prefix sends the new character's full lists while the
    // previous Own still looks current. None of them names an owner, so they stay provisional
    // until Prepare and the full Own on the same transport.
    private static readonly TimeSpan LoginListGap = TimeSpan.FromSeconds(10);
    private sealed record LoginLists(string Stream, DateTimeOffset At, DateTimeOffset Last,
        NetworkCharacterCombatSnapshot Combat, DateTimeOffset? Prepared = null)
    {
        internal NetworkCombatDomain<CharacterPantheonState> Pantheon { get; init; } = NetworkCombatDomain<CharacterPantheonState>.Unknown;
        internal (CurrencyInventoryList List, DateTimeOffset? At)? Wallets { get; init; }
        internal bool InventorySeen { get; init; }
    }
    private LoginLists? _loginLists;
    // 3656 names no owner. A login sends the first one 30-100 ms before its entry prefix or lists (own recordings,
    // 2026-12-22), so a score this young is taken back as soon as a login follows.
    private static readonly TimeSpan LoginScoreLead = TimeSpan.FromSeconds(1);
    private (string Stream, DateTimeOffset At, long? Before)? _scoreChange;

    // Own recordings 2026-11-03: spent points and the new score arrive together, the node follows 50 to 200 ms later.
    private static readonly TimeSpan NodeScoreLead = TimeSpan.FromMilliseconds(400), NodeScoreSkew = TimeSpan.FromMilliseconds(20);
    private (string Stream, DateTimeOffset At, ImmutableDictionary<byte, ushort> Before, ImmutableDictionary<byte, ushort> After)? _pointChange;

    /// <summary>
    /// The score change of exactly one node. A second score in between, several nodes in one step or an unknown
    /// earlier score make the share of this node unknown, so nothing is reported.
    /// </summary>
    private DaevanionNodeScoreObservation? NodeScore(string stream, byte[] message, DateTimeOffset at, long? current)
    {
        var points = _pointChange;
        _pointChange = null;
        if (points is not { } spent || _scoreChange is not { Before: { } before } score || current is not { } after
            || spent.Stream != stream || score.Stream != stream || at < score.At || at < spent.At || at - score.At > NodeScoreLead
            || (score.At - spent.At).Duration() > NodeScoreSkew
            || CharacterCombatMessage.TryParseDaevanionNode(message) is not { } node
            || Soulcrest.Core.Daevanion.DaevanionPoints.CostOf(node.NodeId) is not { Cost: > 0 } price
            || spent.After.GetValueOrDefault(price.Type) - spent.Before.GetValueOrDefault(price.Type) != (node.Active ? price.Cost : -price.Cost)) return null;
        return new(node.NodeId, node.Active ? after - before : before - after, at);
    }

    private bool IsLoginScore(string? stream, DateTimeOffset at) =>
        _scoreChange is { } change && change.Stream == stream && at >= change.At && at - change.At <= LoginScoreLead;

    private static bool IsLoginList(ushort opcode) => opcode is 0x5672 or 0x5679 or 0x5683 or 0x5611;

    // A map change sends only Prepare and Own, neither the inventory nor the Arcana set list, and item instances keep
    // their keys (own recording 2026-12-22). A login always sends both lists with new keys. The last equipment is
    // therefore resumed only for the same character on the same uninterrupted stream when no such list has arrived.
    private sealed record GearCarry(string Stream, long CharacterId, int ServerId, long Capture, DateTimeOffset At,
        NetworkCombatDomain<CharacterEquipmentState> Equipment, NetworkCombatDomain<CharacterArcanaPresets> Presets,
        NetworkCombatDomain<CharacterDaevanionState> Boards);
    private GearCarry? _gearCarry;

    private void CarryGear(bool softEntry, DateTimeOffset? at)
    {
        if (!softEntry) _gearCarry = null;
        else if (_combatSnapshot.Character?.Identity is { } identity)
            _gearCarry = at is { } left && _identityStream is { } stream && !HoldsGear(_loginLists?.Combat)
                ? new(stream, identity.CharacterId, identity.ServerId, Capture.Generation, left, _combatSnapshot.Equipment, _combatSnapshot.ArcanaPresets,
                    _combatSnapshot.DaevanionBoards) : null;
    }

    private static bool HoldsGear(NetworkCharacterCombatSnapshot? lists) => lists is not null
        && (lists.Equipment.Status != NetworkCombatSourceStatus.Unknown || lists.ArcanaPresets.Status != NetworkCombatSourceStatus.Unknown);

    /// <summary>Changes that arrive while the next map loads still belong to the carried state.</summary>
    private void RefineGearCarry(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        if (_gearCarry is not { } carry || carry.Stream != stream) return;
        if (opcode is 0x5611 or CharacterArcanaPresetMessage.ListOpcode) _gearCarry = null;
        else if (opcode is 0xE226) _gearCarry = carry with { Boards = NetworkCombatDomain<CharacterDaevanionState>.Unknown };
        else if (opcode is 0x561B or 0xE228 or 0xE22B or 0xE503 or CharacterArcanaPresetMessage.UpdateOpcode or CharacterArcanaPresetMessage.SwitchOpcode)
        {
            var next = ApplyCombatMessage(NetworkCharacterCombatSnapshot.Empty with { Equipment = carry.Equipment, ArcanaPresets = carry.Presets,
                    DaevanionBoards = carry.Boards },
                null, opcode, message, at, _progressSequence);
            _gearCarry = carry with { Equipment = next.Equipment, Presets = next.ArcanaPresets, Boards = next.DaevanionBoards };
        }
    }

    private NetworkCharacterCombatSnapshot ResumeGear(NetworkCharacterCombatSnapshot snapshot, NetworkCharacterCombatSnapshot? pending,
        OwnCharacterContext own, long sequence)
    {
        var carry = _gearCarry;
        _gearCarry = null;
        if (carry is null || HoldsGear(pending) || carry.Stream != _identityStream || carry.Capture != Capture.Generation
            || carry.CharacterId != own.Identity.CharacterId || carry.ServerId != own.Identity.ServerId
            || own.ObservedAt is not { } entered || entered < carry.At || entered - carry.At > EntryCandidateLifetime) return snapshot;
        return snapshot with
        {
            Equipment = carry.Equipment.IsFresh ? carry.Equipment with { Sequence = sequence } : snapshot.Equipment,
            ArcanaPresets = carry.Presets.IsFresh ? carry.Presets with { Sequence = sequence } : snapshot.ArcanaPresets,
            DaevanionBoards = carry.Boards.IsFresh && (pending is null || pending.DaevanionBoards.Status == NetworkCombatSourceStatus.Unknown)
                ? carry.Boards with { Sequence = sequence } : snapshot.DaevanionBoards
        };
    }

    private void InvalidateLoginLists(string stream)
    {
        if (stream == "*" || _gearCarry?.Stream == stream) _gearCarry = null;
        if (stream == "*" || _loginLists?.Stream == stream) _loginLists = null;
        if (stream == "*" || _unprefixedSkillEntry?.Stream == stream) _unprefixedSkillEntry = null;
    }

    /// <summary>
    /// Observed order within 0.2 s: wings, titles, decorations, achievements, inventory. Boards and decorations may also
    /// be reported on their own while playing, so only the ones arriving together with other login lists are held.
    /// </summary>
    private bool AccompaniesLoginLists(string stream, DateTimeOffset at) => _entryCandidate is null
        && _loginLists is { Prepared: null } held && held.Stream == stream && at >= held.Last && at - held.Last <= LoginListGap;

    private void HoldLoginList(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        var held = _loginLists is { Prepared: null } current && current.Stream == stream
            && at >= current.Last && at - current.Last <= LoginListGap
                ? current : new LoginLists(stream, at, at, NetworkCharacterCombatSnapshot.Empty);
        _loginLists = held with { Last = at, Combat = ApplyCombatMessage(held.Combat, null, opcode, message, at, ++_progressSequence) };
        // Two inventory lists in one login leave the balance open, like within an entry transaction.
        if (opcode == 0x5611)
            _loginLists = _loginLists with { InventorySeen = true,
                Wallets = !held.InventorySeen && CurrencyInventoryMessage.TryParseList(message) is { } list ? (list, at) : null };
    }

    /// <summary>A balance that changes before its owner is confirmed is no longer a comparison base.</summary>
    private void ObserveHeldWallets(string stream, ushort opcode, byte[] message)
    {
        if (opcode != 0x561B || _loginLists is not { Wallets: not null } held || held.Stream != stream) return;
        if (CurrencyInventoryMessage.TryParseChanges(message) is not { } changes || changes.Items.Count != 0
            || changes.AllChanges.Any(change => change.Item.ItemId == AbyssPointItemId))
            _loginLists = held with { Wallets = null };
    }

    /// <summary>Absolute changes after a held list refine that list, never the previous character.</summary>
    private bool RefineLoginList(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        if (opcode is not (0x5684 or 0x561B) || _loginLists is not { } held || held.Stream != stream
            || (opcode == 0x5684 ? held.Combat.Achievements.ObservedAt : held.Combat.Equipment.ObservedAt) is null) return false;
        if (at < held.Last || at - held.Last > (held.Prepared is null ? LoginListGap : EntryCandidateLifetime))
        {
            _loginLists = null;
            return false;
        }
        _loginLists = held with { Combat = ApplyCombatMessage(held.Combat, null, opcode, message, at, ++_progressSequence) };
        return true;
    }

    private void ResetCombatContext(bool softEntry = false, DateTimeOffset? at = null, TitleOwnershipEntry? entry = null)
    {
        CarryGear(softEntry, at);
        _loginLists = null;
        (OwnCharacterContext, long?)? revoked = _combatSnapshot.Character is { } leaving && at is { } entering
            && IsLoginScore(_identityStream, entering) ? (leaving, _scoreChange!.Value.Before) : null;
        _scoreChange = null;
        _pointChange = null;
        ResetPantheonContext();
        var previousAchievementOwner = _combatSnapshot.Character ?? _achievementSnapshot?.Character;
        _combatOwnQualified = false;
        _titleOwnershipTransitionCandidate = softEntry ? _entryCandidate : null;
        _titleOwnershipTransitionStream = softEntry ? entry?.Stream ?? _entryCandidate?.Stream ?? _identityStream : null;
        var preserveTitleOwnership = softEntry && entry is { } target && at is { } entered
            && _titleOwnershipCharacter is { } owner && owner.CharacterId == target.CharacterId
            && (target.ServerId is null || target.ServerId == owner.ServerId)
            && _titleOwnershipStream == target.Stream && _titleOwnershipCaptureGeneration == Capture.Generation
            && _titleOwnershipWitness is { IsFresh: true, ObservedAt: { } observed } && entered >= observed
            && (_titleOwnershipTransitionStartedAt is not { } started
                || entered >= started && entered - started <= EntryCandidateLifetime);
        if (!preserveTitleOwnership) ForgetTitleOwnershipWitness();
        else _titleOwnershipTransitionStartedAt ??= at;
        _combatSnapshot = _combatSnapshot with
        {
            Character = null, NodeScore = null, CurrentCombatScore = null, RevokedCombatScore = revoked, CharacterLevel = null, CombatLevel = null, ConquerorLevel = null,
            Generation = _progressGeneration, Stats = Stale(_combatSnapshot.Stats),
            CraftingProficiencies = Stale(_combatSnapshot.CraftingProficiencies),
            DaevanionBoards = Stale(_combatSnapshot.DaevanionBoards), Titles = Stale(_combatSnapshot.Titles),
            // A prefix never publishes fresh character-owned data. The full Own must first
            // confirm the private witness's native identity and transport continuity.
            TitleOwnership = Stale(_combatSnapshot.TitleOwnership),
            WingOwnership = Stale(_combatSnapshot.WingOwnership), EquippedWing = Stale(_combatSnapshot.EquippedWing),
            Achievements = Stale(_combatSnapshot.Achievements), Equipment = Stale(_combatSnapshot.Equipment),
            ArcanaPresets = Stale(_combatSnapshot.ArcanaPresets),
            Pets = Stale(_combatSnapshot.Pets), DaevanionPoints = Stale(_combatSnapshot.DaevanionPoints),
            Abnormals = Stale(_combatSnapshot.Abnormals),
            HpMaximum = Stale(_combatSnapshot.HpMaximum), MpMaximum = Stale(_combatSnapshot.MpMaximum)
        };
        PublishAchievementObservation(previousAchievementOwner, _combatSnapshot.Achievements,
            NetworkAchievementObservationKind.Invalidated, at ?? DateTimeOffset.UtcNow);
    }

    private void BindCombatBaseline(EntryCandidate? candidate, OwnWorldObservation? world,
        LoginLists? lists = null)
    {
        if (_ownCharacter is not { } own || world is null)
        {
            ForgetTitleOwnershipWitness();
            _combatSnapshot = NetworkCharacterCombatSnapshot.Empty;
            return;
        }
        var same = _combatLastCharacter is { } last && last.CharacterId == own.Identity.CharacterId && last.ServerId == own.Identity.ServerId;
        var previousOwnership = _combatSnapshot.TitleOwnership;
        var snapshot = same ? _combatSnapshot : NetworkCharacterCombatSnapshot.Empty;
        if (same && _titleOwnershipWitness is { } witness && _titleOwnershipCharacter is { } owner
            && owner.CharacterId == own.Identity.CharacterId && owner.ServerId == own.Identity.ServerId
            && _titleOwnershipStream == _identityStream && _titleOwnershipCaptureGeneration == Capture.Generation)
            snapshot = snapshot with { TitleOwnership = witness };
        else ForgetTitleOwnershipWitness();
        _combatLastCharacter = (own.Identity.CharacterId, own.Identity.ServerId);
        _combatOwnQualified = true;
        _scoreChange = null;
        var sequence = ++_progressSequence;
        snapshot = snapshot with
        {
            Character = own, ClassId = own.Identity.ClassId, CharacterLevel = world.CharacterLevel,
            CombatLevel = world.CombatLevel, ConquerorLevel = world.ConquerorLevel,
            CurrentCombatScore = world.CombatScore, RevokedCombatScore = null, Generation = own.Generation, Sequence = sequence,
            ObservedAt = own.ObservedAt,
            CraftingProficiencies = world.CraftingProficiencies is { } crafting
                ? Observed(crafting, own.ObservedAt!.Value, sequence, "own-entry-crafting-proficiencies")
                : NetworkCombatDomain<ImmutableDictionary<byte, CharacterCraftingProficiency>>.Unknown,
            HpMaximum = world.ResourceMaximums.MaxHp is { } hp
                ? Observed(new NetworkCharacterResourceMaximum(hp), own.ObservedAt!.Value, sequence, "own-entry-resource-maxima")
                : NetworkCombatDomain<NetworkCharacterResourceMaximum>.Unknown,
            MpMaximum = world.ResourceMaximums.MaxMp is { } mp
                ? Observed(new NetworkCharacterResourceMaximum(mp), own.ObservedAt!.Value, sequence, "own-entry-resource-maxima")
                : NetworkCombatDomain<NetworkCharacterResourceMaximum>.Unknown,
            Stats = Observed(world.StatSubset, own.ObservedAt!.Value, sequence, "own-entry-stat-subset", NetworkCombatSourceStatus.Partial),
            EquippedWing = world.EquippedWing is { } wing && (wing.WingId is not null || wing.SkinId is not null || wing.EnchantLevel is not null)
                ? Observed(wing, own.ObservedAt.Value, sequence, "own-entry-wing-state",
                    wing.WingId is not null ? NetworkCombatSourceStatus.Complete : NetworkCombatSourceStatus.Partial)
                : NetworkCombatDomain<CharacterWingEquipment>.Unknown,
            Abnormals = world.Abnormals is { } abnormals
                ? Observed(abnormals, own.ObservedAt.Value, sequence, "own-entry-abnormal-list")
                : NetworkCombatDomain<CharacterAbnormalState>.Unknown,
            DaevanionPoints = world.DaevanionPoints is { } points
                ? Observed(points, own.ObservedAt.Value, sequence, "own-entry-used-bonus-points")
                : NetworkCombatDomain<CharacterDaevanionPointState>.Unknown
        };
        // A prepared transaction is confirmed by matching native character+entity+transport in the
        // shared Own binder. No prefix observation supplies authority by itself.
        if ((candidate?.Combat ?? lists?.Combat) is { } pending)
        {
            snapshot = snapshot with
            {
                Stats = BindPending(pending.Stats, snapshot.Stats, own.ObservedAt.Value),
                DaevanionBoards = BindPending(pending.DaevanionBoards, snapshot.DaevanionBoards, own.ObservedAt.Value),
                Titles = BindPending(pending.Titles, snapshot.Titles, own.ObservedAt.Value),
                TitleOwnership = BindPending(pending.TitleOwnership, snapshot.TitleOwnership, own.ObservedAt.Value),
                WingOwnership = BindPending(pending.WingOwnership, snapshot.WingOwnership, own.ObservedAt.Value),
                Achievements = BindPending(pending.Achievements, snapshot.Achievements, own.ObservedAt.Value),
                Equipment = BindPending(pending.Equipment, snapshot.Equipment, own.ObservedAt.Value),
                ArcanaPresets = BindPending(pending.ArcanaPresets, snapshot.ArcanaPresets, own.ObservedAt.Value),
                Pets = BindPending(pending.Pets, snapshot.Pets, own.ObservedAt.Value)
            };
        }
        snapshot = ResumeGear(snapshot, candidate?.Combat ?? lists?.Combat, own, sequence);
        snapshot = ProveEmptyBoards(snapshot, own.ObservedAt.Value, sequence);
        if (snapshot.Equipment is { IsFresh: true, Value: {} gear } &&
            !GearHistory.Compatible(snapshot.ClassId, gear.Items))
            snapshot = snapshot with { Equipment = NetworkCombatDomain<CharacterEquipmentState>.Unknown,
                ArcanaPresets = NetworkCombatDomain<CharacterArcanaPresets>.Unknown };
        RememberTitleOwnership(previousOwnership, snapshot.TitleOwnership, _identityStream!);
        _titleOwnershipTransitionStartedAt = null;
        _titleOwnershipTransitionCandidate = null;
        _titleOwnershipTransitionStream = null;
        _combatSnapshot = snapshot with { Sequence = _progressSequence };
        BindPantheonBaseline(candidate, own, lists?.Pantheon);
        ObserveAchievementBaseline(own.ObservedAt.Value);
    }

    private void ForgetTitleOwnershipWitness()
    {
        _titleOwnershipStream = null;
        _titleOwnershipCharacter = null;
        _titleOwnershipWitness = null;
        _titleOwnershipCaptureGeneration = -1;
        _titleOwnershipTransitionStartedAt = null;
    }

    private void RememberTitleOwnership(NetworkCombatDomain<ImmutableHashSet<int>> previous,
        NetworkCombatDomain<ImmutableHashSet<int>> current, string stream)
    {
        if (ReferenceEquals(previous, current)) return;
        if (current is { IsFresh: true, Status: NetworkCombatSourceStatus.Complete, Value: not null, ObservedAt: not null }
            && current.Source == "own-title-ownership-list" && _ownCharacter is { } own)
        {
            _titleOwnershipStream = stream;
            _titleOwnershipCharacter = (own.Identity.CharacterId, own.Identity.ServerId);
            _titleOwnershipWitness = current;
            _titleOwnershipCaptureGeneration = Capture.Generation;
        }
        else ForgetTitleOwnershipWitness();
    }

    /// <summary>Also revokes a provisional title proof held by a reentrant soft-entry reset.</summary>
    private bool InvalidateTitleOwnershipForGap(string stream)
    {
        var sourceAffected = stream == "*" || _titleOwnershipStream == stream;
        var transitionAffected = stream == "*" || _titleOwnershipTransitionStream == stream;
        if (!sourceAffected && !transitionAffected) return false;
        var previous = _combatSnapshot.TitleOwnership;
        _combatSnapshot = _combatSnapshot with { TitleOwnership = Stale(previous) };
        if (transitionAffected && _titleOwnershipTransitionCandidate is { } candidate)
            candidate.Combat = candidate.Combat with
            {
                TitleOwnership = Stale(candidate.Combat.TitleOwnership),
                Titles = Stale(candidate.Combat.Titles)
            };
        ForgetTitleOwnershipWitness();
        _titleOwnershipTransitionCandidate = null;
        _titleOwnershipTransitionStream = null;
        return !ReferenceEquals(previous, _combatSnapshot.TitleOwnership);
    }

    private static bool IsCombatOpcode(ushort opcode) => opcode is
        0x3649 or 0x364A or 0x3656 or 0x8D00 or 0xE226 or 0xE228 or 0xE22B or 0xE22E or 0xE503 or 0x5672 or 0x5676 or 0x5679 or 0x5683 or 0x5684 or 0x5686 or 0x5611 or 0x561B or 0x9000 or 0x9018 or 0x901A
        or CharacterArcanaPresetMessage.ListOpcode or CharacterArcanaPresetMessage.UpdateOpcode or CharacterArcanaPresetMessage.SwitchOpcode;

    /// <summary>Called under the shared dispatch gate; this method has no callbacks or capture of its own.</summary>
    private bool ProcessOwnCombatMessage(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        if (!IsCombatOpcode(opcode)) return false;
        var own = _combatOwnQualified && _identityStream == stream ? _ownCharacter : null;
        if (own is null) RefineGearCarry(stream, opcode, message, at);
        // A spent-point update never grants its own authority or supplies a provisional login
        // baseline. Only the complete current Own establishes the matching bonus map and epoch.
        if (opcode is 0xE22E or 0xE228 or 0xE22B or 0xE503 or 0x8D00 or 0x5686 or 0x5676 or 0x9018 or 0x901A
            or CharacterArcanaPresetMessage.UpdateOpcode or CharacterArcanaPresetMessage.SwitchOpcode && own is null) return false;
        // Observed login order: Entry -> titles/achievements/boards/inventory -> Prepare -> pets -> Own.
        // These prefixes remain provisional, bounded and transport-bound until a matching full Own.
        var pending = own is null && _entryCandidate is { } candidate && candidate.Stream == stream
            && at >= candidate.StartedAt && (candidate.Prepared && candidate.PreparedAt is { } prepared && at >= prepared
                || !candidate.Prepared && opcode is 0x5672 or 0x5679 or 0x5683 or 0xE226 or 0x5611 or 0x5684 or 0x561B
                    or CharacterArcanaPresetMessage.ListOpcode)
            ? candidate : null;
        // A full login list has no owner field. Like the wallet baseline, bind it only
        // through a matching entry transaction, never to the previous live character.
        if (pending is null && (IsLoginList(opcode) || opcode is 0xE226 or CharacterArcanaPresetMessage.ListOpcode && AccompaniesLoginLists(stream, at)))
        {
            if (_entryCandidate != null || _identityStream != null && _identityStream != stream) return false;
            HoldLoginList(stream, opcode, message, at);
            if (!IsLoginScore(stream, at)) return false;
            var before = _scoreChange!.Value.Before;
            _combatSnapshot = _combatSnapshot with { CurrentCombatScore = before, Sequence = ++_progressSequence,
                RevokedCombatScore = _combatSnapshot.Character is { } bound ? (bound, before) : null };
            _scoreChange = null;
            return true;
        }
        if (opcode == 0x3656 && AccompaniesLoginLists(stream, at)) return false;
        if (pending is null && RefineLoginList(stream, opcode, message, at)) return false;
        if (own is null && pending is null) return false;
        if (own is not null && own.ObservedAt is { } entered && at < entered) return false;
        var snapshot = pending?.Combat ?? _combatSnapshot;
        if (pending is not null)
        {
            pending.CombatMessages++;
            pending.CombatBytes += message.Length;
            if (pending.CombatMessages > 64 || pending.CombatBytes > MaximumCombatEntryBytes)
            {
                pending.Combat = RejectAllCombat(snapshot); return true;
            }
            // A change alone cannot complete a domain. Achievement and inventory changes are
            // absolute, fully read records and may refine their already observed provisional list.
            // Stat updates carry an entity and do not acquire authority before the full Own.
            if (opcode is 0x364A or 0x3656)
            {
                pending.Combat = snapshot.Stats.Value is not null ? RejectCombatDomain(snapshot, opcode) : snapshot;
                return true;
            }
            if (opcode is not (0x5684 or 0x561B) && !pending.CombatSources.Add(opcode))
            {
                pending.Combat = RejectCombatDomain(snapshot, opcode); return true;
            }
        }
        var sequence = ++_progressSequence;
        var next = ApplyCombatMessage(snapshot, own, opcode, message, at, sequence);
        if (ReferenceEquals(next, snapshot)) return false;
        if (opcode == 0x3656)
            _scoreChange = (stream, at, IsLoginScore(stream, at) ? _scoreChange!.Value.Before : snapshot.CurrentCombatScore);
        if (pending is not null) pending.Combat = next;
        else
        {
            if (opcode == 0xE22E)
                _pointChange = snapshot.DaevanionPoints is { IsFresh: true, Value: { } old } && next.DaevanionPoints is { IsFresh: true, Value: { } now }
                    ? (stream, at, old.Used, now.Used) : null;
            if (opcode is 0xE228 or 0xE22B && NodeScore(stream, message, at, next.CurrentCombatScore) is { } nodeScore)
                next = next with { NodeScore = nodeScore };
            RememberTitleOwnership(snapshot.TitleOwnership, next.TitleOwnership, stream);
            _combatSnapshot = next with { Sequence = sequence, ObservedAt = snapshot.ObservedAt is { } previous && previous > at ? previous : at };
            ObserveAchievementChange(snapshot.Achievements, opcode, at);
        }
        return true;
    }

    internal const string RememberedBoards = "own-daevanion-remembered", EmptyBoards = "own-daevanion-empty-pool";

    /// <summary>No spent points of a type prove that its boards hold no node, even without a board list from a login.</summary>
    private static NetworkCharacterCombatSnapshot ProveEmptyBoards(NetworkCharacterCombatSnapshot state, DateTimeOffset at, long sequence)
    {
        if (state.ClassId is not { Length: > 0 } job || state.DaevanionPoints is not { IsFresh: true, Value: { } points } || IsOlder(state.DaevanionBoards, at)) return state;
        bool fresh = state.DaevanionBoards is { IsFresh: true, Value: not null };
        var known = fresh ? state.DaevanionBoards.Value!.Boards : ImmutableDictionary<int, ImmutableHashSet<int>>.Empty;
        var next = known;
        foreach (byte type in points.Used.Where(u => u.Value == 0).Select(u => u.Key))
            foreach (int board in Soulcrest.Core.Daevanion.DaevanionPoints.BoardsOf(job, type))
                if (!next.TryGetValue(board, out var nodes) || nodes.Count > 0) next = next.SetItem(board, []);
        return ReferenceEquals(next, known) ? state : state with { DaevanionBoards = Observed(new CharacterDaevanionState(next), at, sequence,
            fresh ? state.DaevanionBoards.Source : EmptyBoards, NetworkCombatSourceStatus.Partial) };
    }

    public bool ResumeDaevanionBoards(OwnCharacterContext own, IReadOnlyDictionary<byte, ImmutableHashSet<int>> remembered)
    {
        lock (_gate)
        {
            var state = _combatSnapshot;
            if (!ReferenceEquals(state.Character, own) || !_combatOwnQualified || state.ClassId is not { Length: > 0 } job
                || state.DaevanionPoints is not { IsFresh: true, Value: { } points, ObservedAt: { } at }) return false;
            bool fresh = state.DaevanionBoards is { IsFresh: true, Value: not null };
            var boards = fresh ? state.DaevanionBoards.Value!.Boards : ImmutableDictionary<int, ImmutableHashSet<int>>.Empty;
            bool resumed = false;
            foreach (var (type, nodes) in remembered)
            {
                var ids = Soulcrest.Core.Daevanion.DaevanionPoints.BoardsOf(job, type);
                if (ids.Count == 0 || ids.Any(boards.ContainsKey) || nodes.Any(id => Soulcrest.Core.Daevanion.DaevanionPoints.BoardOf(id) is not { } board || !ids.Contains(board))) continue;
                var pool = ids.ToImmutableDictionary(b => b, b => nodes.Where(id => Soulcrest.Core.Daevanion.DaevanionPoints.BoardOf(id) == b).ToImmutableHashSet());
                if (!Soulcrest.Core.Daevanion.DaevanionPoints.Matches(pool, points, ids[0])
                    || pool.Any(b => !Soulcrest.Core.Daevanion.DaevanionPoints.IsConnected(b.Key, b.Value))) continue;
                boards = boards.SetItems(pool);
                resumed = true;
            }
            if (!resumed) return false;
            var sequence = ++_progressSequence;
            if (fresh && state.DaevanionBoards.ObservedAt > at) at = state.DaevanionBoards.ObservedAt.Value;
            _combatSnapshot = state with { Sequence = sequence, DaevanionBoards = Observed(new CharacterDaevanionState(boards), at, sequence,
                RememberedBoards, NetworkCombatSourceStatus.Partial) };
            SafeEvent.Raise(Changed, "Gemerkte Daevanion-Boards");
            return true;
        }
    }

    private static bool IsOlder<T>(NetworkCombatDomain<T> domain, DateTimeOffset at) where T : class =>
        domain.ObservedAt is { } previous && at < previous;

    private NetworkCharacterCombatSnapshot ApplyCombatMessage(NetworkCharacterCombatSnapshot state,
        OwnCharacterContext? own, ushort opcode, byte[] message, DateTimeOffset at, long sequence)
    {
        switch (opcode)
        {
            case 0x3649:
            case 0x364A:
                if (IsOlder(state.Stats, at)) return state;
                var stats = CharacterCombatMessage.TryParseStats(message);
                if (stats is null) return state with { Stats = Conflict(state.Stats) };
                if (stats.EntityKey is { } entity && entity != own?.Identity.EntityKey) return state;
                if (stats.IsComplete) return state with { Stats = Observed(stats.Stats, at, sequence, "own-full-stat-list") };
                if (!state.Stats.IsFresh) return state with { Abnormals = Stale(state.Abnormals) };
                return state with { Stats = Observed((state.Stats.Value ?? ImmutableDictionary<ushort, int>.Empty).SetItems(stats.Stats),
                    at, sequence, "own-stat-update", state.Stats.Status), Abnormals = Stale(state.Abnormals) };
            case 0x8D00:
                // A readable prefix may exclude a clearly foreign entity, but never grants own authority.
                if (CharacterResourceMessage.TryReadEntityKeyPrefix(message) is { } resourceEntity
                    && resourceEntity != own?.Identity.EntityKey) return state;
                var resources = CharacterResourceMessage.TryParseUpdate(message);
                if (resources is null)
                {
                    var invalidHp = IsOlder(state.HpMaximum, at) ? state.HpMaximum : Conflict(state.HpMaximum);
                    var invalidMp = IsOlder(state.MpMaximum, at) ? state.MpMaximum : Conflict(state.MpMaximum);
                    return ReferenceEquals(invalidHp, state.HpMaximum) && ReferenceEquals(invalidMp, state.MpMaximum)
                        ? state : state with { HpMaximum = invalidHp, MpMaximum = invalidMp };
                }
                if (resources.EntityKey != own?.Identity.EntityKey) return state;
                // Each maximum keeps its own fact time. An HP-only update must not refresh MP.
                var hpMaximum = resources.Maximums.MaxHp is { } hp && !IsOlder(state.HpMaximum, at)
                    ? Observed(new NetworkCharacterResourceMaximum(hp), at, sequence, "own-resource-maxima-update") : state.HpMaximum;
                var mpMaximum = resources.Maximums.MaxMp is { } mp && !IsOlder(state.MpMaximum, at)
                    ? Observed(new NetworkCharacterResourceMaximum(mp), at, sequence, "own-resource-maxima-update") : state.MpMaximum;
                return ReferenceEquals(hpMaximum, state.HpMaximum) && ReferenceEquals(mpMaximum, state.MpMaximum)
                    ? state : state with { HpMaximum = hpMaximum, MpMaximum = mpMaximum };
            case 0x3656:
                if (state.ObservedAt is { } scoreAt && at < scoreAt) return state;
                return state with { CurrentCombatScore = CharacterCombatMessage.TryParseCombatScore(message), RevokedCombatScore = null };
            case 0xE226:
                if (IsOlder(state.DaevanionBoards, at)) return state;
                var boards = CharacterCombatMessage.TryParseBoards(message);
                if (boards is null) return state with { DaevanionBoards = Conflict(state.DaevanionBoards) };
                // E226 proves each included board's node set; missing board IDs stay unknown.
                return state with { DaevanionBoards = Observed(boards, at, sequence, "own-daevanion-board-lists", NetworkCombatSourceStatus.Partial) };
            case 0xE228:
            case 0xE22B:
            case 0xE503:
                if (IsOlder(state.DaevanionBoards, at) || state.DaevanionBoards is not { IsFresh: true, Value: { } activated }
                    || CharacterCombatMessage.IsRefusedDaevanionChange(message)) return state;
                bool remembered = state.DaevanionBoards.Source == RememberedBoards;
                var node = CharacterCombatMessage.TryParseDaevanionNode(message);
                var batch = CharacterCombatMessage.TryParseDaevanionBatch(message);
                IReadOnlyList<int> ids = node is null ? batch?.NodeIds ?? [] : [node.NodeId];
                bool bought = node?.Active ?? true;
                if (ids.Count == 0 || Soulcrest.Core.Daevanion.DaevanionPoints.BoardOf(ids[0]) is not { } changedBoard
                    || batch is not null && (batch.BoardId != changedBoard || ids.Any(id => Soulcrest.Core.Daevanion.DaevanionPoints.BoardOf(id) != changedBoard)))
                    return state with { DaevanionBoards = Conflict(state.DaevanionBoards) };
                if (!activated.Boards.TryGetValue(changedBoard, out var nodes))
                {
                    // A list omits boards that were never opened. Only an exact point balance proves such a board empty.
                    if (!bought || !state.DaevanionPoints.IsFresh
                        || !Soulcrest.Core.Daevanion.DaevanionPoints.Matches(activated.Boards.SetItem(changedBoard, [.. ids]), state.DaevanionPoints.Value, changedBoard)) return state;
                    nodes = [];
                }
                var altered = bought ? nodes.Union(ids) : nodes.Except(ids);
                // Only batches of purchases are proven. One that names an active node must mean something else.
                if (batch is not null && altered.Count != nodes.Count + ids.Count) return state with { DaevanionBoards = Conflict(state.DaevanionBoards) };
                // A remembered state may be outdated. A change that is impossible from it proves that. The refund that empties
                // a pool follows its points, which have already emptied the boards.
                bool emptied = !bought && nodes.Count == 0 && Soulcrest.Core.Daevanion.DaevanionPoints.Matches(activated.Boards, state.DaevanionPoints.Value, changedBoard);
                if (remembered && !emptied && (altered.Count == nodes.Count || !Soulcrest.Core.Daevanion.DaevanionPoints.IsConnected(changedBoard, altered)))
                    return state with { DaevanionBoards = Conflict(state.DaevanionBoards) };
                return state with { DaevanionBoards = Observed(new CharacterDaevanionState(activated.Boards.SetItem(changedBoard, altered)),
                    at, sequence, remembered ? RememberedBoards : "own-daevanion-node-update", state.DaevanionBoards.Status) };
            case 0xE22E:
                if (IsOlder(state.DaevanionPoints, at)) return state;
                var used = CharacterCombatMessage.TryParseUsedDaevanionPoints(message);
                if (used is null) return state with { DaevanionPoints = Conflict(state.DaevanionPoints) };
                if (!state.DaevanionPoints.IsFresh || state.DaevanionPoints.Value is not { } points) return state;
                // Same qualified own generation only. Preserve its independently observed bonus
                // values; spent values cannot establish Free, Total or a new bonus-point source.
                return ProveEmptyBoards(state with { DaevanionPoints = Observed(points with { Used = used.Used }, at, sequence,
                    "own-used-daevanion-point-map", state.DaevanionPoints.Status) }, at, sequence);
            case 0x5672:
                if (IsOlder(state.WingOwnership, at)) return state;
                var wings = CharacterWingMessage.TryParseList(message);
                return state with { WingOwnership = wings is null ? Conflict(state.WingOwnership)
                    : Observed(wings, at, sequence, "own-wing-ownership-list") };
            case 0x5676:
                if (own is null || IsOlder(state.EquippedWing, at)) return state;
                // A readable foreign prefix must not invalidate the own domain, including malformed tails.
                if (CharacterWingMessage.TryReadEntityKeyPrefix(message) is { } wingEntity
                    && wingEntity != own.Identity.EntityKey) return state;
                var wingChange = CharacterWingMessage.TryParseChange(message);
                if (wingChange is null) return state with { EquippedWing = Conflict(state.EquippedWing) };
                if (wingChange.EntityKey != own.Identity.EntityKey) return state;
                var currentWing = state.EquippedWing.IsFresh ? state.EquippedWing.Value : null;
                // A cosmetic change carries no evidence about the stat-bearing wing. A stat-wing
                // change carries no enhancement level; never attach the previous wing's level.
                var changedWing = wingChange.IsWingSkin
                    ? new CharacterWingEquipment(currentWing?.WingId, currentWing?.EnchantLevel, wingChange.WingId)
                    : new CharacterWingEquipment(wingChange.WingId,
                        currentWing?.WingId == wingChange.WingId ? currentWing.EnchantLevel : null, currentWing?.SkinId);
                return state with { EquippedWing = Observed(changedWing, at, sequence, "own-wing-change",
                    changedWing.WingId is not null ? NetworkCombatSourceStatus.Complete : NetworkCombatSourceStatus.Partial) };
            case 0x5679:
                if (IsOlder(state.Titles, at)) return state;
                var titles = CharacterCombatMessage.TryParseTitles(message);
                return state with
                {
                    Titles = titles is null ? Conflict(state.Titles) : Observed(titles, at, sequence, "own-title-list"),
                    TitleOwnership = IsOlder(state.TitleOwnership, at) ? state.TitleOwnership : titles is null
                        ? Conflict(state.TitleOwnership) : Observed(titles.OwnedTitleIds, at, sequence, "own-title-ownership-list")
                };
            case 0x5683:
            case 0x5684:
                if (IsOlder(state.Achievements, at)) return state;
                var achievements = CharacterCombatMessage.TryParseAchievements(message);
                if (achievements is null) return state with { Achievements = Conflict(state.Achievements) };
                if (opcode == 0x5683) return state with { Achievements = Observed(achievements, at, sequence, "own-achievement-list") };
                if (!state.Achievements.IsFresh || state.Achievements.Value is not { } existingAchievements)
                {
                    // A current fully bound Own gives absolute rows their own authority. Start a
                    // partial source from only this patch; stale rows and reward groups stay stale.
                    // Provisional login updates still need their already received full list.
                    if (own is null || achievements.Achievements.IsEmpty) return state;
                    return state with { Achievements = Observed(new CharacterAchievementState(
                        achievements.Achievements, ImmutableDictionary<int, ImmutableArray<bool>>.Empty),
                        at, sequence, "own-achievement-update", NetworkCombatSourceStatus.Partial) };
                }
                return state with { Achievements = Observed(existingAchievements with
                { Achievements = existingAchievements.Achievements.SetItems(achievements.Achievements) },
                    at, sequence, "own-achievement-update", state.Achievements.Status) };
            case 0x5686:
                // Controlled tier-II/full-list and independent level-stage observations qualify
                // a shared individual prefix ABI for these explicit no-reset chains only.
                // An ACK supplies no baseline, counter, time, group or availability fact.
                if (own is null || IsOlder(state.Achievements, at) || !state.Achievements.IsFresh
                    || state.Achievements.Status is not (NetworkCombatSourceStatus.Complete or NetworkCombatSourceStatus.Partial)
                    || state.Achievements.Value is not { } rewardedAchievements) return state;
                var reward = CharacterCombatMessage.TryParseAchievementReward(message);
                if (reward is null || !_achievementRewardScopes.Allows(reward.AchievementId, reward.RewardedStep)
                    || !rewardedAchievements.Achievements.TryGetValue(reward.AchievementId, out var rewardedRow)
                    || reward.RewardedStep <= rewardedRow.RewardedStep) return state;
                return state with { Achievements = Observed(rewardedAchievements with
                { Achievements = rewardedAchievements.Achievements.SetItem(reward.AchievementId,
                    rewardedRow with { RewardedStep = reward.RewardedStep }) },
                    at, sequence, "own-achievement-reward", state.Achievements.Status) };
            case 0x5611:
                if (IsOlder(state.Equipment, at)) return state;
                var inventory = CurrencyInventoryMessage.TryParseList(message);
                if (inventory is not null && inventory.AllItems.Where(item => item.Container == 11 && item.Equipment is not null)
                    .GroupBy(item => item.InstanceKey).Any(group => group.Count() > 1))
                    return state with { Equipment = Conflict(state.Equipment) };
                return state with { Equipment = inventory is null ? Conflict(state.Equipment) :
                    Observed(new CharacterEquipmentState(inventory.AllItems.Where(item => item.Container == 11 && item.Equipment is not null)
                        .Select(item => new CharacterEquipmentItem(item.ItemId, item.Equipment!) { InstanceKey = item.InstanceKey }).ToImmutableArray())
                        { StoredArcana = inventory.AllItems.Where(IsStoredArcana)
                            .Select(item => new CharacterEquipmentItem(item.ItemId, item.Equipment!) { InstanceKey = item.InstanceKey }).ToImmutableArray() },
                        at, sequence, "own-observed-equipped-inventory", NetworkCombatSourceStatus.Partial) };
            case 0x561B:
                if (IsOlder(state.Equipment, at)) return state;
                var changes = CurrencyInventoryMessage.TryParseChanges(message);
                if (changes is null) return state with { Equipment = Conflict(state.Equipment) };
                if (!state.Equipment.IsFresh || state.Equipment.Value is not { } currentGear) return state;
                // A preset report newer than the gear still waits for one later message.
                if (!(state.ArcanaPresets.ObservedAt > state.Equipment.ObservedAt) &&
                    !ConcernsGear(currentGear, changes.AllChanges.Select(change => change.Item))) return state;
                var items = currentGear.Items.ToList();
                var stored = currentGear.StoredArcana.ToList();
                foreach (var change in changes.AllChanges)
                {
                    items.RemoveAll(item => item.InstanceKey == change.Item.InstanceKey);
                    stored.RemoveAll(item => item.InstanceKey == change.Item.InstanceKey);
                    if (change.ModificationType != 2 && change.Item is { Container: 11, Equipment: { } detail } item)
                        items.Add(new(item.ItemId, detail) { InstanceKey = item.InstanceKey });
                    else if (change.ModificationType != 2 && IsStoredArcana(change.Item))
                        stored.Add(new(change.Item.ItemId, change.Item.Equipment!) { InstanceKey = change.Item.InstanceKey });
                }
                return state with { Equipment = Observed(new CharacterEquipmentState(items.ToImmutableArray()) { StoredArcana = stored.ToImmutableArray() },
                    at, sequence, "own-equipped-inventory-update", state.Equipment.Status) };
            case CharacterArcanaPresetMessage.ListOpcode:
                if (IsOlder(state.ArcanaPresets, at)) return state;
                var presets = CharacterArcanaPresetMessage.TryParseList(message);
                return state with { ArcanaPresets = presets is null ? Conflict(state.ArcanaPresets)
                    : Observed(presets, at, sequence, "own-arcana-preset-list") };
            case CharacterArcanaPresetMessage.UpdateOpcode:
            case CharacterArcanaPresetMessage.SwitchOpcode:
                // Neither message names an owner or lists every set, so both only refine the current login list. An unread
                // form may concern the gear presets; the comparison with the worn cards catches a missed change.
                if (IsOlder(state.ArcanaPresets, at) || state.ArcanaPresets is not { IsFresh: true, Value: { } known }) return state;
                var refinedPresets = opcode == CharacterArcanaPresetMessage.SwitchOpcode
                    ? CharacterArcanaPresetMessage.TryParseSwitch(message) is { } active ? known with { Active = active } : null
                    : CharacterArcanaPresetMessage.TryParseUpdate(message) is { } edited
                        // An empty row set names no slot. Only a set that could just have lost its last card becomes empty.
                        && (edited.Cards.Count > 0 || known.Cards(edited.Set).Count <= 1)
                        ? known with { Sets = known.Sets.SetItem(edited.Set, edited.Cards) } : null;
                return refinedPresets is null ? state
                    : state with { ArcanaPresets = Observed(refinedPresets, at, sequence, "own-arcana-preset-update") };
            case 0x9000:
                if (IsOlder(state.Pets, at)) return state;
                var pets = PetProgressMessage.TryParseSnapshot(message);
                return state with { Pets = pets is null ? Conflict(state.Pets) : Observed(pets, at, sequence, "own-pet-genus-list") };
            case 0x901A:
                // This reply has no actor key. It can refine only the fresh, complete
                // own-bound list on the current transport; it cannot restore a gap or entry.
                if (IsOlder(state.Pets, at) || state.Pets is not { IsFresh: true, Status: NetworkCombatSourceStatus.Complete,
                        Value: { } baseline } || state.Pets.Source is not ("own-pet-genus-list" or "own-pet-genus-lock-update" or "own-pet-genus-roll-update")) return state;
                var locked = CharacterGenusMessage.TryParseSlotLock(message);
                if (locked is null) return state with { Pets = Conflict(state.Pets) };
                var matchingBoards = baseline.GenusBoards.Where(pair => pair.Value.CreatureType == locked.CreatureType).Take(2).ToArray();
                if (matchingBoards.Length != 1) return state with { Pets = Conflict(state.Pets) };
                var board = matchingBoards[0].Value;
                if (!board.Panels.TryGetValue(locked.Panel, out var panel)
                    || panel.Count(slot => slot.Slot == locked.Slot) != 1)
                    return state with { Pets = Conflict(state.Pets) };
                var changed = panel.Select(slot => slot.Slot == locked.Slot ? slot with { IsLocked = locked.IsLocked } : slot).ToImmutableArray();
                var refined = baseline with { GenusBoards = baseline.GenusBoards.SetItem(matchingBoards[0].Key,
                    board with { Panels = board.Panels.SetItem(locked.Panel, changed) }) };
                return state with { Pets = Observed(refined, at, sequence, "own-pet-genus-lock-update") };
            case 0x9018:
                if (IsOlder(state.Pets, at) || state.Pets is not { IsFresh: true, Status: NetworkCombatSourceStatus.Complete,
                        Value: { } rollBaseline } || state.Pets.Source is not ("own-pet-genus-list" or "own-pet-genus-lock-update" or "own-pet-genus-roll-update")) return state;
                var roll = CharacterGenusMessage.TryParseRoll(message);
                if (roll is null) return state with { Pets = Conflict(state.Pets) };
                var matchingRollBoards = rollBaseline.GenusBoards.Where(pair => pair.Value.CreatureType == roll.CreatureType).Take(2).ToArray();
                if (matchingRollBoards.Length != 1) return state with { Pets = Conflict(state.Pets) };
                var rollBoard = matchingRollBoards[0].Value;
                if (!rollBoard.Panels.TryGetValue(roll.Panel, out var rolledPanel)
                    || roll.Slots.Any(change => rolledPanel.Count(slot => slot.Slot == change.Slot) != 1))
                    return state with { Pets = Conflict(state.Pets) };
                var replacements = roll.Slots.ToDictionary(slot => slot.Slot);
                var rolled = rolledPanel.Select(slot => replacements.GetValueOrDefault(slot.Slot, slot)).ToImmutableArray();
                // A reply for another panel proves that the old selected-panel fact cannot
                // safely stand for the currently applied bonuses. It does not prove the new
                // panel is equipped: preview, roll target and applied panel are distinct.
                var rolledState = rollBaseline with
                { LastGenusRoll = (roll.CreatureType, roll.Panel),
                    SelectedGenusPanel = rollBaseline.SelectedGenusPanel == roll.Panel ? rollBaseline.SelectedGenusPanel : null,
                    GenusBoards = rollBaseline.GenusBoards.SetItem(matchingRollBoards[0].Key,
                    rollBoard with { Level = roll.Level, Experience = roll.Experience,
                        Panels = rollBoard.Panels.SetItem(roll.Panel, rolled) }) };
                return state with { Pets = Observed(rolledState, at, sequence, "own-pet-genus-roll-update") };
            default: return state;
        }
    }

    /// <summary>Loot and consumables change the inventory all the time; only worn pieces and Arcana cards are read again.</summary>
    internal static bool ConcernsGear(CharacterEquipmentState gear, IEnumerable<CurrencyInventoryItem> changed) => changed.Any(item =>
        item is { Container: 11, Equipment: not null } || IsStoredArcana(item) ||
        gear.Items.Any(known => known.InstanceKey == item.InstanceKey) || gear.StoredArcana.Any(known => known.InstanceKey == item.InstanceKey));

    private static bool IsStoredArcana(CurrencyInventoryItem item) =>
        item is { Container: 14, Equipment: not null, ItemId: >= 810100000 and < 810700000 };

    private static NetworkCharacterCombatSnapshot RejectCombatDomain(NetworkCharacterCombatSnapshot state, ushort opcode) => opcode switch
    {
        0x3649 or 0x364A => state with { Stats = Conflict(state.Stats) },
        0xE226 => state with { DaevanionBoards = Conflict(state.DaevanionBoards) },
        0x5672 => state with { WingOwnership = Conflict(state.WingOwnership) },
        0x5676 => state with { EquippedWing = Conflict(state.EquippedWing) },
        0x5679 => state with { Titles = Conflict(state.Titles), TitleOwnership = Conflict(state.TitleOwnership) },
        0x5683 or 0x5684 => state with { Achievements = Conflict(state.Achievements) },
        0x5611 or 0x561B => state with { Equipment = Conflict(state.Equipment) },
        CharacterArcanaPresetMessage.ListOpcode => state with { ArcanaPresets = Conflict(state.ArcanaPresets) },
        0x9000 => state with { Pets = Conflict(state.Pets) },
        _ => state
    };

    private static NetworkCharacterCombatSnapshot RejectAllCombat(NetworkCharacterCombatSnapshot state) => state with
    {
        Stats = Conflict(state.Stats), DaevanionBoards = Conflict(state.DaevanionBoards), Titles = Conflict(state.Titles),
        TitleOwnership = Conflict(state.TitleOwnership), WingOwnership = Conflict(state.WingOwnership), EquippedWing = Conflict(state.EquippedWing),
        Achievements = Conflict(state.Achievements), Equipment = Conflict(state.Equipment), Pets = Conflict(state.Pets),
        ArcanaPresets = Conflict(state.ArcanaPresets)
    };
}
