using System.Globalization;
using System.Text.Json;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.Core.Combat;

/// <summary>One of the five specializations and the skill level it needs.</summary>
public sealed record SkillSpecialty(int Level, DaevanionText Text);

/// <summary>A follow-up skill; <paramref name="Icon"/> is null when it has none of its own.</summary>
public sealed record SkillChain(DaevanionText Name, string? Icon);

/// <summary>The game's description of a skill with its numbers per skill level.</summary>
public sealed record SkillInfo
{
    /// <summary>Null when the game texts of this skill are not known.</summary>
    public DaevanionText? Text { get; init; }
    /// <summary>The values of {0}, {1} … in <see cref="Text"/> and <see cref="Specialties"/>: one for every skill level, or a list starting at level 1. Null is unknown.</summary>
    public IReadOnlyList<IReadOnlyList<string?>> Values { get; init; } = [];
    public string? Value(int index, int level) => index < Values.Count ? At(Values[index], level) : null;
    public DaevanionText? Note { get; init; }
    public IReadOnlyList<DaevanionText> Tags { get; init; } = [];
    public IReadOnlyList<SkillSpecialty> Specialties { get; init; } = [];
    public IReadOnlyList<SkillChain> Chain { get; init; } = [];
    /// <summary>Seconds per skill level like <see cref="Values"/>; 0 is a skill without a cooldown.</summary>
    public IReadOnlyList<decimal> Cooldowns { get; init; } = [0];
    public decimal Cooldown(int level) => At(Cooldowns, level);
    // A level beyond the list keeps its last value.
    private static T At<T>(IReadOnlyList<T> levels, int level) => levels[Math.Clamp(level, 1, levels.Count) - 1];
    public int Mp { get; init; }
    /// <summary>The skill targets its caster.</summary>
    public bool Self { get; init; }
    /// <summary>Metres.</summary>
    public decimal? Range { get; init; }
    public DaevanionText? Weapon { get; init; }
    /// <summary>The game text itself says that cooldown effects do not change this skill.</summary>
    public bool FixedCooldown => Text?.En.Contains("Unaffected by cooldown reduction effects", StringComparison.OrdinalIgnoreCase) == true;
    /// <summary>
    /// The cooldown with the character's signed cooldown stat in percent (-15 is a reduction by 15 %).
    /// An estimate: that the game multiplies the base value with it is not measured.
    /// </summary>
    public decimal? EstimatedCooldown(decimal? percent, int level) => percent is not { } change || change == 0 || Cooldown(level) <= 0 || FixedCooldown
        ? null : Math.Max(0, Cooldown(level) * (100 + change) / 100);
    /// <summary>Some number of the texts is unknown and appears as "?".</summary>
    public bool HasUnknown(int level) => Text is not null && (Values.Any(v => At(v, level) is null) || Specialties.Any(s => s.Text.De.Contains('?') || s.Text.En.Contains('?')));
}

/// <summary>Reads web/skill-planner/data/skill-info.json, which the app shares with the web version.</summary>
public sealed class SkillInfoCatalog(IReadOnlyDictionary<int, SkillInfo> skills)
{
    private static readonly Lazy<SkillInfoCatalog> Embedded = new(() =>
    {
        using var stream = typeof(SkillInfoCatalog).Assembly.GetManifestResourceStream("Soulcrest.SkillInfo.json")!;
        return Read(stream);
    });
    public static SkillInfoCatalog Default => Embedded.Value;
    /// <summary>Skills with a game text.</summary>
    public int Described => skills.Values.Count(s => s.Text is not null);
    public IEnumerable<KeyValuePair<int, SkillInfo>> All => skills;
    public SkillInfo? Get(int skill) => skills.GetValueOrDefault(skill);

    public static SkillInfoCatalog Read(Stream json)
    {
        using var document = JsonDocument.Parse(json);
        return new(document.RootElement.EnumerateObject().ToDictionary(p => int.Parse(p.Name, CultureInfo.InvariantCulture), p => Skill(p.Value)));
    }

    internal static SkillInfo Skill(JsonElement skill)
    {
        JsonElement? Find(string name) => skill.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;
        T[] List<T>(string name, Func<JsonElement, T> read) => Find(name)?.EnumerateArray().Select(read).ToArray() ?? [];
        return new()
        {
            Text = Find("text") is { } text ? Text(text) : null, Values = List("values", v => Levels(v, one => one.GetString())),
            Note = Find("note") is { } note ? Text(note) : null, Tags = List("tags", t => Text(t)),
            Specialties = List("specialties", s => new SkillSpecialty(s[0].GetInt32(), Text(s, 1))),
            Chain = List("chain", c => new SkillChain(Text(c), c[2].GetString())),
            Cooldowns = Levels(Find("cooldowns") ?? skill.GetProperty("cooldown"), one => one.GetDecimal()), Mp = skill.GetProperty("mp").GetInt32(),
            Self = skill.GetProperty("self").GetBoolean(), Range = Find("range")?.GetDecimal(),
            Weapon = Find("weapon") is { } weapon ? Text(weapon) : null
        };
    }

    private static IReadOnlyList<T> Levels<T>(JsonElement value, Func<JsonElement, T> read) =>
        value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Select(read)] : [read(value)];

    internal static DaevanionText Text(JsonElement pair, int start = 0) => new(pair[start].GetString()!, pair[start + 1].GetString()!);
}
