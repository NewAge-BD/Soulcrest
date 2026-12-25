using System.Text;
using System.Text.Json;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class TopGearCatalogTests
{
    private static readonly string[] Pieces = [.. SkillGear.Active, .. SkillGear.Passive];

    /// <summary>The answers come from preset and itemsByUse in web/skill-planner/js/gear.js (tests/skill-planner-web.test.cjs).</summary>
    [Fact]
    public void PresetAndOrderEqualTheWebVersionForEveryClassAndPiece()
    {
        using var answers = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "tests", "fixtures", "skill-planner-web", "top-gear.json")));
        var covered = new HashSet<(string, string)>();
        foreach (var row in answers.RootElement.GetProperty("worn").EnumerateArray())
        {
            string job = row[0].GetString()!, piece = row[1].GetString()!;
            Assert.True(covered.Add((job, piece)));
            Assert.Equal(row[2].EnumerateArray().Select(n => n.GetString()!), TopGearCatalog.Default.Worn(job, piece).Select(i => i.Item.Name));
        }
        Assert.Equal(DaevanionCatalog.Default.Classes.SelectMany(c => Pieces.Select(p => (c.Id, p))).Order(), covered.Order());
        Assert.Equal(9 * 14, covered.Count);
        int count = 0;
        foreach (var row in answers.RootElement.GetProperty("presets").EnumerateArray())
        {
            string job = row[0].GetString()!, piece = row[1].GetString()!;
            var gear = new GearBinding(row[2].GetString()!, [], row[3].GetString());
            var preset = TopGearCatalog.Default.Preset(job, piece, gear, GearTargets.PhilosopherActive(gear, false));
            Assert.NotNull(preset);
            Assert.Equal((row[4].GetString(), row[6].GetString()), (preset.Item, preset.Philosopher));
            Assert.Equal(row[5].EnumerateArray().Select(l => l.GetString()!), preset.Lines);
            count++;
        }
        Assert.Equal(covered.Count * 4, count);
    }

    [Fact]
    public void EveryClassNamesItsCharactersAndOnlyKnownItems()
    {
        Assert.Equal(DaevanionCatalog.Default.Classes.Select(c => c.Id).Order(), TopGearCatalog.Default.Classes.Keys.Order());
        foreach (var (job, top) in TopGearCatalog.Default.Classes)
        {
            Assert.InRange(top.Players, 1, 100);
            Assert.True(top.Sampled is null || top.Sampled > top.Players);
            Assert.True(top.Read >= new DateOnly(2026, 12, 24));
            foreach (var piece in Pieces)
            {
                var used = top.Types[piece.TrimEnd('1', '2')];
                var worn = TopGearCatalog.Default.Worn(job, piece);
                // Every counted item can be offered, so none is lost by a different name.
                Assert.Equal(used.Items.Keys.Order(), worn.Select(i => i.Item.Name).Order());
                Assert.All(worn, i => Assert.False(i.Item.Absent));
                Assert.All(used.Stats, stat => Assert.Contains(stat, SkillGear.Attributes));
            }
        }
    }

    [Fact]
    public void AbsentItemsAreNeverProposedButAChosenOneStays()
    {
        var absent = SkillGear.For("Cleric", "cloak").First(i => i.Absent);
        var known = SkillGear.For("Cleric", "cloak").First(i => !i.Absent);
        var catalog = Catalog($$"""{"{{absent.Name}}":9,"{{known.Name}}":1}""", 10);
        Assert.Equal(new TopGearItem(known, .1), Assert.Single(catalog.Worn("Cleric", "cloak")));
        Assert.Equal(known.Name, catalog.Preset("Cleric", "cloak", GearBinding.Empty, false)!.Item);
        Assert.Equal(absent.Name, catalog.Preset("Cleric", "cloak", new(absent.Name, []), false)!.Item);
        Assert.Null(Catalog($$"""{"{{absent.Name}}":9}""", 9).Preset("Cleric", "cloak", GearBinding.Empty, false));
    }

    [Fact]
    public void UnknownClassesPiecesAndUnboundGearGiveNoPreset()
    {
        var known = SkillGear.For("Cleric", "cloak").First(i => !i.Absent);
        var catalog = Catalog($$"""{"{{known.Name}}":1}""", 1);
        Assert.Null(catalog.For("Nobody"));
        Assert.Empty(catalog.Worn("Nobody", "cloak"));
        Assert.Null(catalog.Preset("Nobody", "cloak", GearBinding.Empty, false));
        Assert.Null(catalog.Preset("Cleric", "helm", GearBinding.Empty, false));
        Assert.Null(Catalog($$"""{"{{known.Name}}":1}""", 1, bound: 0).Preset("Cleric", "cloak", GearBinding.Empty, false));
        // The class's own date and sample replace the common date.
        Assert.Equal((new DateOnly(2027, 1, 2), 500), (catalog.For("Cleric")!.Read, catalog.For("Cleric")!.Sampled));
    }

    private static TopGearCatalog Catalog(string items, int pieces, int? bound = null) => TopGearCatalog.Read(new MemoryStream(Encoding.UTF8.GetBytes(
        """{"read":"2027-01-01","classes":{"Cleric":{"players":1,"sampled":500,"read":"2027-01-02","types":{"cloak": """
        + $$"""{"pieces":{{pieces}},"bound":{{bound ?? pieces}},"items":{{items}},"lines":5,"skills":2,"extra":0,"stats":{"Attack":1} """ + "}}}}}")));

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Soulcrest.slnx"))) directory = directory.Parent;
        return directory!.FullName;
    }
}
