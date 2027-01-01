using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Combat;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class ArcanaDraftLiveTests
{
    private const int Aura = 17150000, Bolt = 17060000;
    private static OwnedArcanaCard Card(bool worn, params ArcanaLine[] lines) => new(ArcanaCard.Chalice, "vigor", lines, worn);
    private static LiveEquipment Own(int gear, bool all = true) => new(new Dictionary<int, int> { [Aura] = gear },
        [Card(true, new ArcanaLine(Bolt, 4)), Card(false, new ArcanaLine(Aura, 3))], gear, 0, all, DateTimeOffset.UnixEpoch);

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 400 && !done(); i++) await Task.Delay(25);
        Assert.True(done());
    }

    [Fact]
    public async Task LiveGearHasItsOwnResultAndNeverChangesTheTargetPlan()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "plan.json");
        var equipment = Own(1);
        var draft = new ArcanaDraft(path) { LiveEquipmentOf = (profile, job) => profile == "me" && job == "Cleric" ? equipment : null };
        draft.FollowCharacter("me", 1, "Cleric");
        await draft.Edit(Aura, new(20, Arcana: 6));
        var (build, solution, plan) = (draft.Build, draft.Solution, draft.Plan);
        Assert.True(draft.AddPreset("Target"));

        draft.SelectGearMode(true);
        await Until(() => draft.LiveSolution != null);
        // Follows the target levels, but uses the real gear and cards.
        Assert.Equal(new SkillInput(20), draft.LiveInputs[Aura]);
        Assert.Equal(new SkillAllocation(9, 4, 3, 1), draft.LiveSolution!.Levels[Aura]);
        Assert.Equal(4, draft.ShownBoards![Aura]);
        draft.ShowMaxima();
        await Until(() => draft.LiveMaxima.Count == 22);
        Assert.Equal(18, draft.LiveMaxima[Aura]);

        draft.EditLive(Aura, new(16));
        await Until(() => !draft.LiveChecking && draft.LiveSolution!.Levels[Aura].Total == 16);
        draft.EditLive(Aura, new(99));
        Assert.NotNull(draft.LiveProblem);
        Assert.Equal(16, draft.LiveInputs[Aura].Target);
        // Better gear in the game counts at once.
        equipment = Own(4);
        draft.FollowCharacter("me", 1, "Cleric");
        await Until(() => !draft.LiveChecking && draft.LiveSolution?.Levels[Aura].Gear == 4);

        Assert.Same(build, draft.Build);
        Assert.Same(solution, draft.Solution);
        Assert.Same(plan, draft.Plan);
        Assert.False(draft.PresetChanged);
        Assert.Same(plan, (await draft.PlanFor("me", "Cleric")).Plan);

        var restored = new ArcanaDraft(path) { LiveEquipmentOf = (_, _) => equipment };
        Assert.True(restored.UseLiveGear);
        restored.FollowCharacter("me", 1, "Cleric");
        await Until(() => restored.LiveSolution != null);
        Assert.Equal(16, restored.LiveInputs[Aura].Target);
        restored.UseTargetLevels();
        Assert.False(restored.HasLiveInputs);
        await Until(() => !restored.LiveChecking && restored.LiveSolution!.Levels[Aura].Total == 20);

        draft.SelectGearMode(false);
        Assert.Null(draft.LiveSolution);
        Assert.Same(build, draft.Build);
    }

    [Fact]
    public async Task StigmaAndCooldownEntriesOfLiveGearNeverReachTheTargetPlanOrItsPreset()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "plan.json");
        var skill = StigmaCatalog.Default.ForClass("Cleric").First().Id;
        var draft = new ArcanaDraft(path) { LiveEquipmentOf = (_, _) => Own(1) };
        draft.FollowCharacter("me", 1, "Cleric");
        await draft.Edit(Aura, new(20));
        Assert.True(draft.SetStigma(skill, 5));
        Assert.True(draft.SetCooldownReduction(12));
        Assert.True(draft.AddPreset("Target"));

        draft.SelectGearMode(true);
        Assert.False(draft.HasLiveInputs);
        Assert.Equal((5, 12m), (draft.StigmaLevel(skill), draft.CooldownReduction));
        Assert.True(draft.SetStigma(skill, 8));
        Assert.True(draft.SetCooldownReduction(null));
        Assert.True(draft.HasLiveInputs);
        Assert.Equal((8, null), (draft.StigmaLevel(skill), draft.CooldownReduction));
        Assert.Equal(5, draft.PlannedStigma[skill]);
        Assert.False(draft.PresetChanged);
        Assert.Equal((5, 12m), (draft.ActivePreset!.Stigma![skill], draft.ActivePreset.CooldownReduction));
        // Saving a preset stores the target plan, whatever the page shows.
        Assert.True(draft.UpdatePreset());
        Assert.Equal((5, 12m), (draft.ActivePreset!.Stigma![skill], draft.ActivePreset.CooldownReduction));
        var html = await Render(draft);
        Assert.Contains("data-target-level=\"20\"", html);
        Assert.Contains("data-target-stigma=\"5\"", html);
        Assert.Contains("data-plan-scope=\"live\"", html);

        var restored = new ArcanaDraft(path) { LiveEquipmentOf = (_, _) => Own(1) };
        restored.FollowCharacter("me", 1, "Cleric");
        Assert.Equal((8, null), (restored.StigmaLevel(skill), restored.CooldownReduction));
        restored.SelectGearMode(false);
        Assert.Equal((5, 12m), (restored.StigmaLevel(skill), restored.CooldownReduction));
        html = await Render(restored);
        Assert.Contains("data-plan-scope=\"target\"", html);
        Assert.DoesNotContain("data-target-level", html);
        restored.SelectGearMode(true);
        restored.UseTargetLevels();
        Assert.False(restored.HasLiveInputs);
        Assert.Equal((5, 12m), (restored.StigmaLevel(skill), restored.CooldownReduction));
    }

    [Fact]
    public async Task TheOtherPlanIsOnlyCalculatedForAnOpenSwitchAndOnlyOnce()
    {
        int plans = 0, maxima = 0;
        var equipment = Own(1);
        var draft = new ArcanaDraft
        {
            LiveEquipmentOf = (_, _) => equipment,
            LiveBest = (job, inputs, own, token) => { Interlocked.Increment(ref plans); return LiveSkillPlanner.Solve(job, inputs, own, token); },
            LiveMaximum = (job, inputs, own, plan, id, token) => { Interlocked.Increment(ref maxima); return 1; }
        };
        draft.FollowCharacter("me", 1, "Cleric");
        await draft.Edit(Aura, new(20, Arcana: 6));
        await Task.Delay(250);
        Assert.Equal((false, 0), (draft.Comparing, plans));
        Assert.Null(draft.LiveResult);

        var open = draft.CompareGear();
        await Until(() => draft.LiveResult != null);
        Assert.Equal(new SkillAllocation(9, 4, 3, 1), draft.LiveResult!.Levels[Aura]);
        Assert.Null(draft.LiveSolution);
        // Equal reports of the game calculate nothing, better gear does.
        for (int i = 0; i < 20; i++) { equipment = Own(1); draft.FollowCharacter("me", 1, "Cleric"); }
        await Task.Delay(250);
        Assert.Equal((1, 0), (plans, maxima));
        equipment = Own(4);
        draft.FollowCharacter("me", 1, "Cleric");
        Assert.Null(draft.LiveResult);
        await Until(() => draft.LiveResult?.Levels[Aura].Gear == 4);
        Assert.Equal(2, plans);

        // In Live Gear the shown plan is the result. Back in Target Gear it stays and is not calculated again.
        draft.SelectGearMode(true);
        await Until(() => draft.LiveResult != null);
        var shown = draft.LiveSolution;
        Assert.Same(shown, draft.LiveResult);
        int before = plans;
        draft.SelectGearMode(false);
        await Task.Delay(250);
        Assert.Same(shown, draft.LiveResult);
        Assert.Equal((before, 0), (plans, maxima));

        open.Dispose(); open.Dispose();
        Assert.False(draft.Comparing);
        equipment = Own(2);
        draft.FollowCharacter("me", 1, "Cleric");
        await Task.Delay(250);
        Assert.Equal(before, plans);
    }

    [Fact]
    public async Task AFailedComparisonWaitsForTheNextVisit()
    {
        int plans = 0;
        var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => Own(1), LiveBest = (_, _, _, _) => { Interlocked.Increment(ref plans); throw new SkillLimitException("test"); } };
        draft.FollowCharacter("me", 1, "Cleric");
        using (draft.CompareGear())
        {
            await Until(() => plans == 1);
            draft.FollowCharacter("me", 1, "Cleric");
            await Task.Delay(250);
            Assert.Equal(1, plans);
        }
        using (draft.CompareGear()) await Until(() => plans == 2);
        Assert.Null(draft.LiveResult); Assert.Null(draft.LiveProblem);
    }

    [Fact]
    public async Task OneMaximumWithoutAnAnswerKeepsAllOthers()
    {
        int calls = 0;
        var draft = new ArcanaDraft
        {
            LiveEquipmentOf = (_, _) => Own(1),
            LiveMaximum = (job, inputs, equipment, plan, id, token) =>
            {
                Interlocked.Increment(ref calls);
                return id == Bolt ? throw new SkillLimitException("test") : LiveSkillPlanner.Maximum(job, inputs, equipment, plan, id, token);
            }
        };
        draft.FollowCharacter("me", 1, "Cleric");
        draft.ShowMaxima();
        draft.SelectGearMode(true);
        await Until(() => draft.LiveMaxima.Count == 21);
        Assert.DoesNotContain(Bolt, draft.LiveMaxima.Keys);
        Assert.NotNull(draft.LiveSolution);
        Assert.NotNull(draft.LiveProblem);
        // Frequent character updates do not repeat the failed search.
        await Until(() => calls == 22);
        draft.FollowCharacter("me", 1, "Cleric");
        await Task.Delay(150);
        Assert.Equal(22, calls);
        // The next visit tries it again.
        draft.ShowMaxima();
        await Until(() => calls == 44);
    }

    [Fact]
    public async Task WithoutALivePlanNeitherTotalsNorBoardPointsLookLikeAResult()
    {
        var before = UiText.Language;
        UiText.Language = "de";
        try
        {
            bool fail = true;
            var draft = new ArcanaDraft
            {
                LiveEquipmentOf = (_, _) => Own(1),
                LiveBest = (job, inputs, equipment, token) => fail ? throw new SkillLimitException("test") : LiveSkillPlanner.Solve(job, inputs, equipment, token)
            };
            draft.FollowCharacter("me", 1, "Cleric");
            await draft.Edit(Aura, new(20));
            draft.SelectGearMode(true);
            await Until(() => draft.LiveUnsolved && draft.LiveProblem != null);
            Assert.Null(draft.ShownBoards);
            var page = await Render(draft);
            foreach (var kind in new[] { "active", "passive" }) Assert.Contains($"data-score-summary-item=\"{kind}\" data-score-summary-value=\"\"", page);
            // Opening the page starts another try; its answer comes later on a slow computer.
            await Until(() => draft.LiveUnsolved);
            var minimum = await Minimum();
            Assert.Contains("data-board-minimum-failed", minimum);
            Assert.Contains("Neu berechnen", minimum);
            Assert.DoesNotContain("0 Punkte", minimum);
            // The button of the page starts the calculation again.
            fail = false;
            draft.ShowMaxima();
            await Until(() => draft.LiveSolution != null);
            Assert.False(draft.LiveUnsolved);
            Assert.Equal(4, draft.ShownBoards![Aura]);
            Assert.DoesNotContain("data-score-summary-item=\"active\" data-score-summary-value=\"\"", await Render(draft));
            Assert.DoesNotContain("data-board-minimum-failed", await Minimum());

            async Task<string> Minimum()
            {
                using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
                await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
                return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<BoardMinimumView>(
                    ParameterView.FromDictionary(new Dictionary<string, object?> { ["Draft"] = draft, ["Character"] = CharacterCombatSnapshot.Empty, ["Section"] = "skill-planner" }))).ToHtmlString()));
            }
        }
        finally { UiText.Language = before; }
    }

    [Fact]
    public async Task CardsWithoutAnAnswerAreReportedAndTriedAgainWithTheNextVisit()
    {
        int calls = 0;
        var draft = new ArcanaDraft
        {
            LiveEquipmentOf = (_, _) => Own(1),
            LiveFitting = (job, inputs, equipment, plan, token) => Interlocked.Increment(ref calls) == 1 ? throw new SkillLimitException("test")
                : LiveSkillPlanner.Remaining(job, inputs, equipment, plan, token)
        };
        draft.FollowCharacter("me", 1, "Cleric");
        draft.ShowMaxima();
        draft.SelectGearMode(true);
        await Until(() => draft.LiveComplete);
        Assert.Empty(draft.LiveRemaining);
        Assert.NotNull(draft.LiveProblem);
        for (int i = 0; i < 20; i++) draft.FollowCharacter("me", 1, "Cleric");
        await Task.Delay(150);
        Assert.Equal(1, calls);
        draft.ShowMaxima();
        await Until(() => draft.LiveComplete);
        Assert.NotEmpty(draft.LiveRemaining);
        Assert.Null(draft.LiveProblem);
        // Everything is known now, so another visit has nothing to do.
        draft.ShowMaxima();
        await Task.Delay(150);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ChosenCardsStayWhileTheSameCardsAreReadAgain()
    {
        // An older profile builds its cards anew with every message.
        OwnedArcanaCard[] Cards() => [new(ArcanaCard.Chalice, "vigor", [new(Aura, 2)], true), new(ArcanaCard.Chalice, "vigor", [new(Aura, 1)], false),
            new(ArcanaCard.Scale, "vigor", [new(Aura, 2)], true), new(ArcanaCard.Scale, "vigor", [new(Aura, 1)], false)];
        ArcanaDraft draft = null!;
        bool again = false;
        draft = new ArcanaDraft
        {
            LiveEquipmentOf = (_, _) => new(new Dictionary<int, int>(), Cards(), 0, 0, false, DateTimeOffset.UnixEpoch),
            LiveMaximum = (job, inputs, equipment, plan, id, token) =>
            {
                if (again) draft.FollowCharacter("me", 1, "Cleric");
                return LiveSkillPlanner.Maximum(job, inputs, equipment, plan, id, token);
            }
        };
        draft.FollowCharacter("me", 1, "Cleric");
        draft.SelectGearMode(true);
        draft.ShowMaxima();
        draft.EditLive(Aura, new(18));
        await Until(() => !draft.LiveChecking && draft.LiveComplete);
        draft.SelectLiveCard(ArcanaCard.Chalice, draft.LiveRemaining[ArcanaCard.Chalice][0]);
        await Until(() => !draft.LiveChecking && draft.LiveComplete);
        again = true;
        draft.SelectLiveCard(ArcanaCard.Scale, draft.LiveRemaining[ArcanaCard.Scale][0]);
        await Until(() => !draft.LiveChecking && draft.LiveComplete);
        Assert.Null(draft.LiveProblem);
        await Until(() => draft.LiveCardUsed(ArcanaCard.Chalice) && draft.LiveCardUsed(ArcanaCard.Scale));
        // 14 + 2 + 2: only the two better cards keep the target.
        Assert.Equal([1, 1], new[] { ArcanaCard.Chalice, ArcanaCard.Scale }.Select(c => draft.LiveRemaining[c].Length));
    }

    [Fact]
    public async Task ChosenCardsHideNoMilestoneAndTheNewestOneWins()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "plan.json");
        int maxima = 0;
        // Either place brings Aura alone to 16; both weaker cards together do not.
        OwnedArcanaCard chalice = new(ArcanaCard.Chalice, "vigor", [new(Aura, 2)], true), weakChalice = new(ArcanaCard.Chalice, "vigor", [new(Bolt, 2)], false),
            scale = new(ArcanaCard.Scale, "vigor", [new(Aura, 2)], true), weakScale = new(ArcanaCard.Scale, "vigor", [new(Bolt, 1)], false);
        ArcanaDraft Open() => new(path)
        {
            LiveEquipmentOf = (_, _) => new(new Dictionary<int, int>(), [chalice, weakChalice, scale, weakScale], 0, 0, true, DateTimeOffset.UnixEpoch),
            LiveMaximum = (job, inputs, equipment, plan, id, token) => { Interlocked.Increment(ref maxima); return LiveSkillPlanner.Maximum(job, inputs, equipment, plan, id, token); }
        };
        var draft = Open();
        draft.FollowCharacter("me", 1, "Cleric");
        draft.SelectGearMode(true);
        draft.ShowMaxima();
        draft.EditLive(Aura, new(17));
        await Until(() => !draft.LiveChecking && draft.LiveComplete);
        // Bolt 16 costs Aura; choosing the worn card changes nothing about it.
        var cost = draft.LiveMilestones[(Bolt, 16)].After[Aura].Target;
        draft.SelectLiveCard(ArcanaCard.Chalice, chalice);
        await Until(() => draft.LiveCardUsed(ArcanaCard.Chalice));
        Assert.Equal(cost, draft.LiveMilestones[(Bolt, 16)].After[Aura].Target);
        Assert.Contains("data-milestone-cost", await Render(draft));
        draft.EditLive(Aura, new(16));
        await Until(() => !draft.LiveChecking && draft.LiveComplete);
        int known = maxima;
        draft.SelectLiveCard(ArcanaCard.Chalice, weakChalice);
        await Until(() => draft.LiveCardUsed(ArcanaCard.Chalice));
        draft.SelectLiveCard(ArcanaCard.Scale, weakScale);
        await Until(() => draft.LiveCardUsed(ArcanaCard.Scale));
        Assert.False(draft.LiveCardUsed(ArcanaCard.Chalice));
        Assert.Same(chalice, draft.LiveSolution!.Cards[ArcanaCard.Chalice]);
        Assert.Equal(16, draft.LiveSolution.Levels[Aura].Total);
        // Only the shown plan was calculated again.
        await Task.Delay(150);
        Assert.Equal(known, maxima);
        // The older place chosen again is the newest one now, also after a restart.
        draft.SelectLiveCard(ArcanaCard.Chalice, weakChalice);
        await Until(() => draft.LiveCardUsed(ArcanaCard.Chalice));
        Assert.False(draft.LiveCardUsed(ArcanaCard.Scale));
        var restored = Open();
        restored.FollowCharacter("me", 1, "Cleric");
        await Until(() => restored.LiveSolution != null);
        Assert.Equal((true, false), (restored.LiveCardUsed(ArcanaCard.Chalice), restored.LiveCardUsed(ArcanaCard.Scale)));
    }

    [Fact]
    public async Task ACardChosenRightBeforeTheSwitchCountsInTheComparison()
    {
        OwnedArcanaCard strong = Card(true, new ArcanaLine(Aura, 3)), weak = Card(false, new ArcanaLine(Bolt, 1));
        var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => new(new Dictionary<int, int>(), [strong, weak], 0, 0, true, DateTimeOffset.UnixEpoch) };
        draft.FollowCharacter("me", 1, "Cleric");
        using var open = draft.CompareGear();
        draft.SelectGearMode(true);
        await Until(() => draft.LiveSolution != null);
        foreach (var card in new[] { weak, strong, weak })
        {
            draft.SelectLiveCard(ArcanaCard.Chalice, card);
            // The plan with this card is not ready yet.
            draft.SelectGearMode(false);
            await Until(() => draft.LiveResult?.Cards[ArcanaCard.Chalice]?.Key == card.Key);
            draft.SelectGearMode(true);
            await Until(() => draft.LiveResult?.Cards[ArcanaCard.Chalice]?.Key == card.Key);
        }
    }

    [Fact]
    public async Task AChosenCardStaysChosenAfterAnUpgrade()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "plan.json");
        OwnedArcanaCard Weak(int level) => Card(false, new ArcanaLine(Bolt, level), new ArcanaLine(Aura, 1));
        var strong = Card(true, new ArcanaLine(Aura, 3));
        OwnedArcanaCard[] cards = [strong, Weak(1), Weak(1), Weak(3)];
        ArcanaDraft Open() => new(path) { LiveEquipmentOf = (_, _) => new(new Dictionary<int, int>(), cards, 0, 0, true, DateTimeOffset.UnixEpoch) };
        async Task Now(ArcanaDraft draft, OwnedArcanaCard? expected, params OwnedArcanaCard[] owned)
        {
            cards = owned;
            draft.FollowCharacter("me", 1, "Cleric");
            Assert.Equal(expected?.Key, draft.LiveCard(ArcanaCard.Chalice)?.Key);
            await Until(() => !draft.LiveChecking && draft.LiveSolution != null && draft.LiveCardUsed(ArcanaCard.Chalice) == expected is not null);
        }
        var draft = Open();
        draft.FollowCharacter("me", 1, "Cleric");
        draft.SelectGearMode(true);
        await Until(() => draft.LiveSolution != null);
        draft.SelectLiveCard(ArcanaCard.Chalice, cards[1]);
        // The other card with the old values and a better one that was there before do not take the wish.
        await Now(draft, Weak(2), strong, Weak(1), Weak(2), Weak(3));
        // An upgrade while the app was closed counts as well.
        cards = [strong, Weak(1), Weak(3)];
        var restored = Open();
        await Now(restored, Weak(3), strong, Weak(1), Weak(3));
        // A sold card passes its wish to nobody.
        await Now(restored, null, strong, Weak(1));
    }

    [Fact]
    public async Task AnEntryBeforeTheFirstAnswerTakesNothingFromEarlierTargets()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "plan.json");
        // One chalice brings Aura, the other Bolt.
        var equipment = new LiveEquipment(new Dictionary<int, int>(), [Card(true, new ArcanaLine(Bolt, 3)), Card(false, new ArcanaLine(Aura, 3))], 0, 0, true, DateTimeOffset.UnixEpoch);
        var draft = new ArcanaDraft(path) { LiveEquipmentOf = (_, _) => equipment };
        draft.FollowCharacter("me", 1, "Cleric");
        draft.SelectGearMode(true);
        draft.EditLive(Aura, new(17));
        draft.EditLive(Bolt, new(14));
        draft.EditLive(Bolt, new(17));
        Assert.Equal([Aura, Bolt], draft.LiveInputs.Keys);
        await Until(() => !draft.LiveChecking && draft.LiveSolution != null);
        Assert.Equal((17, 14), (draft.LiveSolution!.Levels[Aura].Total, draft.LiveSolution.Levels[Bolt].Total));

        var restored = new ArcanaDraft(path) { LiveEquipmentOf = (_, _) => equipment };
        restored.FollowCharacter("me", 1, "Cleric");
        Assert.Null(restored.LiveSolution);
        restored.EditLive(Bolt, new(16));
        Assert.Equal([Aura, Bolt], restored.LiveInputs.Keys);
        await Until(() => !restored.LiveChecking && restored.LiveSolution != null);
        Assert.Equal(17, restored.LiveSolution!.Levels[Aura].Total);
        // Two quick entries: the first one has no answer yet and still counts as the earlier one.
        restored.EditLive(Bolt, new(14));
        await Until(() => !restored.LiveChecking);
        restored.EditLive(Aura, new());
        await Until(() => !restored.LiveChecking);
        restored.EditLive(Aura, new(17));
        restored.EditLive(Bolt, new(17));
        Assert.Equal([Aura, Bolt], restored.LiveInputs.Keys);
        await Until(() => !restored.LiveChecking);
        Assert.Equal((17, 14), (restored.LiveSolution!.Levels[Aura].Total, restored.LiveSolution.Levels[Bolt].Total));
    }

    [Theory]
    [InlineData("de", "Karte nicht lesbar.")]
    [InlineData("en", "Card not readable.")]
    public async Task AnUnreadableWornCardIsShownWithoutASwap(string language, string text)
    {
        var before = UiText.Language;
        UiText.Language = language;
        try
        {
            var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => Own(0) with { Cards = [Card(true), Card(false, new ArcanaLine(Aura, 3))] } };
            draft.FollowCharacter("me", 1, "Cleric");
            await draft.Edit(Aura, new(20));
            draft.SelectGearMode(true);
            await Until(() => draft.LiveSolution != null);
            var html = await Render(draft);
            Assert.Contains("data-live-unread", html);
            Assert.Contains(text, html);
            Assert.DoesNotContain("data-live-worn=\"no\"", html);
            Assert.Contains(language == "de" ? "1 eigene Karten" : "1 ", html);
        }
        finally { UiText.Language = before; }
    }

    [Fact]
    public async Task ACharacterWithoutKnownGearOrAClassPreviewHasNoLiveResult()
    {
        var draft = new ArcanaDraft { LiveEquipmentOf = (profile, _) => profile == "me" ? Own(1) : null };
        draft.FollowCharacter("me", 1, "Cleric");
        draft.SelectGearMode(true);
        await Until(() => draft.LiveSolution != null);
        draft.Select("Ranger", "Cleric");
        Assert.Null(draft.LiveSolution);
        Assert.Null(draft.LiveGear);
        draft.FollowCharacter("other", 2, "Cleric");
        Assert.Null(draft.LiveSolution);
        Assert.Contains("data-live-missing", await Render(draft));
        Assert.DoesNotContain("data-planner-skill", await Render(draft));
    }

    [Theory]
    [InlineData("de", "Mit Live Gear Level 17 · noch 3 bis zum Ziel")]
    [InlineData("en", "Level 17 with live gear · 3 to go")]
    public async Task ThePageShowsRealLevelsGapsAndTheCardsToEquip(string language, string gap)
    {
        var before = UiText.Language;
        UiText.Language = language;
        try
        {
            var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => Own(0, all: false) };
            draft.FollowCharacter("me", 1, "Cleric");
            await draft.Edit(Aura, new(20));
            var target = await Render(draft);
            Assert.Contains("data-gear-mode=\"target\"", target);
            Assert.DoesNotContain("data-live-cards", target);
            draft.SelectGearMode(true);
            await Until(() => draft.LiveSolution != null);
            var html = await Render(draft);
            Assert.Contains("data-gear-mode=\"live\"", html);
            Assert.Contains(gap, html);
            Assert.Contains("data-live-worn=\"no\"", html);
            Assert.Contains("data-live-partial", html);
            // The Combat Score totals follow the shown calculation, not the target plan behind it.
            static string Active(string page) => System.Text.RegularExpressions.Regex.Match(page, "data-score-summary-item=\"active\" data-score-summary-value=\"([^\"]*)\"").Groups[1].Value;
            var live = Soulcrest.Core.Daevanion.DaevanionCatalog.Default.Skills.Where(s => s.ClassId == "Cleric" && s.Kind == Soulcrest.Core.Daevanion.DaevanionSkillKind.Active)
                .Sum(s => CombatScoreWeights.SkillTotal(s.Kind, draft.LiveSolution!.Levels[s.Id].Total).Score);
            Assert.Equal(CombatScoreShareText.Machine(new(live, 0)), Active(html));
            Assert.NotEqual(Active(target), Active(html));
            // Arcana and gear are facts, so their fields are locked on every card.
            Assert.Equal(44, System.Text.RegularExpressions.Regex.Matches(html, "<input type=\"number\"[^>]* disabled").Count);
        }
        finally { UiText.Language = before; }
    }

    [Theory]
    [InlineData("de", "Dieses Ziel begrenzt: Donnerschlag (Max. 14, Ziel 17)", "Level 17 geht nur, wenn du Heilige Aura 17 → 14 senkst. Möchtest du das wirklich?")]
    [InlineData("en", "This target limits: Bolt (max. 14, target 17)", "Level 17 is only possible if you lower Divine Aura 17 → 14. Do you really want that?")]
    public async Task AnEarlierTargetStaysAndThePageNamesWhatItLimits(string language, string holding, string question)
    {
        var before = UiText.Language;
        UiText.Language = language;
        try
        {
            using var folder = new ArcanaDraftTests.TempFolder();
            var path = Path.Combine(folder.FullName, "plan.json");
            // One chalice brings Aura, the other Bolt: 1 + 9 ranks + 4 boards + 3.
            var equipment = new LiveEquipment(new Dictionary<int, int>(), [Card(true, new ArcanaLine(Bolt, 3)), Card(false, new ArcanaLine(Aura, 3))], 0, 0, true, DateTimeOffset.UnixEpoch);
            var draft = new ArcanaDraft(path) { LiveEquipmentOf = (_, _) => equipment };
            draft.FollowCharacter("me", 1, "Cleric");
            draft.SelectGearMode(true);
            draft.ShowMaxima();
            async Task Ready() => await Until(() => !draft.LiveChecking && draft.LiveMaxima.Count == 22 && draft.LiveComplete);
            draft.EditLive(Aura, new(17));
            await Ready();
            // Shown before a target is entered, because the maximum is already lower.
            Assert.Equal((14, 17), (draft.LiveMaxima[Bolt], draft.LiveLimits[Bolt].Level));
            var page = await Render(draft);
            // Bolt shows the price inside its button: 16 needs the card of Aura, 20 is out of reach.
            Assert.Equal(16, Assert.Single(draft.LiveMilestones.Keys, k => k.Skill == Bolt).Level);
            Assert.Equal(14, draft.LiveMilestones[(Bolt, 16)].After[Aura].Target);
            Assert.Contains("data-milestone-cost=\"1\"", page);
            Assert.Contains("<b>17</b><em>→ 14</em>", System.Net.WebUtility.HtmlDecode(page));
            Assert.DoesNotContain("data-live-holding", page);
            Assert.DoesNotContain("data-live-ask", page);
            // The plus button leads to the question instead of stopping at the maximum.
            var plus = System.Text.RegularExpressions.Regex.Match(page[page.IndexOf($"data-planner-skill=\"{Bolt}\"", StringComparison.Ordinal)..], "<button([^>]*)>\\+</button>");
            Assert.True(plus.Success);
            Assert.DoesNotContain("disabled", plus.Groups[1].Value);
            // A typed target beyond the maximum stays open and takes nothing away.
            draft.EditLive(Bolt, new(17));
            await Ready();
            Assert.Equal((17, 14), (draft.LiveSolution!.Levels[Aura].Total, draft.LiveSolution.Levels[Bolt].Total));
            page = await Render(draft);
            Assert.Contains(question, page);
            if (Environment.GetEnvironmentVariable("SOULCREST_LIVE_GEAR_HTML") is { Length: > 0 } export) File.WriteAllText($"{export}.ask.{language}.html", page);
            Assert.Contains(holding, page);
            // Yes: the later one takes the card, the earlier target drops to what still fits. Also after a restart.
            draft.PreferLive(Bolt);
            await Ready();
            Assert.Equal((14, 17), (draft.LiveSolution!.Levels[Aura].Total, draft.LiveSolution.Levels[Bolt].Total));
            Assert.Equal((14, 17), (draft.LiveInputs[Aura].Target, draft.LiveInputs[Bolt].Target));
            Assert.DoesNotContain("data-live-ask", await Render(draft));
            var preferred = new ArcanaDraft(path) { LiveEquipmentOf = (_, _) => equipment };
            preferred.FollowCharacter("me", 1, "Cleric");
            await Until(() => preferred.LiveSolution != null);
            Assert.Equal((14, 17), (preferred.LiveSolution!.Levels[Aura].Total, preferred.LiveSolution.Levels[Bolt].Total));
            draft.EditLive(Aura, new(17));
            await Ready();
            draft.PreferLive(Aura);
            await Ready();
            Assert.Equal((17, 14), (draft.LiveSolution!.Levels[Aura].Total, draft.LiveInputs[Bolt].Target));
            // Nothing to prefer without a target that holds back.
            var same = draft.LiveSolution;
            draft.PreferLive(Aura);
            Assert.Same(same, draft.LiveSolution);
            // Known values are not calculated again.
            int changes = 0;
            void Count() => changes++;
            draft.Changed += Count;
            for (int i = 0; i < 20; i++) draft.FollowCharacter("me", 1, "Cleric");
            await Task.Delay(150);
            Assert.Equal(0, changes);
            draft.Changed -= Count;
            // Touching the open one again changes no order; giving the earlier one up frees the card, also after a restart.
            draft.EditLive(Bolt, new(16));
            await Ready();
            Assert.Equal(17, draft.LiveSolution!.Levels[Aura].Total);
            var restored = new ArcanaDraft(path) { LiveEquipmentOf = (_, _) => equipment };
            restored.FollowCharacter("me", 1, "Cleric");
            await Until(() => restored.LiveSolution != null);
            Assert.Equal((17, 14), (restored.LiveSolution!.Levels[Aura].Total, restored.LiveSolution.Levels[Bolt].Total));
            draft.EditLive(Aura, new(14));
            await Ready();
            Assert.Equal((14, 16), (draft.LiveSolution!.Levels[Aura].Total, draft.LiveSolution.Levels[Bolt].Total));
        }
        finally { UiText.Language = before; }
    }

    [Fact]
    public async Task AChosenSetEffectLimitsTheCardsOfItsPlaceOnly()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "plan.json");
        OwnedArcanaCard vigor = new(ArcanaCard.Chalice, "vigor", [new(Aura, 4)], true), soul = new(ArcanaCard.Chalice, "protection", [new(Aura, 2)], false),
            bell = new(ArcanaCard.Bell, "vigor", [new(17730000, 1)], true);
        LiveEquipment Owned(params OwnedArcanaCard[] cards) => new(new Dictionary<int, int>(), cards, 0, 0, true, DateTimeOffset.UnixEpoch);
        var equipment = Owned(vigor, soul, bell);
        ArcanaDraft Open()
        {
            var draft = new ArcanaDraft(path) { LiveEquipmentOf = (_, _) => equipment };
            draft.FollowCharacter("me", 1, "Cleric");
            return draft;
        }
        var draft = Open();
        await draft.Edit(Aura, new(18));
        var (build, solution) = (draft.Build, draft.Solution);
        draft.SelectGearMode(true);
        await Until(() => !draft.LiveChecking && draft.LiveSolution != null);
        Assert.Equal(18, draft.LiveSolution!.Levels[Aura].Total);

        draft.SelectLiveSet(ArcanaCard.Chalice, "protection");
        await Until(() => !draft.LiveChecking && draft.LiveSolution!.Cards[ArcanaCard.Chalice].Set == "protection");
        Assert.Equal(16, draft.LiveSolution!.Levels[Aura].Total);
        Assert.Same(bell, draft.LiveSolution.Cards[ArcanaCard.Bell]);
        Assert.Equal((1, 1, 0), (draft.OwnedCards(ArcanaCard.Chalice, "vigor"), draft.OwnedCards(ArcanaCard.Chalice, "protection"), draft.OwnedCards(ArcanaCard.Chalice, "magic")));
        // The target plan keeps its own sets and values.
        Assert.Same(build, draft.Build);
        Assert.Same(solution, draft.Solution);
        Assert.Equal("vigor", draft.SelectedSet(ArcanaCard.Chalice).Id);
        var page = await Render(draft);
        Assert.Contains("data-live-set=\"protection\"", page);
        Assert.Contains("Protected Soul (1)", page);
        Assert.Matches("<option value=\"magic\"[^>]*disabled", page);
        // Unknown sets and sets a card does not have change nothing.
        draft.SelectLiveSet(ArcanaCard.Scale, "vigor");
        Assert.Null(draft.LiveSet(ArcanaCard.Scale));

        // A new card of another set is offered without a new calculation, equal messages do nothing.
        var before = draft.LiveSolution;
        int changes = 0;
        draft.Changed += () => changes++;
        equipment = Owned(vigor, soul, bell, new(ArcanaCard.Chalice, "magic", [new(Bolt, 1)], false));
        for (int i = 0; i < 20; i++) draft.FollowCharacter("me", 1, "Cleric");
        Assert.Equal(1, draft.OwnedCards(ArcanaCard.Chalice, "magic"));
        Assert.Equal(1, changes);
        Assert.False(draft.LiveChecking);
        Assert.Same(before, draft.LiveSolution);

        // The choice survives a restart. Without a card of the set the place stays empty and can still be changed.
        equipment = Owned(vigor, bell);
        var restored = Open();
        await Until(() => !restored.LiveChecking && restored.LiveSolution != null);
        Assert.Equal("protection", restored.LiveSet(ArcanaCard.Chalice));
        Assert.False(restored.LiveSolution!.Cards.ContainsKey(ArcanaCard.Chalice));
        Assert.Equal(14, restored.LiveSolution.Levels[Aura].Total);
        Assert.Matches("<option value=\"protection\"[^>]* selected", await Render(restored));
        restored.SelectLiveSet(ArcanaCard.Chalice, "");
        await Until(() => !restored.LiveChecking && restored.LiveSolution!.Levels[Aura].Total == 18);
        Assert.Null(restored.LiveSet(ArcanaCard.Chalice));
    }

    [Fact]
    public async Task ThePageOffersTheRemainingCardsAndCalculatesWithTheChosenOne()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "plan.json");
        OwnedArcanaCard Own(int aura, int? enchant, bool worn = false) => new(ArcanaCard.Chalice, "vigor", [new(Aura, aura), new(Bolt, 1)], worn) { Enchant = enchant };
        OwnedArcanaCard best = Own(4, 3, true), good = Own(3, 5), weak = Own(1, 0), bell = new(ArcanaCard.Bell, "vigor", [new(17730000, 1)], true);
        LiveEquipment Owned(params OwnedArcanaCard[] cards) => new(new Dictionary<int, int>(), cards, 0, 0, true, DateTimeOffset.UnixEpoch);
        var equipment = Owned(best, good, weak, bell);
        ArcanaDraft Open()
        {
            var draft = new ArcanaDraft(path) { LiveEquipmentOf = (_, _) => equipment };
            draft.FollowCharacter("me", 1, "Cleric");
            draft.SelectGearMode(true);
            draft.ShowMaxima();
            return draft;
        }
        var draft = Open();
        Task Ready(ArcanaDraft of) => Until(() => !of.LiveChecking && of.LiveComplete);
        await Ready(draft);
        // Highest upgrade level first.
        Assert.Equal([good, best, weak], draft.LiveRemaining[ArcanaCard.Chalice]);
        draft.EditLive(Aura, new(17));
        await Ready(draft);
        Assert.Equal([good, best], draft.LiveRemaining[ArcanaCard.Chalice]);
        Assert.Same(best, draft.LiveSolution!.Cards[ArcanaCard.Chalice]);
        Assert.Equal(18, draft.LiveMaxima[Aura]);
        var page = await Render(draft);
        Assert.Contains("data-live-rest=\"Chalice\"", page);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(page, "data-live-choice=").Count);
        Assert.DoesNotContain("data-live-chosen", page);

        draft.SelectLiveCard(ArcanaCard.Chalice, good);
        await Until(() => draft.LiveCardUsed(ArcanaCard.Chalice));
        Assert.Same(good, draft.LiveSolution!.Cards[ArcanaCard.Chalice]);
        // The card is a wish: the other ones still count for the maximum, which needs no new calculation.
        Assert.True(draft.LiveComplete);
        Assert.Equal((17, 18), (draft.LiveSolution.Levels[Aura].Total, draft.LiveMaxima[Aura]));
        // The other cards stay on offer.
        Assert.Equal([good, best], draft.LiveRemaining[ArcanaCard.Chalice]);
        Assert.Contains("data-live-chosen", await Render(draft));
        // Known values are not calculated again.
        int changes = 0;
        draft.Changed += () => changes++;
        for (int i = 0; i < 20; i++) draft.FollowCharacter("me", 1, "Cleric");
        await Task.Delay(150);
        Assert.Equal(0, changes);

        // A target that needs another card goes first; the wish returns as soon as it fits again.
        draft.EditLive(Aura, new(18));
        await Ready(draft);
        Assert.Same(best, draft.LiveSolution!.Cards[ArcanaCard.Chalice]);
        Assert.Equal(18, draft.LiveSolution.Levels[Aura].Total);
        Assert.False(draft.LiveCardUsed(ArcanaCard.Chalice));
        Assert.DoesNotContain("data-live-chosen", await Render(draft));
        draft.EditLive(Aura, new(17));
        await Ready(draft);
        Assert.Same(good, draft.LiveSolution!.Cards[ArcanaCard.Chalice]);

        // The choice survives a restart and ends with the card.
        var restored = Open();
        await Ready(restored);
        Assert.Same(good, restored.LiveCard(ArcanaCard.Chalice));
        equipment = Owned(best, weak, bell);
        restored.FollowCharacter("me", 1, "Cleric");
        await Ready(restored);
        Assert.Null(restored.LiveCard(ArcanaCard.Chalice));
        Assert.Same(best, restored.LiveSolution!.Cards[ArcanaCard.Chalice]);
        // The same card again gives the choice back, a chosen set replaces it.
        restored.SelectLiveCard(ArcanaCard.Chalice, best);
        Assert.NotNull(restored.LiveCard(ArcanaCard.Chalice));
        restored.SelectLiveCard(ArcanaCard.Chalice, best);
        Assert.Null(restored.LiveCard(ArcanaCard.Chalice));
        restored.SelectLiveCard(ArcanaCard.Chalice, best);
        restored.SelectLiveSet(ArcanaCard.Chalice, "magic");
        Assert.Null(restored.LiveCard(ArcanaCard.Chalice));
    }

    private static CharacterEquipmentItem Piece(int itemId, byte slot, (ushort Id, int Value)[] stats, params int[] skills) => new(itemId, new(15, 0, 0, 0, 0, 80, false, slot,
        [], 0, [], [], [.. stats.Select(s => new CharacterStatValue(s.Id, s.Value))], [], [.. skills.Select(id => new CharacterSkillBonus(id, 1))], [], [], [], 0));

    [Fact]
    public async Task OnlyFreedSlotsAreCalculatedAnewAndTheChoiceEndsWithTheSoulbind()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "plan.json");
        int weapon = SkillGear.For("Cleric", "weapon").First(i => i.Slots >= 4).Ids[0];
        // The Critical Hit slot and the Bolt slot are bound, the others are empty.
        var worn = Piece(weapon, 1, [(128, 50)], Bolt);
        LiveEquipment Now() => new(worn.Detail.SubSkills.ToDictionary(s => s.SkillId, s => (int)s.Level), [], worn.Detail.SubSkills.Length, 0, true, DateTimeOffset.UnixEpoch)
            { Pieces = [new("weapon", worn.ItemId, [.. GearPresentation.LiveSlots(worn).Select(s => s.Slot)])] };
        ArcanaDraft Open() => new(path) { LiveEquipmentOf = (_, _) => Now() };
        var draft = Open();
        draft.FollowCharacter("me", 1, "Cleric");
        await draft.Edit(Aura, new(20));
        var (build, solution) = (draft.Build, draft.Solution);
        draft.SelectGearMode(true);
        await Until(() => draft.LiveSolution != null);
        Assert.Empty(draft.LiveSolution!.Rerolls);
        Assert.Contains("data-live-rerolls=\"0\"", await Render(draft));

        draft.FreeSlot("weapon", "Critical Hit", true);
        draft.FreeSlot("weapon", "unknown", true);
        await Until(() => !draft.LiveChecking);
        Assert.Equal(1, draft.LiveGear!.FreeSlots);
        Assert.Equal(new KeyValuePair<string, int>("Critical Hit", Aura), Assert.Single(draft.LiveSolution!.Rerolls["weapon"]));
        Assert.Equal((1, 1), (draft.LiveSolution.Levels[Aura].Gear, draft.LiveSolution.Levels[Bolt].Gear));
        Assert.Contains("data-live-reroll=\"weapon\"", await Render(draft));
        var page = await RenderGear(draft, [worn]);
        Assert.Contains($"data-planned-skill=\"{Aura}\"", page);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, "data-automatic=\"yes\""));
        // The target plan knows nothing about it, and equal messages of the game calculate nothing.
        Assert.Same(build, draft.Build);
        Assert.Same(solution, draft.Solution);
        var before = draft.LiveSolution;
        for (int i = 0; i < 20; i++) draft.FollowCharacter("me", 1, "Cleric");
        Assert.False(draft.LiveChecking);
        Assert.Same(before, draft.LiveSolution);

        var restored = Open();
        restored.FollowCharacter("me", 1, "Cleric");
        await Until(() => restored.LiveSolution != null);
        Assert.Equal(1, restored.LiveGear!.FreeSlots);
        // Rerolled in the game: the new skill is a fact and nothing is free any more, also when the old soulbind returns.
        var old = worn;
        worn = Piece(weapon, 1, [], Aura, Bolt);
        restored.FollowCharacter("me", 1, "Cleric");
        await Until(() => !restored.LiveChecking && restored.LiveSolution!.Levels[Aura].Gear == 1 && restored.LiveSolution.Rerolls.Count == 0);
        Assert.Equal(0, restored.LiveGear!.FreeSlots);
        worn = old;
        restored.FollowCharacter("me", 1, "Cleric");
        Assert.Equal(0, restored.LiveGear!.FreeSlots);
        await Until(() => !restored.LiveChecking);
        restored.FreeSlot("weapon", "-0", true);
        Assert.Equal(1, restored.LiveGear!.FreeSlots);
        restored.FixAllSlots();
        Assert.Equal(0, restored.LiveGear!.FreeSlots);
        await Until(() => !restored.LiveChecking);
    }

    /// <summary>The Gear tab with example data; SOULCREST_LIVE_GEAR_HTML exports it like the page below.</summary>
    [Fact]
    public async Task TheGearTabShowsWornSoulbindsAndTheFreedSlots()
    {
        static int Id(string piece) => SkillGear.For("Cleric", piece).Where(i => !i.Absent).MaxBy(i => i.Slots)!.Ids[0];
        CharacterEquipmentItem[] items = [Piece(Id("weapon"), 1, [(128, 50), (317, 20)], Aura, 17010000), Piece(Id("guard"), 2, [(307, 60)], Bolt), Piece(Id("ring1"), 13, [(128, 30), (5, 10)], 17090000),
            Piece(Id("helm"), 3, [(193, 200), (307, 40)], 17730000, 17740000), Piece(Id("top"), 5, [(193, 220)], 17800000), Piece(120000001, 20, [(193, 90)])];
        var skills = items.SelectMany(i => i.Detail.SubSkills).ToArray();
        var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => new(skills.ToDictionary(s => s.SkillId, s => (int)s.Level), [], 4, 3, true, DateTimeOffset.UnixEpoch)
            { Pieces = [.. items.Where(i => i.Detail.EquipSlot != 20).Select(i => new LivePiece(GearPresentation.Piece(i.Detail.EquipSlot), i.ItemId, [.. GearPresentation.LiveSlots(i).Select(s => s.Slot)]))] } };
        draft.FollowCharacter("me", 1, "Cleric");
        await draft.Edit(Aura, new(17));
        draft.SelectGearMode(true);
        await Until(() => draft.LiveSolution != null);
        draft.FreeSlot("guard", "Defense", true);
        draft.FreeSlot("helm", "17740000", true);
        draft.FreeSlot("helm", "HP", true);
        draft.EditLive(17730000, new(16));
        await Until(() => !draft.LiveChecking && draft.LiveSolution!.Rerolls.Count == 1);
        var html = await RenderGear(draft, items);
        Assert.Contains("data-live-free=\"3\"", html);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(html, "data-automatic=\"yes\"").Count);
        // The list itself shows the choice, not the soulbind it was before.
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(html, "<option value=\"automatic\"[^>]* selected").Count);
        // Pieces without skill soulbinds are shown, but have nothing to free.
        Assert.Contains("data-gear-piece=\"slot-20\"", html);
        Assert.Equal(items.Take(5).Sum(i => GearPresentation.LiveSlots(i).Length), System.Text.RegularExpressions.Regex.Matches(html, "<select").Count);
        if (Environment.GetEnvironmentVariable("SOULCREST_LIVE_GEAR_HTML") is not { Length: > 0 } path) return;
        var before = UiText.Language;
        try
        {
            foreach (var language in new[] { "de", "en" }) { UiText.Language = language; File.WriteAllText($"{path}.gear.{language}.html", await RenderGear(draft, items)); }
        }
        finally { UiText.Language = before; }
    }

    private static async Task<string> RenderGear(ArcanaDraft draft, CharacterEquipmentItem[] items)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            "<section class=\"arc\">" + (await renderer.RenderComponentAsync<GearModeSwitch>(ParameterView.FromDictionary(new Dictionary<string, object?> { ["Draft"] = draft, ["GearTab"] = true }))).ToHtmlString() +
            (await renderer.RenderComponentAsync<LiveGearView>(ParameterView.FromDictionary(new Dictionary<string, object?> { ["Draft"] = draft, ["Equipped"] = items }))).ToHtmlString() + "</section>"));
    }

    /// <summary>Writes the real page with example data for a visual check: SOULCREST_LIVE_GEAR_HTML is the path without extension.</summary>
    [Fact]
    public async Task ACompleteExampleIsSolvedAndCanBeExported()
    {
        static OwnedArcanaCard Own(ArcanaCard card, string set, bool worn, params (int Id, int Level)[] lines) =>
            new(card, set, lines.Select(l => new ArcanaLine(l.Id, l.Level)).ToArray(), worn) { Enchant = lines.Sum(l => l.Level) - lines.Length };
        var equipment = new LiveEquipment(new Dictionary<int, int> { [Aura] = 3, [17010000] = 2, [17040000] = 1, [17730000] = 5, [17800000] = 4, [17710000] = 3 },
        [
            Own(ArcanaCard.Chalice, "vigor", true, (17350000, 4), (17090000, 1), (17740000, 3), (17770000, 1)),
            Own(ArcanaCard.Chalice, "magic", false, (Aura, 4), (17730000, 3), (17800000, 1), (17710000, 1)),
            Own(ArcanaCard.Parchment, "vigor", true, (17350000, 1), (Bolt, 1), (17120000, 3), (17010000, 4)),
            Own(ArcanaCard.Compass, "vigor", true, (17040000, 4), (17090000, 1), (Aura, 2), (17240000, 2)),
            Own(ArcanaCard.Bell, "vigor", true, (17710000, 2), (17750000, 2), (17730000, 4), (17770000, 1)),
            Own(ArcanaCard.Mirror, "punishment", true, (17800000, 3), (17720000, 1), (17780000, 3), (17740000, 2)),
            Own(ArcanaCard.Scale, "punishment", true, (17120000, 3), (17240000, 4), (17780000, 1), (17750000, 1)),
            Own(ArcanaCard.Scale, "punishment", false, (Aura, 3), (17010000, 4), (17710000, 1), (17730000, 1)),
            // Cards without an upgrade, so that the page has something to offer.
            .. Enum.GetValues<ArcanaCard>().SelectMany(card => Enumerable.Range(0, 3 + 2 * (int)card).Select(i => Own(card, ArcanaSet.For(card)[i % ArcanaSet.For(card).Count()].Id, false,
                [.. ArcanaPools.ForClass("Cleric").Where(p => card is ArcanaCard.Chalice or ArcanaCard.Scale || p.Value == card).Skip(i % 3).Take(4).Select(p => (p.Key, 1))]))),
        ], 6, 12, true, new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));
        var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => equipment };
        draft.FollowCharacter("me", 1, "Cleric");
        foreach (var (id, level) in new[] { (Aura, 20), (17010000, 20), (17040000, 20) }) await draft.Edit(id, new(level));
        draft.SelectGearMode(true);
        foreach (var (id, level) in new[] { (Aura, 24), (17010000, 24), (17040000, 20), (17120000, 16), (17730000, 20), (17800000, 16), (17710000, 12) })
            draft.EditLive(id, new(level));
        draft.ShowMaxima();
        await Until(() => draft.LiveComplete);
        Assert.Equal(6, draft.LiveSolution!.Cards.Count);
        Assert.False(draft.LiveSolution.Cards[ArcanaCard.Chalice].Worn);
        // 1 + 9 ranks + 4 boards + 3 gear + 2 compass + 4 chalice + 3 scale is enough for 24.
        Assert.Equal(24, draft.LiveSolution.Levels[Aura].Total);
        if (Environment.GetEnvironmentVariable("SOULCREST_LIVE_GEAR_HTML") is not { Length: > 0 } path) return;
        var before = UiText.Language;
        try
        {
            foreach (var language in new[] { "de", "en" })
            {
                UiText.Language = language;
                File.WriteAllText($"{path}.{language}.html", await Render(draft));
                File.WriteAllText($"{path}.arcana.{language}.html", await RenderArcana(draft));
                draft.SelectGearMode(false);
                File.WriteAllText($"{path}.target.{language}.html", await Render(draft));
                draft.SelectGearMode(true);
                await Until(() => draft.LiveComplete);
            }
        }
        finally { UiText.Language = before; }
    }

    [Theory]
    [InlineData("de", "noch 3 bis zum Ziel")]
    [InlineData("en", "3 to go")]
    public async Task TheArcanaTabShowsTheOwnedCardsForTheSameLiveTargets(string language, string gap)
    {
        var before = UiText.Language;
        UiText.Language = language;
        try
        {
            int solved = 0;
            var draft = new ArcanaDraft
            {
                LiveEquipmentOf = (_, _) => Own(0, all: false),
                LiveBest = (job, inputs, equipment, token) => { Interlocked.Increment(ref solved); return LiveSkillPlanner.Solve(job, inputs, equipment, token); }
            };
            draft.FollowCharacter("me", 1, "Cleric");
            await draft.Edit(Aura, new(20));
            var target = await RenderArcana(draft);
            Assert.Contains("data-gear-mode=\"target\"", target); Assert.Contains("data-arcana-skill=", target);
            Assert.DoesNotContain("data-live-arcana-skill=", target); Assert.DoesNotContain("data-live-cards", target);
            // The target view alone never starts the live calculation.
            Assert.Equal(0, solved);
            var build = draft.Build;
            draft.SelectGearMode(true);
            await RenderArcana(draft);
            await Until(() => draft.LiveComplete);
            int calculated = solved;
            var html = await RenderArcana(draft);
            Assert.Equal(calculated, solved);
            Assert.Contains("data-gear-mode=\"live\"", html); Assert.Contains("data-live-cards", html); Assert.Contains("data-arcana-set=", html);
            Assert.DoesNotContain("data-arcana-skill=", html); Assert.DoesNotContain("data-arcana-card=", html);
            string Tile(string page) => System.Text.RegularExpressions.Regex.Match(page, $"<article[^>]*data-live-arcana-skill=\"{Aura}\".*?</article>", System.Text.RegularExpressions.RegexOptions.Singleline).Value;
            Assert.Equal(Soulcrest.Core.Daevanion.DaevanionCatalog.Default.Skills.Count(s => s.ClassId == "Cleric"), System.Text.RegularExpressions.Regex.Count(html, "data-live-arcana-skill="));
            Assert.Contains(gap, Tile(html)); Assert.Contains("value=\"20\"", Tile(html));
            Assert.Contains($"data-live-arcana=\"{draft.LiveSolution!.Levels[Aura].Arcana}\"", Tile(html));
            Assert.Equal(draft.LiveSolution.Cards.Values.SelectMany(c => c.Lines).Where(l => l.SkillId == Aura).Sum(l => l.Level), draft.LiveSolution.Levels[Aura].Arcana);
            // One live plan for both tabs; the target plan stays as it is.
            // The workspace reports its section again with every update; the live maxima must survive that.
            draft.FocusSection("arcana");
            draft.EditLive(Aura, new(12));
            await Until(() => draft.LiveComplete);
            Assert.Equal(Soulcrest.Core.Daevanion.DaevanionCatalog.Default.Skills.Count(s => s.ClassId == "Cleric"), draft.LiveMaxima.Count);
            Assert.Contains("value=\"12\"", Tile(await RenderArcana(draft)));
            Assert.Equal(build, draft.Build); Assert.Equal(20, draft.Build.For(Aura).Target);
            draft.SelectGearMode(false);
            Assert.Contains("data-arcana-skill=", await RenderArcana(draft));
            await Until(() => !draft.Checking && Soulcrest.Core.Daevanion.DaevanionCatalog.Default.Skills.Where(s => s.ClassId == "Cleric").All(s => draft.ArcanaMaximum(s.Id) is not null));
            // The Arcana tab needs no maxima of the target plan.
            Assert.Empty(draft.Maxima);
        }
        finally { UiText.Language = before; }
    }

    [Fact]
    public async Task ChoosingTheOpenArcanaTabAgainKeepsTheLiveMaxima()
    {
        var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => Own(0, all: false) };
        draft.FollowCharacter("me", 1, "Cleric");
        draft.SelectGearMode(true);
        draft.FocusSection("arcana");
        await RenderArcana(draft);
        await Until(() => draft.LiveComplete);
        draft.FocusSection("arcana");
        draft.EditLive(Aura, new(12));
        await Until(() => draft.LiveComplete);
        Assert.Equal(draft.LiveSolution!.Levels.Count, draft.LiveMaxima.Count);
    }

    [Fact]
    public async Task TheArcanaTabSaysWhenNoGearIsKnown()
    {
        var draft = new ArcanaDraft { LiveEquipmentOf = (_, _) => null };
        draft.FollowCharacter("other", 2, "Cleric");
        draft.SelectGearMode(true);
        var html = await RenderArcana(draft);
        Assert.Contains("data-live-missing", html);
        Assert.DoesNotContain("data-live-arcana-skill=", html); Assert.DoesNotContain("data-arcana-skill=", html);
    }

    private static async Task<string> RenderArcana(ArcanaDraft draft)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<ArcanaView>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Draft"] = draft, ["DetectedClass"] = "Cleric" }))).ToHtmlString()));
    }

    private static async Task<string> Render(ArcanaDraft draft)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<SkillPlannerView>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["Draft"] = draft, ["DetectedClass"] = "Cleric" }))).ToHtmlString()));
    }
}
