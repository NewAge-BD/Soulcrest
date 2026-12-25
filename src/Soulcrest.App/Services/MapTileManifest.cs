using System.Text.Json;
using System.Text.RegularExpressions;

namespace Soulcrest.App.Services;

/// <summary>Validated offline map definitions and tile paths from the local map manifest. No download or navigation state.</summary>
public static class MapTileManifest
{
    public sealed record MapDefinition(string Id, string Label, string Tiles, int Size, int RefZoom,
        int TileSize, int MinNativeZoom, int MaxNativeZoom);

    private const int MaxManifestBytes = 1024 * 1024;

    public static IReadOnlyDictionary<string, MapDefinition> Load(string? directory)
    {
        if (!LocalDirectory(directory, out var root)) return new Dictionary<string, MapDefinition>();
        try
        {
            var path = Path.Combine(root, "manifest.json");
            if (!File.Exists(path) || new FileInfo(path).Length > MaxManifestBytes) return new Dictionary<string, MapDefinition>();
            return ParseManifest(File.ReadAllText(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return new Dictionary<string, MapDefinition>(); }
    }

    public static IReadOnlyDictionary<string, MapDefinition> ParseManifest(string json)
    {
        var result = new Dictionary<string, MapDefinition>(StringComparer.Ordinal);
        if (json.Length > MaxManifestBytes) return result;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("maps", out var maps) || maps.ValueKind != JsonValueKind.Array) return result;
            var duplicateIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in maps.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object) continue;
                var id = String(row, "id"); var tiles = String(row, "tiles");
                var size = Integer(row, "size"); var reference = Integer(row, "refZoom");
                var tileSize = OptionalInteger(row, "tileSize", 256);
                var min = OptionalInteger(row, "minNativeZoom", 0); var max = Integer(row, "maxNativeZoom");
                if (id is null || tiles is null || size is null || reference is null || max is null || tileSize is null || min is null) continue;
                var definition = new MapDefinition(id, String(row, "label") ?? id, tiles, size.Value,
                    reference.Value, tileSize.Value, min.Value, max.Value);
                if (!Valid(definition)) continue;
                if (!result.TryAdd(id, definition)) duplicateIds.Add(id);
            }
            foreach (var id in duplicateIds) result.Remove(id);
        }
        catch (JsonException) { result.Clear(); }
        return result;
    }

    /// <summary>Resolves only the validated relative paths emitted by the manifest, below the product mapdata folder.</summary>
    public static bool TileExists(string directory, string relativePath)
    {
        if (!SafeRelativePath(relativePath) || !LocalDirectory(directory, out var localRoot)) return false;
        try
        {
            var root = localRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return false; }
    }

    private static bool Valid(MapDefinition map) => !string.IsNullOrWhiteSpace(map.Id) && map.Id.Length <= 128
        && map.Size is > 0 and <= 1048576 && map.RefZoom is >= 0 and <= 20
        && map.MinNativeZoom >= 0 && map.MaxNativeZoom >= map.MinNativeZoom && map.MaxNativeZoom <= 20
        && map.TileSize is 256 or 512
        && map.Size / (map.TileSize * Math.Pow(2, map.RefZoom - map.MaxNativeZoom)) <= 65536
        && SafeTemplate(map.Tiles);

    private static bool SafeTemplate(string path) => path.Count(character => character == '{') == 3
        && path.Count(character => character == '}') == 3 && path.Contains("{z}", StringComparison.Ordinal)
        && path.Contains("{x}", StringComparison.Ordinal) && path.Contains("{y}", StringComparison.Ordinal)
        && SafeRelativePath(path.Replace("{z}", "0", StringComparison.Ordinal).Replace("{x}", "0", StringComparison.Ordinal).Replace("{y}", "0", StringComparison.Ordinal));

    private static bool SafeRelativePath(string path) => path.Length <= 240 && !path.Contains("..", StringComparison.Ordinal)
        && Regex.IsMatch(path, @"\A[A-Za-z0-9_-]+(?:/[A-Za-z0-9_-]+)*\.(?:webp|png|jpg|jpeg)\z", RegexOptions.CultureInvariant);
    private static string? String(JsonElement row, string key) => row.TryGetProperty(key, out var value)
        && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static int? Integer(JsonElement row, string key) => row.TryGetProperty(key, out var value)
        && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
    private static int? OptionalInteger(JsonElement row, string key, int fallback) => row.TryGetProperty(key, out _)
        ? Integer(row, key) : fallback;
    private static bool LocalDirectory(string? directory, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(directory)) return false;
        try
        {
            var path = Path.GetFullPath(directory);
            if (path.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network) return false;
            fullPath = path;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return false; }
    }
}
