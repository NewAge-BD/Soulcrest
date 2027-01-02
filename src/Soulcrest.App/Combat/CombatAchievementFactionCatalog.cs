using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;
using Soulcrest.App.Services;

namespace Soulcrest.App.Combat;

public enum CombatAchievementFaction { Unknown, All, Asmodian, Elyos }

/// <summary>
/// Reference metadata for faction selection in the achievement browser only. This catalogue
/// never establishes availability, ownership, progress, completion, claims or tracking scope.
/// Unknown definitions remain visible for every faction.
/// </summary>
public sealed class CombatAchievementFactionCatalog
{
    private const int MaximumJsonCharacters = 4 * 1024 * 1024;
    private const int MaximumFamilies = 50000;
    private const int MaximumStages = 100000;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly Lazy<CombatAchievementFactionCatalog> Embedded = new(LoadEmbedded);
    private readonly FrozenDictionary<int, CombatAchievementFaction> _families;

    public static CombatAchievementFactionCatalog Default => Embedded.Value;
    public int MetadataBuild { get; }

    private CombatAchievementFactionCatalog(int metadataBuild, Dictionary<int, CombatAchievementFaction> families)
    {
        MetadataBuild = metadataBuild;
        _families = families.ToFrozenDictionary();
    }

    public CombatAchievementFaction FindFamily(int achievementId) =>
        _families.GetValueOrDefault(achievementId, CombatAchievementFaction.Unknown);

    public bool IncludesFamily(int achievementId, string? faction) => Includes(FindFamily(achievementId), faction);

    private static bool Includes(CombatAchievementFaction definition, string? faction) => faction switch
    {
        Factions.Elyos => definition != CombatAchievementFaction.Asmodian,
        Factions.Asmodian => definition != CombatAchievementFaction.Elyos,
        _ => true
    };

    internal static CombatAchievementFactionCatalog FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaximumJsonCharacters)
            throw new InvalidDataException("Achievement faction metadata exceeds the size limit.");
        try
        {
            var file = JsonSerializer.Deserialize<CatalogFile>(json, Options);
            if (file is not { Schema: 1, MetadataBuild: > 0, ReferenceOnly: true,
                Families: { Length: > 0 and <= MaximumFamilies } })
                throw new InvalidDataException("Unsupported achievement faction metadata.");
            var families = new Dictionary<int, CombatAchievementFaction>();
            var stageIds = new HashSet<int>();
            foreach (var row in file.Families)
            {
                if (row is null || row.Id <= 0 || families.ContainsKey(row.Id)
                    || row.StageIds is not { Length: > 0 and <= 10000 })
                    throw new InvalidDataException("Invalid or duplicate achievement faction definition.");
                families.Add(row.Id, row.Faction switch
                {
                    "Unknown" => CombatAchievementFaction.Unknown,
                    "All" => CombatAchievementFaction.All,
                    "Asmodian" => CombatAchievementFaction.Asmodian,
                    "Elyos" => CombatAchievementFaction.Elyos,
                    _ => throw new InvalidDataException("Unknown achievement faction metadata value.")
                });
                foreach (var stageId in row.StageIds)
                    if (stageId <= 0 || !stageIds.Add(stageId) || stageIds.Count > MaximumStages)
                        throw new InvalidDataException("Invalid or duplicate achievement faction stage.");
            }
            return new(file.MetadataBuild, families);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid achievement faction metadata.", error);
        }
    }

    private static CombatAchievementFactionCatalog LoadEmbedded()
    {
        using var stream = typeof(CombatAchievementFactionCatalog).Assembly
            .GetManifestResourceStream("Soulcrest.CombatAchievementFactions.json")
            ?? throw new InvalidDataException("Missing achievement faction metadata.");
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }

    private sealed record CatalogFile
    {
        public required int Schema { get; init; }
        public required int MetadataBuild { get; init; }
        public required bool ReferenceOnly { get; init; }
        public required FamilyRow?[] Families { get; init; }
    }

    private sealed record FamilyRow
    {
        public required int Id { get; init; }
        public required string Faction { get; init; }
        public required int[] StageIds { get; init; }
    }
}
