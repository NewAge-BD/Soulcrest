using System.Text.Json.Serialization;

namespace Soulcrest.App.Services;

/// <summary>Interactive map, player tracking, navigation and progression targets.</summary>
public sealed partial class AppSettings
{
    public string LastMap { get; set; } = "altgard";

    /// <summary>Last interactive center in native map pixels and Leaflet zoom, independently per map.</summary>
    public Dictionary<string, MapViewport> MapViewports { get; set; } = new(StringComparer.Ordinal);

    /// <summary>User request 2026-10-11: null follows the detected game map; a map id pins the exploration overview.</summary>
    public string? ExplorationPinnedMap { get; set; }

    public int? MapRegionX { get; set; }
    public int? MapRegionY { get; set; }
    public int? MapRegionWidth { get; set; }
    public int? MapRegionHeight { get; set; }

    /// <summary>Settings file of the game that the player has pointed to (user request 2027-01-02); null searches for it.</summary>
    public string? GameSettingsFile { get; set; }

    /// <summary>Where the player marker sits in the marked map area (fractions; the in-game map keeps it there).</summary>
    public double PlayerAnchorX { get; set; } = 0.5;

    public double PlayerAnchorY { get; set; } = 0.5;

    /// <summary>Follow the tracked player by default (user request 2026-10-11); explicit saved choices stay.</summary>
    public bool FollowPlayer { get; set; } = true;

    /// <summary>
    /// Usual zoom of the small map (screen pixels per map unit). Remembered so that a world map that is
    /// already open when tracking starts is not taken for the small map.
    /// </summary>
    public double? MiniMapZoom { get; set; }

    /// <summary>Tracking is enabled by default (user request 2026-10-11); resume after minimap setup and remember explicit choices.</summary>
    public bool MapTrackingActive { get; set; } = true;

    /// <summary>Lines to the marked targets over the in-game map (RouteOverlayForm).</summary>
    public bool ShowRoutesInGame { get; set; } = true;

    /// <summary>Pet symbols with level and souls on the in-game map (RouteOverlayForm).</summary>
    public bool ShowPetsInGame { get; set; } = true;

    /// <summary>Resources and hidden cubes shown in the map legend also on the in-game map (RouteOverlayForm).</summary>
    public bool ShowResourcesInGame { get; set; } = true;

    /// <summary>
    /// Maps (ids) whose guards get a red danger circle on the in-game map: the guards at the Kibelisks
    /// (&lt;Dawn Legion&gt; Guard, &lt;Vigilante Group&gt; Guard) kill players of the other faction with one hit
    /// (user request 2026-10-07). Off by default; chosen per map (Altgard, Verteron).
    /// </summary>
    public string[] GuardZoneMaps { get; set; } = [];

    /// <summary>Radius of a guard's danger circle in game metres (user decision 2026-10-07: 40 m, adjustable).</summary>
    public int GuardRadiusMeters { get; set; } = 40;

    /// <summary>
    /// Legend selection of the interactive map per map id: shown categories as "Group/Name" (names stay
    /// when the data package is rebuilt, indices do not). Replaced as a whole on every change, so the
    /// in-game overlay can read it from another thread.
    /// </summary>
    public Dictionary<string, string[]> MapCategories { get; set; } = [];

    /// <summary>
    /// Resource kinds hidden in the legend per map id, as "Group/Category/Kind" (Gem: Ruby hidden while
    /// Sapphire and Diamond stay). Replaced as a whole on every change, like <see cref="MapCategories"/>.
    /// </summary>
    public Dictionary<string, string[]> MapHiddenKinds { get; set; } = [];

    /// <summary>Independent per-map legend selection for the in-game minimap; missing entries retain legacy choices.</summary>
    public Dictionary<string, MapLayerSelection> MapMinimapLayers { get; set; } = [];

    /// <summary>Independent per-map legend selection for the in-game world map; an empty selection hides all base symbols.</summary>
    public Dictionary<string, MapLayerSelection> MapWorldmapLayers { get; set; } = [];

