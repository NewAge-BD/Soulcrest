using System.Buffers.Binary;
using System.Text.Json;

namespace Soulcrest.App.Services;

/// <summary>Minimap element of the game's "Edit HUD" layout, in HUD units and relative to its own screen anchor.</summary>
public sealed record GameHudElement(int HorizontalAnchor, int VerticalAnchor, double OffsetX, double OffsetY, double Width, double Height, bool Hidden);

/// <summary>How the last look at the game's settings file ended. WrongFile: the chosen file has another name and was not opened.</summary>
public enum GameHudFileState { Missing, Unreadable, Read, WrongFile }

public sealed record GameHudReading(GameHudSettings? Game, GameHudFileState State);

/// <summary>
/// What Soulcrest needs from the game's own device settings file: the UI size and the minimap place of each character.
/// User decision 2027-01-01: read this one file, only when Soulcrest starts and on "Refresh Game Settings" (docs/SAFETY.md).
/// It is opened for reading only; every other value in it is skipped.
/// </summary>
public sealed record GameHudSettings(int? UiSizeStep, IReadOnlyDictionary<long, GameHudElement> Minimaps)
{
    internal const int MaximumBytes = 4 * 1024 * 1024;
    private const int MaximumCharacters = 512;
    // The title row with the area name belongs to the minimap element, the map starts below it.
    // Measured on a 2560×1440 picture: 33 px at 0.8 pixels per unit (live-2026-10-03-screen.png).
    private const double TitleUnits = 41.25;
    private const int SmallestMap = 60;

    /// <summary>The only game file Soulcrest opens, also when the player points to it.</summary>
    public const string FileName = "DeviceSetting_V2.dat";

    /// <summary>The game keeps its save folders here: Saved_Steam with Steam, Saved_Global with the Purple launcher.</summary>
    public static string SearchFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AION2");

    /// <summary>
    /// Place of the minimap in a HUD that was never edited, as the game's own interface defines it. It fits a user picture of
    /// 2026-10-03 to the pixel on all four sides (live-2026-10-03-screen.png).
    /// </summary>
    internal static readonly GameHudElement DefaultMinimap = new(3, 1, -33, 115, 392, 302, Hidden: false);

    /// <summary>The characters in the file were all understood, so one that is not listed has never edited its HUD.</summary>
    public bool ListsEveryCharacter { get; init; }

    /// <summary>Screen pixels per HUD unit in a window of 1440 lines; null for a step the game does not offer (docs/UI_SCALE.md).</summary>
    public static double? PixelsPerUnit(int? step) => step switch { -2 => .75, -1 => .8, 0 => .85, 1 => .9, 2 => 1, _ => null };

    /// <summary>The same size as measured on pictures so far (docs/UI_SCALE.md): 0.9375, 1, 1.0625, 1.125 or 1.25.</summary>
    public double? UiScale => PixelsPerUnit(UiSizeStep) / .8;

    /// <summary>Screen area of the minimap picture, without its title row, for the given game window.</summary>
    public Rectangle? MinimapArea(long characterId, Rectangle window) => Minimaps.TryGetValue(characterId, out var map) ? Area(map, window) : null;

    /// <summary>The same for a character that the file does not list. Null when the file leaves open whether it has its own layout.</summary>
    public Rectangle? DefaultMinimapArea(long characterId, Rectangle window) =>
        ListsEveryCharacter && !Minimaps.ContainsKey(characterId) ? Area(DefaultMinimap, window) : null;

    private Rectangle? Area(GameHudElement map, Rectangle window)
    {
        if (PixelsPerUnit(UiSizeStep) is not { } size || !IsKnownWindow(window.Size)) return null;
        var scale = size * window.Height / 1440;
        var (width, height) = (map.Width * scale, map.Height * scale);
        if (Start(map.HorizontalAnchor, window.Width, width, map.OffsetX * scale) is not { } left
            || Start(map.VerticalAnchor, window.Height, height, map.OffsetY * scale) is not { } top) return null;
        var title = TitleUnits * scale;
        var area = Rectangle.FromLTRB((int)Math.Round(window.X + left), (int)Math.Round(window.Y + top + title),
            (int)Math.Round(window.X + left + width), (int)Math.Round(window.Y + top + height));
        area.Intersect(window);
        return area.Width >= SmallestMap && area.Height >= SmallestMap ? area : null;
    }

    /// <summary>
    /// The HUD grows with the window height between 1080 and 2160 lines. How the game treats other heights and windows
    /// narrower than 16:9 is not proven; such windows keep the marked area. <see cref="GameHudService"/> also leaves out
    /// windows with a title bar, which the size alone shows only at 16:9.
    /// </summary>
    internal static bool IsKnownWindow(Size window) => window.Height is >= 1078 and <= 2162 && window.Width >= window.Height * 1.765;

    // Unreal alignment: 1 left or top, 2 centre, 3 right or bottom.
    private static double? Start(int anchor, double window, double size, double offset) => anchor switch
    {
        1 => offset,
        2 => (window - size) / 2 + offset,
        3 => window - size + offset,
        _ => null,
    };

    /// <summary>
    /// The file chosen by the player while it exists, otherwise the newest readable one of all save folders: with several clients
    /// installed the one played last counts.
    /// </summary>
    public static GameHudReading Read(string? chosen, string searchFolder)
    {
        var files = IsSettingsFile(chosen) && File.Exists(chosen) ? [chosen!] : Find(searchFolder);
        var game = files.OrderByDescending(File.GetLastWriteTimeUtc).Select(Load).FirstOrDefault(game => game is not null);
        return new(game, game is not null ? GameHudFileState.Read : files.Count > 0 ? GameHudFileState.Unreadable : GameHudFileState.Missing);
    }

