using Soulcrest.App.Services;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Combat;

/// <summary>
/// The calculation of a value in words, such as "(Defense + Armor Defense) + 12 % = 1,234.5, rounded down to 1,234". It is put together from the
/// inputs of the row, so it cannot differ from what was calculated.
/// </summary>
public static class CharacterStatCalculation
{
    /// <summary>Null when nothing is calculated, a value is missing or a part has no name; internal numbers are never shown.</summary>
    public static string? Text(CharacterDisplayStatRow row)
    {
        if (row.Value is not { } shown || row.UnroundedValue is not { } exact || row.Inputs.Any(input => input.RawValue is null)) return null;
        var flat = row.Inputs.Where(input => input.Role == CharacterDisplayInputRole.Flat).ToArray();
        var percent = row.Inputs.Where(input => input.Role == CharacterDisplayInputRole.IncreaseBasisPoints).Sum(input => input.RawValue!.Value) / 100m;
        if (flat.Length == 0 || flat.Length == 1 && percent == 0) return null;
        var sum = "";
        foreach (var input in flat)
        {
            if (CharacterStatBreakdown.NameOf(input.NativeId) is not { } stat || CombatEffectCatalog.Default.GetStat(stat) is not { NameDe: not null, NameEn: not null }
                || Math.Abs(input.Coefficient) is not (1 or .5m)) return null;
            sum += (sum.Length == 0 ? input.Coefficient < 0 ? "−" : "" : input.Coefficient < 0 ? " − " : " + ")
                + CombatEffectCatalog.Default.StatLabel(stat, UiText.Language) + (Math.Abs(input.Coefficient) == .5m ? " ÷ 2" : "");
        }
        var unit = row.Unit == CombatStatUnit.Percent ? " %" : "";
        string Number(decimal value) => value.ToString("#,0.###", CombatScoreShareText.Culture) + unit;
        if (percent != 0)
            sum = (flat.Length > 1 ? "(" + sum + ")" : sum) + (percent < 0 ? " − " : " + ") + Math.Abs(percent).ToString("0.##", CombatScoreShareText.Culture) + " %";
        var result = sum + " = " + Number(exact);
        return exact == shown ? result : result + ", " + UiText.F(shown < exact ? "abgerundet {0}" : "aufgerundet {0}", Number(shown));
    }
}