    public ResourceMapSelection ResourceMapDefaultSelection { get; set; } = ResourceMapSelection.Default;
    public bool ResourceMapDontShowAgain { get; set; }
    public int[] TargetedResourceMapItems { get; set; } = [];

    /// <summary>Player tracking rests in instances without a world map and comes back by itself (saves power).</summary>
    public bool PauseTrackingInInstances { get; set; } = true;

    /// <summary>Progression mode: always lead to the nearest pet below <see cref="ProgressionGoal"/> souls.</summary>
    public bool ProgressionEnabled { get; set; }

    private int? _targetArrivalRadius, _legacyArrivalRadius;

    /// <summary>Radius for advancing navigation stops; never changes game exploration progress.</summary>
    public int TargetArrivalRadius
    {
        get => _targetArrivalRadius ?? _legacyArrivalRadius ?? 15;
        set => _targetArrivalRadius = value;
    }

    /// <summary>Read old preferences once; new saves contain only TargetArrivalRadius.</summary>
    [JsonPropertyName("ExplorationCompletionRadius")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LegacyArrivalRadius
    {
        get => null;
        set => _legacyArrivalRadius = value;
    }

    /// <summary>Before revision 3 the only progression choice; read once to fill <see cref="ProgressionKinds"/>.</summary>
    public string ProgressionMode { get; set; } = "pets";

    /// <summary>
    /// What the progression mode leads to, any combination of "pets", "dungeon" and "stronghold" (user request
    /// 2026-10-10: several at once). The nearest open target of the chosen kinds is next.
    /// </summary>
    public string[] ProgressionKinds { get; set; } = ["pets"];

    /// <summary>User request 2026-10-24: only these genera are eligible for automatic pet progression targets.</summary>
    public string[] ProgressionPetGenera { get; set; } = ["cogni", "natura", "varian", "fera"];

    /// <summary>Catalog labels use title case; special and unknown genera are never automatic progression targets.</summary>
    public bool ProgressionIncludesGenus(string genus) => genus?.ToLowerInvariant() is "cogni" or "natura" or "varian" or "fera"
        && (ProgressionPetGenera is null || ProgressionPetGenera.Contains(genus, StringComparer.OrdinalIgnoreCase));

    /// <summary>Pets: true = the pet missing the fewest souls to finish its level, false = up to <see cref="ProgressionGoal"/>.</summary>
    public bool ProgressionPetsClosest { get; set; }

    /// <summary>Prefer the most source-monster spawns on this map, then its densest 200-metre pet-symbol area (user request 2026-10-20).</summary>
    public bool ProgressionPetsHighestDensity { get; set; }

    public bool ProgressionIncludes(string kind) => ProgressionKinds.Contains(kind, StringComparer.Ordinal);

    /// <summary>Total souls a pet should reach: 5 (unlocked), 30 (level 2) or 105 (max).</summary>
    public int ProgressionGoal { get; set; } = 5;

    /// <summary>Pets of these levels are hidden on the map and in the in-game map overlay (3 = finished).</summary>
    public bool HideLevel1 { get; set; }

    public bool HideLevel2 { get; set; }
    public bool HideLevel3 { get; set; }

    /// <summary>Show only pets found on no other map than the one shown (map and in-game map overlay).</summary>
    public bool ExclusivePetsOnly { get; set; }

    public bool HidesLevel(int level) => level switch
    {
        1 => HideLevel1,
        2 => HideLevel2,
        >= 3 => HideLevel3,
        _ => false,
    };

    /// <summary>Screen area of the in-game map for player tracking (docs/MAP_TRACKING.md).</summary>
    public Rectangle? MapRegion
    {
        get => MapRegionX is { } x && MapRegionY is { } y && MapRegionWidth is { } w && MapRegionHeight is { } h && w > 0 && h > 0
            ? new Rectangle(x, y, w, h) : null;
        set
        {
            MapRegionX = value?.X;
            MapRegionY = value?.Y;
            MapRegionWidth = value?.Width;
            MapRegionHeight = value?.Height;
        }
    }
}
