using System.Text.Json;
using System.Text.RegularExpressions;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class UiTextTemplateTests
{
    private static readonly string[] Values = ["", "12", "Altgard", "a b", "{0}", "·", "x\ny", "1,5 %", " von ", ": "];

    /// <summary>The expression used before 2026-12-22 (without the memory-hungry engine) is the reference.</summary>
    private static string? Expected(string template, string translation, string text)
    {
        var match = Regex.Match(text, "^" + Regex.Replace(Regex.Escape(template), @"\\\{(\d+)\}",
            m => "(?<p" + m.Groups[1].Value + ">.*?)") + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        return match.Success ? Regex.Replace(translation, @"\{(\d+)\}", m => match.Groups["p" + m.Groups[1].Value].Value) : null;
    }

    [Fact]
    public void EveryShippedTemplateTranslatesExactlyAsTheFormerExpression()
    {
        using var stream = typeof(UiText).Assembly.GetManifestResourceStream("Soulcrest.App.Localization.en.json")!;
        var templates = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!
            .Where(pair => UiTextTemplate.HasPlaceholder(pair.Key)).ToArray();
        Assert.True(templates.Length > 400);
        for (var t = 0; t < templates.Length; t++)
        {
            var (template, translation) = templates[t];
            var candidate = new UiTextTemplate(template, translation);
            for (var shift = 0; shift < Values.Length; shift++)
            {
                var next = shift;
                var filled = Regex.Replace(template, @"\{\d+\}", _ => Values[next++ % Values.Length]);
                foreach (var text in new[] { filled, filled + "\n", filled + "\n\n", filled + "!", "!" + filled,
                             filled.Length > 0 ? filled[..^1] : "", filled + filled })
                    Assert.Equal(Expected(template, translation, text), candidate.Translate(text));
            }
            // Another template's text must be refused or accepted exactly as before, too.
            var other = templates[(t + 1) % templates.Length].Key;
            Assert.Equal(Expected(template, translation, other), candidate.Translate(other));
        }
    }

    [Theory]
    [InlineData("{0} von {1}", "{1} / {0}", "3 von 4", "4 / 3")]
    [InlineData("{0}{1}", "[{0}|{1}]", "ab", "[|ab]")]
    [InlineData("{0}-{0}", "{0}", "a-b", "b")]
    [InlineData("{0} a", "{0} {5}", "x a", "x ")]
    [InlineData("{0}", "<{0}>", "x\n", "<x>")]
    [InlineData("a{0}a", "{0}", "a", null)]
    [InlineData("ab{0}bc", "{0}", "abc", null)]
    public void EdgeCasesMatchTheFormerExpression(string template, string translation, string text, string? expected)
    {
        Assert.Equal(expected, Expected(template, translation, text));
        Assert.Equal(expected, new UiTextTemplate(template, translation).Translate(text));
    }

    [Fact]
    public void LongUnmatchedTextStaysCheap()
    {
        var template = new UiTextTemplate("{0} a {1} a {2} a {3} a {4} ende", "{0}");
        Assert.Null(template.Translate(string.Concat(Enumerable.Repeat("x a ", 100_000))));
    }
}
