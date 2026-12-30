using System.Collections.Immutable;
using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class CharacterCombatStateTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DisplayProjectionUpdatesSynchronouslyWithSeparateOwnMaximaAndRemainsImmutable()
    {
        using var fixture = new Fixture(); fixture.Publish();
        var current = fixture.Source.CombatSnapshot;
        fixture.Source.CombatSnapshot = current with
        {
            Sequence = 2,
            Stats = new(ImmutableDictionary<ushort, int>.Empty.Add(193, 1000).Add(196, 500).Add(199, 200).Add(197, 2500),
                NetworkCombatSourceStatus.Complete, true, At, 2, "own-full-stat-list"),
            HpMaximum = new(new(1050), NetworkCombatSourceStatus.Complete, true, At, 2, "own-entry-resource-maxima"),
            MpMaximum = new(new(250), NetworkCombatSourceStatus.Complete, true, At, 2, "own-entry-resource-maxima")
        };
        fixture.Source.Raise();
        var before = fixture.Character.Snapshot;
        var hp = before.DisplayStats.Rows.Single(row => row.Id == "HPMax");
        Assert.Equal(1050m, hp.Value); Assert.Equal(1050m, hp.ForwardValue);
        Assert.Equal(CharacterDisplayStatQualification.NativeDirect, hp.Qualification);
        Assert.Equal(250m, before.DisplayStats.Rows.Single(row => row.Id == "MPMax").Value);
        fixture.Source.CombatSnapshot = fixture.Source.CombatSnapshot with
        {
            Sequence = 3,
            HpMaximum = new(new(1049), NetworkCombatSourceStatus.Complete, true, At.AddSeconds(1), 3, "own-resource-maxima-update")
        };
        fixture.Source.Raise();
        var changed = fixture.Character.Snapshot.DisplayStats;
        hp = changed.Rows.Single(row => row.Id == "HPMax");
        Assert.Equal(1049m, hp.Value); Assert.Equal(1050m, hp.ForwardValue);
        Assert.Equal(CombatKnowledgeStatus.Conflict, hp.ComparisonStatus);
        Assert.Equal(At.AddSeconds(1), hp.ObservedAt);
        Assert.Equal(At, changed.Rows.Single(row => row.Id == "MPMax").ObservedAt);
        Assert.Equal(1050m, before.DisplayStats.Rows.Single(row => row.Id == "HPMax").Value);
        fixture.Bound = false; fixture.Source.Raise();
        Assert.False(fixture.Character.Snapshot.IsFresh);
        Assert.All(fixture.Character.Snapshot.DisplayStats.Rows, row => Assert.Null(row.Value));
    }

    [Theory]
    [InlineData("own-full-stat-list", true, true)]
    [InlineData("own-stat-update", true, true)]
    [InlineData("own-stat-update", false, false)]
    [InlineData("own-entry-stat-subset", true, false)]
    public void StatsLeftOutOfACompleteOwnListCountAsZero(string source, bool complete, bool zero)
    {
        using var fixture = new Fixture(); fixture.Publish();
        fixture.Source.CombatSnapshot = fixture.Source.CombatSnapshot with
        {
            Sequence = 2,
            Stats = new(ImmutableDictionary<ushort, int>.Empty.Add(158, 100),
                complete ? NetworkCombatSourceStatus.Complete : NetworkCombatSourceStatus.Partial, true, At, 2, source)
        };
        fixture.Source.Raise();
        var rows = fixture.Character.Snapshot.DisplayStats.Rows;
        Assert.Equal(zero ? 0m : null, rows.Single(row => row.Id == "IntellectDamage").Value);
        Assert.Equal(zero ? 1m : null, rows.Single(row => row.Id == "StunAccuracy").Value);
        Assert.Equal(1m, rows.Single(row => row.Id == "AbnormalAccuracy").Value);
    }

    [Fact]
    public async Task CharacterBoundTitleOwnershipIsProjectedIndependentlyOfStaleCharacterSlots()
    {
        using var fixture = new Fixture(); fixture.Publish();
        var before = fixture.Source.CombatSnapshot;
        fixture.Source.CombatSnapshot = before with
        {
            Sequence = 2,
            TitleOwnership = new(ImmutableHashSet.Create(8001, 8002), NetworkCombatSourceStatus.Complete,
                true, At, 2, "own-title-ownership-list"),
            Titles = before.Titles with { Status = NetworkCombatSourceStatus.Stale, IsFresh = false }
        };
        fixture.Source.Raise(); await fixture.WaitForGraph();
        var snapshot = fixture.Character.Snapshot;
        Assert.True(snapshot.TitleOwnership.IsFresh); Assert.Equal(At, snapshot.TitleOwnership.ObservedAt);
        Assert.Equal(new[] { 8001, 8002 }, snapshot.TitleOwnership.Value!.Order());
        Assert.False(snapshot.Titles.IsFresh);
        Assert.Equal(2, snapshot.Graph!.Sources.Count(row => row.Kind == CombatSourceKind.TitleOwned));
        Assert.DoesNotContain(snapshot.Graph.Sources, row => row.Kind == CombatSourceKind.TitleEquipped
            && row.Status is CombatKnowledgeStatus.Complete or CombatKnowledgeStatus.Partial);
        fixture.Source.Running = false; fixture.Source.Raise();
        Assert.Null(fixture.Character.Snapshot.TitleOwnership.Value);
    }

    [Fact]
    public async Task OwnProfileProjectionKeepsRawStatsAndComponentsWithoutInventingPointBalances()
    {
        using var fixture = new Fixture(); fixture.Publish(); await fixture.WaitForGraph();
        var snapshot = fixture.Character.Snapshot;
        Assert.True(snapshot.IsFresh); Assert.Equal("local-profile", snapshot.ProfileId);
        Assert.Equal("Cleric", snapshot.ClassId); Assert.Equal(45, snapshot.CharacterLevel);
        Assert.Equal(12345, snapshot.CurrentCombatScore);
        Assert.Equal(1250, snapshot.NativeStats.Value![1]);
        Assert.Equal(14, snapshot.Skills[17060000].TotalLevel);
        Assert.Equal(4, snapshot.Skills[17060000].AdditionalLevels?.Daevanion);
        Assert.NotNull(snapshot.Graph); Assert.NotNull(snapshot.Breakdown);
        var normal = snapshot.PointPools.Single(pool => pool.Pool == Soulcrest.Core.Daevanion.DaevanionBudgetPool.Normal);
        Assert.Equal(17, normal.Spent); Assert.Equal(3, normal.Bonus); Assert.Equal(840, normal.Capacity);
        Assert.Null(normal.Free); Assert.Null(normal.Total); Assert.Equal(NetworkCombatSourceStatus.Partial, normal.Status);
        Assert.Equal(0, snapshot.PointPools.Single(pool => pool.Pool == Soulcrest.Core.Daevanion.DaevanionBudgetPool.Ariel).Spent);
        Assert.DoesNotContain("SyntheticIdentity", snapshot.ToString());
    }

    [Fact]
    public void QualifiedBudgetKeepsObservedComponentsAndUpdatesDerivedFreePoints()
    {
        using var fixture = new Fixture(); fixture.Publish();
        PublishPointBudget(fixture);
        var before = fixture.Character.Snapshot;
        Assert.Equal(1, before.CombatLevel); Assert.Equal(0, before.ConquerorLevel);
        Assert.Equal(new int?[] { 416, 120, 44 }, before.PointPools.Select(pool => pool.Total));
        Assert.All(before.PointPools, pool =>
        {
            Assert.Equal(0, pool.Free); Assert.Equal(NetworkCombatSourceStatus.Complete, pool.Status);
            Assert.Equal(CharacterCombatStateService.DerivedPointBudgetSource, pool.Source);
        });
        Assert.Equal(280, before.PointPools[0].Bonus); Assert.Equal(416, before.PointPools[0].Spent);
        PublishPointBudget(fixture, normalSpent: 415);
        Assert.Equal(1, fixture.Character.Snapshot.PointPools[0].Free);
        Assert.Equal(416, fixture.Character.Snapshot.PointPools[0].Total);
        Assert.Equal(0, before.PointPools[0].Free);
        PublishPointBudget(fixture);
        Assert.Equal(0, fixture.Character.Snapshot.PointPools[0].Free);
    }

    [Theory]
    [InlineData(46, 1, 0)]
    [InlineData(45, 2, 0)]
    [InlineData(45, 1, 1)]
    [InlineData(null, 1, 0)]
    [InlineData(45, null, 0)]
    [InlineData(45, 1, null)]
    [InlineData(45, 0, 0)]
    public void UnqualifiedLevelOrGrowthNeverSuppliesBudget(int? level, int? combatLevel, int? conquerorLevel)
    {
        using var fixture = new Fixture(); fixture.Publish();
        PublishPointBudget(fixture, level, combatLevel, conquerorLevel);
        Assert.All(fixture.Character.Snapshot.PointPools, pool =>
        {
            Assert.Null(pool.Free); Assert.Null(pool.Total);
            Assert.Equal(NetworkCombatSourceStatus.Partial, pool.Status);
            Assert.NotNull(pool.Spent); Assert.NotNull(pool.Bonus);
        });
    }

    [Fact]
    public void SparsePointKeysStayUnknownPerPoolAndExplicitZerosRemainKnown()
    {
        using var fixture = new Fixture(); fixture.Publish(); PublishPointBudget(fixture);
        var current = fixture.Source.CombatSnapshot;
        var points = current.DaevanionPoints.Value!;
        fixture.Source.CombatSnapshot = current with { Sequence = current.Sequence + 1,
            DaevanionPoints = current.DaevanionPoints with { Value = points with
                { Used = points.Used.Remove(2), Bonus = points.Bonus.Remove(3) } } };
        fixture.Source.Raise();
        var pools = fixture.Character.Snapshot.PointPools;
        Assert.Equal(416, pools[0].Total);
        Assert.Null(pools[1].Total); Assert.Null(pools[1].Free); Assert.Null(pools[1].Spent);
        Assert.Null(pools[2].Total); Assert.Null(pools[2].Free); Assert.Null(pools[2].Bonus);
        fixture.Source.CombatSnapshot = fixture.Source.CombatSnapshot with { Sequence = current.Sequence + 2,
            DaevanionPoints = new(new(ImmutableDictionary<byte, ushort>.Empty.Add(1, 136).Add(2, 0).Add(3, 0),
                ImmutableDictionary<byte, ushort>.Empty.Add(1, 0).Add(2, 0).Add(3, 0)),
                NetworkCombatSourceStatus.Complete, true, At, 3, "synthetic-points") };
        fixture.Source.Raise();
        Assert.All(fixture.Character.Snapshot.PointPools, pool => { Assert.Equal(0, pool.Free); Assert.Equal(NetworkCombatSourceStatus.Complete, pool.Status); });
        Assert.Equal(new int?[] { 136, 0, 0 }, fixture.Character.Snapshot.PointPools.Select(pool => pool.Total));
    }

    [Theory]
    [InlineData(45, 45, 45, 45)]
    [InlineData(40, 45, 45, 45)]
    [InlineData(0, 0, 45, 0)]
    [InlineData(46, 45, 45, null)]
    [InlineData(45, 181, 45, null)]
    [InlineData(null, 45, 45, null)]
    [InlineData(45, null, 45, null)]
    [InlineData(45, 45, 46, null)]
    public void MarchutanPointsComeFromTheirOwnTypeWithoutChangingTheThreePools(int? used, int? bonus, int level, int? expected)
    {
        using var fixture = new Fixture(); fixture.Publish(); PublishPointBudget(fixture, level);
        Assert.Null(fixture.Character.Snapshot.MarchutanPoints);
        var current = fixture.Source.CombatSnapshot;
        var points = current.DaevanionPoints.Value!;
        var pools = fixture.Character.Snapshot.PointPools;
        fixture.Source.CombatSnapshot = current with { Sequence = current.Sequence + 1,
            DaevanionPoints = current.DaevanionPoints with { Value = new(
                used is { } u ? points.Used.SetItem(4, (ushort)u) : points.Used,
                bonus is { } b ? points.Bonus.SetItem(4, (ushort)b) : points.Bonus) } };
        fixture.Source.Raise();
        Assert.Equal(expected, fixture.Character.Snapshot.MarchutanPoints);
        Assert.Equal(pools, fixture.Character.Snapshot.PointPools);
        fixture.Source.CombatSnapshot = fixture.Source.CombatSnapshot with { Sequence = current.Sequence + 2,
            DaevanionPoints = fixture.Source.CombatSnapshot.DaevanionPoints with { IsFresh = false } };
        fixture.Source.Raise();
        Assert.Null(fixture.Character.Snapshot.MarchutanPoints);
    }

    [Theory]
    [InlineData(417, 280, 120, 120)]
    [InlineData(416, 800, 120, 120)]
    [InlineData(416, 280, 120, 233)]
    public void NegativeFreeOrCapacityOverflowIsConflictAndNeverUsable(int normalSpent, int normalBonus, int arielSpent, int arielBonus)
    {
        using var fixture = new Fixture(); fixture.Publish(); PublishPointBudget(fixture);
        var current = fixture.Source.CombatSnapshot;
        var points = current.DaevanionPoints.Value!;
        fixture.Source.CombatSnapshot = current with { Sequence = current.Sequence + 1,
            DaevanionPoints = current.DaevanionPoints with { Value = new(
                points.Used.SetItem(1, (ushort)normalSpent).SetItem(2, (ushort)arielSpent),
                points.Bonus.SetItem(1, (ushort)normalBonus).SetItem(2, (ushort)arielBonus)) } };
        fixture.Source.Raise();
        var conflict = fixture.Character.Snapshot.PointPools.Single(pool => pool.Status == NetworkCombatSourceStatus.Conflict);
        Assert.Null(conflict.Free); Assert.Null(conflict.Total); Assert.NotNull(conflict.Spent); Assert.NotNull(conflict.Bonus);
    }

    [Fact]
    public void DifferentCatalogBuildAndStalePointEvidenceCannotQualifyABudget()
    {
        var catalog = CombatEffectCatalog.Default;
        var otherBuild = new CombatEffectCatalog("different-build", 26262664, [],
            nativeExpPointLevels: catalog.NativeExpPointLevels);
        using (var fixture = new Fixture(otherBuild))
        {
            fixture.Publish(); PublishPointBudget(fixture);
            Assert.All(fixture.Character.Snapshot.PointPools, pool => { Assert.Null(pool.Free); Assert.Null(pool.Total); });
        }
        using var stale = new Fixture(); stale.Publish(); PublishPointBudget(stale);
        stale.Source.CombatSnapshot = stale.Source.CombatSnapshot with { Sequence = 3,
            DaevanionPoints = stale.Source.CombatSnapshot.DaevanionPoints with { IsFresh = false } };
        stale.Source.Raise();
        Assert.All(stale.Character.Snapshot.PointPools, pool =>
        { Assert.Null(pool.Free); Assert.Null(pool.Total); Assert.Equal(NetworkCombatSourceStatus.Stale, pool.Status); });
    }

    private static void PublishPointBudget(Fixture fixture, int? level = 45, int? combatLevel = 1, int? conquerorLevel = 0, int normalSpent = 416)
    {
        var sequence = fixture.Source.CombatSnapshot.Sequence + 1;
        fixture.Source.CombatSnapshot = fixture.Source.CombatSnapshot with
        {
            CharacterLevel = level, CombatLevel = combatLevel, ConquerorLevel = conquerorLevel, Sequence = sequence,
            DaevanionPoints = new(new(ImmutableDictionary<byte, ushort>.Empty.Add(1, (ushort)normalSpent).Add(2, 120).Add(3, 44),
                ImmutableDictionary<byte, ushort>.Empty.Add(1, 280).Add(2, 120).Add(3, 44)),
                NetworkCombatSourceStatus.Complete, true, At, sequence, "synthetic-points")
        };
        fixture.Source.Raise();
    }

    [Fact]
    public async Task PartialAndStaleDomainsNeverTurnMissingValuesIntoZeroOrActiveWitnesses()
    {
        using var fixture = new Fixture(); fixture.Publish(); await fixture.WaitForGraph();
        var first = fixture.Character.Snapshot;
        fixture.Source.CombatSnapshot = fixture.Source.CombatSnapshot with
        {
            Sequence = 2,
            Stats = new(ImmutableDictionary<ushort, int>.Empty.Add(1, 1600), NetworkCombatSourceStatus.Partial, true, At, 2, "synthetic-subset"),
            Abnormals = new(new([]), NetworkCombatSourceStatus.Complete, false, At, 2, "synthetic-stale"),
            DaevanionPoints = NetworkCombatDomain<CharacterDaevanionPointState>.Unknown
        };
        fixture.Source.Raise(); await fixture.WaitForGraph();
        var current = fixture.Character.Snapshot;
        Assert.Equal(NetworkCombatSourceStatus.Partial, current.NativeStats.Status);
        Assert.Equal(NetworkCombatSourceStatus.Stale, current.Abnormals.Status);
        Assert.Equal(1600, current.NativeStats.Value![1]); Assert.Equal(1250, first.NativeStats.Value![1]);
        Assert.All(current.PointPools, pool => { Assert.Null(pool.Spent); Assert.Null(pool.Bonus); Assert.Null(pool.Free); Assert.Null(pool.Total); });
    }

    [Fact]
    public async Task StopProfileMismatchAndDisposalImmediatelyRemoveCurrentAuthority()
    {
        using var fixture = new Fixture(); fixture.Publish(); await fixture.WaitForGraph();
        fixture.Bound = false;
        Assert.Same(CharacterCombatSnapshot.Empty, fixture.Character.Snapshot);
        fixture.Bound = true; fixture.Source.Running = false; fixture.Source.Raise();
        Assert.Same(CharacterCombatSnapshot.Empty, fixture.Character.Snapshot);
        fixture.Character.Dispose(); fixture.Source.Running = true; fixture.Source.Raise();
        Assert.Same(CharacterCombatSnapshot.Empty, fixture.Character.Snapshot);
    }

    private sealed class Fixture : IDisposable
    {
        internal Source Source { get; } = new();
        internal bool Bound { get; set; } = true;
        internal OwnSkillStateService Skills { get; }
        internal CharacterCombatStateService Character { get; }
        internal Fixture(CombatEffectCatalog? catalog = null)
        {
            LootTrackerCharacterSnapshot? Resolve(OwnCharacterContext _) => Bound ? new("local-profile", "Unused") : null;
            Skills = new(Source, Resolve); Character = new(Source, Skills, Resolve, catalog);
        }
        internal void Publish()
        {
            var own = new OwnCharacterContext(new(101, 501, 300, "SyntheticIdentity") { ClassId = "Cleric" }, 7) { CombatScore = 12345, ObservedAt = At };
            Source.SkillSnapshot = new(own, ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(17060000,
                new(17060000, 14, 10, new(4, 0, 0, 0, 0))), true, true, At, 1, "synthetic-skills");
            Source.CombatSnapshot = new()
            {
                Character = own, ClassId = "Cleric", CharacterLevel = 45, CurrentCombatScore = 12345,
                Generation = 7, Sequence = 1, ObservedAt = At,
                Stats = new(ImmutableDictionary<ushort, int>.Empty.Add(1, 1250), NetworkCombatSourceStatus.Complete, true, At, 1, "synthetic-stats"),
                DaevanionPoints = new(new(ImmutableDictionary<byte, ushort>.Empty.Add(1, 17).Add(2, 0).Add(3, 0),
                    ImmutableDictionary<byte, ushort>.Empty.Add(1, 3)), NetworkCombatSourceStatus.Complete, true, At, 1, "synthetic-points"),
                Titles = new(new(ImmutableHashSet<int>.Empty, ImmutableDictionary<byte, int>.Empty.Add(1, 0)), NetworkCombatSourceStatus.Complete, true, At, 1, "synthetic-titles")
            };
            Source.Raise();
        }
        internal async Task WaitForGraph()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (Character.Snapshot.IsFresh && Character.Snapshot.Graph is null) await Task.Delay(10, timeout.Token);
            Assert.NotNull(Character.Snapshot.Graph);
        }
        public void Dispose() { Character.Dispose(); Skills.Dispose(); }
    }

    private sealed class Source : INetworkCharacterCombatSource, INetworkSkillSource
    {
        public bool Running { get; set; } = true;
        public NetworkCharacterCombatSnapshot CombatSnapshot { get; set; } = NetworkCharacterCombatSnapshot.Empty;
        public NetworkSkillSnapshot SkillSnapshot { get; set; } = NetworkSkillSnapshot.Empty;
        public event Action? Changed;
        public event Action? OwnCharacterChanged { add { } remove { } }
        internal void Raise() => Changed?.Invoke();
    }
}
