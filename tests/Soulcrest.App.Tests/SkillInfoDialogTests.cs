using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class SkillInfoDialogTests
{
    private const int Active = 17150000, WithoutText = 17060000;
    private static readonly int Passive = DaevanionCatalog.Default.Skills.First(s => s.ClassId == "Cleric" && s.Kind == DaevanionSkillKind.Passive).Id;

    // Invented texts and numbers in the format of web/skill-planner/data/skill-info.json.
    private static readonly SkillInfoCatalog Sample = SkillInfoCatalog.Read(new MemoryStream(Encoding.UTF8.GetBytes($$"""
        {
          "{{Active}}": {
            "text": ["Beispiel: {0} Schaden, {1} für {2}.\nZweite Zeile mit {3} und {4}, {5}.", "Example: {0} damage, {1} for {2}.\nSecond line with {3} and {4}, {5}."],
            "values": [null, "1234.5", "7.5s", "1min", "-3", ["85~102", "828.5+131.67%", "1356~1569+135~405%"]], "note": ["Beispielhinweis", "Example note"], "tags": [["Beispielart", "Example kind"]],
            "specialties": [[1, "Erste", "First"], [2, "Zweite mit {5}", "Second with {5}"], [3, "Dritte für ?", "Third for ?"], [12, "Vierte", "Fourth"], [16, "Fünfte", "Fifth"]],
            "chain": [["Folge", "Next", null]], "cooldown": 28.5, "cooldowns": [28.5, 27.5, 26.5], "mp": 1100, "self": false, "range": 7.5, "weapon": ["Streitkolben", "Mace"]
          },
          "{{Passive}}": { "text": ["Nur {0} %", "Only {0}%"], "values": ["7"], "tags": [], "chain": [], "cooldown": 0, "mp": 0, "self": true, "range": null, "weapon": ["Streitkolben", "Mace"] },
          "{{WithoutText}}": { "tags": [["Beispielart", "Example kind"]], "chain": [], "cooldown": 120, "mp": 0, "self": false, "range": 20, "weapon": ["Streitkolben", "Mace"] }
        }
        """)));

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task NumbersFollowTheLanguageAndUnknownOnesStayVisible(string language)
    {
        await using var view = new View(language);
        bool german = language == "de";
        Assert.Equal(german ? ["?", "1.234,5", "7,5 s", "1 min", "-3", "85–102"] : ["?", "1,234.5", "7.5s", "1min", "-3", "85–102"], Values(1));
        Assert.Equal(german ? "828,5 (+131,67 % Angriff)" : "828.5 (+131.67% Attack)", Values(2)[^1]);
        // A level beyond the list keeps its last value.
        Assert.Equal(german ? "1.356–1.569 (+135–405 % Angriff)" : "1,356–1,569 (+135–405% Attack)", Values(50)[^1]);
        Assert.Equal(german ? "26,5 s" : "26.5s", SkillInfoDialog.Facts(Sample.Get(Active)!, 3)[0].Value);
        Assert.Equal(german ? ["28,5 s", "1.100", "7,5 m", "Streitkolben"] : ["28.5s", "1,100", "7.5m", "Mace"], Facts(Active));
        Assert.Equal(german ? ["Keine", "Wirker", "Streitkolben"] : ["None", "Caster", "Mace"], Facts(Passive));
        Assert.Equal(german ? ["2 min", "20 m", "Streitkolben"] : ["2min", "20m", "Mace"], Facts(WithoutText));
        Assert.True(Sample.Get(Active)!.HasUnknown(1)); Assert.False(Sample.Get(Passive)!.HasUnknown(1)); Assert.False(Sample.Get(WithoutText)!.HasUnknown(1));

        static string[] Facts(int skill) => SkillInfoDialog.Facts(Sample.Get(skill)!, 1).Select(f => f.Value).ToArray();
        static string[] Values(int level) => SkillInfoDialog.Parts(Sample.Get(Active)!, Sample.Get(Active)!.Text, level).Where(p => p.Value).Select(p => p.Text).ToArray();
    }

    [Theory]
    [InlineData("de", "Zweite Zeile mit", "ab Level 16")]
    [InlineData("en", "Second line with", "from level 16")]
    public async Task EverySkillOpensItsDescriptionWithThePlannedLevel(string language, string text, string locked)
    {
        await using var view = new View(language);
        await view.Draft.Submit(SkillBuild.Empty.Set(Active, new(Target: 2)));
        var html = await view.Html();
        Assert.Equal(DaevanionCatalog.Default.Skills.Count(s => s.ClassId == "Cleric"), Regex.Matches(html, "data-skill-info-open=").Count);
        Assert.DoesNotContain("<dialog", html);

        html = await view.Open(Active);
        Assert.Contains($"data-skill-info=\"{Active}\"", html);
        Assert.Contains(text, html); Assert.Contains("(+2)", html); Assert.Contains(locked, html); Assert.Contains("si-chain", html);
        // Texts of specializations have values too, at the planned level.
        Assert.Contains(language == "de" ? "Zweite mit <b>828,5 (+131,67 % Angriff)</b>" : "Second with <b>828.5 (+131.67% Attack)</b>", html);
        Assert.Contains(UiText.F("Zahlen gelten für Skill-Level {0}. Schaden: fester Wert plus Anteil deines Angriffs, ohne weitere Boni.", 2), html);
        Assert.Equal(5, Regex.Matches(html, "<li class=").Count);
        Assert.Equal(2, Regex.Matches(html, "<li class=\"open\"").Count);
        Assert.Contains(UiText.T("Mit „?“ markierte Werte sind noch nicht bekannt."), html);
        Assert.DoesNotContain("http", Dialog(html));

        html = await view.Open(Passive);
        Assert.Single(Regex.Matches(html, "<dialog"));
        Assert.Contains("<b>7</b>", html);
        Assert.DoesNotContain(UiText.T("Mit „?“ markierte Werte sind noch nicht bekannt."), html);

        html = await view.Open(WithoutText);
        Assert.Contains("data-skill-info-missing", html);
        Assert.DoesNotContain("si-text", html);
    }

    [Fact]
    public void TheShippedDescriptionsCoverEverySkillAndEveryPlaceholder()
    {
        var skills = SkillInfoCatalog.Default.All.ToDictionary();
        Assert.Equal(DaevanionCatalog.Default.Skills.Select(s => s.Id).Order(), skills.Keys.Order());
        Assert.Equal(skills.Count, SkillInfoCatalog.Default.Described);
        foreach (var info in skills.Values)
        {
            foreach (var text in info.Specialties.Select(s => s.Text).Append(info.Text).SelectMany(t => new[] { t?.De, t?.En }).OfType<string>())
            {
                Assert.False(string.IsNullOrWhiteSpace(text));
                Assert.All(Regex.Matches(text, @"\{(\d+)\}"), m => Assert.InRange(int.Parse(m.Groups[1].Value), 0, info.Values.Count - 1));
            }
            // Every value is known for each skill level and has a form the dialog can show; seconds, not milliseconds.
            Assert.All(info.Values, levels => Assert.True(levels.Count is 1 or 40));
            Assert.All(info.Values.SelectMany(v => v), v => Assert.Matches(SkillInfoDialog.ValueForm, v));
            Assert.All(info.Cooldowns, seconds => Assert.InRange(seconds, 0, 900));
            Assert.All(info.Chain, c => Assert.True(c.Icon is null || File.Exists(Path.Combine(TestPrerequisites.RepositoryRoot, "src", "Soulcrest.App", "wwwroot", c.Icon)), c.Icon));
        }
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task TheShippedTextAppearsInTheView(string language)
    {
        await using var view = new View(language) { Texts = SkillInfoCatalog.Default };
        await view.Draft.Submit(SkillBuild.Empty.Set(Active, new(Target: 12)));
        await view.Html();
        var html = await view.Open(Active);
        Assert.Contains(language == "de" ? "Beschwört eine Heilige Aura" : "Summons a Divine Aura", html);
        Assert.Equal(4, Regex.Matches(html, "<li class=\"open\"").Count);
        Assert.DoesNotContain("data-cooldown-estimate", html);
    }

    [Theory]
    [InlineData("de", "Mit deiner Abklingzeitreduktion (−12,5 %)", "≈ 26,25 s")]
    [InlineData("en", "With your cooldown reduction (−12.5%)", "≈ 26.25s")]
    public async Task TheCooldownOfTheCharacterIsAMarkedEstimateBesideTheBaseValue(string language, string label, string value)
    {
        await using var view = new View(language) { Texts = SkillInfoCatalog.Default, CooldownPercent = -12.5m };
        await view.Html();
        var html = await view.Open(Active);
        Assert.Contains($"<dt>{label}</dt><dd>{value}</dd>", html);
        Assert.Contains(language == "de" ? "<dd>30 s</dd>" : "<dd>30s</dd>", html);
        Assert.Contains("data-cooldown-estimate", html);
        view.WritePreview(html, language);

        // The game text excludes this skill, and passives only have internal cooldowns.
        Assert.DoesNotContain("≈", Dialog(await view.Open(17240000)));
        Assert.DoesNotContain("≈", Dialog(await view.Open(Passive)));
        Assert.Equal(DaevanionCatalog.Default.Classes.Count, SkillInfoCatalog.Default.All.Count(s => s.Value.FixedCooldown));
        foreach (var unknown in new decimal?[] { null, 0 }) Assert.Null(SkillInfoCatalog.Default.Get(Active)!.EstimatedCooldown(unknown, 1));
        Assert.Equal(0, SkillInfoCatalog.Default.Get(Active)!.EstimatedCooldown(-120, 1));
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task ActiveSkillCardsShowTheEnteredCooldownOrTheBaseValue(string language)
    {
        await using var view = new View(language) { Texts = SkillInfoCatalog.Default };
        var html = await view.Html();
        Assert.Equal(DaevanionCatalog.Default.Skills.Count(s => s.ClassId == "Cleric" && s.Kind == DaevanionSkillKind.Active), Regex.Matches(html, "data-cooldown=").Count);
        Assert.DoesNotContain("value=", Field(html)); Assert.Contains("placeholder=\"30\"", Field(html));
        Assert.True(view.Draft.SetCooldown(Active, 12.5m));
        Assert.Contains("value=\"12.5\"", Field(await view.Html()));

        static string Field(string html) => Regex.Match(html, "<input[^>]*data-cooldown=\"" + Active + "\"[^>]*>").Value;
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task CardsCalculateWithTheCharacterUntilThePlayerEntersAnOwnReduction(string language)
    {
        await using var view = new View(language) { Texts = SkillInfoCatalog.Default, CooldownPercent = -12.5m };
        var html = await view.Html();
        Assert.Contains("placeholder=\"≈26.25\"", Card(html, Active));
        Assert.Contains("placeholder=\"12.5\"", Reduction(html)); Assert.DoesNotContain(" value=", Reduction(html));
        Assert.Contains(language == "de" ? "Wert deines Charakters" : "Your character's value", html);
        // The game text excludes this skill from cooldown effects.
        Assert.DoesNotContain("≈", Card(html, 17240000));

        Assert.True(view.Draft.SetCooldownReduction(20));
        html = await view.Html();
        Assert.Contains("placeholder=\"≈24\"", Card(html, Active)); Assert.Contains("value=\"20\"", Reduction(html));
        Assert.Contains(language == "de" ? "Eigener Wert" : "Own value", html);
        html = await view.Open(Active);
        Assert.Contains(language == "de" ? "≈ 24 s" : "≈ 24s", html);
        Assert.Contains(language == "de" ? "deiner eingetragenen Abklingzeitreduktion" : "the cooldown reduction you entered", html);
        view.WritePreview(html, "reduction-" + language);
        // A cooldown entered for one skill stays above both.
        Assert.True(view.Draft.SetCooldown(Active, 9));
        Assert.Contains("value=\"9\"", Card(await view.Html(), Active));
        Assert.True(view.Draft.SetCooldown(Active, null));
        // Zero is an own value as well: no reduction.
        Assert.True(view.Draft.SetCooldownReduction(0));
        Assert.Contains("placeholder=\"30\"", Card(await view.Html(), Active));
        Assert.True(view.Draft.SetCooldownReduction(null));
        Assert.Contains("placeholder=\"≈26.25\"", Card(await view.Html(), Active));

        static string Card(string html, int skill) => Regex.Match(html, "<input[^>]*data-cooldown=\"" + skill + "\"[^>]*>").Value;
        static string Reduction(string html) => Regex.Match(html, "<input[^>]*data-cooldown-reduction[^>]*>").Value;
    }

    [Fact]
    public void TheCooldownStatComesFromTheOwnCharacterOfThePlannedClass()
    {
        static CharacterCombatSnapshot Snapshot(bool complete, params (ushort Id, int Value)[] stats) => new()
        {
            ClassId = "Cleric", DisplayStats = CharacterDisplayStatProjection.Evaluate(new()
            {
                ClientBuild = CharacterDisplayStatProjection.QualifiedClientBuild, ClassId = "Cleric", Generation = 1,
                NativeStats = new(stats.ToDictionary(s => s.Id, s => s.Value), CombatKnowledgeStatus.Complete, true, 1, DateTimeOffset.UnixEpoch, "own-full-stat-list") { OmitsZeroKeys = complete }
            })
        };
        var known = Snapshot(true, (215, 1250));
        Assert.Equal(-12.5m, CombatScoreWorkspaceView.CooldownPercent(known, "Cleric"));
        Assert.Null(CombatScoreWorkspaceView.CooldownPercent(known, "Templar"));
        Assert.Null(CombatScoreWorkspaceView.CooldownPercent(Snapshot(false, (215, 1250)), "Cleric"));
        Assert.Null(CombatScoreWorkspaceView.CooldownPercent(CharacterCombatSnapshot.Empty, "Cleric"));
    }

    private static string Dialog(string html) => html[html.IndexOf("<dialog", StringComparison.Ordinal)..];

    private sealed class View : IAsyncDisposable
    {
        private readonly string _language = UiText.Language;
        private readonly ServiceProvider _services;
        private readonly HtmlRenderer _renderer;
        private HtmlRootComponent _root;
        private Planner? _planner;
        public ArcanaDraft Draft { get; } = new();
        public SkillInfoCatalog Texts { get; init; } = Sample;
        public decimal? CooldownPercent { get; init; }

        public View(string language)
        {
            UiText.Language = language;
            _services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime, NoJs>().BuildServiceProvider();
            _renderer = new(_services, _services.GetRequiredService<ILoggerFactory>());
            Draft.Select("Cleric", null);
        }

        public Task<string> Html() => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            _root = await _renderer.RenderComponentAsync<Planner>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(SkillPlannerView.Draft)] = Draft, [nameof(SkillPlannerView.Texts)] = Texts, [nameof(SkillPlannerView.CooldownPercent)] = CooldownPercent,
                [nameof(Planner.Captured)] = (Action<Planner>)(planner => _planner = planner)
            }));
            return WebUtility.HtmlDecode(_root.ToHtmlString());
        });

        public Task<string> Open(int skill) => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            await _planner!.Open(skill);
            return WebUtility.HtmlDecode(_root.ToHtmlString());
        });

        /// <summary>The planner with its open dialog for looking at it in a browser.</summary>
        public void WritePreview(string html, string language)
        {
            if (Environment.GetEnvironmentVariable("SOULCREST_SKILL_INFO_PREVIEW") is not { Length: > 0 } folder) return;
            var wwwroot = Path.Combine(TestPrerequisites.RepositoryRoot, "src", "Soulcrest.App", "wwwroot");
            var css = string.Join("\n", new[] { "css/app.css", "css/arcana.css", "css/skill-planner.css" }.Select(file => File.ReadAllText(Path.Combine(wwwroot, file))));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "skill-info-" + language + ".html"), "<!doctype html><html lang=\"" + language + "\"><head><meta charset=\"utf-8\"><base href=\""
                + new Uri(wwwroot + Path.DirectorySeparatorChar).AbsoluteUri + "\"><style>" + css + "\nhtml,body{height:auto;overflow:visible}</style></head><body>" + html
                + "<script>document.querySelector('dialog').showModal()</script></body></html>");
        }

        public async ValueTask DisposeAsync()
        {
            await _renderer.DisposeAsync(); await _services.DisposeAsync();
            UiText.Language = _language;
        }
    }

    public sealed class Planner : SkillPlannerView
    {
        [Parameter] public Action<Planner>? Captured { get; set; }
        protected override void OnInitialized() { base.OnInitialized(); Captured?.Invoke(this); }
#pragma warning disable BL0006 // Exercise the production button callback.
        public async Task Open(int skill)
        {
            using var tree = new RenderTreeBuilder();
            BuildRenderTree(tree);
            var frames = tree.GetFrames();
            var index = Enumerable.Range(0, frames.Count).Single(i => frames.Array[i].FrameType == RenderTreeFrameType.Attribute
                && frames.Array[i].AttributeName == "data-skill-info-open" && frames.Array[i].AttributeValue.ToString() == skill.ToString(System.Globalization.CultureInfo.InvariantCulture));
            while (frames.Array[index].FrameType != RenderTreeFrameType.Element) index--;
            var callback = Enumerable.Range(index + 1, frames.Array[index].ElementSubtreeLength - 1).Select(i => frames.Array[i])
                .Single(frame => frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "onclick").AttributeValue;
            await Assert.IsType<EventCallback>(callback).InvokeAsync();
        }
#pragma warning restore BL0006
    }

    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => ValueTask.FromResult(default(TValue)!);
    }
}
