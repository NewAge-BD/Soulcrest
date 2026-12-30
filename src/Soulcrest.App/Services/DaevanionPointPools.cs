using Soulcrest.App.Network;

namespace Soulcrest.App.Services;

/// <summary>Reads the owned points of a pool; contradictory numbers stay unknown.</summary>
internal static class DaevanionPointPools
{
    internal static int? OwnedPoints(CharacterCombatPointPoolSnapshot? state)
    {
        var sum = state?.Free is { } free && state.Spent is { } spent ? (long)free + spent : (long?)null;
        var total = state?.Total ?? (sum is >= 0 and <= int.MaxValue ? (int)sum.Value : (int?)null);
        var consistent = state is { Status: NetworkCombatSourceStatus.Complete } && total is >= 0
            && state.Free is not < 0 && state.Spent is not < 0
            && !(state.Free is { } f && state.Spent is { } s && state.Total is { } t && (long)f + s != t)
            && !(state.Capacity is { } capacity && total > capacity);
        return consistent ? total : null;
    }
}
