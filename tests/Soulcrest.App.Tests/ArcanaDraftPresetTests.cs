using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Tests;

public sealed class ArcanaDraftPresetTests
{
    private const int Skill = 17010000;

    private static async Task Plan(ArcanaDraft draft, int arcana) =>
        await draft.Submit(SkillBuild.Empty.Set(Skill, new(Arcana: arcana)));

    [Fact]
    public async Task TwoCharactersOfOneClassKeepSeparatePlansThatStartFromTheOlderSharedPlan()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        var draft = new ArcanaDraft(path);
        draft.Select("", "Cleric");
        await Plan(draft, 2);

        draft.FollowCharacter("profile-a", 1, "Cleric");
        Assert.Equal(2, draft.Build.For(Skill).Arcana);
        await Plan(draft, 4);
        draft.FollowCharacter("profile-b", 2, "Cleric");
        Assert.Equal(2, draft.Build.For(Skill).Arcana);
        await Plan(draft, 1);

        var restored = new ArcanaDraft(path);
        restored.FollowCharacter("profile-a", 1, "Cleric");
        Assert.Equal(4, restored.Build.For(Skill).Arcana);
        restored.FollowCharacter("profile-b", 2, "Cleric");
        Assert.Equal(1, restored.Build.For(Skill).Arcana);
    }

    [Fact]
    public async Task TheItemNumbersOfOneBraceletShareOnePlan()
    {
        var draft = new ArcanaDraft();
        draft.SetAccessoryTargets("me/15/310440018", ["Might"]);
        draft.SetAccessoryGoal("me/15", (310420003, 20), 310440018, 310420003);
        // The game may give the other number of the same model.
        Assert.Equal(["Might"], draft.AccessoryTargets("me/15/310420014")!);
        draft.SetAccessoryTargets("me/15/310420014", ["Precision"]);
        Assert.Equal(["Precision"], draft.AccessoryTargets("me/15/310420003")!);
        Assert.Null(draft.AccessoryTargets("me/16/310420014"));
        Assert.Equal(1, draft.AccessoryGoals);

        // Plans saved before under the second number stay readable.
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        var old = new ArcanaDraft(path);
        old.FollowCharacter("me", 1, "Cleric");
        await Plan(old, 1);
        old.SetAccessoryTargets("me/15/310420014", ["Might"]);
        old.SetAccessoryGoal("me/16", (310420003, 20), 1, 1);
        var text = File.ReadAllText(path);
        Assert.Contains("me/15/310420003", text);
        File.WriteAllText(path, text.Replace("me/15/310420003", "me/15/310420014"));
        var restored = new ArcanaDraft(path);
        Assert.Equal(["Might"], restored.AccessoryTargets("me/15/310420003")!);
        Assert.Equal(1, restored.AccessoryGoals);
    }

    [Fact]
    public async Task PresetsRestoreTheCompletePlanAndBelongToOneCharacter()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        var draft = new ArcanaDraft(path);
        draft.FollowCharacter("profile-a", 1, "Cleric");
        await Plan(draft, 4);
        draft.SelectSet(ArcanaCard.Bell, "punishment");
        draft.SetAccessoryTargets("profile-a/9/1", ["Might"]);
        // The target bracelet belongs to the plan and takes over the planned soulbinds.
        draft.SetAccessoryGoal("profile-a/15", (310420003, 20), 1, 1);
        Assert.True(draft.AddPreset(" PvE "));
        Assert.False(draft.PresetChanged);
        await Plan(draft, 1);
        draft.SelectSet(ArcanaCard.Bell, "magic");
        draft.SetAccessoryTargets("profile-a/9/1", ["Precision"]);
        draft.SetAccessoryGoal("profile-a/15", null, 1, 1);
        Assert.True(draft.PresetChanged);
        Assert.False(draft.AddPreset("pve"));
        Assert.True(draft.AddPreset("PvP"));

        var restored = new ArcanaDraft(path);
        restored.FollowCharacter("profile-a", 1, "Cleric");
        Assert.Equal(["PvE", "PvP"], restored.Presets.Select(p => p.Name));
        Assert.Equal("PvP", restored.ActivePreset!.Name);
        await restored.LoadPreset(restored.Presets[0].Id);
        Assert.Equal(4, restored.Build.For(Skill).Arcana);
        Assert.Equal("punishment", restored.SelectedSet(ArcanaCard.Bell).Id);
        Assert.Equal(["Might"], restored.AccessoryTargets("profile-a/9/1")!);
        Assert.Equal((310420003, 20), restored.AccessoryGoal("profile-a/15"));
        restored.SetAccessoryGoal("profile-a/9", (2, 5), 1, 2);
        Assert.Equal(["Might"], restored.AccessoryTargets("profile-a/9/2")!);
        await restored.LoadPreset(restored.Presets[0].Id);
        Assert.False(restored.PresetChanged);

        restored.FollowCharacter("profile-b", 2, "Cleric");
        Assert.Empty(restored.Presets);
        Assert.Null(restored.ActivePreset);
    }

    [Fact]
    public async Task OldCooldownsWithoutAFieldNeverCountAsUnsavedInputs()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        var older = new ArcanaDraft(path);
        older.FollowCharacter("profile-a", 1, "Cleric");
        Assert.True(older.AddPreset("A"));
        Assert.True(older.AddPreset("B"));
        // An older version saved seconds the player had entered: 30 in preset A, 20 in B and in the plan.
        var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        System.Text.Json.Nodes.JsonObject Seconds(int value) => new() { [Skill.ToString(System.Globalization.CultureInfo.InvariantCulture)] = value };
        file["Cooldowns"] = new System.Text.Json.Nodes.JsonObject { [older.PlanKey] = Seconds(20) };
        var saved = file["Presets"]!["profile-a"]!.AsArray();
        saved[0]!["Cooldowns"] = Seconds(30);
        saved[1]!["Cooldowns"] = Seconds(20);
        File.WriteAllText(path, file.ToJsonString());

        var draft = new ArcanaDraft(path);
        draft.FollowCharacter("profile-a", 1, "Cleric");
        Assert.False(draft.PresetChanged);
        // The own reduction still has a field and counts.
        Assert.True(draft.SetCooldownReduction(5)); Assert.Equal(5, draft.ActivePreset!.CooldownReduction);
        Assert.True(draft.SetCooldownReduction(null)); Assert.False(draft.PresetChanged);
        Assert.Equal(20, draft.Cooldowns[Skill]);
        await draft.LoadPreset(draft.Presets[0].Id);
        Assert.False(draft.PresetChanged);
        Assert.Equal(30, draft.Cooldowns[Skill]); // The values themselves are kept.
    }

    [Fact]
    public async Task AnOwnCooldownReductionBelongsToThePlanAndTheSelectedPreset()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        var draft = new ArcanaDraft(path);
        draft.Select("Cleric", null);
        Assert.True(draft.SetCooldownReduction(5)); // The older shared class plan.
        draft.Select("", null);
        draft.FollowCharacter("profile-a", 1, "Cleric");
        Assert.Equal(5, draft.CooldownReduction);
        Assert.True(draft.SetCooldownReduction(null));
        Assert.Null(draft.CooldownReduction);
        await Plan(draft, 4);
        Assert.True(draft.AddPreset("PvE"));
        Assert.True(draft.AddPreset("PvP"));
        Assert.True(draft.SetCooldownReduction(12.345m));
        Assert.False(draft.PresetChanged);
        foreach (var refused in new[] { -101m, 101m }) Assert.False(draft.SetCooldownReduction(refused));

        var restored = new ArcanaDraft(path);
        restored.FollowCharacter("profile-a", 1, "Cleric");
        Assert.Equal(12.34m, restored.CooldownReduction);
        await restored.LoadPreset(restored.Presets[0].Id);
        Assert.Null(restored.CooldownReduction);
        await restored.LoadPreset(restored.Presets[1].Id);
        Assert.Equal(12.34m, restored.CooldownReduction);
    }

    [Fact]
    public async Task UpdatingRenamingAndDeletingTouchOnlyTheActivePresetAndNeverThePlan()
    {
        var draft = new ArcanaDraft();
        draft.FollowCharacter("profile-a", 1, "Cleric");
        await Plan(draft, 4);
        Assert.True(draft.AddPreset("A"));
        Assert.True(draft.AddPreset("B"));
        await Plan(draft, 2);
        Assert.True(draft.UpdatePreset());
        Assert.False(draft.PresetChanged);
        Assert.Equal([4, 2], draft.Presets.Select(p => p.Build.For(Skill).Arcana!.Value));
        Assert.False(draft.RenamePreset("a"));
        Assert.True(draft.RenamePreset("b"));
        Assert.True(draft.DeletePreset());
        Assert.Equal(["A"], draft.Presets.Select(p => p.Name));
        Assert.Null(draft.ActivePreset);
        Assert.Equal(2, draft.Build.For(Skill).Arcana);
    }

    [Fact]
    public void PresetsAreUnavailableWithoutACharacterAndInAnotherClassPreview()
    {
        var draft = new ArcanaDraft();
        draft.Select("", "Cleric");
        Assert.False(draft.AddPreset("A"));
        draft.FollowCharacter("profile-a", 1, "Cleric");
        Assert.NotNull(draft.PresetProfile);
        draft.Select("Ranger", "Cleric");
        Assert.Null(draft.PresetProfile);
        draft.FollowCharacter("profile-c", 2, null);
        Assert.Null(draft.PresetProfile);
    }

    [Fact]
    public async Task TheOverlayKeepsTheLivePlanWhileThePageShowsAnotherProfile()
    {
        var draft = new ArcanaDraft();
        draft.FollowCharacter("live", 1, "Cleric");
        await Plan(draft, 4);
        var (own, _) = await draft.PlanFor("live", "Cleric");
        Assert.Same(draft.Plan, own);
        draft.FollowCharacter("other", 0, "Cleric");
        await Plan(draft, 1);
        var (sameClass, goals) = await draft.PlanFor("live", "Cleric");
        Assert.Equal(4, goals[Skill]);
        Assert.Equal(4, sameClass.Cards.Values.SelectMany(lines => lines).Where(line => line.SkillId == Skill).Sum(line => line.Level));
        Assert.Same(sameClass, (await draft.PlanFor("live", "Cleric")).Plan);
        draft.FollowCharacter("third", 0, "Ranger");
        Assert.Equal(4, (await draft.PlanFor("live", "Cleric")).Goals[Skill]);
        // The overlay never switches the page.
        Assert.Equal("Ranger", draft.ClassId);
        Assert.Equal("third", draft.PresetProfile);
    }

    [Fact]
    public async Task ATimeoutNeverBecomesTheLastingOverlayPlan()
    {
        long now = 0;
        int calls = 0;
        bool busy = true;
        IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? worn = null;
        var draft = new ArcanaDraft
        {
            WornCards = (_, _) => worn, LiveClock = () => now,
            LiveSolve = (job, build, cards) =>
            {
                calls++;
                return busy ? throw new SkillLimitException("test") : SkillPlanner.Solve(job, build, worn: cards);
            }
        };
        draft.FollowCharacter("live", 1, "Cleric");
        await Plan(draft, 4);
        draft.FollowCharacter("other", 0, "Ranger");
        Assert.Empty((await draft.PlanFor("live", "Cleric")).Goals);
        // No permanent load: nothing is calculated before the waiting time is over.
        now = 9_999; await draft.PlanFor("live", "Cleric");
        Assert.Equal(1, calls);
        now = 10_000; await draft.PlanFor("live", "Cleric");
        now = 29_999; await draft.PlanFor("live", "Cleric");
        Assert.Equal(2, calls);
        busy = false; now = 30_000;
        var valid = await draft.PlanFor("live", "Cleric");
        Assert.Equal(4, valid.Goals[Skill]);
        // Other worn cards with another timeout keep the plan that is still valid for the same targets.
        busy = true; worn = new Dictionary<ArcanaCard, ArcanaLine[]> { [ArcanaCard.Bell] = [new(Skill, 1)] };
        var kept = await draft.PlanFor("live", "Cleric");
        Assert.Same(valid.Plan, kept.Plan); Assert.Equal(4, kept.Goals[Skill]); Assert.Equal(4, calls);
    }

    [Fact]
    public async Task ARejectedPresetRebuildsTheListSoItShowsTheActiveOneAgain()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        var draft = new ArcanaDraft(path);
        draft.FollowCharacter("profile-a", 1, "Cleric");
        await draft.Submit(SkillBuild.Empty.Set(Skill, new(Arcana: 3)));
        Assert.True(draft.AddPreset("Broken"));
        var broken = draft.ActivePreset!.Id;
        await Plan(draft, 2);
        Assert.True(draft.AddPreset("A"));
        var active = draft.ActivePreset!.Id;
        // A preset the planner has to reject, for example after changed game data.
        draft.Presets.Single(p => p.Id == broken).Build.Skills[1] = new(Arcana: 2);

        await using var page = new PresetPage(folder);
        var view = await page.Show(draft);
        await view.Choose("[data-preset-select]", 0);
        Assert.Equal(active, draft.ActivePreset!.Id);
        // The list takes its selection from the active preset, never from the click.
        Assert.Contains("aria-selected=\"true\" data-item-select-option=\"1\"", await view.OpenList("[data-preset-select]"));
    }

    [Theory]
    [InlineData("de", "Kein aktiver Skill auf Level 20 geplant")]
    [InlineData("en", "No active skill planned at level 20")]
    public async Task ThePresetListNamesTheActiveSkillsPlannedAtLevelTwenty(string language, string none)
    {
        var before = UiText.Language;
        using var folder = new ArcanaDraftTests.TempFolder();
        try
        {
            UiText.Language = language;
            var draft = new ArcanaDraft();
            await using var page = new PresetPage(folder);
            draft.FollowCharacter(page.Exploration.ViewedId, 1, "Cleric");
            await Plan(draft, 2);
            Assert.True(draft.AddPreset("Support"));
            // Passive skills and lower targets are not listed.
            var build = new SkillBuild(new() { [Skill] = new(Target: 20), [17060000] = new(Target: 21), [17150000] = new(Target: 20),
                [17120000] = new(Target: 20), [17040000] = new(Target: 16), [17800000] = new(Target: 26) }, []);
            var preset = draft.Presets[0] with { Build = build };
            Assert.Equal([(Skill, 20), (17060000, 21), (17120000, 20), (17150000, 20)],
                ArcanaDraft.PlannedMaximumSkills(preset).OrderBy(row => row.Id));
            Assert.Equal(20, Assert.Single(ArcanaDraft.PlannedMaximumSkills(preset with
                { Build = new(new() { [Skill] = new(Ranks: 9, Board: 4, Arcana: 6) }, []) })).Level);

            await Plan(draft, 4);
            Assert.True(draft.AddPreset("Boss"));
            foreach (var (id, plan) in build.Skills) draft.ActivePreset!.Build.Skills[id] = plan;
            var view = await page.Show(draft);
            var html = await view.OpenList("[data-preset-select]");
            if (Environment.GetEnvironmentVariable("SOULCREST_PRESET_HTML") is { Length: > 0 } path && language == "en") File.WriteAllText(path, html);
            Assert.Contains("data-preset-skills=\"0\"", html); Assert.Contains(none, html);
            Assert.Contains("data-preset-skills=\"4\"", html);
            Assert.Equal(4, System.Text.RegularExpressions.Regex.Count(html, "data-preset-skill=\"\\d+\"><img src=\"[^\"]+\""));
            Assert.Contains(Soulcrest.App.Combat.CombatScoreCalculatorPresentation.SkillName(Skill), html);
            Assert.Contains("<b>21</b>", html);

            // Live Gear offers nothing that saves, loads or deletes the target plan.
            html = await view.Set(("Draft", draft), ("LiveGear", true));
            Assert.Contains("data-preset-target-only", html);
            foreach (var control in new[] { "select", "new", "update", "revert", "rename", "delete" })
                Assert.DoesNotContain("data-preset-" + control, html);
        }
        finally { UiText.Language = before; }
    }

    private sealed class QuietSource : Soulcrest.App.Network.INetworkCharacterCombatSource, Soulcrest.App.Network.INetworkSkillSource
    {
        public bool Running => false;
        public Soulcrest.App.Network.NetworkCharacterCombatSnapshot CombatSnapshot => Soulcrest.App.Network.NetworkCharacterCombatSnapshot.Empty;
        public Soulcrest.App.Network.NetworkSkillSnapshot SkillSnapshot => Soulcrest.App.Network.NetworkSkillSnapshot.Empty;
        public event Action? Changed { add { } remove { } }
        public event Action? OwnCharacterChanged { add { } remove { } }
    }

    /// <summary>The bar with the presets as the planner page shows it.</summary>
    private sealed class PresetPage : IAsyncDisposable
    {
        private readonly OwnSkillStateService _skills;
        private readonly CharacterCombatStateService _character;
        private readonly ServiceProvider _services;
        private readonly ViewRenderer _renderer;
        internal ExplorationService Exploration { get; }

        internal PresetPage(ArcanaDraftTests.TempFolder folder)
        {
            Exploration = new(Path.Combine(folder.FullName, "exploration.json"), []);
            var network = new QuietSource();
            _skills = new(network, Exploration);
            _character = new(network, _skills, static _ => null, exploration: Exploration);
            _services = new ServiceCollection().AddLogging().AddSingleton(_character).AddSingleton(Exploration).BuildServiceProvider();
            _renderer = new(_services, _services.GetRequiredService<ILoggerFactory>());
        }
        internal Task<RenderedView> Show(ArcanaDraft draft) => _renderer.RenderAsync<Soulcrest.App.Components.CharacterProfileBar>(("Draft", draft));
        public async ValueTask DisposeAsync()
        {
            await _renderer.CloseAsync(); await _services.DisposeAsync();
            _character.Dispose(); _skills.Dispose();
        }
    }

    [Fact]
    public async Task KeptSoulbindsCountAsAChangeOfThePreset()
    {
        var piece = SkillGear.Active.First();
        var draft = new ArcanaDraft();
        draft.FollowCharacter("profile-a", 1, "Cleric");
        await Plan(draft, 4);
        Assert.True(draft.AddPreset("A"));
        await draft.Submit(draft.Build with { Held = new() { [piece] = [0, 0] } });
        Assert.False(draft.PresetChanged); // Nothing is kept.
        await draft.Submit(draft.Build with { Held = new() { [piece] = [Skill, 0] } });
        Assert.True(draft.PresetChanged); Assert.True(draft.PlanUnsaved);
        Assert.True(draft.UpdatePreset());
        Assert.False(draft.PresetChanged); Assert.False(draft.PlanUnsaved);
        Assert.Equal(Skill, draft.ActivePreset!.Build.Held![piece][0]);
    }

    [Fact]
    public async Task AFileWithManyPresetsStaysReadable()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        var draft = new ArcanaDraft(path);
        draft.FollowCharacter("profile-a", 1, "Cleric");
        await Plan(draft, 4);
        Assert.True(draft.AddPreset("A"));
        File.AppendAllText(path, new string(' ', 3 << 20));
        var restored = new ArcanaDraft(path);
        Assert.False(restored.StorageError);
        restored.FollowCharacter("profile-a", 1, "Cleric");
        Assert.Equal("A", Assert.Single(restored.Presets).Name);
    }

    [Fact]
    public async Task ARejectedOwnPlanIsNotReplacedByTheSharedClassPlan()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        File.WriteAllText(path, """
            {"Selection":"","Drafts":{},"Builds":{
              "Cleric":{"Skills":{"17010000":{"Arcana":2}},"Gear":{}},
              "profile-a/Cleric":{"Skills":{"1":{"Arcana":2}},"Gear":{}}}}
            """);
        var draft = new ArcanaDraft(path);
        draft.FollowCharacter("profile-a", 1, "Cleric");
        for (var i = 0; i < 200 && draft.Checking; i++) await Task.Delay(25);
        Assert.NotNull(draft.Problem);
        Assert.Empty(draft.Build.Skills);
        draft.FollowCharacter("profile-b", 2, "Cleric");
        Assert.Equal(2, draft.Build.For(Skill).Arcana);
    }

    [Fact]
    public async Task OnlyAPlanWithoutAnyPresetCopyNeedsAConfirmation()
    {
        var draft = new ArcanaDraft();
        draft.FollowCharacter("profile-a", 1, "Cleric");
        Assert.False(draft.PlanUnsaved);
        await Plan(draft, 4);
        Assert.True(draft.PlanUnsaved);
        Assert.True(draft.AddPreset("A"));
        Assert.True(draft.AddPreset("B"));
        Assert.False(draft.PlanUnsaved);
        Assert.True(draft.DeletePreset());
        Assert.False(draft.PlanUnsaved); // Preset A still holds the same plan.
        await Plan(draft, 2);
        Assert.True(draft.PlanUnsaved);
    }

    [Fact]
    public async Task AnUnreadablePresetKeepsTheWholeFile()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        var draft = new ArcanaDraft(path);
        draft.FollowCharacter("profile-a", 1, "Cleric");
        await Plan(draft, 4);
        Assert.True(draft.AddPreset("A"));
        var broken = File.ReadAllText(path).Replace("\"ClassId\"", "\"Unknown\"");
        File.WriteAllText(path, broken);
        var restored = new ArcanaDraft(path);
        restored.FollowCharacter("profile-a", 1, "Cleric");
        await Plan(restored, 1);
        Assert.True(restored.StorageError);
        Assert.Equal(broken, File.ReadAllText(path));
    }
}
