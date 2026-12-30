using System.Globalization;
using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>Chooses the kill feed rows the player asked for and makes opponent names safe to show.</summary>
internal static class AbyssKillFeedPresentation
{
    internal const int MaximumEntries = 10;

    internal static IReadOnlyList<AbyssKillFeedEntry> Entries(AbyssRankOverlaySnapshot snapshot) =>
        !snapshot.CharacterBound || !snapshot.KillFeedEnabled ? [] : snapshot.KillFeed
            .Where(entry => entry is not null && (entry.Kind switch
            {
                AbyssKillFeedKind.Kill => snapshot.ShowKills,
                AbyssKillFeedKind.Death => snapshot.ShowDeaths,
                AbyssKillFeedKind.Assist => snapshot.ShowAssists,
                _ => false
            }))
            .OrderByDescending(entry => entry.At).ThenByDescending(entry => entry.Sequence)
            .Take(MaximumEntries).ToArray();

    internal static string OpponentLabel(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return UiText.T("Unbekannter Gegner");
        var safe = new string(name.Where(character => !char.IsControl(character)
            && char.GetUnicodeCategory(character) != UnicodeCategory.Format).Take(96).ToArray()).Trim();
        return safe.Length == 0 ? UiText.T("Unbekannter Gegner") : safe;
    }
}
