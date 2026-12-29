using System.Globalization;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Components;

/// <summary>One total above a collection.</summary>
public sealed record CombatScoreSummaryItem(string Key, string Label, CombatScoreShare? Share, bool Gain, params string[] Notes);

/// <summary>One wording for every estimated combat score share.</summary>
public static class CombatScoreShareText
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE"), English = CultureInfo.GetCultureInfo("en-US");
    /// <summary>Kept, because GetCultureInfo takes a global lock and the Stat Overview asks for it in every cell.</summary>
    public static CultureInfo Culture => UiText.Language == "de" ? German : English;

    /// <summary>A share counts as rough when its uncertainty reaches a quarter of it. A gain carries its plus sign.</summary>
    public static string Text(CombatScoreShare? share, bool gain = false)
    {
        if (share is not { } known) return "—";
        var points = Math.Round(known.Value, MidpointRounding.AwayFromZero);
        var rough = IsRough(known);
        // A negative share smaller than its uncertainty says nothing but "about zero".
        if (rough && points < 0 && known.Deviation >= -known.Value) points = 0;
        return (rough ? "≈ " : "") + (points < 0 ? "−" : gain && points > 0 ? "+" : "") + Math.Abs(points).ToString("#,0", Culture) + " CP";
    }

    public static bool IsRough(CombatScoreShare share) => share.Deviation > 0.5 && share.Deviation * 4 >= Math.Abs(share.Value);

    /// <summary>From the lowest to the highest value; one number when both are shown alike.</summary>
    public static string Range(double low, double high, bool gain, bool rough)
    {
        string Number(double value)
        {
            var points = Math.Round(value, MidpointRounding.AwayFromZero);
            return (points < 0 ? "−" : gain && points > 0 ? "+" : "") + Math.Abs(points).ToString("#,0", Culture);
        }
        var (from, to) = (Number(low), Number(high));
        return (rough ? "≈ " : "") + (from == to ? from : from + " … " + to) + " CP";
    }

    public static string Hint(CombatScoreShare? share) => share is { Value: 0, Deviation: 0 } ? UiText.T("Geht nach heutigem Stand nicht in den Combat Score ein") : share is { } known
        ? UiText.F("Errechneter Combat Score, Unsicherheit ± {0} CP", Math.Round(known.Deviation).ToString("#,0", Culture)) : UiText.T("Für diesen Wert ist kein Beitrag zum Combat Score belegt");

    public static string Machine(CombatScoreShare? share) => share is { } known ? Math.Round(known.Value).ToString(CultureInfo.InvariantCulture) : "";
}
