using System.Collections.Immutable;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class CharacterStatPersistenceTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 22, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EachCharacterKeepsItsOwnStatsAcrossSwitchRestartAndLostSource()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var first = f.Exploration.ActiveId;
        Assert.False(f.State.StatOverview.Saved);
        var live = Value(f.State.StatOverview.Snapshot, "HPMax");
        Assert.NotNull(live);
        f.Login(102, 8, 700, 5000); var second = f.Exploration.ActiveId;
        Assert.NotEqual(first, second);

        f.Exploration.Select(first);
        var view = f.State.StatOverview;
        Assert.True(view.Saved);
        Assert.False(view.Snapshot.IsFresh);
        Assert.Equal(first, view.Snapshot.ProfileId);
        Assert.Equal(1200, view.Snapshot.NativeStats.Value![193]);
        Assert.Equal(live, Value(view.Snapshot, "HPMax"));
        Assert.Equal(45, view.Snapshot.CharacterLevel);
        Assert.Equal(45678, view.Snapshot.CurrentCombatScore);
        // Overlays and calculations keep the live character.
        Assert.Equal(second, f.State.Snapshot.ProfileId);

        f.Exploration.Select(second);
        Assert.False(f.State.StatOverview.Saved);
        f.Source.Running = false; f.Source.Raise();
        Assert.True(f.State.StatOverview.Saved);
        Assert.Equal(700, f.State.StatOverview.Snapshot.NativeStats.Value![193]);

        var restored = new ExplorationService(f.Path, []);
        Assert.Equal(1200, restored.TryGetSavedStats(first)!.Values[193]);
        Assert.Equal(5000, restored.TryGetSavedStats(second)!.HpMaximum!.Value);
        Assert.DoesNotContain("Synthetic", File.ReadAllText(restored.StatPath));
    }

    [Fact]
    public void PartialStaleAndForeignStatsNeverReplaceTheSavedValues()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var id = f.Exploration.ActiveId;
        var own = f.Source.CombatSnapshot.Character!;
        f.Publish(300, NetworkCombatSourceStatus.Partial, true);
        Assert.Equal(1200, f.Exploration.TryGetSavedStats(id)!.Values[193]);
        Assert.True(f.State.StatOverview.Saved);
        f.Publish(300, NetworkCombatSourceStatus.Complete, false);
        Assert.Equal(1200, f.Exploration.TryGetSavedStats(id)!.Values[193]);
        f.Publish(400, NetworkCombatSourceStatus.Complete, true);
        Assert.Equal(400, f.Exploration.TryGetSavedStats(id)!.Values[193]);
        Assert.False(f.State.StatOverview.Saved);
        var state = f.State.Snapshot;
        Assert.False(f.Exploration.ApplyNetworkStats(own, state with { ProfileId = "foreign" }));
        Assert.False(f.Exploration.ApplyNetworkStats(own with { Generation = 6 }, state with { Generation = 6 }));
        f.Exploration.MarkNetworkStale();
        Assert.False(f.Exploration.ApplyNetworkStats(own, state));
    }

    [Fact]
    public void FrequentChangesAreCollectedAndWrittenOnExitAndRemovedWithTheProfile()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var id = f.Exploration.ActiveId;
        var written = File.ReadAllText(f.Exploration.StatPath);
        f.Publish(1300, NetworkCombatSourceStatus.Complete, true);
        Assert.Equal(1300, f.Exploration.TryGetSavedStats(id)!.Values[193]);
        Assert.Equal(written, File.ReadAllText(f.Exploration.StatPath));
        f.State.Dispose();
        Assert.Equal(1300, new ExplorationService(f.Path, []).TryGetSavedStats(id)!.Values[193]);
        Assert.True(f.Exploration.Remove(id));
        Assert.Null(f.Exploration.TryGetSavedStats(id));
        Assert.DoesNotContain(id, File.ReadAllText(f.Exploration.StatPath));
    }

    [Fact]
    public void AScoreTakenBackAtTheNextLoginIsAlsoTakenBackInTheProfile()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var id = f.Exploration.ActiveId;
        var own = f.Source.CombatSnapshot.Character!;
        f.Source.CombatSnapshot = f.Source.CombatSnapshot with { Sequence = 2, CurrentCombatScore = 700 };
        f.Source.Raise();
        Assert.Equal(700, f.Exploration.TryGetSavedStats(id)!.CombatScore);
        f.Source.CombatSnapshot = NetworkCharacterCombatSnapshot.Empty with { RevokedCombatScore = (own, 45678) };
        f.Source.Raise();
        Assert.Equal(45678, f.Exploration.TryGetSavedStats(id)!.CombatScore);
    }

    [Fact]
    public void ViewingAnotherProfileLeavesTheActiveOneAndEndsWithTheNextEntry()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var first = f.Exploration.ActiveId;
        f.Login(102, 8, 700, 5000); var second = f.Exploration.ActiveId;
        f.Exploration.View(first);
        Assert.Equal(second, f.Exploration.ActiveId); // Map targets, routes and overlays follow this one.
        Assert.Equal(first, f.Exploration.ViewedId);
        Assert.Equal(first, f.State.SelectedProfile);
        Assert.Equal(1200, f.State.StatOverview.Snapshot.NativeStats.Value![193]);
        Assert.Equal(second, new ExplorationService(f.Path, []).ViewedId);
        f.Exploration.View("missing");
        Assert.Equal(first, f.Exploration.ViewedId);
        f.Login(102, 9, 700, 5000);
        Assert.Equal(second, f.Exploration.ViewedId);
        f.Exploration.View(first);
        Assert.True(f.Exploration.Remove(first));
        Assert.Equal(second, f.Exploration.ViewedId);
    }

    [Fact]
    public void AnUnknownScoreNeverErasesTheSavedOne()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var id = f.Exploration.ActiveId;
        f.Login(101, 8, 1200, 9000, score: null);
        f.Publish(1300, NetworkCombatSourceStatus.Complete, true);
        Assert.Equal(1300, f.Exploration.TryGetSavedStats(id)!.Values[193]);
        Assert.Equal(45678, f.Exploration.TryGetSavedStats(id)!.CombatScore);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TakingBackAForeignScoreWithoutAnOwnOneRestoresTheSavedValue(bool stillBound)
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var id = f.Exploration.ActiveId;
        f.Login(101, 8, 1200, 9000, score: null);
        var bound = f.Source.CombatSnapshot;
        f.Source.CombatSnapshot = bound with { Sequence = 2, CurrentCombatScore = 700 };
        f.Source.Raise();
        Assert.Equal(700, f.Exploration.TryGetSavedStats(id)!.CombatScore);
        f.Source.CombatSnapshot = (stillBound ? bound with { Sequence = 3 } : NetworkCharacterCombatSnapshot.Empty)
            with { RevokedCombatScore = (bound.Character!, null) };
        f.Source.Raise(); f.Source.Raise();
        Assert.Equal(45678, f.Exploration.TryGetSavedStats(id)!.CombatScore);
    }

    [Fact]
    public void PartialLiveStatsNeverHideTheConfirmedLiveScoreAndMaximum()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000);
        f.Login(101, 8, 300, 9500, score: 50000, status: NetworkCombatSourceStatus.Partial);
        var overview = f.State.StatOverview;
        Assert.True(overview.Saved);
        Assert.Equal(1200, overview.Snapshot.NativeStats.Value![193]);
        Assert.Equal(50000, overview.Snapshot.CurrentCombatScore);
        Assert.Equal(9500, Value(overview.Snapshot, "HPMax"));
    }

    [Fact]
    public async Task TheWorkspaceShowsSavedValuesOfTheChosenProfileAsSaved()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var first = f.Exploration.ActiveId;
        f.Login(102, 8, 700, 5000);
        var live = await Render(f);
        Assert.DoesNotContain("data-saved-stats", live);
        f.Exploration.Select(first);
        var saved = await Render(f);
        Assert.Contains("data-saved-stats", saved);
        Assert.Contains("data-character-profile-bar", saved);
        Assert.Matches("data-display-stat=\"HPMax\" data-display-value=\"9000\"", saved);
    }

    [Fact]
    public void EachCharacterKeepsWhatItWoreAndLearnedWithItsValues()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var first = f.Exploration.ActiveId;
        var node = f.Wear(title: 11, wing: 22, skillLevel: 14);
        f.Login(102, 8, 700, 5000); var second = f.Exploration.ActiveId;
        f.Wear(title: 33, wing: 0, skillLevel: 3);

        Assert.Equal(2, f.Exploration.SavedSourceProfiles);
        f.State.Dispose();
        var restored = new ExplorationService(f.Path, []);
        var sources = restored.TryGetSavedStats(first)!.Sources!;
        Assert.Equal(11, sources.WornTitles![1]);
        Assert.Equal(22, sources.WornWing);
        Assert.Equal([node], sources.Boards![DaevanionPoints.BoardOf(node)!.Value]);
        // The points prove that the boards the game did not list are empty.
        Assert.All(DaevanionPoints.BoardsOf("Cleric", 1), board => Assert.True(sources.Boards.ContainsKey(board)));
        Assert.Equal(new OwnSkillLevel(17060000, 14, 10, new(4, 0, 0, 0, 0)), sources.Skills![17060000]);
        Assert.Equal(25, Assert.Single(Assert.Single(sources.Arcana!.Value).Detail.ArcanaMainStats).Value);
        var other = restored.TryGetSavedStats(second)!.Sources!;
        Assert.Equal((33, 0, 3), (other.WornTitles![1], other.WornWing!.Value, other.Skills![17060000].TotalLevel));
        Assert.DoesNotContain("InstanceKey", File.ReadAllText(restored.StatPath));
    }

    [Fact]
    public void SavedSourcesExplainSavedValuesWithoutBecomingLive()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var first = f.Exploration.ActiveId;
        f.Wear(title: 11, wing: 22, skillLevel: 14);
        f.Login(102, 8, 700, 5000);
        f.Exploration.Select(first);
        var overview = f.State.StatOverview;
        Assert.True(overview.Saved);
        // Outside the comparison of values nothing may take the saved facts for current ones.
        Assert.False(overview.Snapshot.IsFresh);
        Assert.Null(CharacterStatSources.Known(overview.Snapshot.Titles));
        Assert.NotEqual(NetworkCombatSourceStatus.Complete, overview.Snapshot.SkillStatus);

        var used = CharacterStatSources.WithSaved(f.State.ViewSnapshot, overview.Snapshot);
        Assert.False(used.IsFresh);
        Assert.Equal(11, CharacterStatSources.Known(used.Titles)!.EquippedByCategory[1]);
        Assert.Equal(22, CharacterStatSources.Known(used.EquippedWing)!.WingId);
        Assert.Equal(14, used.Skills[17060000].TotalLevel);
        // A live observation of the same character always wins.
        var live = f.State.ViewSnapshot with { EquippedWing = new(new(44, null, null), NetworkCombatSourceStatus.Complete, true, At, 2, "own-wing-change") };
        Assert.Equal(44, CharacterStatSources.WithSaved(live, overview.Snapshot).EquippedWing.Value!.WingId);
    }

    [Fact]
    public void SourcesThatWereNotReportedKeepTheirLastStateAndContradictingOnesAreForgotten()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var id = f.Exploration.ActiveId;
        Assert.Null(f.Exploration.TryGetSavedStats(id)!.Sources!.WornTitles);
        Assert.Equal(0, f.Exploration.SavedSourceProfiles);
        f.Wear(title: 11, wing: 22, skillLevel: 14);
        f.Login(101, 8, 1300, 9000);
        var kept = f.Exploration.TryGetSavedStats(id)!;
        Assert.Equal((1300, 11, 22), (kept.Values[193], kept.Sources!.WornTitles![1], kept.Sources.WornWing!.Value));
        f.Source.CombatSnapshot = f.Source.CombatSnapshot with { Sequence = 2, Titles = new(null, NetworkCombatSourceStatus.Conflict, false, At, 2, "own-title-list") };
        f.Source.Raise();
        Assert.Null(f.Exploration.TryGetSavedStats(id)!.Sources!.WornTitles);
        Assert.Equal(22, f.Exploration.TryGetSavedStats(id)!.Sources!.WornWing);
    }

    [Fact]
    public void DamagedSourcesAreDroppedWithoutLosingTheValuesOfOlderOrDamagedProfiles()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var id = f.Exploration.ActiveId;
        f.Wear(title: 11, wing: 22, skillLevel: 14);
        f.State.Dispose();
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f.Exploration.StatPath))!;
        json[id]!["Sources"]!["Boards"] = System.Text.Json.Nodes.JsonNode.Parse("{\"71\":null}");
        File.WriteAllText(f.Exploration.StatPath, json.ToJsonString());
        var damaged = new ExplorationService(f.Path, []).TryGetSavedStats(id)!;
        Assert.Equal(1200, damaged.Values[193]); Assert.Null(damaged.Sources);
        json[id]!.AsObject().Remove("Sources");
        File.WriteAllText(f.Exploration.StatPath, json.ToJsonString());
        var older = new ExplorationService(f.Path, []).TryGetSavedStats(id)!;
        Assert.Equal(1200, older.Values[193]); Assert.Null(older.Sources);
    }

    [Fact]
    public async Task TheTabsShowSavedWornTitlesAndWingsAsSaved()
    {
        using var f = new Fixture();
        var title = CombatTitleDisplayCatalog.Default.Titles.First(entry => entry.Value.EquippedEffects is { Count: > 0 }).Key;
        var wing = CombatWingDisplayCatalog.Default.Entries.First(entry => entry.Value.EquippedEffects is { Count: > 0 }).Key;
        f.Login(101, 7, 1200, 9000); var first = f.Exploration.ActiveId;
        f.Wear(title, wing, skillLevel: 14);
        f.Login(102, 8, 700, 5000);
        f.Exploration.Select(first);
        var titles = await Render(f, "titles");
        Assert.Contains("data-title-slot-status=\"Saved\"", titles);
        Assert.Contains("data-equipped-title=\"" + title + "\"", titles);
        Assert.DoesNotContain("data-title-slot-status=\"Current\"", titles);
        var wings = await Render(f, "wings");
        Assert.Contains("data-equipped-wing=\"" + wing + "\"", wings);
        Assert.DoesNotContain("data-wing-equipped-awaiting-current", wings);
    }

    /// <summary>With every value of the Stat Overview opened.</summary>
    public sealed class OpenedWorkspace : CombatScoreWorkspaceView
    {
        protected override void OnInitialized() { base.OnInitialized(); foreach (var row in CombatStatOverviewCatalog.ActiveMainGroups.Concat(CombatStatOverviewCatalog.ActiveSubGroups).SelectMany(group => group.Rows)) OpenStats.Add(row.Id); }
    }
    private static async Task<string> Render(Fixture f, string? section = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddSingleton(f.State); services.AddSingleton(f.Exploration);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<OpenedWorkspace>(section is null ? ParameterView.Empty
                : ParameterView.FromDictionary(new Dictionary<string, object?> { ["Section"] = section }))).ToHtmlString());
    }

    private static decimal? Value(CharacterCombatSnapshot state, string id) => state.DisplayStats.Rows.Single(row => row.Id == id).Value;

    [Fact]
    public async Task SavedValuesKeepTheirLevelAndTransmittedListAsSources()
    {
        using var f = new Fixture();
        f.Login(101, 7, 1200, 9000); var first = f.Exploration.ActiveId;
        f.Login(102, 8, 700, 5000);
        f.Exploration.Select(first);
        Assert.False(f.State.ViewSnapshot.IsFresh);
        var html = await Render(f);
        Assert.Contains("data-saved-stats", html);
        // The growth of the saved level 45 explains a part of the saved HP.
        Assert.Contains("data-breakdown-origin=\"Level\"", html);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("soulcrest-stat-history-").FullName;
        internal string Path => System.IO.Path.Combine(_directory, "exploration.json");
        internal Source Source { get; } = new();
        internal ExplorationService Exploration { get; }
        private readonly OwnSkillStateService _skills;
        internal CharacterCombatStateService State { get; }
        internal Fixture() { Exploration = new(Path, []); _skills = new(Source, Exploration); State = new(Source, _skills, Exploration); }

        internal void Login(long character, long generation, int stat, long hp, long? score = 45678,
            NetworkCombatSourceStatus status = NetworkCombatSourceStatus.Complete)
        {
            var identity = new OwnCharacterIdentity(character, 501, 300, "Synthetic character " + character) { ClassId = "Cleric" };
            Exploration.BindNetworkContext(new(identity, generation, 1, At));
            Source.CombatSnapshot = new()
            {
                Character = new(identity, generation) { ObservedAt = At }, Generation = generation, Sequence = 1, ClassId = "Cleric",
                CharacterLevel = 45, CurrentCombatScore = score, Stats = Stats(stat, status, true, 1),
                HpMaximum = new(new(hp), NetworkCombatSourceStatus.Complete, true, At, 1, "own-entry-resource-maxima"),
            };
            Source.Raise();
        }
        /// <summary>Everything that arrives only at a login; returns the one active node.</summary>
        internal int Wear(int title, int wing, int skillLevel)
        {
            var own = Source.CombatSnapshot.Character!;
            var sequence = Source.CombatSnapshot.Sequence + 1;
            NetworkCombatDomain<T> Known<T>(T value) where T : class => new(value, NetworkCombatSourceStatus.Partial, true, At, sequence, "fixture");
            var board = DaevanionCatalog.Default.Boards.First(row => row.ClassId == "Cleric" && DaevanionPoints.TypeOf(row.FamilyId) == 1);
            var node = board.Nodes.Select(row => row.Id).First(id => DaevanionPoints.CostOf(id)?.Cost > 0);
            var card = new CharacterEquipmentItem(810160001, new(0, 0, 0, 0, 0, 0, false, 41, [], 0, [], [new(11, 25)], [], [], [], [], [], [], 0)) { InstanceKey = 99 };
            Source.SkillSnapshot = new(own, ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(17060000, new(17060000, skillLevel, 10, new(4, 0, 0, 0, 0))), true, true, At, sequence, "fixture");
            Source.CombatSnapshot = Source.CombatSnapshot with
            {
                Sequence = sequence, Titles = Known(new CharacterTitleState([title], ImmutableDictionary<byte, int>.Empty.Add(1, title))),
                EquippedWing = Known(new CharacterWingEquipment(wing, null, null)), Equipment = Known(new CharacterEquipmentState([card])),
                DaevanionBoards = Known(new CharacterDaevanionState(ImmutableDictionary<int, ImmutableHashSet<int>>.Empty.Add(board.Id, [node]))),
                DaevanionPoints = Known(new CharacterDaevanionPointState(ImmutableDictionary<byte, ushort>.Empty.Add(1, (ushort)DaevanionPoints.CostOf(node)!.Value.Cost), ImmutableDictionary<byte, ushort>.Empty))
            };
            Source.Raise();
            return node;
        }
        internal void Publish(int stat, NetworkCombatSourceStatus status, bool fresh)
        {
            var sequence = Source.CombatSnapshot.Sequence + 1;
            Source.CombatSnapshot = Source.CombatSnapshot with { Sequence = sequence, Stats = Stats(stat, status, fresh, sequence) };
            Source.Raise();
        }
        private static NetworkCombatDomain<ImmutableDictionary<ushort, int>> Stats(int value, NetworkCombatSourceStatus status, bool fresh, long sequence) =>
            new(ImmutableDictionary<ushort, int>.Empty.Add(193, value), status, fresh, At.AddSeconds(sequence), sequence, "own-full-stat-list");
        public void Dispose() { State.Dispose(); _skills.Dispose(); Directory.Delete(_directory, true); }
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
