using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Soulcrest.App.Services;

/// <summary>
/// Everything the user can choose, stored as one file. Each area has its own part; a value keeps its name in the file forever.
/// Lists and dictionaries are replaced as a whole and never edited: other threads read them while they change.
/// </summary>
public sealed partial class AppSettings
{
    private static readonly FieldInfo[] Fields = typeof(AppSettings).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    /// <summary>The same values with the same lists.</summary>
    internal AppSettings Copy() => (AppSettings)MemberwiseClone();
    internal void TakeOver(AppSettings other)
    {
        foreach (var field in Fields) field.SetValue(this, field.GetValue(other));
    }

    public string NameLanguage { get; set; } = "en";
    public string UiLanguage { get; set; } = "";

    /// <summary>User request 2026-11-11: app appearance is independent of all in-game overlay themes.</summary>
    public string AppTheme { get; set; } = AppThemeDefinition.DefaultId;

    public bool AutoOcrLanguage { get; set; } = true;
    public string OcrLanguage { get; set; } = "en-US";
    public string? DetectedGameLanguage { get; set; }

    /// <summary>Look for a new version on GitHub after every start (UpdateService).</summary>
    public bool CheckUpdatesOnStart { get; set; } = true;

    public int? MainX { get; set; }
    public int? MainY { get; set; }
    public int? MainWidth { get; set; }
    public int? MainHeight { get; set; }
    public bool MainWindowMaximized { get; set; }

    /// <summary>Position and size of the Soulcrest window (restored on the next start).</summary>
    [JsonIgnore]
    public Rectangle? MainWindowBounds
    {
        get => MainX is { } x && MainY is { } y && MainWidth is { } w && MainHeight is { } h && w > 0 && h > 0 ? new Rectangle(x, y, w, h) : null;
        set
        {
            MainX = value?.X;
            MainY = value?.Y;
            MainWidth = value?.Width;
            MainHeight = value?.Height;
        }
    }

    /// <summary>The player's faction (<see cref="Factions"/>), chosen in the setup; sets <see cref="GuardZoneMaps"/>.</summary>
    public string? Faction { get; set; }

    /// <summary>
    /// One-time adjustments of saved settings (1: arrival radius default 40 → 15, 2026-10-05;
    /// 2: existing installations count the first-start tutorial as seen, 2026-10-07;
    /// 3: the single progression mode becomes a selection of kinds, 2026-10-10;
    /// 4: notification banners inherit their former shared HUD position and scale, 2026-10-12).
    /// </summary>
    public int SettingsRevision { get; set; }

    /// <summary>The first-start tutorial (minimap) was closed.</summary>
    public bool TutorialDone { get; set; }

    /// <summary>
    /// Values this version does not know: retired windows or a newer build sharing the same file. Saving keeps them,
    /// because the tester switches between versions.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherValues { get; set; }
}
