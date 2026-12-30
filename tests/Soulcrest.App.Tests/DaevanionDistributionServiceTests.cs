using System.Collections.Immutable;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Capture;
using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;
using Soulcrest.Core.Pets;
using Soulcrest.Ocr.Daevanion;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class DaevanionDistributionServiceTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DaevanionBoard Nezekan = DaevanionCatalog.Default.GetBoard("Cleric", "nezekan")!;
    private static string? Preview => Environment.GetEnvironmentVariable("SOULCREST_DISTRIBUTION_PREVIEW") is { Length: > 0 } folder ? folder : null;

    [Fact]
    public async Task ARouteCannotBeStartedWhileTheSkillPlannerChecksAChange()
    {
        using var f = new Fixture();
        await f.Plan(17150000);
        var before = f.Planner.State("normal").Plan!.NodeIds;
        var pending = f.Draft.Submit(SkillBuild.Empty.Set(17060000, new(Board: 1)));
        Assert.True(f.Draft.Checking);
        f.Planner.Follow(f.Draft, CharacterCombatSnapshot.Empty);
        f.Planner.SetPoints("normal", 80);
        Assert.False(f.Planner.State("normal").Current);
        Assert.False(f.Planner.StateOf(f.Planner.State("normal").Group.Boards[0])!.Current);
        Assert.False(f.Service.Start(f.Planner, "normal"));
        Assert.Equal(0, f.Service.Targets);
        await pending;
        await f.Plan(null);
        Assert.False(before.SetEquals(f.Planner.State("normal").Plan!.NodeIds));
        Assert.True(f.Service.Start(f.Planner, "normal"));
    }

    [Fact]
    public async Task ARouteByHandCanBeDistributedAndLaterStepsAskForAnUpdate()
    {
        using var f = new Fixture();
        await f.Plan(17150000);
        int far = f.Planner.State("normal").Group.Boards[0].Nodes[^1].Id;
        f.Planner.EditNode("normal", far, true);
        Assert.True(f.Service.Start(f.Planner, "normal"));
        Assert.True(f.Service.Matches(Fixture.Key, "normal", f.Planner.State("normal").Plan!.NodeIds));
        f.Planner.EditNode("normal", far, false);
        Assert.False(f.Service.Matches(Fixture.Key, "normal", f.Planner.State("normal").Plan!.NodeIds));
    }

    [Fact]
    public async Task OwnChangesInLiveGearStartAndUpdateTheGuidance()
    {
        using var f = new Fixture();
        f.Service.FollowLive(f.Planner);
        await f.Plan(17150000);
        f.Planner.SetTarget("normal", "Critical", 1);
        await Fixture.Until(() => f.Planner.State("normal").Current);
        // Neither the target board nor just looking at Live Gear starts anything.
        await f.Mode(true);
        Assert.Equal((true, 0, 0), (f.Planner.Live, f.Service.Targets, f.Planner.WaitingLiveRoutes));

        f.Planner.SetTarget("normal", "Critical", 3);
        await Fixture.Until(() => f.Planner.State("normal").Current && f.Guided);
        Assert.True(f.Service.View(Fixture.Key, "normal")!.On);

        // A level from the Skill Planner counts as well.
        f.Draft.EditLive(17060000, new(Board: 1));
        await f.Mode(true);
        await Fixture.Until(() => f.Planner.State("normal").Current && f.Guided);
        Assert.Contains(17060000, f.Planner.State("normal").Skills.Keys);

        // Hidden in the game stays hidden, but the target follows. The same route is not stored again.
        f.Service.Toggle(Fixture.Key);
        f.Planner.SetTarget("normal", "Critical", 2);
        await Fixture.Until(() => f.Planner.State("normal").Current && f.Guided);
        var view = f.Service.View(Fixture.Key, "normal")!;
        Assert.False(view.On);
        await f.Mode(true);
        Assert.Same(view, f.Service.View(Fixture.Key, "normal"));

        // After the end the next change starts again.
        f.Service.End(Fixture.Key, "normal");
        Assert.False(f.Service.Started(Fixture.Key, "normal"));
        f.Planner.EditNode("normal", f.Planner.State("normal").Group.Boards[0].Nodes[^1].Id, !f.Planner.State("normal").Plan!.NodeIds.Contains(f.Planner.State("normal").Group.Boards[0].Nodes[^1].Id));
        Assert.True(f.Guided);
        Assert.True(f.Service.View(Fixture.Key, "normal")!.On);

        // The target board never replaces it on its own.
        await f.Mode(false);
        f.Planner.SetTarget("normal", "Critical", 2);
        await Fixture.Until(() => f.Planner.State("normal").Current);
        await f.Mode(true);
        Assert.True(f.Guided);
    }

    [Fact]
    public async Task AResultOfTheOldRouteDoesNotUseUpALiveChange()
    {
        using var f = new Fixture();
        f.Service.FollowLive(f.Planner);
        await f.Plan(17150000);
        await f.Mode(true);
        var old = f.Planner.State("normal").Plan!.NodeIds;
        List<IReadOnlySet<int>> reported = [];
        f.Planner.LiveRouteChanged += (_, state) => reported.Add(state.Plan!.NodeIds);
        // A maximum of the old route arrives while the change is still being saved.
        f.Planner.Saving = f.Planner.ReportLive;
        f.Planner.SetTarget("normal", "Critical", 5);
        Assert.Empty(reported);
        await Fixture.Until(() => f.Planner.State("normal").Current && f.Guided);
        Assert.False(old.SetEquals(f.Planner.State("normal").Plan!.NodeIds));
    }

    [Fact]
    public async Task LeavingTheBoardsStillFinishesTheRouteForTheGame()
    {
        using var f = new Fixture();
        f.Service.FollowLive(f.Planner);
        await f.Plan(17150000);
        await f.Mode(true);
        f.Planner.SetTarget("normal", "Critical", 5);
        f.Planner.Pause();
        await Fixture.Until(() => f.Planner.State("normal") is { Current: true, Busy: false } && f.Guided);
        // Only the route: nobody looks at the maxima until the boards are opened again.
        Assert.Empty(f.Planner.State("normal").Maxima);
        f.Planner.Follow(f.Draft, CharacterCombatSnapshot.Empty);
        await Fixture.Until(() => f.Planner.State("normal").Maxima.Count > 0);
    }

    [Fact]
    public async Task ResettingTheLiveTargetsEndsTheGuidanceButKeepsItHidden()
    {
        using var f = new Fixture();
        f.Service.FollowLive(f.Planner);
        await f.Plan(17150000);
        await f.Mode(true);
        var stat = f.Planner.State("ariel").Group.Boards[0].Nodes.Select(DaevanionStatPlanner.KindOf).First(k => k is not null)!;
        f.Planner.SetTarget("ariel", stat, 1);
        await Fixture.Until(() => f.Service.Started(Fixture.Key, "ariel"));
        f.Service.Toggle(Fixture.Key);
        f.Planner.Clear("ariel");
        await Fixture.Until(() => !f.Service.Started(Fixture.Key, "ariel"));
        Assert.Equal(0, f.Service.Targets);
        f.Planner.SetTarget("ariel", stat, 1);
        await Fixture.Until(() => f.Service.Started(Fixture.Key, "ariel"));
        Assert.False(f.Service.View(Fixture.Key, "ariel")!.On);
    }

    [Fact]
    public async Task AStartedRouteStaysFrozenAndFollowsLiveNodes()
    {
        using var f = new Fixture();
        await f.Plan(17150000);
        Assert.Null(f.Service.View(Fixture.Key, "normal"));
        Assert.True(f.Service.Start(f.Planner, "normal"));
        var route = f.Planner.State("normal").Plan!.NodeIds;
        Assert.True(f.Service.Matches(Fixture.Key, "normal", route));
        Assert.True(f.Service.View(Fixture.Key, "normal")!.Paused);

        f.Publish([], 0);
        var view = f.Service.ForOverlay(f.Own, Nezekan)!;
        Assert.True(view.On); Assert.NotNull(view.Steps!.NextPurchase); Assert.Equal(4, view.Boards.Count);
        Assert.Same(view, f.Service.ForOverlay(f.Own, Nezekan));
        // An unrelated message must not cause a new picture.
        f.Publish([], 0); Assert.Same(view, f.Service.ForOverlay(f.Own, Nezekan));
        int first = view.Steps.NextPurchase!.Value;
        f.Publish([first], view.CostOf(first));
        var next = f.Service.ForOverlay(f.Own, Nezekan)!;
        Assert.DoesNotContain(first, next.Steps!.Purchases); Assert.Equal(view.Steps.Purchases.Count - 1, next.Steps.Purchases.Count);

        // A later plan only counts after an explicit update.
        await f.Plan(17060000);
        Assert.False(f.Service.Matches(Fixture.Key, "normal", f.Planner.State("normal").Plan!.NodeIds));
        Assert.Same(next, f.Service.ForOverlay(f.Own, Nezekan));
        Assert.True(f.Service.Start(f.Planner, "normal"));
        Assert.NotSame(next, f.Service.ForOverlay(f.Own, Nezekan));

        f.Service.Toggle(Fixture.Key); Assert.False(f.Service.ForOverlay(f.Own, Nezekan)!.On);
        using (var reloaded = new DaevanionDistributionService(f.Character, f.Source, f.File, () => f.Now))
            Assert.False(reloaded.ForOverlay(f.Own, Nezekan)!.On);
        f.Service.End(Fixture.Key, "normal"); Assert.Null(f.Service.ForOverlay(f.Own, Nezekan));
    }

    [Fact]
    public async Task PointsWithoutTheirNodeOnlyWaitBrieflyAndThenPause()
    {
        using var f = new Fixture();
        await f.Plan(17150000); f.Service.Start(f.Planner, "normal");
        f.Publish([], 0);
        var certain = f.Service.ForOverlay(f.Own, Nezekan)!;
        f.Publish([], 1); f.Now = f.Seen.AddMilliseconds(300);
        Assert.Equal(certain.Steps!.Purchases, f.Service.ForOverlay(f.Own, Nezekan)!.Steps!.Purchases);
        f.Now = f.Seen.AddSeconds(2);
        Assert.True(f.Service.ForOverlay(f.Own, Nezekan)!.Paused);
        // Once unclear, an old state never comes back on its own.
        f.Now = f.Seen; Assert.True(f.Service.ForOverlay(f.Own, Nezekan)!.Paused);
        f.Publish([], 0); Assert.False(f.Service.ForOverlay(f.Own, Nezekan)!.Paused);
        f.Publish([], 0, fresh: false); Assert.True(f.Service.ForOverlay(f.Own, Nezekan)!.Paused);
        // Another character of the same class has no target of its own.
        f.Profile = "other"; f.Publish([], 0); Assert.Null(f.Service.ForOverlay(f.Own, Nezekan));
        Assert.True(f.Service.View(Fixture.Key, "normal")!.Paused);
    }

    [Fact]
    public async Task FreePointsWaitTogetherWithTheirNode()
    {
        using var f = new Fixture();
        await f.Plan(17150000);
        int cost = f.Planner.State("normal").Plan!.Cost;
        f.Planner.SetPoints("normal", cost); await DaevanionBoardPlannerTests.Settled(f.Planner, onlyRoute: true);
        Assert.True(f.Service.Start(f.Planner, "normal"));
        f.Publish([], 0);
        var before = f.Service.ForOverlay(f.Own, Nezekan)!;
        int next = before.Steps!.NextPurchase!.Value, price = before.CostOf(next);
        Assert.Equal(0, before.Steps.Shortage); Assert.Equal(before.Steps.OpenCost, before.Steps.Free);
        // The spent points arrive first: nothing on the screen may change until the node follows.
        f.Publish([], price);
        Assert.Same(before, f.Service.ForOverlay(f.Own, Nezekan));
        f.Publish([next], price);
        var after = f.Service.ForOverlay(f.Own, Nezekan)!;
        Assert.Equal(before.Steps.Free - price, after.Steps!.Free); Assert.Equal(0, after.Steps.Shortage);
        // The same for a refund: its points only count once the node is gone.
        f.Publish([next], 0);
        Assert.Same(after, f.Service.ForOverlay(f.Own, Nezekan));
    }

    [Fact]
    public async Task ACharacterKeepsAndEndsSharedTargetsOnItsOwn()
    {
        using var f = new Fixture();
        const string plan = """{"Cleric":{"On":true,"Groups":{"normal":{"Nodes":[1],"First":[]},"ariel":{"Nodes":[2],"First":[]}}}}""";
        File.WriteAllText(f.File, plan);
        using (var service = new DaevanionDistributionService(f.Character, f.Source, f.File, () => f.Now))
        {
            f.Publish([], 0); await f.Plan(17150000);
            Assert.True(service.Started(Fixture.Key, "normal"));
            Assert.True(service.Start(f.Planner, "normal"));
            Assert.True(service.Started(Fixture.Key, "ariel"));
            Assert.True(service.Matches("Cleric", "normal", new HashSet<int> { 1 }));
            service.End(Fixture.Key, "normal"); service.End(Fixture.Key, "ariel");
            Assert.False(service.Started(Fixture.Key, "normal")); Assert.False(service.Started(Fixture.Key, "ariel"));
        }
        // Ended targets stay ended after a restart, and other characters still have the shared ones.
        using (var service = new DaevanionDistributionService(f.Character, f.Source, f.File, () => f.Now))
        {
            Assert.False(service.Started(Fixture.Key, "normal")); Assert.True(service.Started("other/Cleric", "normal"));
            service.End("other/Cleric", "ariel");
            Assert.True(service.Started("other/Cleric", "normal")); Assert.True(service.Started("Cleric", "ariel"));
            service.Toggle("other/Cleric"); Assert.True(service.View("third/Cleric", "normal")!.On);
            Assert.False(service.View("other/Cleric", "normal")!.On);
        }
    }

    [Fact]
    public void TheLastCertainBoardsAreOfferedAfterARestartAndForgottenOnAContradiction()
    {
        using var f = new Fixture();
        var file = Path.Combine(f.Directory, "boards.json");
        int first = DaevanionRuleCatalog.NodesOf(Nezekan).First(r => r.Node.Kind == DaevanionNodeKind.Start).NeighborIds[0];
        int cost = DaevanionRuleCatalog.NodesOf(Nezekan).First(r => r.Node.Id == first).Cost;
        using (var memory = new DaevanionBoardMemory(f.Character, f.Source, file))
        {
            f.Publish([first], cost); Assert.Equal(1, memory.Characters);
            // Points that do not fit the nodes yet never replace the certain state.
            f.Publish([first], cost + 1);
        }
        f.Own = f.Own with { ObservedAt = At.AddMinutes(1) };
        using (var memory = new DaevanionBoardMemory(f.Character, f.Source, file))
        {
            f.Source.Offers.Clear();
            f.Publish([], cost, fresh: true, boards: false);
            var offer = Assert.Single(f.Source.Offers);
            Assert.Equal([first], offer[1]);
            f.Publish([], cost, boards: false); Assert.Single(f.Source.Offers);
            f.Publish([], cost, conflict: true); Assert.Equal(0, memory.Characters);
        }
        File.WriteAllText(file, "{ broken");
        using var broken = new DaevanionBoardMemory(f.Character, f.Source, file);
        f.Publish([first], cost);
        Assert.True(broken.StorageError); Assert.Equal("{ broken", File.ReadAllText(file));
    }

    [Fact]
    public void AnUnreadableTargetFileIsNeverReplaced()
    {
        using var f = new Fixture();
        File.WriteAllText(f.File, "{ broken");
        using var service = new DaevanionDistributionService(f.Character, f.Source, f.File);
        Assert.True(service.StorageError); service.Toggle(Fixture.Key);
        Assert.Equal("{ broken", File.ReadAllText(f.File));
    }

    [Fact]
    public void MeasuredNodesCountForEqualNodesAndSkillNodesFollowTheirLevel()
    {
        using var f = new Fixture();
        var node = Nezekan.Nodes.First(n => n.Effects is [{ StatId: "HPMax" }]);
        var same = Nezekan.Nodes.Last(n => n.Effects is [{ StatId: "HPMax" }] && n.Effects[0].Amount == node.Effects[0].Amount);
        Assert.NotEqual(node.Id, same.Id);
        f.Publish([], 0);
        // Before the first purchase the own weights give a range; a stat without own weight stays unknown.
        Assert.Equal(new DaevanionNodeScore(20, 21, Estimated: true), f.Scores.For(Fixture.Key, node));
        Assert.Null(f.Scores.For(Fixture.Key, DaevanionCatalog.Default.GetBoard("Cleric", "ariel")!.Nodes.First(n => n.Effects is [{ StatId: "PvEAddDamage" }])));
        Assert.All(MarchutanBoard.For(Nezekan).Nodes.Where(n => n.Effects.All(e => e.StatId is not null)), n => Assert.Null(f.Scores.For(Fixture.Key, n)));
        f.Publish([], 0, score: new(node.Id, 19, At)); f.Publish([], 0, score: new(same.Id, 20, At)); f.Publish([], 0, score: new(same.Id, -4000, At));
        Assert.Equal(new DaevanionNodeScore(19, 20), f.Scores.For(Fixture.Key, same));
        Assert.True(f.Scores.For("other/Cleric", same)!.Estimated);
        // One value with another change in the same moment (seen: 221 instead of 21) does not widen the range.
        f.Publish([], 0, score: new(node.Id, 221, At));
        Assert.Equal(new DaevanionNodeScore(19, 20), f.Scores.For(Fixture.Key, same));
        using (var reloaded = new DaevanionNodeScoreService(f.Character, f.Source, f.ScoreFile))
            Assert.Equal("+19 – +20", reloaded.For(Fixture.Key, node)!.Text("de"));
        var skill = Nezekan.Nodes.First(n => n.Effects.Any(e => e.SkillId == 17150000));
        Assert.Equal(DaevanionSkillKind.Active, DaevanionCatalog.Default.GetSkill(17150000)!.Kind);
        f.SkillLevel = 15; f.Publish([], 0);
        Assert.Equal(new DaevanionNodeScore(900, 900, 16), f.Scores.For(Fixture.Key, skill));
        f.Publish([skill.Id], 2); Assert.Equal(100, f.Scores.For(Fixture.Key, skill)!.Min);
        f.Publish([skill.Id], 2, score: new(skill.Id, 5, At)); Assert.Equal(100, f.Scores.For(Fixture.Key, skill)!.Min);
    }

    [Fact]
    public void ThePanelNamesOneStepAndEveryState()
    {
        var free = Nezekan.Nodes.First(n => n.Kind == DaevanionNodeKind.Start);
        var rules = DaevanionRuleCatalog.NodesOf(Nezekan);
        int first = rules.First(r => r.Node.Id == free.Id).NeighborIds[0];
        DaevanionPanelContent Panel(DaevanionDistribution? steps, string language = "de") => DaevanionPanelContent.From(
            new("normal", true, 1, steps, [(Nezekan, steps?.Purchases.Count + steps?.Refunds.Count)]), Nezekan.Id, language);
        var buy = Panel(DaevanionDistribution.Calculate([Nezekan], new HashSet<int> { first }, new HashSet<int>(), 9));
        Assert.Equal("Als Nächstes kaufen", buy.Headline); Assert.EndsWith("noch 1", buy.Detail); Assert.Equal("9", buy.Free);
        var refund = Panel(DaevanionDistribution.Calculate([Nezekan], new HashSet<int> { first }, new HashSet<int> { rules.First(r => r.Node.Id == free.Id).NeighborIds[1] }, 0));
        Assert.Equal(DaevanionPanelTone.Refund, refund.Tone); Assert.Equal("−1", refund.Rows[0].Remove); Assert.Equal("+1", refund.Rows[0].Value);
        Assert.Equal("Stand unklar", Panel(null).Step); Assert.Equal("—", Panel(null).Free); Assert.Equal("?", Panel(null).Rows[0].Value);
        var done = Panel(DaevanionDistribution.Calculate([Nezekan], new HashSet<int> { first }, new HashSet<int> { first }, 0), "en");
        Assert.Equal("All assigned", done.Step); Assert.True(done.Rows[0].Done); Assert.Equal(1, done.Progress);
        var short_ = Panel(DaevanionDistribution.Calculate([Nezekan], new HashSet<int> { first }, new HashSet<int>(), 0));
        Assert.Equal("Kein Kauf möglich", short_.Step); Assert.Contains("fehl", short_.Detail);
    }

    [Fact]
    public void ANodeThatCannotBePaidYetNeverLooksLikeTheNextPurchase()
    {
        // As reported on 2026-12-24: the open board only misses one dear node, the points for it come from another board.
        var zikel = DaevanionCatalog.Default.GetBoard("Cleric", "zikel")!;
        var rules = DaevanionRuleCatalog.NodesOf(Nezekan).ToDictionary(r => r.Node.Id);
        var dear = rules.Values.First(r => r.Cost == 4);
        var start = Nezekan.Nodes.Single(n => n.Kind == DaevanionNodeKind.Start).Id;
        var from = new Dictionary<int, int> { [start] = start };
        var queue = new Queue<int>([start]);
        while (queue.TryDequeue(out int id)) foreach (int n in rules[id].NeighborIds) if (from.TryAdd(n, id)) queue.Enqueue(n);
        var target = new HashSet<int>();
        for (int at = dear.Node.Id; at != start; at = from[at]) target.Add(at);
        int spare = DaevanionRuleCatalog.NodesOf(zikel).First(r => r.Node.Kind == DaevanionNodeKind.Start).NeighborIds[0];
        var active = target.Where(id => id != dear.Node.Id).Append(spare).ToHashSet();
        DaevanionDistribution Steps(int free, HashSet<int> nodes) => DaevanionDistribution.Calculate([Nezekan, zikel], target, nodes, free, shown: Nezekan.Id);
        DaevanionPanelContent Panel(DaevanionDistribution s) => DaevanionPanelContent.From(new("normal", true, 1, s, [(Nezekan, 1), (zikel, s.Refunds.Count)]), Nezekan.Id, "de");
        int Colored(DaevanionDistribution s)
        {
            var detection = Detection(Nezekan, new(80, 80), 100, 79);
            using var image = new DaevanionRouteRenderer().RenderSteps(new(1700, 1700), Nezekan, detection, s);
            var bounds = detection.Nodes.Single(n => n.Row == dear.Node.Row && n.Column == dear.Node.Column).Bounds;
            return image.GetPixel(bounds.Right - 2, bounds.Top + 2).A;
        }
        var waiting = Steps(3, active);
        Assert.Equal(spare, waiting.NextRefund); Assert.Null(waiting.NextPurchase); Assert.Empty(waiting.Buyable);
        Assert.Equal(0, Colored(waiting)); Assert.Equal("Auf diesem Board reichen die Punkte noch nicht", Panel(waiting).Notice);
        active.Remove(spare);
        var ready = Steps(4, active);
        Assert.Equal(dear.Node.Id, ready.NextPurchase); Assert.True(Colored(ready) > 0); Assert.Null(Panel(ready).Notice);
    }

    [Fact]
    public void PointsAreOnlyCalledMissingWhenTheyReallyAre()
    {
        static DaevanionNode Node(int id, int row, int column, bool start = false) => new() { Id = id, Row = row, Column = column,
            Quality = DaevanionNodeQuality.Common, Kind = start ? DaevanionNodeKind.Start : DaevanionNodeKind.Stat };
        var open = Nezekan with { Id = 1, Nodes = [Node(100, 1, 1, true), Node(1, 1, 2)] };
        // The planned 13 hangs on the unplanned 12; its planned way is 14, 15, 16.
        var other = Nezekan with { Id = 2, Nodes = [Node(200, 1, 1, true), Node(12, 1, 2), Node(13, 1, 3), Node(14, 2, 1), Node(15, 2, 2), Node(16, 2, 3)] };
        DaevanionPanelContent Panel(int free, HashSet<int> active, HashSet<int> target)
        {
            var steps = DaevanionDistribution.Calculate([open, other], target, active, free, shown: open.Id);
            Assert.True((steps.NextRefund ?? steps.NextPurchase) > 1); Assert.DoesNotContain(1, steps.Buyable);
            return DaevanionPanelContent.From(new("normal", true, 1, steps, [(open, 1), (other, 3)]), open.Id, "de");
        }
        Assert.Equal("Dieses Board kommt nach dem nächsten Schritt", Panel(3, [12, 13], [1, 13, 14, 15, 16]).Notice);
        Assert.Equal("Auf diesem Board reichen die Punkte noch nicht", Panel(0, [12], [1]).Notice);
    }

    [Theory]
    [InlineData(1920, 1080, 62.0, 96)]
    [InlineData(2560, 1440, 82.0, 96)]
    [InlineData(3840, 2160, 123.0, 144)]
    public void ThePanelStaysInsideTheWindowBesideTheBoard(int width, int height, double spacing, int dpi)
    {
        var detection = Detection(Nezekan, new(width * .2, height * .1), spacing, spacing * .79);
        var content = DaevanionPanelContent.From(new("normal", true, 1, null, Enumerable.Repeat((Nezekan, (int?)null), 4).ToArray()), Nezekan.Id, "de");
        var layout = DaevanionPanelLayout.Build(content, Nezekan, detection, new(width, height), dpi: dpi);
        Assert.True(layout.HasSpace); Assert.True(new Rectangle(0, 0, width, height).Contains(layout.Bounds));
        Assert.True(layout.Bounds.Left > DaevanionToggleLayout.BoardArea(Nezekan, detection)!.Value.Right);
        Assert.True(layout.Bounds.Contains(layout.Button));
        Assert.False(DaevanionPanelLayout.Build(content, Nezekan, detection, new((int)DaevanionToggleLayout.BoardArea(Nezekan, detection)!.Value.Right + 40, height), dpi: dpi).HasSpace);
        using var image = layout.Render(content);
        Assert.Equal(layout.Bounds.Size, image.Size);
    }

    [Fact]
    public void FramesNeverTouchNodePicturesAndOnlyNodesForNowHaveABadge()
    {
        var detection = Detection(Nezekan, new(80, 80), 100, 79);
        var start = Nezekan.Nodes.Single(n => n.Kind == DaevanionNodeKind.Start);
        var target = Reach(Nezekan, 12);
        var steps = DaevanionDistribution.Calculate([Nezekan], target, new HashSet<int> { start.Id }, 99);
        using var image = new DaevanionRouteRenderer().RenderSteps(new(1700, 1700), Nezekan, detection, steps);
        var badge = 0;
        foreach (var anchor in detection.Nodes)
        {
            var id = Nezekan.Nodes.Single(n => n.Row == anchor.Row && n.Column == anchor.Column).Id;
            // The badges may reach into the corners of nodes; the middle always stays free.
            var middle = anchor.Bounds;
            Assert.Equal(0, image.GetPixel(middle.X + middle.Width / 2, middle.Y + middle.Height / 2).A);
            Assert.Equal(0, image.GetPixel(anchor.Bounds.Left + 1, anchor.Bounds.Bottom - 2).A);
            if (image.GetPixel(anchor.Bounds.Right - 2, anchor.Bounds.Top + 2).A > 0) { badge++; Assert.Contains(id, steps.Buyable); }
        }
        Assert.Equal(steps.Buyable.Count, badge); Assert.True(steps.Purchases.Count > badge);
        // Covered nodes (a tooltip of the game) get no frame at all.
        using var hidden = new DaevanionRouteRenderer().RenderSteps(new(1700, 1700), Nezekan, detection with { Nodes = [] }, steps);
        for (int x = 0; x < 1700; x += 9) for (int y = 0; y < 1700; y += 9) Assert.Equal(0, hidden.GetPixel(x, y).A);
    }

    [RequiresFact(TestRequirement.InteractiveDesktop)]
    public Task TheOverlayReplacesTheStatSwitchesAndFollowsPurchases() => DaevanionTestThread.Run(() =>
    {
        using var f = new Fixture();
        f.Plan(17150000).GetAwaiter().GetResult(); f.Service.Start(f.Planner, "normal");
        var settings = new SettingsService(); var backup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        using var capture = new GameCaptureService();
        using var network = new NetworkLootService(new ProgressService(Path.Combine(f.Directory, "progress.json"), new PetCatalog([])));
        try
        {
            settings.Update(s => { s.DaevanionOverlayEnabled = true; s.DaevanionNodeContentVisible = true; s.OverlayLanguage = "de"; });
            typeof(NetworkLootService).GetProperty(nameof(NetworkLootService.Running))!.SetValue(network, true);
            Rectangle? game = new(40, 40, 1240, 900);
            using var service = new DaevanionService(network, settings, capture, () => game);
            network.ObserveIdentity("own", f.Own.Identity, DateTimeOffset.UnixEpoch);
            f.Own = network.OwnCharacter!;
            f.Publish([], 0);
            using var form = new DaevanionOverlayForm(service, settings, distribution: f.Service);
            void Show()
            {
                var snapshot = new DaevanionSnapshot(network.OwnCharacter!, Nezekan, game!.Value, Stopwatch.GetTimestamp(), Detection(Nezekan, new(-40, -20), 66, 52), "de");
                Assert.True(service.TryPublishObservation(snapshot, service.ObservationRevision));
                form.Present();
            }
            Show();
            Assert.True(form.DistributeWindow.Visible); Assert.True(form.DistributeWindow.ContentVisible);
            Assert.False(form.DistributeWindow.Bounds.IntersectsWith(form.ToggleWindow.Bounds));
            Assert.False(form.StatRailWindow.Visible); Assert.True(form.PanelWindow.Visible); Assert.True(form.EndWindow.Visible); Assert.True(form.RouteWindow.Visible);
            Assert.NotEqual(0, NativeMethods.GetWindowLongPtr(form.PanelWindow.Handle, NativeMethods.GWL_EXSTYLE) & NativeMethods.WS_EX_TRANSPARENT);
            var before = form.PanelWindow.Content!;
            int next = f.Service.ForOverlay(f.Own, Nezekan)!.Steps!.NextPurchase!.Value;
            f.Publish([next], f.Service.ForOverlay(f.Own, Nezekan)!.CostOf(next)); Show();
            Assert.NotEqual(before.Detail + before.Step, form.PanelWindow.Content!.Detail + form.PanelWindow.Content.Step);
            f.Publish([next], 0); f.Now = f.Seen.AddSeconds(9); Show();
            Assert.Equal(DaevanionPanelTone.Paused, form.PanelWindow.Content!.Tone); Assert.False(form.RouteWindow.Visible);
            f.Service.Toggle(Fixture.Key); Show();
            Assert.True(form.DistributeWindow.Visible); Assert.False(form.PanelWindow.Visible); Assert.False(form.EndWindow.Visible); Assert.True(form.StatRailWindow.Visible);
            f.Service.End(Fixture.Key, "normal"); Show();
            Assert.False(form.DistributeWindow.Visible); Assert.True(form.ToggleWindow.Visible);
        }
        finally { if (backup is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, backup); }
    });

    [Fact]
    public async Task ThePlannerShowsSkillNodesValuesAndTheStartButton()
    {
        using var f = new Fixture();
        var language = UiText.Language;
        try
        {
            UiText.Language = Preview is null ? "en" : "de";
            await f.Draft.Submit(SkillBuild.Empty.Set(17150000, new(Target: 16, Board: 2)).Set(17060000, new(Board: 1)));
            var stat = DaevanionStatPlanner.KindOf(Nezekan.Nodes.First(n => n.Effects is [{ StatId: "Critical" }]))!;
            f.Planner.SetPoints("normal", 60);
            await f.Plan(null);
            f.Planner.SetTarget("normal", stat, 5);
            await DaevanionBoardPlannerTests.Settled(f.Planner, onlyRoute: true);
            var route = f.Planner.State("normal");
            var pick = Nezekan.Nodes.First(n => n.Effects.Any(e => e.SkillId is int id && id is not 17150000 and not 17060000) && !route.Plan!.NodeIds.Contains(n.Id)).Effects[0].SkillId!.Value;
            f.Planner.SetTarget("normal", DaevanionStatPlanner.SkillKey(pick), 1);
            await DaevanionBoardPlannerTests.Settled(f.Planner);
            foreach (var (id, value) in new[] { ("Critical", 35L), ("HPMax", 21L), ("MPMax", 13L), ("Defense", 21L), ("FixingDamage", 78L) })
                f.Publish([], 0, score: new(Nezekan.Nodes.First(n => n.Effects is [{ StatId: { } s }] && s == id).Id, value, At));
            var html = await f.Html();
            Assert.Equal(22, Regex.Matches(html, "data-board-skill=").Count); Assert.Equal(88, Regex.Matches(html, "data-skill-node=").Count);
            var state = f.Planner.State("normal");
            var marked = Regex.Matches(html, "data-skill-node=\"(\\d+)\" data-planned=\"yes\"").Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
            Assert.Equal(state.Group.Boards.SelectMany(b => b.Nodes).Where(state.Planned).Select(n => n.Id).ToHashSet(), marked);
            Assert.InRange(marked.Count, 3, 88);
            string Card(string kind, object key) => Regex.Match(html, $"<article[^>]*data-board-{kind}=\"{Regex.Escape(key.ToString()!)}\".*?</article>", RegexOptions.Singleline).Value;
            // Exactly the wanted cards are highlighted; nodes only needed by the Skill Planner are named on theirs.
            Assert.Equal(2, Regex.Matches(html, "bp-goal[^>]*>" + (Preview is null ? "Target" : "Ziel") + "<").Count);
            Assert.Contains("class=\"target\"", Card("skill", pick)); Assert.Contains("bp-goal", Card("skill", pick)); Assert.Contains("bp-goal", Card("stat", stat));
            Assert.Contains("class=\"planned\"", Card("skill", 17150000)); Assert.Contains("data-skill-needed", Card("skill", 17150000));
            Assert.Matches("data-stat-max[^>]*>[1-4]</b> / 4", Card("skill", pick));
            // Combat score belongs to the Skill Planner only (user decision 2026-12-23); nodes keep their level.
            var aura = Regex.Match(html, "data-board-skill=\"17150000\".*?</article>", RegexOptions.Singleline).Value;
            Assert.Contains("data-skill-node-level", aura);
            Assert.DoesNotContain("data-skill-total", html); Assert.DoesNotContain("combat-score.png", html); Assert.DoesNotContain("Combat Score", html);
            Assert.All(marked, id => Assert.Contains(state.Group.Boards.SelectMany(b => b.Nodes).Single(n => n.Id == id).Effects[0].SkillId!.Value, new[] { 17150000, 17060000, pick }));
            var card = Regex.Match(html, "<article[^>]*data-board-stat=\"" + Regex.Escape(stat) + "\".*?</article>", RegexOptions.Singleline).Value;
            Assert.DoesNotContain("+35", card);
            // The planned skill cards: 16 is confirmed step by step from level 2, one more step gives 200.
            var skills = await f.Html(false);
            Assert.Contains("+2,", Regex.Match(skills, "data-planner-skill=\"17150000\".*?</article>", RegexOptions.Singleline).Value.Replace("+2.", "+2,"));
            Assert.Equal(Regex.Matches(skills, "data-planner-skill=").Count, Regex.Matches(skills, "data-skill-total").Count);
            Assert.Contains("+200", Regex.Match(skills, "data-planner-skill=\"17150000\".*?</article>", RegexOptions.Singleline).Value);
            if (Preview is { } skillFolder) { System.IO.Directory.CreateDirectory(skillFolder); File.WriteAllText(Path.Combine(skillFolder, "skills.html"), skills); }
            Assert.Contains("data-distribute=\"start\"", html); Assert.DoesNotContain("data-distribute=\"end\"", html);
            Assert.True(f.Service.Start(f.Planner, "normal")); f.Publish([], 0);
            html = await f.Html();
            Assert.Contains("data-distribute=\"end\"", html); Assert.Contains("data-distribute-state=\"buy\"", html);
            if (Preview is { } folder) f.WritePreview(folder, html);
        }
        finally { UiText.Language = language; }
    }

    [Fact]
    public void MarchutanGetsTheSameOverlayAsTheOtherBoards()
    {
        var board = DaevanionService.BoardOf("Cleric", "marchutan")!;
        Assert.Same(board, DaevanionService.BoardOf("Cleric", "marchutan"));
        Assert.Null(DaevanionService.BoardOf("Unknown", "marchutan"));
        Assert.Same(Nezekan, DaevanionService.BoardOf("Cleric", "nezekan"));
        var size = new Size(1920, 1080);
        var detection = Detection(board, new(420, 60), 64, 58);
        var active = Reach(board, 6); var target = Reach(board, 20);
        var steps = DaevanionDistribution.Calculate([board], target, active, 45);
        Assert.NotNull(steps.NextPurchase);
        using var frames = new DaevanionRouteRenderer().RenderSteps(size, board, detection, steps);
        var next = board.Nodes.Single(n => n.Id == steps.NextPurchase);
        var center = new Point((int)(420 + (next.Column - 1) * 64), (int)(60 + (next.Row - 1) * 64));
        Assert.Contains(Enumerable.Range(-45, 91), x => frames.GetPixel(center.X + x, center.Y).A > 0);
        foreach (var language in new[] { "de", "en" })
        {
            using var renderer = new DaevanionOverlayRenderer();
            using var nodes = renderer.Render(size, board, detection.Nodes, language, default, detection.Spacing);
            var rail = DaevanionStatRailLayout.Build(board, detection, size, new HashSet<string>(), language);
            Assert.True(rail.HasSpace);
            Assert.Equal(board.Nodes.SelectMany(n => n.Effects).Select(e => e.StatId).Distinct().Count(), DaevanionStatRailLayout.StatsFor(board).Count);
            Assert.All(rail.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Label)));
            var content = DaevanionPanelContent.From(new("marchutan", true, 1, steps, [(board, steps.Purchases.Count)]), board.Id, language);
            var layout = DaevanionPanelLayout.Build(content, board, detection, size);
            Assert.True(layout.HasSpace); Assert.False(DaevanionToggleLayout.Bounds(board, detection, size, 96).IsEmpty);
            if (Preview is not { } folder || language != "de") continue;
            System.IO.Directory.CreateDirectory(folder);
            using var image = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(image))
            {
                g.Clear(Color.FromArgb(17, 23, 26));
                var layers = DaevanionBoardPicture.Render(board, active, null, new HashSet<int>(), language);
                double half = DaevanionBoardPicture.NodeSize / 2d, scale = 64d / DaevanionBoardPicture.Spacing;
                foreach (var data in new[] { layers.Board })
                {
                    using var picture = new Bitmap(new MemoryStream(Convert.FromBase64String(data[(data.IndexOf(',') + 1)..])));
                    int row = board.Nodes.Min(n => n.Row), column = board.Nodes.Min(n => n.Column);
                    g.DrawImage(picture, (float)(420 + (column - 1) * 64 - (DaevanionBoardPicture.Margin + half) * scale), (float)(60 + (row - 1) * 64 - (DaevanionBoardPicture.Margin + half) * scale),
                        (float)(picture.Width * scale), (float)(picture.Height * scale));
                }
                g.DrawImage(nodes, 0, 0, size.Width, size.Height); g.DrawImage(frames, 0, 0, size.Width, size.Height);
                using var panel = layout.Render(content);
                g.DrawImage(panel, layout.Bounds);
                DaevanionToggleRenderer.Paint(g, layout.Button, false, language, kind: DaevanionToggleKind.End);
            }
            image.Save(Path.Combine(folder, "marchutan.png"), ImageFormat.Png);
        }

    }

    private static HashSet<int> Reach(DaevanionBoard board, int count)
    {
        var rules = DaevanionRuleCatalog.NodesOf(board).ToDictionary(r => r.Node.Id);
        var found = new List<int> { board.Nodes.Single(n => n.Kind == DaevanionNodeKind.Start).Id };
        for (int i = 0; found.Count < count; i++) foreach (int id in rules[found[i]].NeighborIds) if (!found.Contains(id)) found.Add(id);
        return found.ToHashSet();
    }

    private static DaevanionBoardDetection Detection(DaevanionBoard board, PointD origin, double spacing, double size) => new(board.FamilyId, new(origin.X, origin.Y), spacing, size,
        board.Nodes.Where(n => n.Kind != DaevanionNodeKind.Start).Select(n => new DaevanionNodeAnchor(n.Row, n.Column,
            new((int)(origin.X + (n.Column - 1) * spacing - size / 2), (int)(origin.Y + (n.Row - 1) * spacing - size / 2), (int)size, (int)size), .95)).ToArray(), .95) { StartVisible = true };
    private readonly record struct PointD(double X, double Y);

    private sealed class Fixture : IDisposable
    {
        internal const string Key = "profile-a/Cleric";
        internal readonly string Directory = Path.Combine(Path.GetTempPath(), "soulcrest-distribution-" + Guid.NewGuid().ToString("N"));
        internal string File => Path.Combine(Directory, "distribution.json");
        internal string ScoreFile => Path.Combine(Directory, "scores.json");
        internal readonly CombatWorkspaceViewTests.Source Source = new();
        internal readonly OwnSkillStateService Skills;
        internal readonly CharacterCombatStateService Character;
        internal readonly DaevanionDistributionService Service;
        internal readonly DaevanionNodeScoreService Scores;
        internal readonly DaevanionBoardPlanner Planner = new();
        private static readonly LiveEquipment Gear = new(new Dictionary<int, int> { [17150000] = 1 }, [], 1, 0, true, DateTimeOffset.UnixEpoch);
        internal readonly ArcanaDraft Draft = new() { LiveEquipmentOf = (_, _) => Gear };
        internal OwnCharacterContext Own = new(new(101, 501, 300, "Synthetic") { ClassId = "Cleric" }, 7) { ObservedAt = At };
        internal string Profile = "profile-a";
        internal int SkillLevel = 10;
        internal DateTimeOffset Now = At, Seen = At;
        private long _sequence;
        internal Fixture()
        {
            System.IO.Directory.CreateDirectory(Directory);
            LootTrackerCharacterSnapshot? Resolve(OwnCharacterContext _) => new(Profile, "Synthetic");
            Skills = new(Source, Resolve); Character = new(Source, Skills, Resolve);
            Service = new(Character, Source, File, () => Now); Scores = new(Character, Source, ScoreFile);
            Draft.Select("Cleric", null);
        }
        internal static async Task Until(Func<bool> done)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            while (!done()) await Task.Delay(20, timeout.Token);
        }
        /// <summary>Shows the board of one gear mode with the current draft.</summary>
        internal async Task Mode(bool live)
        {
            Draft.SelectGearMode(live);
            await Until(() => !live || !Draft.LiveChecking && Draft.LiveSolution is not null);
            Planner.Follow(Draft, CharacterCombatSnapshot.Empty);
            await Until(() => Planner.State("normal").Current);
        }
        internal bool Guided => Service.Matches(Key, "normal", Planner.State("normal").Plan!.NodeIds);
        /// <summary>One skill node (or the current draft) as the route, stored under the key of the played character.</summary>
        internal async Task Plan(int? skill)
        {
            if (skill is int id) { await Draft.Submit(SkillBuild.Empty.Set(id, new(Board: 2))); Planner.SetPoints("normal", 60); }
            typeof(ArcanaDraft).GetField("_key", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(Draft, Key);
            Planner.Follow(Draft, CharacterCombatSnapshot.Empty);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            while (!Planner.State("normal").Current) await Task.Delay(20, timeout.Token);
        }
        internal void Publish(int[] nodes, int used, bool fresh = true, DaevanionNodeScoreObservation? score = null, bool boards = true, bool conflict = false)
        {
            var sequence = ++_sequence; Seen = At.AddSeconds(sequence); Now = Seen;
            var skills = ImmutableDictionary<int, OwnSkillLevel>.Empty.Add(17150000, new(17150000, SkillLevel, SkillLevel, null));
            Source.SkillSnapshot = new(Own, skills, true, true, Seen, sequence, "synthetic-skills");
            Source.CombatSnapshot = new()
            {
                Character = Own, ClassId = "Cleric", CharacterLevel = 45, Generation = Own.Generation, Sequence = sequence, NodeScore = score,
                DaevanionBoards = conflict ? new(null, NetworkCombatSourceStatus.Conflict, false, Seen, sequence, "synthetic")
                    : !boards ? NetworkCombatDomain<CharacterDaevanionState>.Unknown : new(new(ImmutableDictionary<int, ImmutableHashSet<int>>.Empty.Add(Nezekan.Id, [.. nodes])),
                    NetworkCombatSourceStatus.Partial, fresh, Seen, sequence, "own-daevanion-node-update"),
                DaevanionPoints = new(new(ImmutableDictionary<byte, ushort>.Empty.Add(1, (ushort)used), ImmutableDictionary<byte, ushort>.Empty),
                    NetworkCombatSourceStatus.Partial, fresh, Seen, sequence, "own-used-daevanion-point-map")
            };
            Source.Raise();
        }
        internal async Task<string> Html(bool board = true)
        {
            var services = new ServiceCollection(); services.AddLogging();
            services.AddSingleton(Planner); services.AddSingleton(Service); services.AddSingleton(Scores);
            var provider = services.BuildServiceProvider();
            await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            if (!board) return await renderer.Dispatcher.InvokeAsync(async () => WebUtility.HtmlDecode((await renderer.RenderComponentAsync<SkillPlannerView>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(SkillPlannerView.Draft)] = Draft }))).ToHtmlString()));
            return await renderer.Dispatcher.InvokeAsync(async () => WebUtility.HtmlDecode((await renderer.RenderComponentAsync<CurrentBoards>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(CurrentBoards.Character)] = CharacterCombatSnapshot.Empty, [nameof(CurrentBoards.Draft)] = Draft }))).ToHtmlString()));
        }
        internal void WritePreview(string folder, string html)
        {
            System.IO.Directory.CreateDirectory(folder);
            System.IO.File.WriteAllText(Path.Combine(folder, "planner.html"), html);
            // The overlay as the player sees it: the board, then all windows of the production renderers.
            var view = Service.ForOverlay(Own, Nezekan)!;
            var active = Reach(Nezekan, 9).Where(id => id != view.Steps!.NextPurchase).ToArray();
            using var native = new Bitmap(1, 1);
            var layers = DaevanionBoardPicture.Render(Nezekan, active.ToHashSet(), null, new HashSet<int>(), "de");
            Bitmap Layer(string data) => new(new MemoryStream(Convert.FromBase64String(data[(data.IndexOf(',') + 1)..])));
            int cost = DaevanionRuleCatalog.NodesOf(Nezekan).Where(r => active.Contains(r.Node.Id)).Sum(r => r.Cost);
            Publish(active, cost);
            view = Service.ForOverlay(Own, Nezekan)!;
            const int top = 70, left = 30;
            using var board = Layer(layers.Board); using var overlay = Layer(layers.Overlay);
            var size = new Size(board.Width + left + 290, board.Height + top + 20);
            int row = Nezekan.Nodes.Min(n => n.Row), column = Nezekan.Nodes.Min(n => n.Column);
            double half = DaevanionBoardPicture.NodeSize / 2d;
            var detection = Detection(Nezekan, new(left + DaevanionBoardPicture.Margin + half - (column - 1) * DaevanionBoardPicture.Spacing,
                top + DaevanionBoardPicture.Margin + half - (row - 1) * DaevanionBoardPicture.Spacing), DaevanionBoardPicture.Spacing, DaevanionBoardPicture.NodeSize);
            var content = DaevanionPanelContent.From(view, Nezekan.Id, "de");
            var layout = DaevanionPanelLayout.Build(content, Nezekan, detection, size, dpi: 120);
            using var image = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(image))
            {
                g.Clear(Color.FromArgb(17, 23, 26));
                g.DrawImage(board, left, top, board.Width, board.Height); g.DrawImage(overlay, left, top, overlay.Width, overlay.Height);
                using var frames = new DaevanionRouteRenderer().RenderSteps(size, Nezekan, detection, view.Steps!);
                g.DrawImage(frames, 0, 0, size.Width, size.Height);
                using var panel = layout.Render(content);
                g.DrawImage(panel, layout.Bounds);
                DaevanionToggleRenderer.Paint(g, layout.Button, false, "de", kind: DaevanionToggleKind.End);
                var toggle = DaevanionToggleLayout.Bounds(Nezekan, detection, size, 120);
                DaevanionToggleRenderer.Paint(g, toggle, true, "de");
                DaevanionToggleRenderer.Paint(g, DaevanionToggleLayout.Beside(toggle, DaevanionToggleLayout.BoardArea(Nezekan, detection)!.Value, size, 120), true, "de", kind: DaevanionToggleKind.Distribute);
            }
            image.Save(Path.Combine(folder, "overlay.png"), ImageFormat.Png);
        }
        public void Dispose()
        {
            Service.Dispose(); Scores.Dispose(); Planner.Dispose(); Character.Dispose(); Skills.Dispose();
            System.IO.Directory.Delete(Directory, true);
        }
    }
}

internal static class DaevanionTestThread
{
    internal static Task Run(Action action)
    {
        var done = new TaskCompletionSource();
        var thread = new Thread(() => { try { action(); done.SetResult(); } catch (Exception error) { done.SetException(error); } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        return done.Task;
    }
}
