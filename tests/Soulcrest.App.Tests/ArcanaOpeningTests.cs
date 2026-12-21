using Soulcrest.App.Network;
using Soulcrest.App.Overlay;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class ArcanaOpeningTests
{
    private static CurrencyInventoryChange Create(long key, params int[] skills) =>
        new(0, new CurrencyInventoryItem(key, 810430005, 1, 14)
        {
            Equipment = new(0, 0, 0, 0, 0, 90, false, 0, [], 0, [], [new(13, 20)], [], [],
                [.. skills.Select(id => new CharacterSkillBonus(id, 1))], [], [], [], 0)
        }, 70, 0, 0);

    private static ArcanaOpening? Read(params CurrencyInventoryChange[] changes) =>
        ArcanaOpening.Read(new(new(1, 1, 1, "Test") { ClassId = "Cleric" }, 1), new([]) { AllChanges = changes });

    [Fact]
    public void OneBatchKeepsBothOrdersAndRejectsMixedOrRepeatedInstances()
    {
        var a = Create(2, 17750000, 17730000, 17770000, 17710000);
        var b = Create(1, 17790000, 17750000, 17730000, 17710000);
        var opening = Assert.IsType<ArcanaOpening>(Read(a, b));
        Assert.Equal(ArcanaCard.Bell, opening.Card);
        Assert.Equal(new[] { 17750000, 17730000, 17770000, 17710000 }, opening.Skills[0]);
        Assert.Equal(17790000, opening.Skills[1][0]);
        Assert.Null(Read(a, a));
        Assert.Null(Read(a, b with { Item = b.Item with { ItemId = 810430006 } }));
        Assert.Null(Read(a with { ModificationType = 1, UpdateReason = 8 }));
        Assert.Null(Read(Create(3, 11710000, 11730000, 11750000)));
    }

    [Theory]
    [InlineData(ArcanaCard.Scale)]
    [InlineData(ArcanaCard.Chalice)]
    public void UnrestrictedCardsOnlyStarTheirOwnTargets(ArcanaCard card)
    {
        ArcanaLine[] plan = [new(1, 2), new(2, 4), new(3, 2), new(4, 1)];
        Dictionary<int, int> goals = new() { [1] = 6, [5] = 4, [6] = 0 };
        Assert.True(ArcanaRenderer.MarkerGoal(card, plan, goals, 1) > 0);
        Assert.Equal(-1, ArcanaRenderer.MarkerGoal(card, plan, goals, 2));
        Assert.Equal(-1, ArcanaRenderer.MarkerGoal(card, plan, goals, 5));
        Assert.Equal(0, ArcanaRenderer.MarkerGoal(card, plan, goals, 6));
        Assert.Equal(4, ArcanaRenderer.MarkerGoal(ArcanaCard.Compass, plan, goals, 5));
    }

    [Fact]
    public void OnlyAbsentPositiveTargetsFromThisCardAreMissing()
    {
        ArcanaLine[] plan = [new(1, 4), new(2, 2), new(3, 2), new(4, 1)];
        Dictionary<int, int> goals = new() { [1] = 4, [2] = 7, [3] = 2, [5] = 0, [6] = 4 };
        Assert.Equal(new[] { 2, 1 }, ArcanaRenderer.Missing(plan, goals, [3, 5, 6]));
        Assert.Empty(ArcanaRenderer.Missing(plan, goals, [1, 2, 3]));
    }

    [Fact]
    public void DrawsDistinctSkillArtworkAndKeepsTheGameTextClear()
    {
        const int first = 17150000, second = 17100000;
        var layout = new ArcanaLayout(40, 1, 1);
        using var image = ArcanaRenderer.Render(new System.Drawing.Size(2560, 1440), layout, ArcanaCard.Compass,
            [[first, second, -1]], [new(17040000, 1)], new Dictionary<int, int> { [17040000] = 1 }, out var area);
        int x = 1280 - area.Left;
        int y = (int)layout.Row(0) - area.Top;
        int[] Art(int row) => Enumerable.Range(-8, 17)
            .Select(dx => image.GetPixel(x - 105 + dx, y + row * 40).ToArgb()).ToArray();

        Assert.True(Art(0).Distinct().Count() > 3);
        Assert.False(Art(0).SequenceEqual(Art(1)));
        Assert.All(Art(2), pixel => Assert.Equal(0, pixel));
        Assert.Equal(0, image.GetPixel(x - 88, y).A);
        // Missing skill artwork sits to the left of the centered name, above the dark wash.
        Assert.Contains(Enumerable.Range(x - 130, 75), px => image.GetPixel(px, y + 157).A == 255);
    }

    [Theory]
    [InlineData(1, 2, 4, 37.5f)]
    [InlineData(2, 1, 4, 40f)]
    [InlineData(3, 1, 3, 50f)]
    public void RequiresEveryColumnAndConfirmation(int columns, int stats, int rows, float pitch)
    {
        using var frame = new OpenCvSharp.Mat(1440, 2560, OpenCvSharp.MatType.CV_8UC3, OpenCvSharp.Scalar.Black);
        var card = stats == 2 ? ArcanaCard.Scale : ArcanaCard.Bell;
        var cards = Enumerable.Range(0, columns).Select(_ => new int[rows]).ToArray();
        for (int i = 0; i < columns; i++)
        for (int j = 0; j < rows; j++)
        {
            float x = 1280 + (i - (columns - 1) / 2f) * 7.8f * pitch;
            float y = (14.5f + stats + j) * pitch;
            frame.Rectangle(new OpenCvSharp.Rect((int)(x - 2.8f * pitch), (int)(y - .22f * pitch),
                (int)(.36f * pitch), (int)(.45f * pitch)), new OpenCvSharp.Scalar(215, 210, 25), -1);
            frame.Rectangle(new OpenCvSharp.Rect((int)(x + 2 * pitch), (int)y - 3, 16, 7),
                OpenCvSharp.Scalar.White, -1);
        }
        Assert.Null(ArcanaLayout.Find(frame, card, cards));
        frame.Rectangle(new OpenCvSharp.Rect(1050, 1440 - (int)(5 * pitch), 460, (int)pitch),
            new OpenCvSharp.Scalar(28, 190, 245), -1);
        var result = ArcanaLayout.Find(frame, card, cards);
        Assert.NotNull(result);
        Assert.InRange(result.Value.Pitch, pitch - .25f, pitch + .25f);
        Assert.Null(ArcanaLayout.Find(frame, card, [.. cards, new int[rows]]));
    }
}
