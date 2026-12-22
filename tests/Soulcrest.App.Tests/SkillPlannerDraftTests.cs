using System.Diagnostics;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Xunit;
using Xunit.Abstractions;

namespace Soulcrest.App.Tests;

public sealed class SkillPlannerDraftTests(ITestOutputHelper output)
{
    private const int Aura = 17150000, Bolt = 17060000;

    [Fact]
    public async Task LegacyTargetsAreOptInAndPerClassPlansRoundTrip()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var legacy = Path.Combine(folder.FullName, "old.json");
        var path = Path.Combine(folder.FullName, "plan.json");
        const string data = """{"Selection":"Cleric","Drafts":{"Cleric":{"17060000":3}}}""";
        File.WriteAllText(legacy, data);
        var draft = new ArcanaDraft(path, legacy);
        draft.Select(draft.Selection, null);
        Assert.Empty(draft.Build.Skills);
        Assert.True(draft.CanImport);
        await draft.Import();
        Assert.Equal(3, draft.Build.For(Bolt).Arcana);
        await draft.Edit(Aura, new(20, 9, 4));
        await draft.Bind("ring1", new("", ["Attack", "Might", "17060000"]));
        Assert.Equal(6, draft.Goals[Aura]);
        Assert.Equal(6, draft.Plan.Cards.Values.SelectMany(x => x).Where(l => l.SkillId == Aura).Sum(l => l.Level));
        draft.Select("Fighter", null);
        Assert.Empty(draft.Build.Skills);
        Assert.False(draft.CanImport);
        var restored = new ArcanaDraft(path, legacy);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        restored.Changed += () => { if (!restored.Checking) ready.TrySetResult(); };
        restored.Select("Cleric", null);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Null(restored.Problem);
        Assert.Equal(20, restored.Solution!.Levels[Aura].Total);
        Assert.Equal(3, restored.Goals[Bolt]);
        Assert.Equal(Bolt, restored.Solution.Gear["ring1"][2]);
        Assert.Equal(data, File.ReadAllText(legacy));
        await restored.ClearArcana();
        Assert.Null(restored.Build.For(Bolt).Arcana);
        Assert.Equal(20, restored.Build.For(Aura).Target);
    }

    [Fact]
    public async Task ResettingTargetsKeepsFixedAndAutomaticSoulbinds()
    {
        using var folder = new ArcanaDraftTests.TempFolder();
        var path = Path.Combine(folder.FullName, "plan.json");
        var draft = new ArcanaDraft(path);
        draft.Select("Cleric", null);
        await draft.Bind("ring1", new("", ["17060000", "", ""]));
        await draft.Edit(Aura, new(20, 9, 4, 5));
        var before = draft.Solution!.Gear["ring1"];
        Assert.Contains(Aura, before);
        await draft.ClearArcana();
        Assert.Null(draft.Problem);
        Assert.Null(draft.Build.For(Aura).Arcana);
        Assert.Equal(before, draft.Solution!.Gear["ring1"]);
        Assert.Equal(["17060000", "", ""], draft.Build.Gear["ring1"].Lines);
        var restored = new ArcanaDraft(path);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        restored.Changed += () => { if (!restored.Checking) ready.TrySetResult(); };
        restored.Select("Cleric", null);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(before, restored.Solution!.Gear["ring1"]);
        // Removing the target by hand frees its automatic slot again.
        await restored.Edit(Aura, new());
        Assert.DoesNotContain(Aura, restored.Solution!.Gear["ring1"]);
    }

    [Fact]
    public async Task ConflictsPreserveTheLastPlanAndOfferACheckedAlternative()
    {
        var draft = new ArcanaDraft();
        draft.Select("Cleric", null);
        await draft.Edit(Aura, new(19, 9, 4, 5));
        var last = draft.Plan;
        await draft.Edit(Aura, new(20, 9, 4, 5));
        Assert.Same(last, draft.Plan);
        Assert.NotNull(draft.Problem);
        Assert.Equal(19, draft.Suggestion!.Value);
        await draft.ApplySuggestion();
        Assert.Null(draft.Problem);
        Assert.Equal(19, draft.Solution!.Levels[Aura].Total);
    }

    [Fact]
    public async Task BoardComparisonRequiresOptInAndRespectsLocks()
    {
        var draft = new ArcanaDraft();
        draft.Select("Cleric", null);
        await draft.Edit(Aura, new(20, 9, 4));
        var last = draft.Solution;
        draft.CompareBoard("Cleric", []);
        Assert.Contains(Aura, draft.BoardDifferences);
        Assert.Same(last, draft.Solution);
        await draft.UseBoard();
        Assert.NotNull(draft.Problem);
        Assert.Same(last, draft.Solution);
        await draft.Edit(Aura, new(20, 9));
        await draft.UseBoard();
        Assert.Empty(draft.BoardDifferences);
        Assert.Equal(20, draft.Solution!.Levels[Aura].Total);
        Assert.Equal(0, draft.Solution.Levels[Aura].Board);
    }

    [Fact]
    public async Task NewestEditWinsAndMaximaRespectOtherPins()
    {
        var draft = new ArcanaDraft();
        draft.Select("Cleric", null);
        draft.ShowMaxima();
        draft.ShowArcanaMaxima();
        var old = draft.Edit(Aura, new(16));
        var watch = Stopwatch.StartNew();
        var observed = new List<int>();
        draft.Changed += () =>
        {
            if (draft.Checking) return;
            if (observed.Count == 0) output.WriteLine($"First plan {watch.ElapsedMilliseconds} ms");
            observed.Add(draft.Maxima.Count);
        };
        await Task.WhenAll(old, draft.Edit(Aura, new(20, 9, 4)));
        output.WriteLine($"All maxima {watch.ElapsedMilliseconds} ms");
        Assert.Contains(1, observed);
        Assert.Equal(22, draft.Maxima.Count);
        Assert.Equal(26, draft.Maxima[Aura]);
        Assert.Equal(6, draft.ArcanaMaximum(Aura));
        Assert.Equal(20, draft.Solution!.Levels[Aura].Total);
        var abandoned = draft.Edit(Aura, new(12));
        draft.Select("Fighter", null);
        await abandoned;
        await draft.Submit(SkillBuild.Empty);
        Assert.DoesNotContain(Aura, draft.Maxima.Keys);
        Assert.Empty(draft.Build.Skills);
    }
}
