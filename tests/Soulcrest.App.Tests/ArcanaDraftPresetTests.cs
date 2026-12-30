using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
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
    public async Task PresetsRestoreTheCompletePlanAndBelongToOneCharacter()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        var draft = new ArcanaDraft(path);
        draft.FollowCharacter("profile-a", 1, "Cleric");
        await Plan(draft, 4);
        draft.SelectSet(ArcanaCard.Bell, "punishment");
        draft.SetAccessoryTargets("profile-a/9/1", ["Might"]);
        Assert.True(draft.AddPreset(" PvE "));
        Assert.False(draft.PresetChanged);
        await Plan(draft, 1);
        draft.SelectSet(ArcanaCard.Bell, "magic");
        draft.SetAccessoryTargets("profile-a/9/1", ["Precision"]);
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
        Assert.False(restored.PresetChanged);

        restored.FollowCharacter("profile-b", 2, "Cleric");
        Assert.Empty(restored.Presets);
        Assert.Null(restored.ActivePreset);
    }

    [Fact]
    public async Task AnEnteredCooldownIsSavedInTheSelectedPresetAtOnceWithoutItsOtherChanges()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "planner.json");
        var draft = new ArcanaDraft(path);
        draft.FollowCharacter("profile-a", 1, "Cleric");
        await Plan(draft, 4);
        Assert.True(draft.SetCooldown(Skill, 30));
        Assert.True(draft.PlanUnsaved);
        Assert.True(draft.AddPreset("PvE"));
        Assert.True(draft.AddPreset("PvP"));
        Assert.True(draft.SetCooldown(Skill, 12.345m));
        Assert.False(draft.PresetChanged);
        // Other unsaved changes stay unsaved.
        await Plan(draft, 1);
        Assert.True(draft.SetCooldown(Skill, 11.5m));
        Assert.True(draft.PresetChanged);
        Assert.Equal(4, draft.ActivePreset!.Build.For(Skill).Arcana);
        foreach (var refused in new[] { -1m, ArcanaDraft.MaximumCooldown + 1 }) Assert.False(draft.SetCooldown(Skill, refused));
        Assert.False(draft.SetCooldown(1, 5));

        var restored = new ArcanaDraft(path);
        restored.FollowCharacter("profile-a", 1, "Cleric");
        Assert.Equal(11.5m, restored.Cooldowns[Skill]);
        Assert.Equal([30m, 11.5m], restored.Presets.Select(p => p.Cooldowns![Skill]));
        await restored.LoadPreset(restored.Presets[0].Id);
        Assert.Equal(30, restored.Cooldowns[Skill]);
        Assert.False(restored.PresetChanged);
        Assert.True(restored.SetCooldown(Skill, null));
        Assert.Empty(restored.Cooldowns); Assert.Empty(restored.ActivePreset!.Cooldowns!);
        Assert.Equal(11.5m, restored.Presets[1].Cooldowns![Skill]);
        // Another character has its own cooldowns.
        restored.FollowCharacter("profile-b", 2, "Cleric");
        Assert.Empty(restored.Cooldowns);
    }

    [Fact]
    public async Task OldCooldownsWithoutAFieldNeverCountAsUnsavedInputs()
    {
        var draft = new ArcanaDraft();
        draft.FollowCharacter("profile-a", 1, "Cleric");
        // The own reduction still has a field and counts.
        Assert.True(draft.SetCooldownReduction(5)); Assert.True(draft.PlanUnsaved);
        Assert.True(draft.SetCooldownReduction(null)); Assert.False(draft.PlanUnsaved);
        Assert.True(draft.SetCooldown(Skill, 30));
        Assert.False(draft.PlanUnsaved);
        Assert.True(draft.AddPreset("A"));
        Assert.True(draft.AddPreset("B"));
        Assert.True(draft.SetCooldown(Skill, 20));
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

#pragma warning disable BL0005 // Only the load action is exercised, without a renderer.
        var bar = new Soulcrest.App.Components.CharacterProfileBar { Draft = draft };
#pragma warning restore BL0005
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Static;
        object? Call(string name, params object?[] values) => bar.GetType().GetMethod(name, hidden)!.Invoke(bar, values);
        await (Task)Call("Load", broken)!;
        Assert.Equal(active, draft.ActivePreset!.Id);
        // The list takes its selection from the active preset, never from the click.
        Assert.Equal(1, Call("Index", draft.Presets, draft.ActivePreset));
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
            var exploration = new ExplorationService(Path.Combine(folder.FullName, "exploration.json"), []);
            draft.FollowCharacter(exploration.ViewedId, 1, "Cleric");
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

            var presets = (Dictionary<string, List<PlannerPreset>>)typeof(ArcanaDraft).GetField("_presets",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(draft)!;
            presets[draft.PresetProfile!].Add(preset with { Id = "boss", Name = "Boss" });
            var network = new QuietSource();
            using var skills = new OwnSkillStateService(network, exploration);
            using var character = new CharacterCombatStateService(network, skills, static _ => null, exploration: exploration);
            using var services = new ServiceCollection().AddLogging().AddSingleton(character).AddSingleton(exploration).BuildServiceProvider();
            await using var renderer = new OpenRenderer(services, services.GetRequiredService<ILoggerFactory>());
            var html = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var root = renderer.BeginRenderingComponent(typeof(Soulcrest.App.Components.CharacterProfileBar),
                    ParameterView.FromDictionary(new Dictionary<string, object?> { ["Draft"] = draft }));
                await root.QuiescenceTask;
                await renderer.Click("item-select-trigger");
                return System.Net.WebUtility.HtmlDecode(root.ToHtmlString());
            });
            if (Environment.GetEnvironmentVariable("SOULCREST_PRESET_HTML") is { Length: > 0 } path && language == "en") File.WriteAllText(path, html);
            Assert.Contains("data-preset-skills=\"0\"", html); Assert.Contains(none, html);
            Assert.Contains("data-preset-skills=\"4\"", html);
            Assert.Equal(4, System.Text.RegularExpressions.Regex.Count(html, "data-preset-skill=\"\\d+\"><img src=\"[^\"]+\""));
            Assert.Contains(Soulcrest.App.Components.CombatScoreCalculatorPresentation.SkillName(Skill), html);
            Assert.Contains("<b>21</b>", html);

            // Live Gear offers nothing that saves, loads or deletes the target plan.
            html = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var root = renderer.BeginRenderingComponent(typeof(Soulcrest.App.Components.CharacterProfileBar),
                    ParameterView.FromDictionary(new Dictionary<string, object?> { ["Draft"] = draft, ["LiveGear"] = true }));
                await root.QuiescenceTask;
                return System.Net.WebUtility.HtmlDecode(root.ToHtmlString());
            });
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

#pragma warning disable BL0006 // The open list is the production markup after a real click.
    private sealed class OpenRenderer(IServiceProvider services, ILoggerFactory logs)
        : Microsoft.AspNetCore.Components.HtmlRendering.Infrastructure.StaticHtmlRenderer(services, logs)
    {
        internal Task Click(string cssClass)
        {
            for (var component = 0; component < 20; component++)
            {
                var frames = GetCurrentRenderTreeFrames(component);
                for (var i = 0; i < frames.Count; i++)
                {
                    if (frames.Array[i] is not { FrameType: RenderTreeFrameType.Element } element) continue;
                    var attributes = frames.Array.Skip(i + 1).TakeWhile(frame => frame.FrameType == RenderTreeFrameType.Attribute).ToArray();
                    if (!attributes.Any(frame => frame.AttributeName == "class" && Equals(frame.AttributeValue, cssClass))) continue;
                    return DispatchEventAsync(attributes.Single(frame => frame.AttributeName == "onclick").AttributeEventHandlerId,
                        null, new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
                }
            }
            throw new InvalidOperationException("Button not found.");
        }
    }
#pragma warning restore BL0006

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
