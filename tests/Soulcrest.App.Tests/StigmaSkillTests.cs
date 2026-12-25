using System.Collections.Immutable;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class StigmaSkillTests
{
    private const string Job = "Cleric", Profile = "profile-a";
    private const int Earth = 17400000, Mark = 17700000, Root = 17190000;
    private static StigmaCatalog Catalog => StigmaCatalog.Default;

    private static ImmutableDictionary<int, OwnSkillLevel> Skills(params (int Id, int Total, int Original)[] rows) =>
        rows.ToImmutableDictionary(r => r.Id, r => new OwnSkillLevel(r.Id, r.Total, r.Original, null));

    private static ArcanaDraft Draft(string? path = null)
    {
        var draft = new ArcanaDraft(path);
        draft.FollowCharacter(Profile, 1, Job);
        return draft;
    }

    [Fact]
    public void TheCatalogueCoversEveryClassWithTextsPicturesAndTheConfirmedCosts()
    {
        Assert.Equal(DaevanionCatalog.Default.Classes.Select(c => c.Id).Order(), Catalog.Skills.Select(s => s.ClassId).Distinct().Order());
        Assert.All(DaevanionCatalog.Default.Classes, c => Assert.Equal(13, Catalog.ForClass(c.Id).Count()));
        Assert.Empty(Catalog.Skills.Select(s => s.Id).Intersect(DaevanionCatalog.Default.Skills.Select(s => s.Id)));
        // The cost doubles every five levels.
        Assert.Equal([0, 1, 5, 7, 15, 19, 35, 43, 75], new[] { 0, 1, 5, 6, 10, 11, 15, 16, 20 }.Select(Catalog.Shards));
        Assert.Equal(20, Catalog.MaximumLevel);
        Assert.Equal([0, 0, 5, 19, 20, 20], new[] { -4, 0, 6, 74, 75, 390 }.Select(Catalog.Affordable));
        foreach (var skill in Catalog.Skills)
        {
            Assert.True(File.Exists(Path.Combine(TestPrerequisites.RepositoryRoot, "src", "Soulcrest.App", "wwwroot", skill.Icon)), skill.Icon);
            Assert.False(string.IsNullOrWhiteSpace(skill.Name.De)); Assert.False(string.IsNullOrWhiteSpace(skill.Name.En));
            Assert.Equal([5, 10, 15, 20], skill.Info.Specialties.Select(s => s.Level));
            foreach (var text in skill.Info.Specialties.Select(s => s.Text).Append(skill.Info.Text!).SelectMany(t => new[] { t.De, t.En }))
            {
                Assert.False(string.IsNullOrWhiteSpace(text));
                Assert.All(Regex.Matches(text, @"\{(\d+)\}"), m => Assert.InRange(int.Parse(m.Groups[1].Value), 0, skill.Info.Values.Count - 1));
            }
            Assert.All(skill.Info.Values, levels => Assert.True(levels.Count is 1 or 20));
            Assert.All(skill.Info.Values.SelectMany(v => v), v => Assert.Matches(SkillInfoDialog.ValueForm, v));
            Assert.All(skill.Info.Cooldowns, seconds => Assert.InRange(seconds, 0, 900));
        }
    }

    // The Cleric pictures come from screenshots of the skill window; the number of a picture does not follow the skill.
    [Theory]
    [InlineData(17280000, "Power Burst", "cl_skill_027")]
    [InlineData(17290000, "Absolution", "cl_skill_028")]
    [InlineData(17160000, "Benevolence", "cl_skill_047")]
    [InlineData(17430000, "Prayer of Amplification", "cl_skill_044")]
    [InlineData(17390000, "Summon Resurrection", "cl_skill_039")]
    [InlineData(17400000, "Earth Punishment", "cl_skill_040")]
    [InlineData(17270000, "Salvation", "cl_skill_026")]
    [InlineData(17190000, "Root", "cl_skill_019")]
    [InlineData(17410000, "Light of Protection", "cl_skill_041")]
    [InlineData(17420000, "Yustiel's Power", "cl_skill_042")]
    [InlineData(17300000, "Voice of Doom", "cl_skill_029")]
    [InlineData(17700000, "Assault Mark", "co_skill_003")]
    [InlineData(17440000, "Noble Aura", "cl_skill_046")]
    [InlineData(11400000, "Lunge Stance", "gl_skill_024")]
    [InlineData(11250000, "Zikel's Blessing", "gl_skill_040")]
    public void ThePictureIsTheOneTheGameShows(int id, string name, string picture)
    {
        var skill = Catalog.Skills.Single(skill => skill.Id == id);
        Assert.Equal((name, $"stigma/icon_{picture}.png"), (skill.Name.En, skill.Icon));
    }

    [Fact]
    public void TheCombatScoreFollowsTheMeasuredLadder()
    {
        // Own ladder of Earth Punishment, step by step from level 0.
        int[] steps = [100, 100, 100, 100, 600, 200, 200, 200, 200, 1200, 400, 400, 400, 400, 1900, 800, 800, 800, 800, 2800];
        Assert.Equal(steps, Enumerable.Range(1, 20).Select(level => Catalog.Score(level) - Catalog.Score(level - 1)));
        Assert.Equal([0, 0, 12500, 12500], new[] { -1, 0, 20, 21 }.Select(Catalog.Score));
    }

    [Fact]
    public void ThePlanFollowsTheOwnLevelsAndNeverRaisesAboveTheShards()
    {
        var draft = Draft();
        Assert.Null(draft.OwnStigma); Assert.Null(draft.OwnStigmaShards); Assert.Equal(0, draft.StigmaShards);
        // A temporary bonus costs nothing; skills of other kinds and classes stay out.
        draft.ObserveStigma(Profile, Job, Skills((Earth, 20, 20), (Mark, 24, 15), (17010000, 12, 9), (11400000, 5, 5)));
        Assert.Equal([Mark, Earth], draft.OwnStigma!.Keys.OrderDescending());
        Assert.Equal(75 + 35, draft.OwnStigmaShards); Assert.Equal(110, draft.StigmaShards); Assert.Equal(15, draft.StigmaLevel(Mark));

        var others = Catalog.ForClass(Job).Select(s => s.Id).Except([Earth, Mark, Root]).ToArray();
        foreach (var id in others[..3]) Assert.True(draft.SetStigma(id, 20));
        Assert.Equal(335, draft.StigmaShards);
        // 55 shards are left: level 17 costs 51, level 18 costs 59.
        Assert.Equal(17, draft.StigmaMaximum(Root)); Assert.Equal(20, draft.StigmaMaximum(Mark));
        Assert.False(draft.SetStigma(Root, 18)); Assert.True(draft.SetStigma(Root, 17));
        Assert.Equal(386, draft.StigmaShards); Assert.Equal(15, draft.StigmaMaximum(Mark));
        foreach (var refused in new[] { -1, 21 }) Assert.False(draft.SetStigma(Earth, refused));
        Assert.False(draft.SetStigma(11400000, 1)); Assert.False(draft.SetStigma(17010000, 1));

        // A target of zero is an own choice, removing it returns to the character.
        Assert.True(draft.SetStigma(Earth, 0)); Assert.Equal(0, draft.StigmaLevel(Earth));
        Assert.True(draft.SetStigma(Earth, null)); Assert.Equal(20, draft.StigmaLevel(Earth));
        // The character may learn more than the plan leaves free; the plan then only goes down.
        draft.ObserveStigma(Profile, Job, Skills((Earth, 20, 20), (Mark, 16, 16)));
        Assert.Equal(394, draft.StigmaShards);
        Assert.False(draft.SetStigma(Mark, 17)); Assert.True(draft.SetStigma(Mark, 10));
        Assert.True(draft.ClearStigma()); Assert.Equal(118, draft.StigmaShards);
    }

    [Fact]
    public async Task LevelsAndTargetsAreSavedPerCharacterAndInThePreset()
    {
        var folder = Directory.CreateTempSubdirectory("soulcrest-stigma-");
        try
        {
            var path = Path.Combine(folder.FullName, "arcana.json");
            var draft = Draft(path);
            draft.ObserveStigma(Profile, Job, Skills((Earth, 20, 20)));
            Assert.True(draft.AddPreset("A"));
            Assert.True(draft.SetStigma(Mark, 10));
            Assert.Equal(10, draft.ActivePreset!.Stigma![Mark]); Assert.False(draft.PresetChanged);
            Assert.True(draft.AddPreset("B")); Assert.True(draft.SetStigma(Mark, 5));
            // An empty list of another character is known and different from no list at all.
            draft.ObserveStigma("profile-b", Job, Skills());

            var restored = Draft(path);
            Assert.False(restored.StorageError);
            Assert.Equal(20, restored.OwnStigma![Earth]); Assert.Equal(5, restored.StigmaTargets[Mark]);
            await restored.LoadPreset(restored.Presets.Single(p => p.Name == "A").Id);
            Assert.Equal(10, restored.StigmaTargets[Mark]);
            restored.FollowCharacter("profile-b", 2, Job);
            Assert.Empty(restored.OwnStigma!); Assert.Empty(restored.StigmaTargets); Assert.Equal(0, restored.StigmaShards);
            restored.FollowCharacter("profile-c", 3, Job);
            Assert.Null(restored.OwnStigma);

            // Unknown skills and impossible levels of a changed file do not reach the page.
            File.WriteAllText(path, Regex.Replace(File.ReadAllText(path), "\"" + Mark + "\":\\s*\\d+", "\"" + Mark + "\":99,\"5\":3"));
            restored = Draft(path);
            Assert.Empty(restored.StigmaTargets); Assert.Equal(20, restored.OwnStigma![Earth]);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task TheSolverIgnoresStigma()
    {
        var draft = Draft();
        await draft.Submit(SkillBuild.Empty);
        var solution = draft.Solution;
        draft.ObserveStigma(Profile, Job, Skills((Earth, 20, 20)));
        Assert.True(draft.SetStigma(Mark, 20));
        Assert.Same(solution, draft.Solution); Assert.False(draft.Checking);
        Assert.DoesNotContain(Mark, draft.Solution!.Levels.Keys); Assert.DoesNotContain(Mark, draft.Build.Skills.Keys);
    }

    [Theory]
    [InlineData("de", "Strafe der Erde", "Stigmasplitter", "Stand deines Charakters", "Jede wird mit ihrem Level automatisch aktiv.", "≈ 26,25 s")]
    [InlineData("en", "Earth Punishment", "Stigma Shards", "Your character's levels", "Each one becomes active automatically at its level.", "≈ 26.25s")]
    public async Task ThePageShowsLevelsShardsAndTheDescription(string language, string name, string shards, string live, string hint, string cooldown)
    {
        var before = UiText.Language;
        UiText.Language = language;
        try
        {
            await using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime, NoJs>().BuildServiceProvider();
            await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
            var draft = Draft();
            draft.ObserveStigma(Profile, Job, Skills((Earth, 15, 15), (Mark, 10, 10)));
            Assert.True(draft.SetStigma(Root, 12));
            var (page, html) = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                Page? page = null;
                var root = await renderer.RenderComponentAsync<Page>(ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(StigmaSkillsView.Draft)] = draft, [nameof(StigmaSkillsView.CooldownPercent)] = -12.5m, [nameof(StigmaSkillsView.Live)] = true,
                    [nameof(Page.Captured)] = (Action<Page>)(p => page = p)
                }));
                var closed = WebUtility.HtmlDecode(root.ToHtmlString());
                await page!.Open(Earth);
                return (closed, WebUtility.HtmlDecode(root.ToHtmlString()));
            });
            Assert.Equal(13, Regex.Matches(page, "data-stigma-skill=").Count);
            Assert.Contains(name, page); Assert.Contains(shards, page); Assert.Contains(live, page); Assert.Contains("data-stigma-shards=\"73\"", page);
            Assert.Contains($"data-stigma-own=\"15\"", page); Assert.Contains("data-stigma-score=\"6500\"", page); Assert.Contains(language == "de" ? "+6.500" : "+6,500", page); Assert.DoesNotContain("<dialog", page);

            var dialog = html[html.IndexOf("<dialog", StringComparison.Ordinal)..];
            Assert.Contains($"data-skill-info=\"{Earth}\"", dialog); Assert.Contains("(+15)", dialog); Assert.Contains("stigma/icon_cl_skill_040.png", dialog);
            Assert.Contains(hint, dialog); Assert.Contains(cooldown, dialog);
            Assert.Equal(4, Regex.Matches(dialog, "<li class=").Count); Assert.Equal(3, Regex.Matches(dialog, "<li class=\"open\"").Count);
            Assert.DoesNotContain("?</b>", dialog);
            WritePreview(page, "stigma-" + language); WritePreview(html, "stigma-dialog-" + language);
        }
        finally { UiText.Language = before; }
    }

    [Fact]
    public void TheDebugBlockShowsOnlyACompleteOwnListWithoutIdentity()
    {
        var snapshot = new CharacterCombatSnapshot
        {
            ProfileId = "PRIVATE_PROFILE", ClassId = "PRIVATE_CLASS", IsFresh = true, Generation = 3, Sequence = 8, SkillsObservedAt = DateTimeOffset.UnixEpoch,
            SkillStatus = NetworkCombatSourceStatus.Complete, Skills = Skills((Earth, 24, 20), (17010000, 12, 9))
        };
        var json = CombatSkillObservationPresentation.Serialize(CombatSkillObservationPresentation.Create(snapshot)!);
        Assert.DoesNotContain("PRIVATE_", json);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(new[] { "generation", "isFresh", "observedAt", "schema", "sequence", "skills", "status" }, document.RootElement.EnumerateObject().Select(p => p.Name).Order());
        var row = document.RootElement.GetProperty("skills").EnumerateArray().Single(s => s.GetProperty("stigma").GetBoolean());
        Assert.Equal((Earth, 24, 20), (row.GetProperty("id").GetInt32(), row.GetProperty("total").GetInt32(), row.GetProperty("original").GetInt32()));

        var stale = CombatSkillObservationPresentation.Create(snapshot with { SkillStatus = NetworkCombatSourceStatus.Stale })!;
        Assert.False(stale.IsFresh); Assert.Null(stale.Skills);
        Assert.Null(CombatSkillObservationPresentation.Create(snapshot with { IsFresh = false }));
        Assert.Null(CombatSkillObservationPresentation.Create(snapshot with { ProfileId = null }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheDebugBlockNeedsThePort(bool enabled)
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<CombatSkillObservationData>(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(CombatSkillObservationData.Snapshot)] = new CharacterCombatSnapshot { ProfileId = Profile, IsFresh = true, Generation = 1 },
            [nameof(CombatSkillObservationData.Enabled)] = enabled
        }))).ToHtmlString());
        Assert.Equal(enabled, html.Contains("data-skill-observation"));
    }

    [Fact]
    public async Task EnteringALevelReplacesOnlyTheFieldOfThatSkill()
    {
        await using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime, NoJs>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var draft = Draft();
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            Page? page = null;
            await renderer.RenderComponentAsync<Page>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(Page.Draft)] = draft, [nameof(Page.Captured)] = (Action<Page>)(value => page = value)
            }));
            // Also a refused text and the same level again need a new field; the others keep focus and typed text.
            foreach (var (text, level) in new[] { ("10", 10), ("10", 10), ("x", 10), ("", 0) })
            {
                var before = page!.FieldKeys();
                await page.Type(Earth, text);
                var after = page.FieldKeys();
                Assert.Equal(level, draft.StigmaLevel(Earth));
                Assert.Equal(13, after.Count);
                Assert.Equal(["stigma-" + Earth], after.Where(field => !Equals(field.Value, before[field.Key])).Select(field => field.Key));
            }
        });
    }

    /// <summary>The production markup for looking at it in a browser.</summary>
    private static void WritePreview(string html, string name)
    {
        if (Environment.GetEnvironmentVariable("SOULCREST_SKILL_INFO_PREVIEW") is not { Length: > 0 } folder) return;
        var wwwroot = Path.Combine(TestPrerequisites.RepositoryRoot, "src", "Soulcrest.App", "wwwroot");
        var css = string.Join("\n", new[] { "css/app.css", "css/arcana.css", "css/skill-planner.css" }.Select(file => File.ReadAllText(Path.Combine(wwwroot, file))));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name + ".html"), "<!doctype html><html><head><meta charset=\"utf-8\"><base href=\"" + new Uri(wwwroot + Path.DirectorySeparatorChar).AbsoluteUri
            + "\"><style>" + css + "\nhtml,body{height:auto;overflow:visible}body{padding:20px}</style></head><body><section class=\"arc sp\">" + html
            + "</section><script>document.querySelector('dialog')?.showModal()</script></body></html>");
    }

    public sealed class Page : StigmaSkillsView
    {
        [Parameter] public Action<Page>? Captured { get; set; }
        protected override void OnInitialized() { base.OnInitialized(); Captured?.Invoke(this); }
#pragma warning disable BL0006 // Exercise the production button callback.
        public async Task Open(int skill)
        {
            using var tree = new Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder();
            BuildRenderTree(tree);
            var frames = tree.GetFrames();
            var index = Enumerable.Range(0, frames.Count).Single(i => frames.Array[i].FrameType == Microsoft.AspNetCore.Components.RenderTree.RenderTreeFrameType.Attribute
                && frames.Array[i].AttributeName == "data-stigma-info-open" && frames.Array[i].AttributeValue.ToString() == skill.ToString(System.Globalization.CultureInfo.InvariantCulture));
            while (frames.Array[index].FrameType != Microsoft.AspNetCore.Components.RenderTree.RenderTreeFrameType.Element) index--;
            var callback = Enumerable.Range(index + 1, frames.Array[index].ElementSubtreeLength - 1).Select(i => frames.Array[i])
                .Single(frame => frame.FrameType == Microsoft.AspNetCore.Components.RenderTree.RenderTreeFrameType.Attribute && frame.AttributeName == "onclick").AttributeValue;
            await Assert.IsType<EventCallback>(callback).InvokeAsync();
        }

        private List<(string Id, object Key, object Change)> Fields()
        {
            using var tree = new Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder();
            BuildRenderTree(tree);
            var frames = tree.GetFrames();
            var fields = new List<(string, object, object)>();
            for (var i = 0; i < frames.Count; i++)
            {
                var element = frames.Array[i];
                if (element.FrameType != Microsoft.AspNetCore.Components.RenderTree.RenderTreeFrameType.Element || element.ElementName != "input") continue;
                var attributes = frames.Array.Skip(i + 1).Take(element.ElementSubtreeLength - 1).ToDictionary(frame => frame.AttributeName, frame => frame.AttributeValue);
                fields.Add(((string)attributes["id"], element.ElementKey, attributes["onchange"]));
            }
            return fields;
        }
        public Dictionary<string, object> FieldKeys() => Fields().ToDictionary(field => field.Id, field => field.Key);
        public Task Type(int skill, string text) =>
            Assert.IsType<EventCallback>(Fields().Single(field => field.Id == "stigma-" + skill).Change).InvokeAsync(new ChangeEventArgs { Value = text });
#pragma warning restore BL0006
    }

    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => ValueTask.FromResult(default(TValue)!);
    }
}
