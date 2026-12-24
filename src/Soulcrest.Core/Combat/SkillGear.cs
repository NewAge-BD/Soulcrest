using System.Text.Json;

namespace Soulcrest.Core.Combat;

/// <param name="Absent">The Global client does not contain this item. Saved plans keep it, but it is not offered any more.</param>
public sealed record SkillGearItem(string Type, string Job, string Name, string Grade, int Slots,
    int Level, string Icon, int[] Ids, int Pool, string[]? Former = null,
    bool Absent = false)
{
    public string Image => $"skill-gear/{Icon}.png";
    public string[] Attributes => SkillGear.Options(Type, Pool);
}

public static class SkillGear
{
    // Equipment and normal engraving rows are joined by part and the original item name.
    // The optional additional line is never inferred from rarity.
    public static readonly string[] Active = ["weapon", "guard", "ring1", "ring2"];
    public static readonly string[] Passive = ["helm", "pauldrons", "top", "gloves", "legs", "shoes",
        "cloak", "necklace", "earrings1", "earrings2"];
    private sealed record Catalog(Dictionary<string, Dictionary<string, int>> Weights, string[][] Pools, SkillGearItem[] Items, SkillGearItem[] Accessories);
    private static readonly Catalog Data = Load();
    public static string[][] Pools => Data.Pools;
    public static IReadOnlyList<SkillGearItem> Items => Data.Items;
    private static readonly Dictionary<int, SkillGearItem> ById = Data.Items.Concat(Data.Accessories)
        .SelectMany(item => item.Ids.Select(id => (id, item))).ToDictionary(pair => pair.id, pair => pair.item);
    public static SkillGearItem? Identify(int id) => ById.GetValueOrDefault(id);
    public static string[] Options(string type, int pool = 10) =>
        Data.Weights.TryGetValue(type, out var weights) ? weights.Keys.ToArray() : Pools[pool];

    // One replacement roll. The game redistributes weight within each category.
    public static decimal? Chance(string type, string target, IEnumerable<string> retained, int skillCount)
    {
        if (!Data.Weights.TryGetValue(type, out var weights)) return null;
        var held = retained.ToHashSet();
        if (held.Contains(target)) return 0m;
        if (int.TryParse(target, out _))
        {
            int remaining = skillCount - held.Count(x => int.TryParse(x, out _));
            return remaining > 0 && type != "bracelet" ? 20m / remaining : null;
        }
        if (!weights.TryGetValue(target, out int weight)) return null;
        int total = weights.Where(x => !held.Contains(x.Key)).Sum(x => x.Value);
        return (type == "bracelet" ? 100m : 80m) * weight / total;
    }
    public static readonly string[] Attributes = Pools.SelectMany(p => p).Concat(Data.Weights.Values.SelectMany(w => w.Keys)).Concat(["Other"]).Distinct().ToArray();


    private static Catalog Load()
    {
        using var stream = typeof(SkillGear).Assembly.GetManifestResourceStream("Soulcrest.SkillGear.json")!;
        return JsonSerializer.Deserialize<Catalog>(stream)!;
    }

    public static IEnumerable<SkillGearItem> For(string job, string piece)
    {
        string type = piece.TrimEnd('1', '2');
        return Items.Where(item => item.Type == type && (item.Job.Length == 0 || item.Job == job));
    }

    /// <summary>Carries a saved choice over to the current name and slot count of the same model.</summary>
    public static GearBinding Upgrade(string job, string piece, GearBinding saved)
    {
        if (string.IsNullOrEmpty(saved.Item)) return saved;
        var choices = For(job, piece).ToArray();
        var item = choices.FirstOrDefault(x => x.Name == saved.Item)
            ?? choices.FirstOrDefault(x => x.Former?.Contains(saved.Item) == true);
        if (item == null || item.Name == saved.Item && item.Slots == saved.Lines.Length) return saved;
        var lines = saved.Lines.ToList();
        while (lines.Count > item.Slots)
        {
            // Give up a slot without a target before touching a chosen one.
            int unused = lines.LastIndexOf("-");
            lines.RemoveAt(unused >= 0 ? unused : lines.Count - 1);
        }
        while (lines.Count < item.Slots) lines.Add("-");
        return saved with { Item = item.Name, Lines = lines.ToArray() };
    }
}

// Lines use an empty string for automatic, "-" for disabled, a stat name or a decimal skill ID.
public sealed record GearBinding(string Item, string[] Lines, string? Philosopher = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<string> All => Philosopher == null ? Lines : Lines.Append(Philosopher);
    public static GearBinding Empty => new("", []);
}

public sealed record SkillInput(int? Target = null, int? Ranks = null, int? Board = null, int? Arcana = null, int? Gear = null);
/// <param name="Held">Automatic soulbinds by piece and line that stay in place until they block a plan or are changed.</param>
public sealed record SkillBuild(Dictionary<int, SkillInput> Skills, Dictionary<string, GearBinding> Gear,
    Dictionary<string, int[]>? Held = null)
{
    public static SkillBuild Empty => new([], []);
    public SkillInput For(int id) => Skills.GetValueOrDefault(id) ?? new();
    public SkillBuild Set(int id, SkillInput input)
    {
        var skills = new Dictionary<int, SkillInput>(Skills);
        if (input == new SkillInput()) skills.Remove(id);
        else skills[id] = input;
        return this with { Skills = skills };
    }
    /// <summary>User request 2026-12-22: resetting targets keeps the soulbinds the plan chose for automatic slots.</summary>
    public SkillBuild Hold(IReadOnlyDictionary<string, int[]> soulbinds) => this with
    {
        Held = Gear.Where(g => soulbinds.ContainsKey(g.Key)).ToDictionary(g => g.Key, g => g.Value.All
            .Select((line, i) => line == "" ? soulbinds[g.Key].ElementAtOrDefault(i) : 0).ToArray())
    };
    /// <summary>Drops held soulbinds of one removed target, or of the lines of one piece that are no longer automatic.</summary>
    public SkillBuild Release(int skill) => Held is null ? this : this with
    {
        Held = Held.ToDictionary(h => h.Key, h => h.Value?.Select(id => id == skill ? 0 : id).ToArray() ?? [])
    };
    public SkillBuild Bind(string piece, GearBinding binding)
    {
        var next = this with { Gear = new(Gear) { [piece] = binding } };
        if (Held?.GetValueOrDefault(piece) is not { } held) return next;
        // The Philosopher line is last, so a changed slot count would shift it.
        var lines = binding.All.ToArray();
        return next with { Held = new(Held) { [piece] = lines.Length != held.Length ? []
            : held.Select((id, i) => lines[i] == "" ? id : 0).ToArray() } };
    }
}

public sealed record SkillAllocation(int Ranks, int Board, int Arcana, int Gear)
{
    public int Total => 1 + Ranks + Board + Arcana + Gear;
    public int Cost => SkillPlanner.Cost(Ranks);
}

public sealed record SkillSolution(Dictionary<int, SkillAllocation> Levels,
    Dictionary<string, int[]> Gear, Dictionary<ArcanaCard, ArcanaLine[]> Cards)
{
    public int Points => Levels.Values.Sum(x => x.Cost);
    public int Bindings => Levels.Values.Sum(x => x.Gear);
}
