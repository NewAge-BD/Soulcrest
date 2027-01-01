namespace Soulcrest.Core.Combat;

/// <summary>
/// The combat score rates the unenchanted attack of a weapon by its tier: every type of a tier counts the same, 1.2 times the mean attack of a sword,
/// although a mace shows less attack than a sword. Enchantment counts as shown. 28 weapon swaps with mace, spellbook, bow and orb on four own
/// characters follow this one factor within 1 % (2027-01-01); the other types take it from the same tier table of the client.
/// </summary>
public static class WeaponScoreBonus
{
    private const decimal TierFactor = 1.2m;
    /// <summary>The usual bonus per point of minimum attack, while the worn weapon is not known.</summary>
    public const decimal Unknown = 1m / 3;

    /// <summary>The weapon type from 1 to 9 in an item id: 1107…, 1007… and the starter weapons 1507… are all maces. Null for other items.</summary>
    public static int? Kind(int itemId) => IsHeld(itemId) && itemId / 100000 % 100 is >= 1 and <= 9 and var kind ? kind : null;

    private static bool IsHeld(int itemId) => itemId / 10000000 is 10 or 11 or 15;

    /// <summary>Mean attack of a weapon type in sixteenths of a mace of the same tier.</summary>
    private static decimal Mean(int kind) => kind switch
    {
        1 or 9 => 20, // sword, fist
        2 or 6 => 18, // greatsword, orb
        4 => 17.5m, // bow
        5 or 8 => 19, // spellbook, staff
        _ => 16 // dagger, mace
    };

    /// <summary>What the weapon scores beyond its displayed attack in points of attack; zero for other items, null for a weapon without known values or of an
    /// unknown type.</summary>
    /// <param name="collection">The share of the appearance collection, which raises the unenchanted attack.</param>
    public static decimal? Of(int itemId, decimal collection = 0)
    {
        if (GearStats.Default.Fixed(itemId, 0) is not { } start) return IsHeld(itemId) ? null : 0;
        if (!start.TryGetValue("WeaponMinDamage", out var low) || !start.TryGetValue("WeaponDamage", out var high)) return 0;
        return Kind(itemId) is { } kind ? (TierFactor * 20 / Mean(kind) - 1) * (low + high) / 2m * (1 + collection) : null;
    }
}
