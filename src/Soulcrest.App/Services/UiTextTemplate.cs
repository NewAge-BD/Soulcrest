using System.Text.RegularExpressions;

namespace Soulcrest.App.Services;

/// <summary>
/// Recognizes a formatted text by its template ("{0} Karten") and moves the values into the translation.
/// Same result as the regex ^literal(.*?)literal(.*?)…$, but linear and without an automaton per template:
/// the former NonBacktracking expressions held about 290 MB for 426 templates (measured 2026-12-22).
/// </summary>
internal sealed class UiTextTemplate
{
    private static readonly Regex Placeholder = new(@"\{(\d+)\}", RegexOptions.CultureInvariant);
    private readonly string[] _literals; // one more than placeholders: before, between and after them
    private readonly string[] _names;
    private readonly string _translation;

    public UiTextTemplate(string template, string translation)
    {
        var placeholders = Placeholder.Matches(template);
        if (placeholders.Count == 0) throw new ArgumentException("Template without placeholder.", nameof(template));
        _translation = translation;
        _names = placeholders.Select(match => match.Groups[1].Value).ToArray();
        _literals = new string[placeholders.Count + 1];
        var start = 0;
        for (var i = 0; i < placeholders.Count; i++)
        {
            _literals[i] = template[start..placeholders[i].Index];
            start = placeholders[i].Index + placeholders[i].Length;
        }
        _literals[^1] = template[start..];
    }

    public static bool HasPlaceholder(string text) => Placeholder.IsMatch(text);

    /// <summary>The translation with the values of the text, or null when the text has another form.</summary>
    public string? Translate(string text)
    {
        if (!text.StartsWith(_literals[0], StringComparison.Ordinal)) return null;
        var last = _literals[^1];
        // As "$": the end of the text or the position before one final line break, the earlier one first.
        var beforeBreak = text.EndsWith('\n') && text.AsSpan(0, text.Length - 1).EndsWith(last, StringComparison.Ordinal)
            ? text.Length - 1 - last.Length : -1;
        var atEnd = text.EndsWith(last, StringComparison.Ordinal) ? text.Length - last.Length : -1;
        if (beforeBreak < 0 && atEnd < 0) return null;

        var values = new Dictionary<string, string>(_names.Length, StringComparer.Ordinal);
        var position = _literals[0].Length;
        for (var i = 0; i < _names.Length - 1; i++)
        {
            // The earliest place of each literal leaves the most text for the rest, so no retry is needed.
            var next = text.IndexOf(_literals[i + 1], position, StringComparison.Ordinal);
            if (next < 0) return null;
            values[_names[i]] = text[position..next]; // a repeated placeholder keeps its last value
            position = next + _literals[i + 1].Length;
        }
        var end = beforeBreak >= position ? beforeBreak : atEnd;
        if (end < position) return null;
        values[_names[^1]] = text[position..end];
        return Placeholder.Replace(_translation, match => values.GetValueOrDefault(match.Groups[1].Value, ""));
    }
}
