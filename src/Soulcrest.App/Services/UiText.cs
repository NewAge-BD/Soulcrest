using System.Text.Json;
using System.Globalization;

namespace Soulcrest.App.Services;

/// <summary>Application text only; game names and OCR source text are never translated here.</summary>
public static class UiText
{
    private static string _language = "en";
    private static readonly IReadOnlyDictionary<string, string> English = Load();
    private static readonly UiTextTemplate[] Templates = English
        .Where(pair => UiTextTemplate.HasPlaceholder(pair.Key))
        .OrderByDescending(pair => pair.Key.Length)
        .Select(pair => new UiTextTemplate(pair.Key, pair.Value)).ToArray();
    public static string Language
    {
        get => Volatile.Read(ref _language);
        set => Volatile.Write(ref _language, value == "de" ? "de" : "en");
    }
    public static string T(string? text) => T(text, Language);
    /// <summary>For windows with a language of their own, such as overlays in the language of the game.</summary>
    public static string T(string? text, string language)
    {
        if (text is null) return "";
        if (language != "en") return text;
        if (English.TryGetValue(text, out var translated)) return translated;
        foreach (var template in Templates)
        {
            if (template.Translate(text) is { } filled)
                return filled;
        }
        return text;
    }
    public static string F(string format, params object?[] arguments) =>
        string.Format(CultureInfo.GetCultureInfo(Language == "de" ? "de-DE" : "en-US"), T(format), arguments);
    private static IReadOnlyDictionary<string, string> Load()
    {
        using var stream = typeof(UiText).Assembly.GetManifestResourceStream("Soulcrest.App.Localization.en.json")
            ?? throw new InvalidOperationException("Missing UI translations.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}
