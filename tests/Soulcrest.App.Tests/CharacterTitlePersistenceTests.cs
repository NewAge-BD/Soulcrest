using Soulcrest.Core.Combat;
using System.Collections.Immutable;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class CharacterTitlePersistenceTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 6, 12, 0, 0, TimeSpan.Zero);
    private const string TitleSource = "own-title-ownership-list";

    [Fact]
    public void CompleteOwnListPersistsDistinctNativeIdsAndReloadsOnlyAsHistory()
    {
        using var fixture = new Fixture();
        fixture.Login(101, 7, [8001, 8002]);
        var first = Assert.IsType<ProfileTitleSnapshot>(fixture.State.SavedTitles);
        Assert.Equal(fixture.Exploration.ActiveId, first.ProfileId);
        Assert.True(first.OwnedTitleIds.SetEquals([8001, 8002]));
        Assert.Equal(At, first.ObservedAt); Assert.Equal(TitleSource, first.Source);
        var reloaded = new ExplorationService(fixture.Path, []);
        var saved = Assert.IsType<ProfileTitleSnapshot>(reloaded.TryGetSavedTitles());
        Assert.Equal(first.ProfileId, saved.ProfileId);
        Assert.Equal(first.ObservedAt, saved.ObservedAt); Assert.Equal(first.Source, saved.Source);
        Assert.True(first.OwnedTitleIds.SetEquals(saved.OwnedTitleIds));
        using var source = new Source { Running = false };
        using var skills = new OwnSkillStateService(source, reloaded);
        using var state = new CharacterCombatStateService(source, skills, reloaded);
        Assert.Equal(saved.ProfileId, state.SavedTitles!.ProfileId);
        Assert.True(saved.OwnedTitleIds.SetEquals(state.SavedTitles!.OwnedTitleIds));
        Assert.False(state.Snapshot.IsFresh);
        Assert.Null(state.Snapshot.TitleOwnership.Value);
        Assert.Null(state.Snapshot.Graph);
    }

    [Theory]
    [InlineData(NetworkCombatSourceStatus.Unknown, true)]
    [InlineData(NetworkCombatSourceStatus.Partial, true)]
    [InlineData(NetworkCombatSourceStatus.Stale, true)]
    [InlineData(NetworkCombatSourceStatus.Conflict, true)]
    [InlineData(NetworkCombatSourceStatus.Complete, false)]
    public void IncompleteOrInvalidatedSourcesNeverEraseSavedOwnership(NetworkCombatSourceStatus status, bool fresh)
    {
        using var fixture = new Fixture(); fixture.Login(101, 7, [8001, 8002]);
        var before = File.ReadAllText(fixture.Path);
        fixture.Publish(fixture.Source.CombatSnapshot.TitleOwnership with
        {
            Value = ImmutableHashSet<int>.Empty, Status = status, IsFresh = fresh, ObservedAt = At.AddSeconds(1)
        });
        Assert.Equal(before, File.ReadAllText(fixture.Path));
        Assert.True(fixture.State.SavedTitles!.OwnedTitleIds.SetEquals([8001, 8002]));
    }

    [Fact]
    public void ConfirmedEmptyListReplacesThePreviousCompleteListAndSurvivesReload()
    {
        using var fixture = new Fixture(); fixture.Login(101, 7, [8001, 8002]);
        var previous = fixture.State.SavedTitles!;
        fixture.Publish(new(ImmutableHashSet<int>.Empty, NetworkCombatSourceStatus.Complete, true,
            At.AddSeconds(1), 2, TitleSource));
        Assert.Empty(fixture.State.SavedTitles!.OwnedTitleIds);
        Assert.Equal(2, previous.OwnedTitleIds.Count);
        var reloaded = new ExplorationService(fixture.Path, []);
        Assert.Empty(reloaded.TryGetSavedTitles()!.OwnedTitleIds);
    }

    [Fact]
    public void OlderOrRepeatedTitleFactsDoNotRewriteTheProfileDuringOtherStatUpdates()
    {
        using var fixture = new Fixture(); fixture.Login(101, 7, [8001]);
        var unchanged = File.ReadAllText(fixture.Path);
        var marker = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(fixture.Path, marker);
        var changes = 0; fixture.Exploration.Changed += () => changes++;
        fixture.Publish(fixture.Source.CombatSnapshot.TitleOwnership);
        fixture.Publish(new(ImmutableHashSet.Create(9999), NetworkCombatSourceStatus.Complete, true,
            At.AddSeconds(-1), 0, TitleSource));
        Assert.Equal(0, changes);
        Assert.Equal(marker, File.GetLastWriteTimeUtc(fixture.Path));
        Assert.Equal(unchanged, File.ReadAllText(fixture.Path));
        Assert.True(fixture.State.SavedTitles!.OwnedTitleIds.SetEquals([8001]));
    }

    [Fact]
    public void CharacterProfilesKeepSeparateListsAndAnotherSavedProfileCanBeViewedWhileLoggedIn()
    {
        using var fixture = new Fixture(); fixture.Login(101, 7, [8001]);
        var first = fixture.Exploration.ActiveId;
        fixture.Login(102, 8, [9001, 9002]);
        var second = fixture.Exploration.ActiveId;
        Assert.NotEqual(first, second);
        Assert.Null(fixture.State.SelectedProfile);
        fixture.Exploration.Select(first);
        // User request 2026-12-22: only the viewed page changes, the live source stays with its own character.
        Assert.Equal(first, fixture.State.SavedTitles!.ProfileId);
        Assert.Equal(first, fixture.State.SelectedProfile);
        Assert.Equal(second, fixture.State.LiveProfile);
        Assert.False(fixture.State.ViewSnapshot.IsFresh);
        Assert.Equal(second, fixture.State.Snapshot.ProfileId);
        fixture.Exploration.Select(second);
        Assert.Null(fixture.State.SelectedProfile);
        Assert.Equal(second, fixture.State.ViewSnapshot.ProfileId);
        fixture.Exploration.Select(first);
        fixture.Login(102, 9, [9001, 9002]);
        Assert.Equal(second, fixture.Exploration.ActiveId);
        Assert.Equal(second, fixture.State.SavedTitles!.ProfileId);
        fixture.Exploration.Select(first);
        Assert.True(fixture.Exploration.TryGetSavedTitles(second)!.OwnedTitleIds.SetEquals([9001, 9002]));
        fixture.Exploration.Select(second);
        Assert.True(fixture.State.SavedTitles!.OwnedTitleIds.SetEquals([9001, 9002]));
        Assert.True(fixture.Exploration.TryGetSavedTitles(first)!.OwnedTitleIds.SetEquals([8001]));
        fixture.Exploration.Select(first);
        fixture.Source.Running = false; fixture.Source.Raise();
        Assert.Equal(first, fixture.State.SavedTitles!.ProfileId);
        var changes = 0; fixture.State.Changed += () => changes++;
        fixture.Exploration.Select(second);
        Assert.True(changes > 0);
        Assert.Equal(second, fixture.State.SavedTitles!.ProfileId);
        Assert.False(fixture.State.Snapshot.IsFresh);
        fixture.Exploration.Add("Synthetic unsampled character");
        Assert.Null(fixture.State.SavedTitles);
        Assert.Null(fixture.Exploration.TryGetSavedTitles());
        Assert.True(fixture.Exploration.TryGetSavedTitles(first)!.OwnedTitleIds.SetEquals([8001]));
    }

    [Fact]
    public void LostBindingForeignProfilesAndUnqualifiedSourcesCannotReceiveACompleteList()
    {
        using var fixture = new Fixture(); fixture.Login(101, 7, [8001]);
        var own = fixture.Source.CombatSnapshot.Character!;
        var profileId = fixture.Exploration.ActiveId;
        var domain = new NetworkCombatDomain<ImmutableHashSet<int>>(ImmutableHashSet.Create(9001),
            NetworkCombatSourceStatus.Complete, true, At.AddSeconds(1), 2, TitleSource);
        Assert.False(fixture.Exploration.ApplyNetworkTitleOwnership(own, "unrelated-local-profile", domain));
        Assert.False(fixture.Exploration.ApplyNetworkTitleOwnership(own with { Generation = 6 }, profileId, domain));
        Assert.False(fixture.Exploration.ApplyNetworkTitleOwnership(own with { Identity = own.Identity with { EntityKey = 301 } }, profileId, domain));
        Assert.False(fixture.Exploration.ApplyNetworkTitleOwnership(own, profileId, domain with { Source = "catalog" }));
        Assert.False(fixture.Exploration.ApplyNetworkTitleOwnership(own, profileId, domain with { Value = ImmutableHashSet.Create(0) }));
        fixture.Exploration.MarkNetworkStale();
        Assert.False(fixture.Exploration.ApplyNetworkTitleOwnership(own, profileId, domain));
        fixture.Publish(domain);
        Assert.False(fixture.State.Snapshot.IsFresh);
        Assert.True(fixture.Exploration.TryGetSavedTitles(profileId)!.OwnedTitleIds.SetEquals([8001]));
    }

    [Fact]
    public void BindingAndSourceChangesDuringHistoricalReadsReturnNoPreviousOwnHistory()
    {
        using var fixture = new Fixture(); fixture.Login(101, 7, [8001]);
        var reads = 0;
        fixture.Source.ReadCombat = () =>
        {
            if (++reads == 3) fixture.Source.Running = false;
        };
        Assert.Null(fixture.State.SavedTitles);
        fixture.Source.ReadCombat = null;
        Assert.NotNull(fixture.State.SavedTitles); // Selected historical profile is still available offline.
    }

    [Fact]
    public void MismatchedCombatGenerationCannotPersistAnotherOwnershipList()
    {
        using var fixture = new Fixture(); fixture.Login(101, 7, [8001]);
        fixture.Source.CombatSnapshot = fixture.Source.CombatSnapshot with
        {
            Generation = 8, Sequence = 2,
            TitleOwnership = new(ImmutableHashSet.Create(9001), NetworkCombatSourceStatus.Complete,
                true, At.AddSeconds(1), 2, TitleSource)
        };
        fixture.Source.Raise();
        Assert.True(fixture.State.SavedTitles!.OwnedTitleIds.SetEquals([8001]));
    }

    [Fact]
    public void LegacyProfilesWithoutTheOptionalHistoryStayUnknownAndCallbacksRunAfterTheProfileLock()
    {
        using var fixture = new Fixture(legacy: true);
        Assert.Null(fixture.State.SavedTitles);
        var callbacksReadWithoutLock = true;
        fixture.Exploration.Changed += () =>
        {
            var read = Task.Run(() => fixture.Exploration.TryGetSavedTitles());
            callbacksReadWithoutLock &= read.Wait(TimeSpan.FromSeconds(5));
        };
        fixture.Login(101, 7, [8001]);
        Assert.True(callbacksReadWithoutLock);
        Assert.NotNull(fixture.State.SavedTitles);
    }

    [Fact]
    public void GearFollowsConfirmedLoginEvenBetweenCharactersOfSameClass()
    {
        using var f = new Fixture();
        f.Login(101, 7, []);
        var first = f.State.Snapshot;
        var firstId = first.ProfileId!;
        void Equip(int itemId)
        {
            var item = new CharacterEquipmentItem(itemId, new(10, 0, 0, 0, 0, 75, false, 1,
                [], 0, [], [], [], [], [], [], [], [], 0)) { InstanceKey = 123 };
            f.Source.CombatSnapshot = f.Source.CombatSnapshot with
            {
                Equipment = new(new([item]), NetworkCombatSourceStatus.Partial, true, At, 2, "own-observed-equipped-inventory")
            };
            f.Source.Raise();
        }
        Equip(110730105);
        Assert.Equal(110730105, Assert.Single(f.State.ReadGear(f.State.Snapshot)).ItemId);
        f.Login(102, 8, []);
        Assert.Empty(f.State.ReadGear(first));
        Assert.Empty(f.State.ReadGear(f.State.Snapshot));
        Equip(110430048); // Ranger weapon cannot belong to this Cleric.
        Assert.Empty(f.State.ReadGear(f.State.Snapshot));
        Equip(110730046);
        var secondId = f.State.Snapshot.ProfileId!;
        Assert.NotEqual(firstId, secondId);
        f.Login(101, 9, []);
        Assert.Equal(110730105, Assert.Single(f.State.ReadGear(f.State.Snapshot)).ItemId);
        var reloaded = new ExplorationService(f.Path, []);
        Assert.Equal(110730105, Assert.Single(reloaded.SavedGear(firstId)!.Items).ItemId);
        var second = Assert.Single(reloaded.SavedGear(secondId)!.Items);
        Assert.Equal(110730046, second.ItemId);
        Assert.Equal(0, second.InstanceKey);
    }

    [Fact]
    public void WornArcanaIsSavedPerProfileAndStaysOutOfTheGearList()
    {
        using var f = new Fixture();
        f.Login(101, 7, []);
        var id = f.State.Snapshot.ProfileId!;
        CharacterEquipmentItem Card(int itemId, byte slot, int skill, byte extra) => new(itemId, new(5, 0, 0, 0, 0, 80, false, slot,
            [], 0, [], [], [], [], [new(skill, 1)], [new(skill, extra)], [], [], 0)) { InstanceKey = slot };
        void Equip(params CharacterEquipmentItem[] items)
        {
            f.Source.CombatSnapshot = f.Source.CombatSnapshot with
            {
                Equipment = new(new([.. items]), NetworkCombatSourceStatus.Partial, true, At, 2, "own-equipped-inventory-update")
            };
            f.Source.Raise();
        }
        var mace = new CharacterEquipmentItem(110730105, new(10, 0, 0, 0, 0, 75, false, 1, [], 0, [], [], [], [], [], [], [], [], 0));
        Equip(mace, Card(810130001, 41, 17150000, 3));
        Assert.Equal(110730105, Assert.Single(f.State.ReadGear(f.State.Snapshot)).ItemId);
        Assert.Equal(new ArcanaLine(17150000, 4), Assert.Single(f.Exploration.WornArcana(id, "Cleric")![ArcanaCard.Chalice]));
        Assert.Null(f.Exploration.WornArcana(id, "Ranger"));
        Assert.Null(f.Exploration.WornArcana("unknown", "Cleric"));
        // Only the card changes; the unchanged gear must not suppress the update.
        Equip(mace, Card(810130001, 41, 17010000, 1), Card(810630006, 46, 17060000, 3));
        var worn = new ExplorationService(f.Path, []).WornArcana(id, "Cleric")!;
        Assert.Equal(new ArcanaLine(17010000, 2), Assert.Single(worn[ArcanaCard.Chalice]));
        Assert.Equal(new ArcanaLine(17060000, 4), Assert.Single(worn[ArcanaCard.Scale]));
        // The same skills on a card of another set still update the saved profile.
        Equip(mace, Card(810130002, 41, 17010000, 1), Card(810630006, 46, 17060000, 3));
        var sets = new ExplorationService(f.Path, []).WornArcanaSets(id, "Cleric")!;
        Assert.Equal(("magic", "protection", 2), (sets[ArcanaCard.Chalice], sets[ArcanaCard.Scale], sets.Count));
        Assert.Null(f.Exploration.WornArcanaSets(id, "Ranger"));
        f.Login(102, 8, []);
        Assert.Null(f.Exploration.WornArcana(f.State.Snapshot.ProfileId!, "Cleric"));
    }

    [Fact]
    public void AllArcanaSetsAreSavedPerProfileWithTheProvenActiveOne()
    {
        using var f = new Fixture();
        f.Login(101, 7, []);
        var id = f.State.Snapshot.ProfileId!;
        CharacterEquipmentItem Card(long key, int itemId, byte slot) => new(itemId, new(5, 0, 0, 0, 0, 80, false, slot,
            [], 0, [], [], [], [], [new(17150000, 1)], [], [], [], 0)) { InstanceKey = key };
        void Send(CharacterEquipmentState gear, int gearAt, byte? active, int setsAt)
        {
            var sets = System.Collections.Immutable.ImmutableDictionary<byte, System.Collections.Immutable.ImmutableDictionary<byte, long>>.Empty;
            foreach (var (number, key) in new (byte, long)[] { (1, 11), (2, 12) })
                sets = sets.Add(number, System.Collections.Immutable.ImmutableDictionary<byte, long>.Empty.Add(41, key));
            f.Source.CombatSnapshot = f.Source.CombatSnapshot with
            {
                Equipment = new(gear, NetworkCombatSourceStatus.Partial, true, At.AddSeconds(gearAt), 2, "own-equipped-inventory-update"),
                ArcanaPresets = active is { } set ? new(new(set, sets), NetworkCombatSourceStatus.Complete, true, At.AddSeconds(setsAt), 3, "own-arcana-preset-list")
                    : NetworkCombatDomain<CharacterArcanaPresets>.Unknown
            };
            f.Source.Raise();
        }
        ArcanaLoadouts Saved() => new ExplorationService(f.Path, []).SavedArcanaLoadouts(id, "Cleric")!;
        var first = new CharacterEquipmentState([Card(11, 810130001, 41)]) { StoredArcana = [Card(12, 810130005, 0)] };
        var second = new CharacterEquipmentState([Card(12, 810130005, 41)]) { StoredArcana = [Card(11, 810130001, 0)] };
        var none = new CharacterEquipmentState([]) { StoredArcana = [Card(11, 810130001, 0), Card(12, 810130005, 0)] };

        Send(first, 1, 1, 0);
        Assert.Equal(("vigor", "punishment", 0), (Saved().Sets[1].Sets[ArcanaCard.Chalice], Saved().Sets[2].Sets[ArcanaCard.Chalice], Saved().Sets[3].Occupied));
        // The switch arrives before its cards and must not leave a half state.
        Send(first, 1, 2, 2);
        Assert.Equal(1, Saved().Active);
        Send(second, 3, 2, 2);
        Assert.Equal(2, Saved().Active);
        Send(none, 4, 3, 4);
        Assert.Equal(3, Saved().Active);
        // Without a current list the saved sets stay; changed cards no longer prove the active one.
        Send(none, 5, null, 0);
        Assert.Equal(3, Saved().Active);
        Send(first, 6, null, 0);
        Assert.Null(Saved().Active);
        Assert.Equal(3, Saved().Sets.Count);
        Assert.DoesNotContain("InstanceKey", File.ReadAllText(f.Path));
        // Every owned card reaches the live calculation, also after a restart.
        var live = new ExplorationService(f.Path, []).OwnLiveEquipment(id, "Cleric")!;
        Assert.True(live.AllCards);
        Assert.Equal([("vigor", true), ("punishment", false)], live.Cards.Select(c => (c.Set!, c.Worn)));
        // The upgrade levels are part of the saved character.
        Assert.All(live.Cards, c => Assert.NotNull(c.Enchant));
        Assert.Null(f.Exploration.OwnLiveEquipment(id, "Ranger"));
        Assert.Null(f.Exploration.SavedArcanaLoadouts(id, "Ranger"));
        f.Login(102, 8, []);
        Assert.Null(f.Exploration.SavedArcanaLoadouts(f.State.Snapshot.ProfileId!, "Cleric"));
    }

    [Fact]
    public void OwnedCardsAreOnlyReadAgainWhenTheyWereReportedAgain()
    {
        using var f = new Fixture();
        f.Login(101, 7, []);
        var id = f.State.Snapshot.ProfileId!;
        CharacterEquipmentItem Card(int level) => new(810130001, new(5, 0, 0, 0, 0, 80, false, 41, [], 0, [], [], [], [], [new(17150000, (byte)level)], [], [], [], 0));
        void Report(int level, int at)
        {
            f.Source.CombatSnapshot = f.Source.CombatSnapshot with { Equipment = new(new([Card(level)]), NetworkCombatSourceStatus.Partial, true, At.AddSeconds(at), at, "own-equipped-inventory-update") };
            f.Source.Raise();
        }
        // In combat only other values change.
        void Fight(int sequence)
        {
            for (int i = 0; i < 20; i++)
            {
                f.Source.CombatSnapshot = f.Source.CombatSnapshot with { Sequence = sequence + i };
                f.Source.Raise();
            }
        }
        int start = f.Exploration.GearReads;
        Report(1, 1); Fight(100);
        Assert.Equal(start + 1, f.Exploration.GearReads);
        // The next login lists the same cards; the saved time stays older, but nothing is read again and again.
        Report(1, 2); Fight(200);
        Assert.Equal(start + 2, f.Exploration.GearReads);
        // A real change is still saved.
        Report(2, 3); Fight(300);
        Assert.Equal(start + 3, f.Exploration.GearReads);
        Assert.Equal(2, new ExplorationService(f.Path, []).OwnLiveEquipment(id, "Cleric")!.Cards.Single().Lines.Single().Level);
    }

    [Fact]
    public void OnlyWornPiecesAndArcanaCardsConcernTheGear()
    {
        CharacterEquipmentDetail detail = new(5, 0, 0, 0, 0, 80, false, 41, [], 0, [], [], [], [], [new(17150000, 1)], [], [], [], 0);
        var gear = new CharacterEquipmentState([new(810130001, detail) { InstanceKey = 11 }]) { StoredArcana = [new(810130005, detail) { InstanceKey = 12 }] };
        bool Concerns(long key, int item, byte container, bool equipment) => NetworkLootService.ConcernsGear(gear,
            [new(key, item, 1, container) { Equipment = equipment ? detail : null }]);
        Assert.False(NetworkLootService.ConcernsGear(gear, []));
        Assert.False(Concerns(90, 200000001, 14, false));
        Assert.False(Concerns(91, 120000001, 14, true));
        // A new card, a newly worn piece, and anything that happens to a known one.
        Assert.True(Concerns(92, 810230001, 14, true));
        Assert.True(Concerns(93, 120000001, 11, true));
        Assert.True(Concerns(11, 810130001, 0, false));
        Assert.True(Concerns(12, 810130005, 0, false));
    }

    [Fact]
    public void LiveGearAddsEnhancementLevelsWithoutCountingThemAsSoulbinds()
    {
        using var f = new Fixture(); f.Login(101, 7, []);
        var id = f.State.Snapshot.ProfileId!;
        CharacterEquipmentItem Piece(int itemId, byte slot, int skill, byte level, byte extra) => new(itemId, new(5, 0, 0, 0, 0, 80, false, slot,
            [], 0, [], [], [], [], [new(skill, level)], [new(skill, extra)], [], [], 0));
        f.Source.CombatSnapshot = f.Source.CombatSnapshot with
        {
            Equipment = new(new([Piece(120000003, 3, 17730000, 1, 1), Piece(810130001, 41, 11020000, 1, 0)]),
                NetworkCombatSourceStatus.Partial, true, At.AddSeconds(1), 2, "own-equipped-inventory-update")
        };
        f.Source.Raise();
        // The worn card of another class is unreadable, but its slot stays occupied, also after a restart.
        var live = new ExplorationService(f.Path, []).OwnLiveEquipment(id, "Cleric")!;
        Assert.Equal(2, live.Gear[17730000]);
        Assert.Equal((0, 1), (live.ActiveSoulbinds, live.PassiveSoulbinds));
        Assert.True(Assert.Single(live.Cards).Unread);
        // The enhancement level stays with the piece, so the soulbind slot itself holds only one level.
        var piece = Assert.Single(live.Pieces);
        Assert.Equal(("helm", 17730000, 1), (piece.Key, piece.Slots[0].Skill, piece.Slots[0].Level));
    }

    internal sealed class Fixture : IDisposable
    {
        private readonly string _directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "soulcrest-title-history-" + Guid.NewGuid().ToString("N"));
        internal string Path => System.IO.Path.Combine(_directory, "exploration.json");
        internal Source Source { get; } = new();
        internal ExplorationService Exploration { get; }
        internal OwnSkillStateService Skills { get; }
        internal CharacterCombatStateService State { get; }
        internal Fixture(bool legacy = false)
        {
            Directory.CreateDirectory(_directory);
            if (legacy) File.WriteAllText(Path, "{\"SchemaVersion\":2,\"Active\":\"11111111111111111111111111111111\",\"Characters\":[{\"Id\":\"11111111111111111111111111111111\",\"Name\":\"Character 1\"}]}");
            Exploration = new(Path, []); Skills = new(Source, Exploration); State = new(Source, Skills, Exploration);
        }
        internal void Login(long character, long generation, int[] owned)
        {
            var identity = new OwnCharacterIdentity(character, 501, 300, "Synthetic character " + character) { ClassId = "Cleric" };
            Exploration.BindNetworkContext(new(identity, generation, 1, At));
            var own = new OwnCharacterContext(identity, generation) { ObservedAt = At };
            Source.CombatSnapshot = new() { Character = own, Generation = generation, Sequence = 1, ClassId = "Cleric",
                TitleOwnership = new(owned.ToImmutableHashSet(), NetworkCombatSourceStatus.Complete, true, At, 1, TitleSource) };
            Source.Raise();
        }
        internal void Publish(NetworkCombatDomain<ImmutableHashSet<int>> ownership)
        {
            Source.CombatSnapshot = Source.CombatSnapshot with { Sequence = Source.CombatSnapshot.Sequence + 1, TitleOwnership = ownership };
            Source.Raise();
        }
        public void Dispose() { State.Dispose(); Skills.Dispose(); Source.Dispose(); Directory.Delete(_directory, true); }
    }

    internal sealed class Source : INetworkCharacterCombatSource, INetworkSkillSource, IDisposable
    {
        private NetworkCharacterCombatSnapshot _snapshot = NetworkCharacterCombatSnapshot.Empty;
        internal Action? ReadCombat { get; set; }
        public bool Running { get; set; } = true;
        public NetworkCharacterCombatSnapshot CombatSnapshot { get { ReadCombat?.Invoke(); return _snapshot; } set => _snapshot = value; }
        public NetworkSkillSnapshot SkillSnapshot { get; set; } = NetworkSkillSnapshot.Empty;
        public event Action? Changed;
        public event Action? OwnCharacterChanged { add { } remove { } }
        internal void Raise() => Changed?.Invoke();
        public void Dispose() { }
    }
}
