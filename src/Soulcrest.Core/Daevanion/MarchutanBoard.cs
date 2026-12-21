using System.Text.Json;

namespace Soulcrest.Core.Daevanion;

// Display-only. All nine class layouts share the same 153 offsets. Keep these out of the route solver.
public static class MarchutanBoard
{
    private sealed record Cell(int Row, int Column, int Offset, string Grade, string[][] Effects);
    private static readonly Cell[] Cells = Load();
    private static Cell[] Load()
    {
        using var stream = typeof(MarchutanBoard).Assembly.GetManifestResourceStream("Soulcrest.Marchutan.json")!;
        return JsonSerializer.Deserialize<Cell[]>(stream)!;
    }

    public static DaevanionBoard For(DaevanionBoard first)
    {
        int id = first.Id / 10 * 10 + 7;
        return new()
        {
            Id = id, ClassId = first.ClassId, FamilyId = "marchutan", Name = new("Marchutan", "Marchutan"),
            Nodes = Cells.Select(cell =>
            {
                bool start = cell.Grade == "None";
                string frame = start ? "start" : cell.Grade.ToLowerInvariant();
                var effects = cell.Effects.Select(e =>
                {
                    var (_, shortDe, shortEn) = Label(e[0]);
                    return new DaevanionEffect
                    {
                        ShortLabel = new(shortDe, shortEn), StatId = e[0], Amount = e[1].TrimEnd('%'),
                        DisplayAmount = new("+" + e[1].Replace('.', ','), "+" + e[1])
                    };
                }).ToArray();
                return new DaevanionNode
                {
                    Id = id * 10000 + cell.Offset, Row = cell.Row, Column = cell.Column,
                    Kind = start ? DaevanionNodeKind.Start : DaevanionNodeKind.Stat,
                    Quality = Enum.Parse<DaevanionNodeQuality>(cell.Grade),
                    FrameAssetId = $"ut_fwindow_daevanion_node_{frame}_sprite",
                    Title = start ? new("Start", "Start") : new(string.Join(" / ", cell.Effects.Select(e => Label(e[0]).Item1)),
                        string.Join(" / ", cell.Effects.Select(e => e[0]))), Effects = effects
                };
            }).ToArray()
        };
    }

    private static (string, string, string) Label(string name) => name switch
    {
        "Critical Hit" => ("Kritischer Treffer", "Krit", "Crit"),
        "Critical Hit Resist" => ("Krit-Widerstand", "Krit-W", "Crit R"),
        "Defense" => ("Verteidigung", "VTD", "DEF"),
        "Attack" => ("Angriff", "ANG", "ATK"),
        "Accuracy" => ("Präzision", "Präz.", "ACC"),
        "Weapon Damage Boost" => ("Waffenschaden", "W-SCH", "W DMG"),
        "Weapon Damage Tolerance" => ("Waffenschaden-Resistenz", "W-Res.", "W Res"),
        "HP Increase" => ("LP-Erhöhung", "LP", "HP"),
        "HP" => ("LP", "LP", "HP"),
        "Regeneration" => ("Regeneration", "Regen.", "Regen"),
        "Regeneration Penetration" => ("Regenerationsdurchdringung", "Reg-D", "Reg P"),
        "Endurance" => ("Ausdauer", "Ausd.", "End."),
        "Endurance Penetration" => ("Ausdauerdurchdringung", "Aus-D", "End P"),
        _ => (name, name, name)
    };
}
