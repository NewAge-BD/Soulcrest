using Soulcrest.App.Services;

namespace Soulcrest.App.Tests;

/// <summary>Alert files of older versions, which still chose the events of a combined overlay.</summary>
internal static class StoredAlerts
{
    public static void ShowEvent(string path, string id) => JsonFile.Save(path, new
    {
        Version = 1,
        EventPresentation = new Dictionary<string, object>
        {
            [id] = new { ShowOverlay = true, AlwaysShowOverlay = true, OverlayLeadMinutes = 3 },
            ["retired-event"] = new { ShowOverlay = true },
        },
    });
}
