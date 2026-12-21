using System.Diagnostics;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

internal sealed record ArcanaOpening(OwnCharacterContext Owner, ArcanaCard Card, int[][] Skills, long Started)
{
    internal static ArcanaOpening? Read(OwnCharacterContext owner, CurrencyInventoryChanges changes)
    {
        if (owner.Identity.ClassId is not { } job) return null;
        int? itemId = null;
        var rows = new List<int[]>();
        var instances = new HashSet<long>();
        foreach (var change in changes.AllChanges)
        {
            var item = change.Item;
            // Only creation, never the subsequent equipment refresh or the consumed stack.
            if (change is not { ModificationType: 0, IncreaseReason: 70 } || item.Container != 14) continue;
            itemId ??= item.ItemId;
            if (item.ItemId != itemId || item.ItemId is < 810100000 or >= 810700000 ||
                !instances.Add(item.InstanceKey) ||
                item.Equipment is not { EquipSlot: 0, EnchantLevel: 0 } detail ||
                detail.ArcanaMainStats.Length != (item.ItemId >= 810600000 ? 2 : 1) ||
                detail.SubSkills.Length is < 1 or > 4 || detail.SubSkills.Any(s => s.Level != 1) ||
                detail.AdditionalSubSkills.Any(s => s.Level != 0)) return null;
            var ids = detail.SubSkills.Select(s => s.SkillId).ToArray();
            if (ids.Distinct().Count() != ids.Length) return null;
            rows.Add(ids);
        }
        if (itemId is null) return null;
        var card = (ArcanaCard)((itemId.Value - 810100000) / 100000);
        var pool = ArcanaPools.ForClass(job);
        if (rows.SelectMany(row => row).Any(id => !pool.TryGetValue(id, out var group) ||
            (card is not (ArcanaCard.Scale or ArcanaCard.Chalice) && group != card))) return null;
        return new(owner, card, rows.ToArray(), Stopwatch.GetTimestamp());
    }
}

public sealed partial class NetworkLootService
{
    private ArcanaOpening? _opening;
    internal ArcanaOpening? LatestOpening => Volatile.Read(ref _opening) is { } current &&
        ReferenceEquals(current.Owner, OwnCharacterSnapshot) ? current : null;
}