    internal static bool IsSettingsFile(string? path) => string.Equals(Path.GetFileName(path), FileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Looks only for the one file at its fixed place in every folder whose name starts with Saved; opens nothing.</summary>
    internal static IReadOnlyList<string> Find(string searchFolder)
    {
        try
        {
            return Directory.Exists(searchFolder) ? Directory.EnumerateDirectories(searchFolder, "Saved*")
                .Select(folder => Path.Combine(folder, "PersistentDownloadDir", "UserSetting", FileName)).Where(File.Exists).ToArray() : [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return []; }
    }

    /// <summary>Reads the file once, without locking it for the game. Null when it is missing, unreadable or of another format.</summary>
    public static GameHudSettings? Load(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length is < 16 or > MaximumBytes) return null;
            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            return Parse(data);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Length-prefixed JSON blocks: device settings, one empty block, then one block per character id. The whole file is
    /// masked with four repeating bytes, which follow from the constant start of the first JSON block.
    /// </summary>
    internal static GameHudSettings? Parse(ReadOnlySpan<byte> file)
    {
        if (file.Length < 16) return null;
        var data = new byte[file.Length];
        ReadOnlySpan<byte> start = "{\r\n\t"u8;
        for (var i = 0; i < data.Length; i++) data[i] = (byte)(file[i] ^ file[4 + i % 4] ^ start[i % 4]);

        var at = 0;
        if (Block(data, ref at) is not { Length: > 0 } device || Json(device) is not { } settings) return null;
        int? step;
        using (settings)
        {
            if (settings.RootElement.ValueKind != JsonValueKind.Object || !settings.RootElement.TryGetProperty("Version", out _)) return null;
            step = Integer(settings.RootElement, "UIScale_PC");
        }
        var minimaps = new Dictionary<long, GameHudElement>();
        // The UI size stays usable when only the character part has changed.
        if (Block(data, ref at) is null || Number(data, ref at) is not (>= 0 and <= MaximumCharacters and var count)) return new(step, minimaps);
        var complete = true;
        for (var i = 0; i < count; i++)
        {
            if (data.Length - at < 8) { complete = false; break; }
            var character = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(at));
            at += 8;
            if (Block(data, ref at) is not { } block) { complete = false; break; }
            if (character <= 0 || block.Length == 0 || Json(block) is not { } layout) { complete = false; continue; }
            using (layout)
            {
                if (Minimap(layout.RootElement) is { } minimap) minimaps[character] = minimap;
                else complete = false;
            }
        }
        return new(step, minimaps) { ListsEveryCharacter = complete };
    }

    /// <summary>The game writes only what was changed: without an entry its own place counts. Null for a form that is not known.</summary>
    private static GameHudElement? Minimap(JsonElement character)
    {
        if (character.ValueKind != JsonValueKind.Object) return null;
        if (!character.TryGetProperty("HudEditPreset", out var presets)) return DefaultMinimap;
        if (presets.ValueKind != JsonValueKind.Array) return null;
        var selected = character.TryGetProperty("HudEditPresetIndex", out _) ? Integer(character, "HudEditPresetIndex") : 0;
        if (selected is not { } index || index < 0 || index >= presets.GetArrayLength()) return null;
        var preset = presets[index];
        if (preset.ValueKind != JsonValueKind.Object || !preset.TryGetProperty("Edit", out var edit) || edit.ValueKind != JsonValueKind.Object) return null;
        if (!edit.TryGetProperty("Minimap", out var map)) return DefaultMinimap;
        if (map.ValueKind != JsonValueKind.Object) return null;
        // Only the unscaled form is known. Another size step would need its own factor.
        if (map.TryGetProperty("SizeStep", out _) && Integer(map, "SizeStep") != 0) return null;
        if (Integer(map, "HA") is not { } horizontal || Integer(map, "VA") is not { } vertical
            || Value(map, "HO") is not { } x || Value(map, "VO") is not { } y
            || !map.TryGetProperty("Size", out var size) || size.ValueKind != JsonValueKind.Array || size.GetArrayLength() != 2
            || Finite(size[0]) is not (> 0 and var width) || Finite(size[1]) is not (> 0 and var height)) return null;
        return new(horizontal, vertical, x, y, width, height, map.TryGetProperty("Hide", out var hide) && hide.ValueKind == JsonValueKind.True);
    }

    private static int? Integer(JsonElement owner, string name) =>
        owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static double? Value(JsonElement owner, string name) => owner.TryGetProperty(name, out var value) ? Finite(value) : null;

    private static double? Finite(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) && Math.Abs(number) < 100_000 ? number : null;

    private static int? Number(byte[] data, ref int at)
    {
        if (data.Length - at < 4) return null;
        var value = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));
        at += 4;
        return value;
    }

    private static ReadOnlyMemory<byte>? Block(byte[] data, ref int at)
    {
        if (Number(data, ref at) is not (>= 0 and var length) || length > data.Length - at) return null;
        var block = data.AsMemory(at, length);
        at += length;
        return block;
    }

    private static JsonDocument? Json(ReadOnlyMemory<byte> block)
    {
        var length = block.Length;
        while (length > 0 && block.Span[length - 1] == 0) length--;
        try { return JsonDocument.Parse(block[..length]); }
        catch (JsonException) { return null; }
    }
}
