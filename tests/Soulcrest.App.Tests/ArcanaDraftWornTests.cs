using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class ArcanaDraftWornTests
{
    private static Dictionary<ArcanaCard, ArcanaLine[]> Set(bool swapped = false)
    {
        ArcanaLine aura = new(17150000, 1), retribution = new(17010000, 1);
        ArcanaLine[] shared = [new(17730000, 3), new(17800000, 4), new(17780000, 1)];
        return new()
        {
            [ArcanaCard.Chalice] = [swapped ? retribution : aura, .. shared],
            [ArcanaCard.Parchment] = [new(17350000, 3), new(17060000, 1), new(17120000, 3), new(17010000, 2)],
            [ArcanaCard.Compass] = [new(17040000, 4), new(17090000, 1), new(17100000, 3), new(17240000, 1)],
            [ArcanaCard.Bell] = [new(17710000, 2), new(17750000, 2), new(17730000, 4), new(17770000, 1)],
            [ArcanaCard.Mirror] = [new(17800000, 3), new(17720000, 1), new(17780000, 3), new(17740000, 2)],
            [ArcanaCard.Scale] = [swapped ? aura : retribution, .. shared],
        };
    }

    private static SkillBuild Exact(Dictionary<ArcanaCard, ArcanaLine[]> set) => new(set.Values.SelectMany(l => l)
        .GroupBy(l => l.SkillId).ToDictionary(g => g.Key, g => new SkillInput(Arcana: g.Sum(l => l.Level))), []);

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 400 && !done(); i++) await Task.Delay(25);
        Assert.True(done());
    }

    [Fact]
    public async Task PageAndOverlayFollowANewWornSetWithoutTouchingInputs()
    {
        var worn = new Dictionary<string, Dictionary<ArcanaCard, ArcanaLine[]>?> { ["live"] = Set(), ["other"] = null };
        var draft = new ArcanaDraft { WornCards = (profile, job) => job == "Cleric" ? worn.GetValueOrDefault(profile) : null };
        draft.FollowCharacter("live", 1, "Cleric");
        await draft.Submit(Exact(Set()));
        Assert.Equal(new ArcanaMatch(6, 24, 24, 0), draft.Match);
        var build = draft.Build;

        worn["live"] = Set(swapped: true);
        draft.FollowCharacter("live", 1, "Cleric");
        await Until(() => draft.Match is { Kept: 24 });
        Assert.Equal(17010000, draft.Plan.Cards[ArcanaCard.Chalice].Min(l => l.SkillId));
        Assert.Same(build, draft.Build);
        Assert.Same(draft.Plan, (await draft.PlanFor("live", "Cleric")).Plan);

        // Another profile without observed cards has no comparison, the overlay still uses the live character's set.
        draft.FollowCharacter("other", 0, "Cleric");
        await Until(() => !draft.Checking);
        Assert.Null(draft.Match);
        var live = (await draft.PlanFor("live", "Cleric")).Plan;
        Assert.Equal(24, EquippedArcana.Compare(live.Cards, worn["live"]!).Kept);
        Assert.Same(live, (await draft.PlanFor("live", "Cleric")).Plan);
        worn["live"] = Set();
        live = (await draft.PlanFor("live", "Cleric")).Plan;
        Assert.Equal(24, EquippedArcana.Compare(live.Cards, worn["live"]!).Kept);
        // A manual class preview belongs to no character.
        draft.Select("Ranger", "Cleric");
        Assert.Null(draft.Match);
    }

    [Fact]
    public async Task ARejectedEditDoesNotLeaveThePlanOnTheOldCards()
    {
        var worn = Set();
        var draft = new ArcanaDraft { WornCards = (_, _) => worn };
        draft.FollowCharacter("live", 1, "Cleric");
        await draft.Submit(Exact(Set()));
        worn = Set(swapped: true);
        // The alignment starts and is overtaken by an edit that the planner rejects.
        draft.FollowCharacter("live", 1, "Cleric");
        var build = draft.Build;
        await draft.Edit(17800000, new(Arcana: 12));
        Assert.NotNull(draft.Problem);
        await Until(() => draft.Match is { Kept: 24, LevelChanges: 0 });
        Assert.Same(build, draft.Build);
    }

    [Fact]
    public void TheChosenCardViewIsRemembered()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "plan.json");
        var draft = new ArcanaDraft(path);
        draft.Select("Cleric", null);
        Assert.False(draft.ShowTargetBuild);
        draft.ShowCards(true);
        Assert.True(new ArcanaDraft(path).ShowTargetBuild);
    }

    [Fact]
    public async Task ACharacterWithoutAnyPlanStartsFromTheWornCards()
    {
        var draft = new ArcanaDraft { WornCards = (_, _) => Set() };
        draft.FollowCharacter("live", 1, "Cleric");
        await Until(() => draft.Match is { Kept: 24, LevelChanges: 0 });
        Assert.Empty(draft.Goals);
    }

    [Theory]
    [InlineData("de", "Ausgerüstete Arcana", "Ziellevel")]
    [InlineData("en", "Equipped Arcana", "Target")]
    public async Task TheCardsShowTheWornSkillsInOverlayColours(string language, string title, string target)
    {
        var before = UiText.Language;
        UiText.Language = language;
        try
        {
            var set = Set();
            set[ArcanaCard.Chalice] = [new(17740000, 2), new(17150000, 4), new(17350000, 1), new(17090000, 2)];
            var sets = new Dictionary<ArcanaCard, string>
            {
                [ArcanaCard.Chalice] = "vigor", [ArcanaCard.Parchment] = "magic", [ArcanaCard.Compass] = "vigor",
                [ArcanaCard.Bell] = "punishment", [ArcanaCard.Mirror] = "punishment", [ArcanaCard.Scale] = "protection",
            };
            var other2 = new Dictionary<ArcanaCard, string>(sets) { [ArcanaCard.Compass] = "punishment" };
            int? active = 1;
            var draft = new ArcanaDraft
            {
                WornCards = (_, _) => set, WornSets = (_, _) => sets,
                Loadouts = (_, _) => new(active, new() { [1] = new(6, set, sets), [2] = new(6, Set(), other2), [3] = new(0, [], []) })
            };
            draft.FollowCharacter("live", 1, "Cleric");
            await draft.Submit(Exact(Set()));
            foreach (var card in new[] { ArcanaCard.Parchment, ArcanaCard.Bell, ArcanaCard.Mirror }) draft.SelectSet(card, sets[card]);
            draft.SelectSet(ArcanaCard.Compass, "punishment");
            using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
            await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
            var html = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<ArcanaView>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Draft"] = draft, ["DetectedClass"] = "Cleric" }))).ToHtmlString());
            html = System.Net.WebUtility.HtmlDecode(html);
            if (Environment.GetEnvironmentVariable("SOULCREST_ARCANA_HTML") is { Length: > 0 } path && language == "en") File.WriteAllText(path, html);
            async Task<string> Render() => System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
                (await renderer.RenderComponentAsync<ArcanaView>(ParameterView.FromDictionary(new Dictionary<string, object?>
                { ["Draft"] = draft, ["DetectedClass"] = "Cleric" }))).ToHtmlString()));
            static string Active(string page) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(page, "data-arcana-loadout=\"(\\d)\" data-active=\"true\"").Select(m => m.Groups[1].Value));
            // Two of them switch between Target and Live Gear.
            Assert.Equal(6, System.Text.RegularExpressions.Regex.Count(html, "aria-pressed="));
            Assert.Equal("1", Active(html));
            // Green with a tick only for the set the target wants.
            Assert.Matches("class=\"arc-set exact\" data-worn-set=\"punishment\"[^>]*>✓ ", html);
            Assert.Matches("class=\"arc-set below\" data-worn-set=\"vigor\"[^>]*>(?!✓)", html);
            draft.ShowLoadout(2);
            var second = await Render();
            Assert.Matches("data-arcana-card=\"Compass\"(?:(?!</article>)[\\s\\S])*arc-set exact\" data-worn-set=\"punishment\"", second);
            Assert.Equal(2, draft.ShownLoadout);
            Assert.Equal(EquippedArcana.Compare(draft.Plan.Cards, Set()), draft.EquippedMatch);
            draft.ShowLoadout(3);
            var empty = await Render();
            Assert.DoesNotContain("data-worn-level=", empty);
            Assert.DoesNotContain("data-worn-set=", empty);
            Assert.DoesNotContain("data-arcana-set=", empty);
            Assert.Equal(6, System.Text.RegularExpressions.Regex.Count(empty, "arc-vacant"));
            // A switch in the game takes the view along again.
            active = 2;
            Assert.Equal(2, draft.ShownLoadout);
            active = null;
            Assert.Null(draft.ShownLoadout);
            Assert.Same(set, draft.Equipped);
            active = 1;
            draft.ShowLoadout(1);
            // The ideal build is only another view of the same plan.
            var plan = draft.Plan;
            draft.ShowCards(true);
            var ideal = System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<ArcanaView>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Draft"] = draft, ["DetectedClass"] = "Cleric" }))).ToHtmlString()));
            if (Environment.GetEnvironmentVariable("SOULCREST_ARCANA_HTML") is { Length: > 0 } other && language == "en") File.WriteAllText(other + ".ideal", ideal);
            Assert.Same(plan, draft.Plan);
            Assert.DoesNotContain("data-worn-level=", ideal);
            // Detected sets belong to the worn cards; the target build keeps its own choice.
            foreach (var (card, id) in sets)
                Assert.Matches($"data-arcana-card=\"{card}\"(?:(?!</article>)[\\s\\S])*data-worn-set=\"{id}\"", html);
            Assert.Contains("data-arcana-set=\"protection\"", html);
            Assert.DoesNotContain("data-worn-set=", ideal);
            Assert.DoesNotContain("data-arcana-set=\"protection\"", ideal);
            Assert.DoesNotContain("data-missing-skill=", ideal);
            Assert.Equal(6, System.Text.RegularExpressions.Regex.Count(ideal, "aria-pressed="));
            Assert.Contains($"data-arcana-match=\"{draft.Match!.Kept}\"", html);
            Assert.InRange(draft.Match.Kept, 21, 23);
            Assert.Contains(title, html);
            Assert.Contains(target + " +", html);
            Assert.Equal(24, System.Text.RegularExpressions.Regex.Count(html, "data-worn-level="));
            Assert.Matches("data-missing-skill=\"\\d+\"[^>]*>\\s*<img src=\"[^\"]+\"[^>]*>\\s*<span[^>]*>[^<]+</span>", html);
            foreach (var state in new[] { "exact", "above", "below" }) Assert.Contains($"class=\"worn {state}\"", html);
        }
        finally { UiText.Language = before; }
    }
}
