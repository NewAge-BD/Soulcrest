using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Soulcrest.App.Components;

/// <summary>Where wings come from; never evidence of availability, possession or completion.</summary>
public sealed class CombatWingOriginCatalog
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly FrozenSet<string> Kinds = new[]
    {
        "SubstanceMorph", "HiddenCube", "Gathering", "TradeShop", "Quest", "Ascension", "ClosetShop", "ItemBox"
    }.ToFrozenSet(StringComparer.Ordinal);
    private static readonly Lazy<CombatWingOriginCatalog> Embedded = new(LoadEmbedded);
    private readonly FrozenDictionary<int, CombatWingOrigin> _wings;

    public static CombatWingOriginCatalog Default => Embedded.Value;
    public int MetadataBuild { get; }
    public IReadOnlyDictionary<int, CombatWingOrigin> Wings => _wings;
    public CombatWingOrigin? Find(int id) => _wings.GetValueOrDefault(id);

    private CombatWingOriginCatalog(int build, IEnumerable<CombatWingOrigin> wings)
    {
        var entries = new Dictionary<int, CombatWingOrigin>();
        foreach (var wing in wings)
        {
            if (wing is null || wing.Id <= 0 || wing.Routes is null || wing.Routes.Any(route => !Valid(route)))
                throw new InvalidDataException("Invalid Wing origin.");
            var copy = wing with
            {
                Routes = Array.AsReadOnly(wing.Routes.Select(route => route with { Materials = Array.AsReadOnly(route.Materials.ToArray()) }).ToArray())
            };
            if (!entries.TryAdd(copy.Id, copy)) throw new InvalidDataException("Duplicate Wing origin.");
        }
        MetadataBuild = build;
        _wings = entries.ToFrozenDictionary();
    }

    internal static CombatWingOriginCatalog FromJson(string json)
    {
        try
        {
            var file = JsonSerializer.Deserialize<CatalogFile>(json, Options);
            if (file is not { Schema: 1, MetadataBuild: > 0, ReferenceOnly: true,
                DoesNotEstablishAvailabilityOwnershipOrCompletion: true, Wings: not null })
                throw new InvalidDataException("Unsupported Wing origin schema.");
            return new(file.MetadataBuild, file.Wings);
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid Wing origin metadata.", error); }
    }

    private static bool Valid(CombatWingRoute? route) => route is { Materials: not null } && Kinds.Contains(route.Kind)
        && ValidText(route.NameDe) && ValidText(route.NameEn)
        && (route.DetailDe is null) == (route.DetailEn is null)
        && (route.DetailDe is null || ValidText(route.DetailDe) && ValidText(route.DetailEn))
        && (route.Kind == "TradeShop"
            ? route.Price is > 0 && ValidText(route.CurrencyDe) && ValidText(route.CurrencyEn)
            : route is { Price: null, CurrencyDe: null, CurrencyEn: null })
        && (route.Kind is "SubstanceMorph" or "Gathering") == route.Materials.Count > 0
        && route.Materials.All(material => material is { ItemId: > 0, Count: > 0 } && ValidText(material.NameDe) && ValidText(material.NameEn));

    private static bool ValidText(string? value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() && value.Length <= 512
        && !value.Any(character => char.IsControl(character) || character is '<' or '>' or '\uFFFD');

    private static CombatWingOriginCatalog LoadEmbedded()
    {
        using var stream = typeof(CombatWingOriginCatalog).Assembly.GetManifestResourceStream("Soulcrest.CombatWingOrigins.json")
            ?? throw new InvalidDataException("Missing Wing origin metadata.");
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }

    private sealed record CatalogFile
    {
        public required int Schema { get; init; }
        public required int MetadataBuild { get; init; }
        public required bool ReferenceOnly { get; init; }
        public required bool DoesNotEstablishAvailabilityOwnershipOrCompletion { get; init; }
        public required CombatWingOrigin[] Wings { get; init; }
    }
}

public sealed record CombatWingOrigin(int Id, IReadOnlyList<CombatWingRoute> Routes);

public sealed record CombatWingRoute(string Kind, string NameDe, string NameEn, string? DetailDe, string? DetailEn,
    int? Price, string? CurrencyDe, string? CurrencyEn, IReadOnlyList<CombatWingMaterial> Materials);

public sealed record CombatWingMaterial(int ItemId, string NameDe, string NameEn, int Count);
