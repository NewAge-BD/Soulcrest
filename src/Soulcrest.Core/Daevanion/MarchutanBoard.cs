using System.Collections.Concurrent;
using System.Text.Json;

namespace Soulcrest.Core.Daevanion;

// All nine class layouts share the same 153 offsets. The unlock level is not qualified: keep this board out of
// the rule catalog and the CP optimizer. Only the board planner uses it.
public static class MarchutanBoard
{
    /// <summary>Most points a character can own (user confirmation 2026-12-22); the whole board costs 232.</summary>
    public const int MaximumPoints = 180;

    private sealed record Cell(int Row, int Column, int Offset, string Grade, string[][] Effects);
    private static readonly Cell[] Cells = Load();
    private static Cell[] Load()
    {
        using var stream = typeof(MarchutanBoard).Assembly.GetManifestResourceStream("Soulcrest.Marchutan.json")!;
        return JsonSerializer.Deserialize<Cell[]>(stream)!;
    }

    private static readonly ConcurrentDictionary<(string ClassId, int Id), Lazy<DaevanionBoard>> Boards = new();

    /// <summary>One lasting board per class, like the catalog: overlays compare boards by reference between frames.</summary>
    public static DaevanionBoard For(DaevanionBoard first) =>
        Boards.GetOrAdd((first.ClassId, first.Id / 10), _ => new(() => Create(first))).Value;

    private static DaevanionBoard Create(DaevanionBoard first)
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

    /// <summary>Stats of this board; the catalog only lists those of the other boards.</summary>
    public static IReadOnlyList<DaevanionStat> Stats { get; } = Array.AsReadOnly(Cells.SelectMany(cell => cell.Effects).DistinctBy(e => e[0])
        .Select(e => new DaevanionStat { Id = e[0], Name = StatName(e[0]), ShortLabel = new(Label(e[0]).Item2, Label(e[0]).Item3) }).ToArray());

    /// <summary>Full stat name for the ids used on this board only.</summary>
    public static DaevanionText StatName(string id) => new(Label(id).Item1, id);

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
