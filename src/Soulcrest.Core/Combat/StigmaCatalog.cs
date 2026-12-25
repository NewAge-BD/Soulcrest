using System.Globalization;
using System.Text.Json;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.Core.Combat;

public sealed record StigmaSkill(int Id, string ClassId, DaevanionText Name, string Icon, SkillInfo Info);

/// <summary>The Stigma skills of every class with their game texts. They take no part in any planner calculation.</summary>
public sealed class StigmaCatalog
{
    /// <summary>User statement 2026-12-25: nobody can own more Stigma shards at the moment.</summary>
    public const int MaximumShards = 390;
    private static readonly Lazy<StigmaCatalog> Embedded = new(() =>
    {
        using var stream = typeof(StigmaCatalog).Assembly.GetManifestResourceStream("Soulcrest.StigmaSkills.json")!;
        return new(stream);
    });
    public static StigmaCatalog Default => Embedded.Value;

    private readonly int[] _total;
    /// <summary>All skills in the order of the game.</summary>
    public IReadOnlyList<StigmaSkill> Skills { get; }
    public int MaximumLevel => _total.Length - 1;
    /// <summary>The character level that opens the skills.</summary>
    public int CharacterLevel { get; }

    private StigmaCatalog(Stream json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        CharacterLevel = root.GetProperty("characterLevel").GetInt32();
        var total = new List<int> { 0 };
        foreach (var cost in root.GetProperty("costs").EnumerateArray()) total.Add(total[^1] + cost.GetInt32());
        _total = [.. total];
        Skills = [.. root.GetProperty("skills").EnumerateObject().Select(p => new StigmaSkill(int.Parse(p.Name, CultureInfo.InvariantCulture),
            p.Value.GetProperty("class").GetString()!, SkillInfoCatalog.Text(p.Value.GetProperty("name")), p.Value.GetProperty("icon").GetString()!,
            SkillInfoCatalog.Skill(p.Value)))];
    }

    public IEnumerable<StigmaSkill> ForClass(string? job) => Skills.Where(skill => skill.ClassId == job);
    /// <summary>All shards from level 0 up to a level.</summary>
    public int Shards(int level) => _total[Math.Clamp(level, 0, MaximumLevel)];
    /// <summary>
    /// Combat score above level 0, from three own Cleric ladders (Earth Punishment and Noble Aura 0-20, Assault Mark 0-15): 100 per
    /// shard and 100 times the level at 5, 10, 15 and 20. Using it for every Stigma skill and class is an assumption.
    /// </summary>
    public int Score(int level)
    {
        level = Math.Clamp(level, 0, MaximumLevel);
        var marks = level / 5;
        return 100 * Shards(level) + 250 * marks * (marks + 1);
    }
    /// <summary>The highest level these shards pay for.</summary>
    public int Affordable(int shards) => Math.Max(0, Array.FindLastIndex(_total, total => total <= shards));
}
