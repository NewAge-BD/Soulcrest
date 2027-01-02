using System.Globalization;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Combat;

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
        var points = Points(known);
        return (IsRough(known) ? "≈ " : "") + (points < 0 ? "−" : gain && points > 0 ? "+" : "") + Math.Abs(points).ToString("#,0", Culture) + " CP";
    }

    /// <summary>Points of skill levels, always with their sign.</summary>
    public static string SkillLevels(int score, bool estimated = false) => (estimated ? "≈ " : "") + score.ToString("+#,0;−#,0;0", Culture);

    /// <summary>The number as shown. A negative share smaller than its uncertainty says nothing but "about zero".</summary>
    public static double Points(CombatScoreShare share)
    {
        var points = Math.Round(share.Value, MidpointRounding.AwayFromZero);
        return points < 0 && IsRough(share) && share.Deviation >= -share.Value ? 0 : points;
    }

    /// <summary>The difference of two totals as they are shown, so that it never seems miscalculated. Both are rated on the same character,
    /// where their uncertainties largely cancel out; the larger one's excess remains.</summary>
    public static CombatScoreShare? Difference(CombatScoreShare? next, CombatScoreShare? old) =>
        next is { } gained && old is { } lost ? new(Points(gained) - Points(lost), Math.Abs(gained.Deviation - lost.Deviation)) : null;

    /// <summary>User request 2026-12-30: what one board point brings. Only a real division shows a decimal place.</summary>
    public static string PerPoint(CombatScoreShare? share, int cost)
    {
        if (share is not { } known || cost <= 0) return "—";
        if (cost == 1) return Text(share);
        var value = Math.Round(known.Value / cost, 1, MidpointRounding.AwayFromZero);
        var rough = IsRough(known);
        if (rough && value < 0 && known.Deviation >= -known.Value) value = 0;
        return (rough ? "≈ " : "") + (value < 0 ? "−" : "") + Math.Abs(value).ToString("#,0.#", Culture) + " CP";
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
