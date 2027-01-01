using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.App.Network;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Combat;
using Xunit;
using Xunit.Abstractions;

namespace Soulcrest.App.Tests;

public sealed class DaevanionBoardPlannerTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "soulcrest-board-planner-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_directory, "planner.json");
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }

    private static ArcanaDraft Draft(string job = "Cleric") { var draft = new ArcanaDraft(); draft.Select(job, null); return draft; }
    private static CharacterCombatSnapshot Character(int? points, int level = 55) => CharacterCombatSnapshot.Empty with
    {
        ClassId = "Cleric", IsFresh = true, CharacterLevel = level,
        PointPools = points is null ? [] : [new(DaevanionBudgetPool.Normal, Total: points, Status: NetworkCombatSourceStatus.Complete)]
    };

    internal static async Task Settled(DaevanionBoardPlanner planner, string group = "normal", bool onlyRoute = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        while (planner.State(group) is var s && (s.Plan is null || s.Busy) && !(onlyRoute && s.Plan is not null && s.Maxima.Count > 0))
            await Task.Delay(20, timeout.Token);
    }

    /// <summary>The way the guide describes: maximum by maximum in order of importance keeps every earlier stat.</summary>
    [Fact]
    public async Task FollowingTheGuideKeepsEveryEarlierStat()
    {
        using var planner = new DaevanionBoardPlanner(FilePath);
        planner.Follow(Draft(), Character(60));
        await Settled(planner);
        var stats = planner.State("normal").Maxima.Where(m => m.Key.Board is null && DaevanionStatPlanner.SkillOf(m.Key.Stat) is null)
            .OrderByDescending(m => m.Value).ThenBy(m => m.Key.Stat, StringComparer.Ordinal).Select(m => m.Key.Stat).Take(4).ToArray();
        var chosen = new Dictionary<string, int>();
        foreach (var stat in stats)
        {
            int most = planner.State("normal").Maxima[(stat, null)];
            if (most == 0) continue;
            planner.SetTarget("normal", stat, most);
            chosen[stat] = most;
            await Settled(planner);
            var plan = planner.State("normal").Plan!;
            Assert.InRange(plan.Cost, 0, 60);
            Assert.All(chosen, c => Assert.True(plan.Count(c.Key) >= c.Value));
        }
        Assert.NotEmpty(chosen);
    }

    [Theory]
    [InlineData("de", "So planst du deine Boards")]
    [InlineData("en", "How to plan your boards")]
    public async Task TheGuideIsOpenUntilItIsClosedAndCanBeOpenedAgain(string language, string title)
    {
        var before = Soulcrest.App.Services.UiText.Language;
        Soulcrest.App.Services.UiText.Language = language;
        try
        {
            using (var planner = new DaevanionBoardPlanner(FilePath))
            {
                planner.Follow(Draft(), Character(60));
                await Settled(planner);
                var html = await RenderView(planner);
                Assert.Contains("data-board-guide-close", html);
                Assert.Contains(title, html);
                if (Environment.GetEnvironmentVariable("SOULCREST_BOARD_GUIDE_HTML") is { Length: > 0 } path) File.WriteAllText($"{path}.{language}.html", html);
                planner.ToggleGuide();
            }
            using var again = new DaevanionBoardPlanner(FilePath);
            again.Follow(Draft(), Character(60));
            Assert.False(again.GuideVisible);
            var closed = await RenderView(again);
            Assert.DoesNotContain("data-board-guide-close", closed);
            Assert.Contains("data-board-guide-toggle", closed);
            again.ToggleGuide();
            Assert.True(again.GuideVisible);
        }
        finally { Soulcrest.App.Services.UiText.Language = before; }
    }

    private static async Task<string> RenderView(DaevanionBoardPlanner planner)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<Soulcrest.App.Components.BoardPlannerView>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Planner"] = planner }))).ToHtmlString()));
    }

    [Fact]
    public async Task PointsTargetsAndMaximaStayWithinTheGroup()
    {
        using var planner = new DaevanionBoardPlanner(FilePath);
        planner.Follow(Draft(), Character(60));
        Assert.Equal(4, planner.State("normal").Group.Boards.Count);
        Assert.All(new[] { "ariel", "azphel", "marchutan" }, id => Assert.Single(planner.State(id).Group.Boards));
        var clock = Stopwatch.StartNew();
        await Settled(planner);
        output.WriteLine("normal maxima " + clock.ElapsedMilliseconds + " ms");
        foreach (var id in DaevanionBoardPlanner.GroupIds) await Settled(planner, id);
        output.WriteLine("all groups " + clock.ElapsedMilliseconds + " ms");
        var state = planner.State("normal");
        Assert.Equal(60, state.Points);
        Assert.False(state.HasInputs);
        Assert.Null(planner.State("ariel").Points);
        var stat = state.Maxima.Where(m => m.Key.Board is null).MaxBy(m => m.Value).Key.Stat;
        Assert.All(state.Group.Boards.Where(b => state.Maxima.ContainsKey((stat, b.Id))),
            b => Assert.True(state.Maxima[(stat, b.Id)] <= state.Maxima[(stat, null)]));

        // More than possible is reduced to the shown maximum, which then really is reached.
        int maximum = state.Maxima[(stat, null)];
        planner.SetTarget("normal", stat, 9999);
        Assert.Equal(maximum, planner.Target("normal", stat));
        await Settled(planner);
        state = planner.State("normal");
        Assert.True(state.HasInputs);
        Assert.True(state.Plan!.Count(stat) >= maximum);
        Assert.InRange(state.Plan.Cost, 1, 60);
        Assert.True(DaevanionBoardPlanner.Amount(state, stat) > 0);
        Assert.False(planner.State("ariel").HasInputs);
        planner.Clear("normal");
        Assert.Null(planner.Target("normal", stat));
    }

    [Fact]
    public async Task TargetAndLiveGearKeepTwoSeparateBoards()
    {
        const int Aura = 17150000;
        var gear = new LiveEquipment(new Dictionary<int, int> { [Aura] = 1 }, [], 1, 0, true, DateTimeOffset.UnixEpoch);
        var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => gear };
        draft.FollowCharacter("me", 1, "Cleric");
        await draft.Submit(SkillBuild.Empty.Set(Aura, new(Board: 2)));
        async Task Mode(DaevanionBoardPlanner planner, bool live)
        {
            draft.SelectGearMode(live);
            while (live && (draft.LiveChecking || draft.LiveSolution is null)) await Task.Delay(20);
            planner.Follow(draft, Character(60));
        }
        using (var planner = new DaevanionBoardPlanner(FilePath))
        {
            planner.Follow(draft, Character(60));
            planner.SetTarget("normal", "Critical", 3);
            planner.SetPoints("ariel", 30);
            await Settled(planner);
            planner.EditNode("ariel", planner.State("ariel").Group.Boards[0].Nodes.First(n => n.Kind != DaevanionNodeKind.Start).Id, true);
            var target = planner.State("normal").Plan;

            // Until its first change the Live board shows the target board, but uses its own skill levels.
            draft.SelectGearMode(true);
            draft.EditLive(Aura, new(Board: 1));
            await Mode(planner, true);
            await Settled(planner);
            Assert.Equal((true, false, 3, 1), (planner.Live, planner.HasLiveBoard, planner.Target("normal", "Critical"), planner.State("normal").Skills[Aura]));
            Assert.True(planner.State("ariel").Manual);
            planner.SetTarget("normal", "Critical", 1);
            planner.SetTarget("normal", "HPMax", 2);
            planner.CalculateAgain("ariel");
            planner.SetPoints("ariel", 40);
            await Settled(planner);
            Assert.True(planner.HasLiveBoard);
            Assert.False(planner.State("ariel").Manual);

            // Back on the target board everything is still there, without a new calculation. Points belong to the character.
            await Mode(planner, false);
            Assert.Same(target, planner.State("normal").Plan);
            Assert.False(planner.State("normal").Busy);
            Assert.Equal((3, null, 40, 2), (planner.Target("normal", "Critical"), planner.Target("normal", "HPMax"), planner.EnteredPoints("ariel"), planner.State("normal").Skills[Aura]));
            Assert.Equal((true, 1), (planner.State("ariel").Manual, planner.State("ariel").UndoSteps));
            planner.SetTarget("normal", "Critical", 2);
        }
        using var again = new DaevanionBoardPlanner(FilePath);
        again.Follow(draft, Character(60));
        Assert.Equal((2, null), (again.Target("normal", "Critical"), again.Target("normal", "HPMax")));
        await Mode(again, true);
        Assert.Equal((1, 2, 40), (again.Target("normal", "Critical"), again.Target("normal", "HPMax"), again.EnteredPoints("ariel")));
        Assert.False(again.State("ariel").Manual);
    }

    [Fact]
    public async Task TheBoardThatIsNotShownGetsItsRouteWithoutMaxima()
    {
        const int Aura = 17150000;
        var gear = new LiveEquipment(new Dictionary<int, int> { [Aura] = 1 }, [], 1, 0, true, DateTimeOffset.UnixEpoch);
        var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => gear };
        draft.FollowCharacter("me", 1, "Cleric");
        await draft.Submit(SkillBuild.Empty.Set(Aura, new(Board: 2)));
        using var planner = new DaevanionBoardPlanner();
        async Task Until(Func<bool> done)
        {
            for (int i = 0; i < 1000 && !done(); i++) { planner.Follow(draft, Character(60)); await Task.Delay(20); }
            Assert.True(done());
        }
        planner.Follow(draft, Character(60));
        planner.SetTarget("normal", "Critical", 3);
        await Settled(planner);
        Assert.Null(planner.Finished("normal", true));

        using var open = draft.CompareGear();
        await Until(() => planner.Finished("normal", true) is not null);
        var (target, other) = (planner.Finished("normal", false)!, planner.Finished("normal", true)!);
        Assert.Equal((3, 2, true), (other.Plan!.Count("Critical"), other.Skills[Aura], other.HasInputs));
        Assert.Empty(other.Maxima); Assert.False(other.Busy); Assert.NotEmpty(target.Maxima);
        // Nothing starts again while nothing changes.
        var route = other.Plan;
        for (int i = 0; i < 5; i++) planner.Follow(draft, Character(60));
        await Task.Delay(300);
        Assert.Same(route, planner.Finished("normal", true)!.Plan);

        // Until its first own change the Live board follows the target board at once.
        planner.SetTarget("normal", "Critical", 5);
        Assert.Null(planner.Finished("normal", true));
        await Until(() => planner.Finished("normal", true)?.Plan!.Count("Critical") >= 5);

        draft.SelectGearMode(true);
        await Until(() => planner.Live && planner.Finished("normal", true) is not null);
        planner.SetTarget("normal", "Critical", 1);
        await Settled(planner);
        Assert.Equal((true, 5), (planner.HasLiveBoard, planner.Finished("normal", false)!.Plan!.Count("Critical")));
        planner.Pause();
        Assert.Null(planner.Finished("normal", false));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nezekan")]
    public async Task WithoutKnownGearTheLiveBoardOnlyOffersTheSwitch(string? family)
    {
        var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => null };
        draft.FollowCharacter("me", 1, "Cleric");
        draft.SelectGearMode(true);
        using var planner = new DaevanionBoardPlanner();
        using var services = new ServiceCollection().AddLogging().AddSingleton(planner).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var root = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<Soulcrest.App.Components.CurrentBoards>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Draft"] = draft, ["Character"] = Character(60), ["InitialFamily"] = family })));
        var html = await renderer.Dispatcher.InvokeAsync(root.ToHtmlString);
        Assert.Contains("data-gear-mode=\"live\"", html);
        Assert.Contains("data-live-missing", html);
        Assert.DoesNotContain("data-board-group", html);
        Assert.DoesNotContain("data-board-route", html);
        Assert.True(planner.GearMissing);
        Assert.All(DaevanionBoardPlanner.GroupIds, id => Assert.False(planner.State(id).Busy));
    }

    [Fact]
    public async Task SkillPlannerLevelsAreAlwaysReached()
    {
        var draft = Draft();
        await draft.Submit(SkillBuild.Empty.Set(17150000, new(Board: 2)).Set(17060000, new(Board: 1)));
        using var planner = new DaevanionBoardPlanner();
        planner.Follow(draft, Character(5));
        await Settled(planner, onlyRoute: true);
        var state = planner.State("normal");
        Assert.True(state.Plan!.SkillsReached);
        Assert.True(state.Missing > 0);
        Assert.Equal(state.Plan.Cost - 5, state.Missing);
        planner.SetPoints("normal", 90);
        await Settled(planner, onlyRoute: true);
        Assert.Equal(0, planner.State("normal").Missing);
        planner.SetPoints("normal", null);
        Assert.Equal(5, planner.DetectedPoints("normal"));
        Assert.Null(planner.EnteredPoints("normal"));
    }

    [Fact]
    public async Task AWantedNumberOfSkillNodesCountsAboveTheSkillPlannersNodes()
    {
        var draft = Draft();
        await draft.Submit(SkillBuild.Empty.Set(17150000, new(Board: 2)));
        string aura = DaevanionStatPlanner.SkillKey(17150000);
        using (var planner = new DaevanionBoardPlanner(FilePath))
        {
            planner.Follow(draft, Character(120));
            await Settled(planner);
            var state = planner.State("normal");
            var nodes = state.Group.Boards.SelectMany(b => b.Nodes).Where(n => DaevanionStatPlanner.KeyOf(n) == aura).ToArray();
            Assert.Equal((2, 2), (state.Skills[17150000], nodes.Count(state.Planned)));
            Assert.InRange(state.Maxima[(aura, null)], 3, nodes.Length);
            // What the Skill Planner needs anyway is no wish of its own.
            planner.SetTarget("normal", aura, 2);
            Assert.Equal((null, 0, 0), (planner.Target("normal", aura), planner.SkillTargets, planner.Targets));
            planner.SetTarget("normal", aura, 3);
            await Settled(planner, onlyRoute: true);
            state = planner.State("normal");
            Assert.True(state.HasInputs); Assert.True(planner.HasTargets("normal"));
            Assert.Equal((3, 3, 1), (state.Plan!.Count(aura), nodes.Count(state.Planned), planner.SkillTargets));
            planner.SetTarget("normal", aura, null);
            await Settled(planner, onlyRoute: true);
            Assert.Equal(2, planner.State("normal").Plan!.Count(aura));
            planner.SetTarget("normal", aura, 3);
        }
        using var again = new DaevanionBoardPlanner(FilePath);
        again.Follow(draft, Character(120));
        Assert.Equal(3, again.Target("normal", aura));
        again.Clear("normal");
        Assert.Equal((0, false), (again.SkillTargets, again.HasTargets("normal")));
    }

    [Fact]
    public async Task FormerlyChosenSingleNodesBecomeAWantedNumber()
    {
        var draft = Draft();
        await draft.Submit(SkillBuild.Empty.Set(17150000, new(Board: 2)));
        int Node(int skill) => DaevanionCatalog.Default.GetBoard("Cleric", "nezekan")!.Nodes.First(n => n.Effects.Any(e => e.SkillId == skill)).Id;
        System.IO.Directory.CreateDirectory(_directory);
        File.WriteAllText(FilePath, $"{{\"Overlay\":true,\"Plans\":{{\"Cleric\":{{\"Stats\":{{\"normal\":{{\"Critical\":4}}}},\"Nodes\":{{\"normal\":[{Node(17150000)},{Node(17060000)}]}},\"Points\":{{}},\"Seen\":{{}}}}}}}}");
        for (int start = 0; start < 2; start++)
        {
            using var planner = new DaevanionBoardPlanner(FilePath);
            planner.Follow(draft, Character(120));
            Assert.False(planner.StorageError);
            Assert.Equal((3, 1, 4), (planner.Target("normal", DaevanionStatPlanner.SkillKey(17150000)),
                planner.Target("normal", DaevanionStatPlanner.SkillKey(17060000)), planner.Target("normal", "Critical")));
        }
    }

    [Fact]
    public void AFileWithoutChosenNodesIsStillRead()
    {
        System.IO.Directory.CreateDirectory(_directory);
        File.WriteAllText(FilePath, "{\"Overlay\":true,\"Plans\":{\"Cleric\":{\"Stats\":{},\"Points\":{\"ariel\":7},\"Seen\":{}}}}");
        using var planner = new DaevanionBoardPlanner(FilePath);
        planner.Follow(Draft(), Character(null));
        Assert.False(planner.StorageError);
        Assert.Equal((7, 0), (planner.EnteredPoints("ariel"), planner.SkillTargets));
    }

    [Fact]
    public void MarchutanUsesRecognizedPointsAndNeverMoreThanItsMaximum()
    {
        using var planner = new DaevanionBoardPlanner(FilePath);
        planner.Follow(Draft(), Character(null));
        Assert.Null(planner.State("marchutan").Points);
        planner.Follow(Draft(), Character(null) with { MarchutanPoints = 45 });
        Assert.Equal((45, 45), (planner.DetectedPoints("marchutan"), planner.State("marchutan").Points));
        // The last recognized points stay available without the running game.
        planner.Follow(Draft(), CharacterCombatSnapshot.Empty);
        Assert.Equal(45, planner.State("marchutan").Points);
        planner.SetPoints("marchutan", 500);
        Assert.Equal(180, planner.State("marchutan").Points);
    }

    [Fact]
    public void ActiveMarchutanNodesOfTheOwnLoginCostExactlyTheSpentPoints()
    {
        int[] active = [770001, 770002, 770003, 770007, 770008, 770018, 770019, 770021, 770022, 770034, 770035, 770036, 770051, 770052,
            770053, 770068, 770069, 770084, 770098, 770099, 770113, 770127, 770128, 770142, 770157, 770158, 770173, 770187, 770188];
        var board = MarchutanBoard.For(DaevanionCatalog.Default.Boards.First(b => b.Id == 71));
        var rules = DaevanionRuleCatalog.NodesOf(board).Where(n => active.Contains(n.Node.Id)).ToArray();
        Assert.Equal((active.Length, 45), (rules.Length, rules.Sum(n => n.Cost)));
    }

    [Fact]
    public async Task ARouteByHandReplacesTheCalculationUntilItIsDiscarded()
    {
        var draft = Draft();
        await draft.Submit(SkillBuild.Empty.Set(17150000, new(Board: 2)));
        int[] byHand;
        using (var planner = new DaevanionBoardPlanner(FilePath))
        {
            planner.Follow(draft, Character(120));
            planner.SetTarget("normal", "Critical", 4);
            await Settled(planner);
            var calculated = planner.State("normal").Plan!.NodeIds;
            var auras = planner.State("normal").Group.Boards.SelectMany(b => b.Nodes)
                .Where(n => calculated.Contains(n.Id) && n.Effects.Any(e => e.SkillId == 17150000)).ToArray();

            // The first step takes over the shown route and stops the calculation at once.
            planner.EditNode("normal", auras[0].Id, false);
            var state = planner.State("normal");
            Assert.Equal((true, true, false, 1), (state.Manual, state.Current, state.Busy, state.UndoSteps));
            Assert.DoesNotContain(auras[0].Id, state.Plan!.NodeIds);
            Assert.True(state.Plan.NodeIds.IsProperSubsetOf(calculated));
            Assert.False(state.Plan.SkillsReached);
            Assert.Equal(2, state.Skills[17150000]);
            Assert.Empty(state.Maxima);
            Assert.False(planner.State("ariel").Manual);

            // Start fields stay, and a step without effect cannot be taken back.
            planner.EditNode("normal", state.Group.Boards[0].Nodes.Single(n => n.Kind == DaevanionNodeKind.Start).Id, false);
            planner.EditNode("normal", auras[0].Id, false);
            Assert.Equal(1, planner.State("normal").UndoSteps);
            planner.EditNode("normal", auras[0].Id, true);
            Assert.True(planner.State("normal").Plan!.SkillsReached);
            planner.UndoNode("normal");
            Assert.True(state.Plan.NodeIds.SetEquals(planner.State("normal").Plan!.NodeIds));

            // Too few points are shown but block nothing; targets stay saved.
            planner.SetPoints("normal", 1);
            Assert.Equal(state.Plan.Cost - 1, planner.State("normal").Missing);
            Assert.Equal((4, 1), (planner.Target("normal", "Critical"), planner.ManualRoutes));
            planner.SetPoints("normal", null);
            byHand = [.. state.Plan.NodeIds];
        }
        using var again = new DaevanionBoardPlanner(FilePath);
        again.Follow(draft, Character(120));
        Assert.Equal((true, 0), (again.State("normal").Manual, again.State("normal").UndoSteps));
        Assert.True(again.State("normal").Plan!.NodeIds.SetEquals(byHand));
        again.CalculateAgain("normal");
        Assert.True(again.State("normal").Busy);
        await Settled(again);
        var route = again.State("normal");
        Assert.Equal((false, true, true, 0), (route.Manual, route.Plan!.SkillsReached, route.Plan.Count("Critical") >= 4, again.ManualRoutes));
    }

    [Fact]
    public async Task UndoingTheFirstStepByHandReturnsToTheCalculation()
    {
        using var planner = new DaevanionBoardPlanner(FilePath);
        planner.Follow(Draft(), Character(60));
        await Settled(planner, "ariel");
        // Nothing is wanted here, so the first added node starts from an empty board.
        int far = planner.State("ariel").Group.Boards[0].Nodes[^1].Id;
        planner.EditNode("ariel", far, true);
        Assert.Contains(far, planner.State("ariel").Plan!.NodeIds);
        planner.UndoNode("ariel");
        Assert.True(planner.State("ariel").Busy);
        await Settled(planner, "ariel");
        Assert.Equal((false, false, 0), (planner.State("ariel").Manual, planner.State("ariel").HasInputs, planner.State("ariel").Plan!.Cost));
        planner.UndoNode("ariel");
        Assert.False(planner.State("ariel").Manual);
        // Another class has its own routes and steps.
        planner.EditNode("ariel", far, true);
        planner.Follow(Draft("Templar"), Character(null));
        Assert.Equal((false, 0), (planner.State("ariel").Manual, planner.State("ariel").UndoSteps));
        planner.Follow(Draft(), Character(null));
        Assert.Contains(far, planner.State("ariel").Plan!.NodeIds);
    }

    [Fact]
    public async Task ABrawlerRouteFromBeforeTheReworkKeepsOnlyConnectedNodesThatStillExist()
    {
        var boards = DaevanionCatalog.Default.Boards.Where(b => b.ClassId == "Fighter" && DaevanionBoardPlanner.GroupOf(b.FamilyId) == "normal").ToArray();
        var kept = new DaevanionStatPlanner(boards).With(new HashSet<int>(), boards[0].Nodes[^1].Id);
        // The old boards had 153 places; many of their ids do not exist any more.
        int[] old = [.. kept, 910003, 910008, 910153, 919999];
        int alone = boards[0].Nodes.First(n => n.Kind != DaevanionNodeKind.Start && !kept.Contains(n.Id)
            && !DaevanionRuleCatalog.NodesOf(boards[0]).First(r => r.Node.Id == n.Id).NeighborIds.Any(id => kept.Contains(id) || old.Contains(id))).Id;
        Directory.CreateDirectory(_directory);
        File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(new { Overlay = true, Plans = new Dictionary<string, object>
        {
            ["Fighter"] = new { Stats = new { normal = new { NoSuchStat = 3 } }, Nodes = new { }, Points = new { }, Seen = new { }, Manual = new { normal = old.Append(alone).Distinct() } }
        } }));
        using var planner = new DaevanionBoardPlanner(FilePath);
        planner.Follow(Draft("Fighter"), CharacterCombatSnapshot.Empty);
        var state = planner.State("normal");
        Assert.False(planner.StorageError);
        Assert.True(state.Manual);
        var valid = new DaevanionStatPlanner(boards).Manual(old.ToHashSet()).NodeIds;
        Assert.True(state.Plan!.NodeIds.SetEquals(valid));
        Assert.True(state.Plan.NodeIds.IsSupersetOf(kept));
        Assert.DoesNotContain(alone, state.Plan.NodeIds); Assert.DoesNotContain(919999, state.Plan.NodeIds);
        planner.CalculateAgain("normal");
        await Settled(planner, onlyRoute: true);
        Assert.False(planner.State("normal").Failed);
    }

    [Fact]
    public void InputsSurviveARestartAndADamagedFileIsKept()
    {
        using (var planner = new DaevanionBoardPlanner(FilePath))
        {
            planner.Follow(Draft(), Character(null));
            planner.SetPoints("ariel", 33);
            planner.SetTarget("ariel", planner.State("ariel").Group.Boards[0].Nodes.SelectMany(n => n.Effects).First(e => e.StatId != null).StatId!, 1);
            planner.ToggleOverlay();
        }
        using (var planner = new DaevanionBoardPlanner(FilePath))
        {
            planner.Follow(Draft(), Character(null));
            Assert.Equal((33, 1, false), (planner.EnteredPoints("ariel"), planner.Targets, planner.OverlayVisible));
            planner.Follow(Draft("Templar"), Character(null));
            Assert.Equal((null, 0), (planner.EnteredPoints("ariel"), planner.Targets));
        }
        File.WriteAllText(FilePath, "{ damaged");
        using var broken = new DaevanionBoardPlanner(FilePath);
        Assert.True(broken.StorageError);
        broken.Follow(Draft(), Character(null));
        broken.SetPoints("ariel", 1);
        Assert.Equal("{ damaged", File.ReadAllText(FilePath));
    }

    [Fact]
    public void LockedBoardsAreExcludedForLowLevels()
    {
        using var planner = new DaevanionBoardPlanner();
        planner.Follow(Draft(), Character(10, 12));
        var group = planner.State("normal").Group;
        Assert.NotEmpty(group.Locked);
        Assert.Equal(4, group.Boards.Count + group.Locked.Count);
    }

    [Fact]
    public void LockedBoardsStayLockedWithoutTheRunningGame()
    {
        using (var planner = new DaevanionBoardPlanner(FilePath)) planner.Follow(Draft(), Character(10, 25));
        using var again = new DaevanionBoardPlanner(FilePath);
        again.Follow(Draft(), CharacterCombatSnapshot.Empty);
        Assert.Equal(["vaizel", "triniel"], again.State("normal").Group.Locked.Select(b => b.FamilyId).OrderByDescending(f => f));
        Assert.False(again.State("ariel").Group.Open);
    }

    [Fact]
    public void ACharacterKeepsClassTargetsButNeverForeignPoints()
    {
        var draft = Draft();
        using var planner = new DaevanionBoardPlanner(FilePath);
        planner.Follow(draft, Character(null));
        var stat = DaevanionStatPlanner.KindOf(planner.State("ariel").Group.Boards[0].Nodes.First(n => n.Kind == DaevanionNodeKind.Stat))!;
        planner.SetTarget("ariel", stat, 1);
        planner.SetPoints("normal", 90);
        foreach (var profile in new[] { "first", "second" })
        {
            draft.FollowCharacter(profile, 1, "Cleric");
            Assert.Equal(profile + "/Cleric", draft.PlanKey);
            planner.Follow(draft, Character(416));
            Assert.Equal((null, 416, 1), (planner.EnteredPoints("normal"), planner.State("normal").Points, planner.Target("ariel", stat)));
        }
    }

    [Fact]
    public async Task ACharacterSwitchTakesOverBeforeTheSkillPlanIsReady()
    {
        var draft = Draft();
        using var planner = new DaevanionBoardPlanner(FilePath);
        planner.Follow(draft, Character(null));
        planner.SetPoints("normal", 60);
        draft.Select("Templar", null);
        var pending = draft.Submit(SkillBuild.Empty);
        Assert.True(draft.Checking);
        planner.Follow(draft, Character(null));
        Assert.Equal("Templar", planner.ClassId);
        Assert.All(DaevanionBoardPlanner.GroupIds, id => Assert.All(planner.State(id).Group.Boards, b => Assert.Equal("Templar", b.ClassId)));
        planner.SetPoints("normal", 30);
        Assert.False(planner.State("normal").Busy);
        await pending;
        planner.Follow(draft, Character(null));
        Assert.Equal(30, planner.State("normal").Points);
        draft.Select("Cleric", null);
        planner.Follow(draft, Character(null));
        Assert.Equal(60, planner.EnteredPoints("normal"));
    }

    [Fact]
    public async Task MissingSkillPointsNeverPromiseMoreStats()
    {
        var draft = Draft();
        await draft.Submit(SkillBuild.Empty.Set(17150000, new(Board: 4)).Set(17060000, new(Board: 3)));
        using var planner = new DaevanionBoardPlanner();
        planner.Follow(draft, Character(5));
        await Settled(planner);
        var state = planner.State("normal");
        Assert.True(state.Missing > 0);
        Assert.NotEmpty(state.Maxima);
        Assert.All(state.Maxima, m => Assert.Equal(state.Plan!.Count(m.Key.Stat, m.Key.Board), m.Value));
    }

    [Fact]
    public async Task NoBoardMaximumExceedsTheGroupMaximum()
    {
        using var planner = new DaevanionBoardPlanner();
        foreach (int points in new[] { 40, 75, 120 })
        {
            planner.Follow(Draft(), Character(points));
            await Settled(planner);
            var state = planner.State("normal");
            Assert.All(state.Maxima, m => Assert.True(m.Value <= state.Maxima[(m.Key.Stat, null)]));
        }
    }

    [Fact]
    public void PictureKeepsNativeNodesAndOverlayApart()
    {
        var root = Path.Combine(TestPrerequisites.RepositoryRoot, "src", "Soulcrest.App", "wwwroot");
        foreach (var board in DaevanionCatalog.Default.Boards.Where(b => b.ClassId == "Cleric").OrderBy(b => b.Id)
            .Take(1).SelectMany(b => new[] { b, MarchutanBoard.For(b) }))
        {
            var start = board.Nodes.Single(n => n.Kind == DaevanionNodeKind.Start);
            var next = board.Nodes.First(n => Math.Abs(n.Row - start.Row) + Math.Abs(n.Column - start.Column) == 1);
            var route = new HashSet<int> { start.Id, next.Id };
            var plain = DaevanionBoardPicture.Render(board, new HashSet<int>(), null, new HashSet<int>(), "en", root);
            var planned = DaevanionBoardPicture.Render(board, route, route, new HashSet<int>(), "en", root);
            Assert.StartsWith("data:image/png;base64,", plain.Board);
            Assert.NotEqual(plain.Board, planned.Board);
            Assert.NotEqual(plain.Overlay, planned.Overlay);
            using var image = new Bitmap(new MemoryStream(Convert.FromBase64String(planned.Overlay.Split(',')[1])));
            Assert.Equal((planned.Width, planned.Height), (image.Width, image.Height));
            Assert.Equal(0, image.GetPixel(2, 2).A);
        }
        // Every stat gets its own node picture, so that cards of one quality stay distinguishable.
        var first = DaevanionCatalog.Default.Boards.First(b => b.FamilyId == "nezekan");
        var icons = first.Nodes.Where(n => n.Kind == DaevanionNodeKind.Stat).GroupBy(n => (n.FrameAssetId, n.Effects[0].StatId, n.Effects[0].Amount))
            .Select(g => DaevanionBoardPicture.NodeIcon(first, g.First(), "en", root)).ToArray();
        Assert.Equal(icons.Length, icons.Distinct().Count());
    }
}
