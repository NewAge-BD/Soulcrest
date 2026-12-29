using System.Collections.Immutable;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Soulcrest.Core.Pantheon;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class PantheonPlanServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "soulcrest-pantheon-plan-" + Guid.NewGuid().ToString("N"));
    private string Store => Path.Combine(_folder, "pantheon-planner.json");
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private static PantheonSnapshot Snapshot(string profile, params int[] owned) => new()
    { ProfileId = profile, SourceKind = PantheonSourceKind.Saved, IsOwnershipKnown = true, OwnedIds = owned.ToImmutableHashSet() };
    private static int[] Artworks(string stat, int count) => PantheonCatalog.Default.Items.Where(item => item.IncludesFaction("asmodian")
        && item.Category == PantheonDecorCategory.Artwork && item.EffectAmount(stat) > 0).Take(count).Select(item => item.Id).ToArray();

    [Fact]
    public void AGoalLowersTheOtherLimitsAndTooHighValuesBecomeTheHighestPossibleOne()
    {
        var planner = new PantheonPlanService();
        planner.Follow(Snapshot("a"), "asmodian");
        var open = planner.Limit("Wisdom");
        Assert.Equal(planner.OpenLimits["Wisdom"], open);
        planner.Maximize("Illusion");
        Assert.True(planner.Limit("Wisdom") < open);
        Assert.Equal(open, planner.OpenLimits["Wisdom"]);
        planner.SetGoal("Wisdom", 5000);
        Assert.Equal(planner.Limit("Wisdom"), planner.Goals["Wisdom"]);
        Assert.True(planner.Plan!.Reachable);
        Assert.Equal(planner.OpenLimits["Illusion"], planner.Plan.Totals["Illusion"]);
        planner.SetGoal("Illusion", null); planner.SetGoal("Wisdom", 0);
        Assert.Empty(planner.Goals);
        Assert.Equal(open, planner.Limit("Wisdom"));
    }

    [Fact]
    public void ColossusStatsStepBetweenTheValuesOfRealItems()
    {
        var planner = new PantheonPlanService();
        planner.Follow(Snapshot("a"), "asmodian");
        Assert.Equal(35, planner.Step("Justice", 1));
        planner.SetGoal("Justice", 45);
        Assert.Equal(55, planner.Step("Justice", 1)); Assert.Equal(35, planner.Step("Justice", -1));
        Assert.Equal(1, planner.Step("Life", 1)); Assert.Equal(0, planner.Step("Life", -1));
    }

    [Fact]
    public void OwnedOnlyUsesNothingElseAndNeedsAKnownCollection()
    {
        var owned = Artworks("Wisdom", 5);
        var planner = new PantheonPlanService();
        planner.Follow(Snapshot("a", owned), "asmodian");
        planner.Maximize("Wisdom");
        planner.SetOwnedOnly(true);
        Assert.False(planner.Plan!.Reachable);
        Assert.Equal(owned.Order(), planner.Plan.Items.Select(item => item.Id).Order());
        // An unknown collection is not an empty one.
        planner.Follow(PantheonSnapshot.Empty with { ProfileId = "a" }, "asmodian");
        Assert.False(planner.OwnedOnly);
        Assert.Equal(17, planner.Plan.Items.Count);
    }

    [Fact]
    public void GoalsBelongToOneCharacterAndSurviveARestart()
    {
        var planner = new PantheonPlanService(Store);
        planner.Follow(Snapshot("a", Artworks("Wisdom", 5)), "asmodian");
        planner.SetGoal("Wisdom", 7); planner.SetOwnedOnly(true);
        planner.Follow(Snapshot("b"), "asmodian");
        Assert.Empty(planner.Goals); Assert.False(planner.OwnedOnly);
        var restarted = new PantheonPlanService(Store);
        restarted.Follow(Snapshot("a", Artworks("Wisdom", 5)), "asmodian");
        Assert.Equal(7, restarted.Goals["Wisdom"]); Assert.True(restarted.OwnedOnly);
        restarted.Follow(Snapshot("a"), null);
        Assert.Null(restarted.Plan);
    }

    [Fact]
    public void AnUnreadableFileIsReportedAndNeverReplaced()
    {
        Directory.CreateDirectory(_folder); File.WriteAllText(Store, "broken");
        var planner = new PantheonPlanService(Store);
        Assert.True(planner.StorageError);
        planner.Follow(Snapshot("a"), "asmodian"); planner.SetGoal("Wisdom", 7);
        Assert.Equal(7, planner.Goals["Wisdom"]);
        Assert.Equal("broken", File.ReadAllText(Store));
    }

    [Fact]
    public async Task ConflictingGoalsHaveNoLimitAndCanOnlyBeLowered()
    {
        var planner = new PantheonPlanService();
        var statues = PantheonCatalog.Default.Items.Where(item => item.IncludesFaction("asmodian") && item.EffectAmount("Death") == 10).Take(2).ToArray();
        int[] owned = [.. Artworks("Wisdom", 5), .. statues.Select(item => item.Id)];
        planner.Follow(Snapshot("a", owned), "asmodian");
        planner.Maximize("Wisdom"); planner.SetGoal("Death", 30);
        planner.SetOwnedOnly(true);
        Assert.False(planner.Plan!.Reachable);
        Assert.Null(planner.Limit("Illusion"));
        planner.Maximize("Illusion"); planner.SetGoal("Illusion", 5);
        Assert.False(planner.Goals.ContainsKey("Illusion"));
        var html = await Render(planner, Snapshot("a", owned), "asmodian");
        Assert.Contains("disabled", Regex.Match(html, "<button[^>]*data-pantheon-max=\"Illusion\"[^>]*>").Value);
        Assert.Contains("<b>–</b>", html);
        Assert.Equal(30, planner.Goals["Death"]);
        planner.SetGoal("Death", 12);
        Assert.Equal(12, planner.Goals["Death"]);
        planner.SetGoal("Death", 0); planner.SetGoal("Wisdom", 1);
        Assert.True(planner.Plan!.Reachable); Assert.NotNull(planner.Limit("Illusion"));
    }

    [Fact]
    public async Task AFailedCalculationKeepsTheControlsAndCanBeRepeatedOrReset()
    {
        var planner = new PantheonPlanService();
        var solve = planner.Solver;
        planner.Follow(Snapshot("a"), "asmodian");
        planner.Solver = (_, _, _, _, _) => throw new InvalidOperationException("timeout");
        planner.SetGoal("Wisdom", 7);
        Assert.True(planner.Failed); Assert.Null(planner.Plan); Assert.False(planner.Calculating);
        var html = await Render(planner, Snapshot("a"), "asmodian");
        Assert.Contains("data-pantheon-retry", html);
        Assert.Equal(10, Regex.Matches(html, "data-pantheon-goal=").Count);
        Assert.DoesNotContain("disabled", Regex.Match(html, "<button[^>]*data-pantheon-reset[^>]*>").Value);
        planner.SetGoal("Wisdom", 6);
        Assert.Equal(6, planner.Goals["Wisdom"]);
        planner.Solver = solve;
        planner.Retry();
        Assert.False(planner.Failed); Assert.Equal(6, planner.Goals["Wisdom"]); Assert.True(planner.Plan!.Totals["Wisdom"] >= 6);
        planner.Reset();
        Assert.Empty(planner.Goals);
    }

    [Fact]
    public async Task BackgroundCalculationNeverBlocksTheCallerAndOnlyTheLastOneCounts()
    {
        var planner = new PantheonPlanService(Store, background: true);
        var solve = planner.Solver;
        using var release = new ManualResetEventSlim();
        planner.Solver = (pool, goals, owned, placed, token) => { release.Wait(TimeSpan.FromSeconds(30)); return solve(pool, goals, owned, placed, token); };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var published = 0;
        planner.Changed += () => { Interlocked.Increment(ref published); done.TrySetResult(); };
        planner.Follow(Snapshot("a"), "asmodian");
        planner.SetGoal("Illusion", 5000); planner.SetGoal("Wisdom", 5000);
        // Still held by the solver: the calls above have already returned.
        Assert.True(planner.Calculating); Assert.Null(planner.Plan); Assert.Equal(0, Volatile.Read(ref published));
        release.Set();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(planner.Calculating); Assert.True(planner.Plan!.Reachable);
        Assert.Equal(planner.OpenLimits["Illusion"], planner.Goals["Illusion"]);
        Assert.Equal(planner.Limit("Wisdom"), planner.Goals["Wisdom"]);
        Assert.True(planner.Goals["Wisdom"] < planner.OpenLimits["Wisdom"]);
        Assert.Equal(1, Volatile.Read(ref published));
    }

    [Fact]
    public void GoalsEnteredBeforeTheCharacterIsKnownMoveToItButNeverReplaceItsOwn()
    {
        var planner = new PantheonPlanService(Store);
        planner.Follow(PantheonSnapshot.Empty, "asmodian");
        planner.SetGoal("Wisdom", 7);
        planner.Follow(Snapshot("a"), "asmodian");
        Assert.Equal(7, planner.Goals["Wisdom"]);
        // A read without a profile in between is not another character.
        planner.Follow(PantheonSnapshot.Empty, "asmodian");
        planner.SetGoal("Wisdom", 9);
        planner.Follow(Snapshot("a"), "asmodian");
        Assert.Equal(9, planner.Goals["Wisdom"]);
        planner.Follow(Snapshot("b"), "asmodian");
        Assert.Empty(planner.Goals);
        var restarted = new PantheonPlanService(Store);
        restarted.Follow(PantheonSnapshot.Empty, "asmodian");
        restarted.SetGoal("Wisdom", 3);
        restarted.Follow(Snapshot("a"), "asmodian");
        Assert.Equal(9, restarted.Goals["Wisdom"]);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task CalculatorIsTheDefaultViewAndShowsLoweredLimitsAndOwnership(string language)
    {
        var previous = UiText.Language; UiText.Language = language;
        try
        {
            var planner = new PantheonPlanService();
            var best = PantheonPlanner.Solve(PantheonCatalog.Default.Items.Where(item => item.IncludesFaction("asmodian")).ToArray(),
                new Dictionary<string, int>()).Items;
            var snapshot = PantheonStateService.Project("private-fixture-profile",
                best.Take(5).ToImmutableDictionary(item => item.Id, item => (byte)0), DateTimeOffset.UnixEpoch, PantheonSourceKind.Saved);
            planner.Follow(snapshot, "asmodian"); planner.Maximize("Illusion");
            var html = await Render(planner, snapshot, "asmodian");
            Assert.Equal(PantheonPlanner.Stats.Order(), Regex.Matches(html, "data-pantheon-god=\"([^\"]+)\"").Select(match => match.Groups[1].Value).Order());
            Assert.Equal(17, Regex.Matches(html, "data-pantheon-plan-item=").Count);
            Assert.Contains("data-state=\"missing\"", html);
            Assert.Contains(">" + planner.OpenLimits["Wisdom"] + "</s>", html);
            Assert.DoesNotContain("data-pantheon-layout", html); Assert.DoesNotContain("private-fixture-profile", html);
            var unknown = await Render(new(), PantheonSnapshot.Empty, "asmodian");
            Assert.Equal(17, Regex.Matches(unknown, "data-state=\"unknown\"").Count);
            Assert.Contains("disabled", Regex.Match(unknown, "<button[^>]*data-pantheon-pool=\"owned\"[^>]*>").Value);
            Assert.DoesNotContain("data-pantheon-god", await Render(new(), PantheonSnapshot.Empty, "unknown"));
        }
        finally { UiText.Language = previous; }
    }

    [DiagnosticTheory]
    [Trait("Category", "Diagnostic")]
    [InlineData("de")]
    [InlineData("en")]
    public async Task ExportCalculatorWithSampleData(string language)
    {
        var repository = TestPrerequisites.RepositoryRoot;
        var folder = Path.GetFullPath(TestPrerequisites.RequiredValue("SOULCREST_PANTHEON_UI_EXPORT"));
        Assert.StartsWith(Path.GetFullPath(Path.Combine(repository, "output", "social-media")) + Path.DirectorySeparatorChar,
            folder, StringComparison.OrdinalIgnoreCase);
        var previous = UiText.Language; UiText.Language = language;
        try
        {
            // An invented collection: every second decoration owned, the first ones of each category placed.
            var owned = PantheonCatalog.Default.Items.Where(item => item.IncludesFaction("asmodian")).Where((_, i) => i % 2 == 0).ToArray();
            var decorations = owned.ToImmutableDictionary(item => item.Id, _ => (byte)0);
            foreach (var slots in PantheonCatalog.Default.Slots.GroupBy(slot => slot.Category))
                foreach (var (slot, item) in slots.Zip(owned.Where(item => item.Category == slots.Key))) decorations = decorations.SetItem(item.Id, (byte)slot.Id);
            var snapshot = PantheonStateService.Project("sample", decorations, DateTimeOffset.UnixEpoch.AddYears(56), PantheonSourceKind.Saved);
            var planner = new PantheonPlanService();
            planner.Follow(snapshot, "asmodian");
            planner.Maximize("Wisdom"); planner.SetGoal("Illusion", 20); planner.Maximize("Freedom");
            var html = await Render(planner, snapshot, "asmodian");
            var wwwroot = Path.Combine(repository, "src", "Soulcrest.App", "wwwroot");
            var css = string.Join("\n", new[] { "css/app.css", "combat-score-calculator.css", "pantheon.css" }.Select(file => File.ReadAllText(Path.Combine(wwwroot, file))));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "pantheon-calculator-" + language + ".html"), "<!doctype html><html lang=\"" + language
                + "\"><head><meta charset=\"utf-8\"><base href=\"" + new Uri(wwwroot + Path.DirectorySeparatorChar).AbsoluteUri + "\"><style>" + css
                + "\nhtml,body{height:auto;overflow:auto}</style></head><body>" + html + "</body></html>");
        }
        finally { UiText.Language = previous; }
    }

    private static async Task<string> Render(PantheonPlanService planner, PantheonSnapshot snapshot, string faction)
    {
        var services = new ServiceCollection(); services.AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () => WebUtility.HtmlDecode((await renderer.RenderComponentAsync<CombatPantheonView>(
            ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(CombatPantheonView.Snapshot)] = snapshot, [nameof(CombatPantheonView.Faction)] = faction,
                [nameof(CombatPantheonView.Planner)] = planner
            }))).ToHtmlString()));
    }
}
