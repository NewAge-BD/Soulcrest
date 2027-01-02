using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class ArcanaDraftTests
{
    [Fact]
    public void OldDraftEnablesOverlayAndRemembersOptOut()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.FullName, "drafts.json");
        File.WriteAllText(path, """{"Selection":"","Drafts":{}}""");
        var draft = new ArcanaDraft(path);
        Assert.True(draft.OverlayEnabled);
        Assert.True(draft.PanelOverlayEnabled);
        draft.ToggleOverlay();
        var restored = new ArcanaDraft(path);
        Assert.False(restored.OverlayEnabled);
        Assert.True(restored.PanelOverlayEnabled);
        restored.TogglePanelOverlay();
        Assert.False(new ArcanaDraft(path).PanelOverlayEnabled);
    }

    [Fact]
    public void SavedGearFollowsTheCurrentCatalogue()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.FullName, "drafts.json");
        File.WriteAllText(path, """
            {"Selection":"Cleric","Drafts":{},"Builds":{"Cleric":{"Skills":{},"Gear":{
              "weapon":{"Item":"Yinglong Dragon Lord Mace","Lines":["Attack","-","Might","","Block","HP"],"Philosopher":"-"}}}}}
            """);
        var draft = new ArcanaDraft(path);
        draft.Select("Cleric", null);
        var weapon = draft.Editing.Gear["weapon"];
        Assert.Equal("Noble Dragon Lord Mace", weapon.Item);
        Assert.Equal(["Attack", "Might", "", "Block", "HP"], weapon.Lines);
    }

    [Fact]
    public async Task CardSetsAreIndependentOfGoalsAndPersistPerClass()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.FullName, "drafts.json");
        File.WriteAllText(path, """{"Selection":"Fighter","Drafts":{"Fighter":{"19010000":6}}}""");
        var draft = new ArcanaDraft(path);
        draft.Select(draft.Selection, null);
        var plan = draft.Plan;
        Assert.Equal("vigor", draft.SelectedSet(ArcanaCard.Bell).Id);
        Assert.Equal("punishment", draft.SelectedSet(ArcanaCard.Scale).Id);
        draft.SelectSet(ArcanaCard.Scale, "protection");
        draft.SelectSet(ArcanaCard.Scale, "magic");
        draft.SelectSet(ArcanaCard.Bell, "indomitability");
        Assert.Same(plan, draft.Plan);
        draft.Select("Cleric", null);
        Assert.Equal("vigor", draft.SelectedSet(ArcanaCard.Bell).Id);
        var restored = new ArcanaDraft(path);
        restored.Select("Fighter", null);
        Assert.Equal(6, restored.Goals[19010000]);
        Assert.Equal("indomitability", restored.SelectedSet(ArcanaCard.Bell).Id);
        Assert.Equal("Justice", restored.SelectedSet(ArcanaCard.Scale).Stat);
        Assert.Equal("Life", restored.SelectedSet(ArcanaCard.Scale).SecondStat);
        await restored.ClearArcana();
        Assert.Equal("protection", restored.SelectedSet(ArcanaCard.Scale).Id);
    }

    [Fact]
    public void EveryAvailableSetHasItsOwnArtworkAndKnownGodStats()
    {
        var images = new HashSet<string>();
        foreach (var card in Enum.GetValues<ArcanaCard>())
        {
            var options = ArcanaSet.For(card);
            Assert.Equal(card == ArcanaCard.Scale ? 3 : 5, options.Count);
            foreach (var option in options)
            {
                var image = option.Image(card);
                Assert.True(images.Add(image));
                Assert.True(File.Exists(Path.Combine(TestPrerequisites.RepositoryRoot, "src", "Soulcrest.App", "wwwroot", image)), image);
                Assert.NotNull(CombatEffectCatalog.Default.GetStat(option.Stat));
                Assert.Equal(card == ArcanaCard.Scale, option.SecondStat is not null);
                if (option.SecondStat is { } second) Assert.NotNull(CombatEffectCatalog.Default.GetStat(second));
            }
        }
    }

    internal sealed class TempFolder : IDisposable
    {
        public string FullName { get; } = Directory.CreateTempSubdirectory("arcana-").FullName;
        public void Dispose() => Directory.Delete(FullName, true);
    }

    private static async Task Calculated(ArcanaDraft draft)
    {
        for (var wait = 0; draft.Checking && wait < 500; wait++) await Task.Delay(20);
        Assert.False(draft.Checking);
    }

    [Fact]
    public async Task RestartRestoresOnlyAcceptedGoalsAndClassChoice()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.FullName, "drafts.json");
        var draft = new ArcanaDraft(path);
        draft.Select("", "Gladiator");
        await draft.Edit(11020000, new(Arcana: 9));
        await draft.Edit(11010000, new(Arcana: 0));
        Assert.Null(draft.Problem);
        await draft.Edit(11020000, new(Arcana: 15));
        Assert.NotNull(draft.Problem);
        draft.Select("Cleric", "Gladiator");
        await draft.Edit(17010000, new(Arcana: 4));

        var restored = new ArcanaDraft(path);
        restored.Select(restored.Selection, "Gladiator");
        await Calculated(restored);
        Assert.Equal("Cleric", restored.ClassId);
        Assert.Equal(4, restored.Goals[17010000]);
        await restored.ClearArcana();
        restored.Select("", "Gladiator");
        await Calculated(restored);
        Assert.Equal(2, restored.Goals.Count);
        Assert.Equal(0, restored.Goals[11010000]);
        Assert.Equal(9, restored.Goals[11020000]);

        var cleared = new ArcanaDraft(path);
        Assert.Equal("", cleared.Selection);
        cleared.Select(cleared.Selection, "Cleric");
        await Calculated(cleared);
        Assert.Empty(cleared.Goals);
    }

    [Fact]
    public async Task UnreadableDraftStaysIntactAndCalculatorRemainsUsable()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.FullName, "drafts.json");
        File.WriteAllText(path, "{");
        var draft = new ArcanaDraft(path);
        draft.Select("", "Gladiator");
        await draft.Edit(11020000, new(Arcana: 4));
        Assert.Equal(4, draft.Goals[11020000]);
        Assert.True(draft.StorageError);
        Assert.Equal("{", File.ReadAllText(path));
    }

    [Fact]
    public async Task ButtonsUseTargetsAndAutomaticClassChangesKeepDraftsSeparate()
    {
        var draft = new ArcanaDraft();
        draft.Select("", "Gladiator");
        const int id = 11020000;
        Assert.Equal(1, draft.Step(id, 1));
        Assert.Equal(0, draft.Step(id, -1));
        await draft.Edit(id, new(Arcana: 12));
        Assert.Equal(9, draft.Plan.Allowed[11190000].Max());
        await draft.Edit(id, new(Arcana: 13));
        Assert.NotNull(draft.Problem);
        Assert.Equal(12, draft.Goals[id]);
        draft.Select("Cleric", "Gladiator");
        Assert.Empty(draft.Goals);
        draft.Select("", "Gladiator");
        await Calculated(draft);
        Assert.Equal(12, draft.Goals[id]);
        await draft.Edit(id, new(Arcana: 0));
        Assert.DoesNotContain(draft.Plan.Cards.Values.SelectMany(lines => lines), line => line.SkillId == id);
        await draft.Edit(id, new());
        Assert.Empty(draft.Goals);
        Assert.Equal(12, draft.Plan.Allowed[11190000].Max());
        var contributor = DiagnosticContributors.Create(new DiagnosticServiceRegistry(draft))
            .Single(item => item.FeatureIds.Contains("combat-arcana"));
        var result = contributor.Collect("combat-arcana");
        Assert.Equal(DiagnosticStatus.Healthy, result.Status);
        Assert.Equal(6, result.Facts["cards"]);
        Assert.Equal(22, result.Facts["skills"]);
        Assert.Null(result.Facts["panelStage"]);
        draft.ReportPanel("text", 2560, 1440);
        draft.ReportPanel("read", 2560, 1440, 4, 3);
        result = contributor.Collect("combat-arcana");
        Assert.Equal("read", result.Facts["panelStage"]);
        Assert.Equal(1, result.Facts["panelReads"]);
        Assert.Equal(4, result.Facts["panelRows"]);
        Assert.Equal(3, result.Facts["panelLevelsRead"]);
        Assert.Equal(1, result.Facts["panelMisses"]);
        draft.ReportSoulbind("layout", 2560, 1440, 0);
        draft.ReportSoulbind("shown", 2560, 1440, 5, true);
        Assert.Equal(new ArcanaDraft.PanelSummary("shown", 1, 1, 2560, 1440, 5, TargetGear: true), draft.SoulbindHealth);
    }
}
