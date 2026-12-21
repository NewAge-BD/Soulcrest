using OpenCvSharp;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class ArcanaPanelTests
{
    [Fact]
    public void NamesResolveInBothLanguagesAndRespectTheClassAndSlot()
    {
        foreach (var skill in DaevanionCatalog.Default.Skills)
        {
            var slot = ArcanaPools.ForClass(skill.ClassId)[skill.Id];
            Assert.Equal(skill.Id, ArcanaPanelReader.Resolve(skill.ClassId, slot, skill.Name.En));
            Assert.Equal(skill.Id, ArcanaPanelReader.Resolve(skill.ClassId, ArcanaCard.Scale, skill.Name.De));
        }
        Assert.Equal(17730000, ArcanaPanelReader.Resolve("Cleric", ArcanaCard.Bell, "Empyrean Lords Grace"));
        Assert.Equal(0, ArcanaPanelReader.Resolve("Cleric", ArcanaCard.Bell, "Divine Aura"));
        Assert.Equal(0, ArcanaPanelReader.Resolve("Cleric", ArcanaCard.Chalice, "Empyrean Lord"));
        Assert.Equal(0, ArcanaPanelReader.Resolve("Ranger", ArcanaCard.Scale, "Divine Aura"));
    }

    [Fact]
    public void EveryCardSetMatchesItsOwnFamily()
    {
        using var frame = new Mat(1080, 1920, MatType.CV_8UC3, Scalar.Black);
        var reader = new ArcanaPanelReader();
        Assert.Null(reader.CardAt(frame, 30));
        using var crop = new Mat(frame, new Rect(942 - 141, 360 - 141, 282, 282));
        foreach (var card in Enum.GetValues<ArcanaCard>())
        foreach (var set in ArcanaSet.For(card))
        {
            using var image = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "wwwroot", set.Image(card)));
            Cv2.Resize(image, crop, crop.Size());
            Assert.Equal(card, reader.CardAt(frame, 30));
        }
    }

    [Fact]
    public void ChangingOrderCardOrTabInvalidatesPreviousOverlay()
    {
        var panel = new ArcanaPanel(false, 1050, 913, 37.5f, ArcanaCard.Chalice, [1, 2, 3]);
        Assert.True(ArcanaPanel.SameSelection(panel, panel with { Skills = [1, 2, 3] }));
        Assert.False(ArcanaPanel.SameSelection(panel, panel with { Skills = [2, 1, 3] }));
        Assert.False(ArcanaPanel.SameSelection(panel, panel with { Enhancement = true }));
        Assert.False(ArcanaPanel.SameSelection(panel, panel with { Card = ArcanaCard.Scale }));
        Assert.False(ArcanaPanel.SameSelection(panel, panel with { Redistribution = true }));
        Assert.False(ArcanaPanel.SameSelection(panel, null));
    }

    [Fact]
    public void TargetUsesOnlyExplicitGoalsAndTheCurrentCardAllocation()
    {
        ArcanaLine[] plan = [new(1, 3), new(2, 1)];
        Dictionary<int, int> goals = new() { [1] = 7, [3] = 0, [4] = 2 };
        Assert.Equal(3, ArcanaRenderer.TargetLevel(plan, goals, 1));
        Assert.Equal(-1, ArcanaRenderer.TargetLevel(plan, goals, 2));
        Assert.Equal(0, ArcanaRenderer.TargetLevel(plan, goals, 3));
        Assert.Equal(-1, ArcanaRenderer.TargetLevel(plan, goals, 4));
    }

    [Fact]
    public void ModalRequiresAnIdentifiableSlot()
    {
        Assert.Equal(ArcanaCard.Chalice, ArcanaPanelReader.Slot("Chalice Item Level 80(+5)"));
        Assert.Equal(ArcanaCard.Scale, ArcanaPanelReader.Slot("Scales Item Level 90"));
        Assert.Equal(ArcanaCard.Scale, ArcanaPanelReader.Slot("Waage"));
        Assert.Null(ArcanaPanelReader.Slot("Item Level 80"));
    }

    [Fact]
    public void LargeScaleCardFitsFourMissingSkillsAboveTheButtons()
    {
        var panel = new ArcanaPanel(false, 1966, 685, 50, ArcanaCard.Scale, [1, 2, 3, 4]);
        ArcanaLine[] plan = [new(17060000, 3), new(17080000, 1), new(17350000, 3), new(17120000, 2)];
        using var bitmap = ArcanaRenderer.RenderPanel(new(2560, 1440), panel, plan,
            plan.ToDictionary(line => line.SkillId, line => line.Level), out var area);
        Assert.InRange(area.Bottom, 1250, 1300);
    }

    [Fact]
    public void EquipKeepsTheCenterAndSetEffectsClear()
    {
        var panel = new ArcanaPanel(false, 2113, 476, 37.5f, ArcanaCard.Parchment,
            [17060000, 17080000, 17350000, 17120000]);
        using var bitmap = ArcanaRenderer.RenderPanel(new(2560, 1440), panel, [new(17040000, 3)],
            new Dictionary<int, int> { [17040000] = 7 }, out var area);
        Assert.True(area.Left > 2000);
        Assert.InRange(area.Bottom, 895, 1345);
        for (int y = 615; y <= 795; y++)
            for (int x = 0; x < bitmap.Width; x++)
                Assert.Equal(0, bitmap.GetPixel(x, y - area.Top).A);
    }
}
