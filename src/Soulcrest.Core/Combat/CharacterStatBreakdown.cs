namespace Soulcrest.Core.Combat;

/// <summary>One flat part of the base value. The amount already includes the coefficient (half of each weapon damage bound).</summary>
public sealed record CharacterStatFlatPart(string StatId, decimal Amount)
{
    /// <summary>Where the amount comes from; empty when no source of it is known.</summary>
    public IReadOnlyList<CharacterStatIncreasePart> Origins { get; init; } = [];
}

/// <summary>In display order. Values of passive skills come last because they never count for the combat score; only the skill level does.</summary>
public enum CharacterStatSourceKind { Level, Base, Gear, Collection, Arcana, ArcanaSet, WornTitle, OwnedTitle, WornWing, OwnedWing, Pantheon, Pets, Genus, Daevanion, PassiveSkill }

/// <summary>What one known source adds, in the unit the value is shown in; the id names the item, skill, title, wing or board.</summary>
public sealed record CharacterStatSource(CharacterStatSourceKind Kind, int? Id, decimal Percent)
{
    /// <summary>The transmitted stat it adds to; only set where a value is the sum of several, because the combat score may rate them differently.</summary>
    public string? StatId { get; init; }
}

/// <summary>Percentage points from one attribute or one kind of source; without both it is the unassigned remainder.</summary>
public sealed record CharacterStatIncreasePart(string? AttributeId, decimal? Points, decimal Percent, decimal Amount)
{
    public CharacterStatSourceKind? Kind { get; init; }
    public IReadOnlyList<CharacterStatSource> Sources { get; init; } = [];
    /// <summary>The transmitted stats behind this part in raw units; only set for values that are a plain sum.</summary>
    public IReadOnlyList<(string StatId, decimal Raw)> Raw { get; init; } = [];
}

/// <summary>
/// The parts of one displayed character value in numbers. All percentages of a stat are added first and then applied once
/// to the whole base, so no attribute increases the share of another one.
/// </summary>
public sealed record CharacterStatBreakdown(IReadOnlyList<CharacterStatFlatPart> Flat, decimal Base,
    IReadOnlyList<CharacterStatIncreasePart> Increases, decimal TotalPercent, decimal Total)
{
    /// <summary>The value itself is a percentage; its parts are percentage points and there is no base.</summary>
    public bool IsPercentValue { get; init; }
    /// <summary>The value is the plain sum of its parts, without a base that a percentage raises.</summary>
    public bool IsSum { get; init; }

    private static readonly Dictionary<ushort, string> Names = new()
    {
        [19] = "FixingDamage", [31] = "WeaponDamage", [33] = "WeaponMinDamage", [317] = "WeaponFixingDamage",
        [52] = "Defense", [307] = "ArmorDefense", [104] = "Accuracy", [318] = "WeaponAccuracy", [116] = "Evasion",
        [312] = "ArmorEvasion", [128] = "Critical", [133] = "CriticalResist", [193] = "HPMax", [199] = "MPMax", [255] = "Block",
        [196] = "MaxHPRatio", [197] = "MaxMPRatio", [425] = "DamageRatio", [426] = "DefenseRatio", [427] = "AccuracyRatio",
        [428] = "EvasionRatio", [429] = "CriticalRatio", [430] = "CriticalResistRatio", [432] = "BlockRatio"
    };
    private static readonly Dictionary<string, string> DisplayIds = new(StringComparer.Ordinal)
    {
        ["STR"] = "Might", ["DEX"] = "Dexterity", ["INT"] = "Intelligence", ["CON"] = "Constitution", ["AGI"] = "Precision", ["WIS"] = "Willpower"
    };

    /// <summary>Whether the game transmits a stat in hundredths of its shown unit.</summary>
    public static bool InHundredths(string statId, CombatEffectCatalog catalog) =>
        statId is "SPMax" or "FPMax" or "BattleSPRegen" or "RestSPRegen" or "BattleFPRegen" or "RestFPRegen" || catalog.GetStat(statId)?.Unit == CombatStatUnit.Percent;

    /// <summary>The name behind a transmitted number; null when it is unknown.</summary>
    public static string? NameOf(ushort nativeId) => Names.GetValueOrDefault(nativeId) ?? NativeStatDisplayBindings.Stats.GetValueOrDefault(nativeId) ?? CombatScoreFormula.Default.NameOf(nativeId);

    /// <summary>Null when the row has no complete calculation or nothing beyond the value itself to explain.</summary>
    public static CharacterStatBreakdown? Create(CharacterDisplayStatRow row, IReadOnlyDictionary<string, CharacterDisplayStatRow> attributes,
        CombatEffectCatalog catalog, Func<string, ushort, IEnumerable<CharacterStatSource>>? sources = null)
    {
        if (row.Value is null || row.Inputs.Count == 0 || row.Inputs.Any(input => input.RawValue is null)) return null;
        var flat = row.Inputs.Where(input => input.Role == CharacterDisplayInputRole.Flat).ToArray();
        var ratio = row.Inputs.SingleOrDefault(input => input.Role == CharacterDisplayInputRole.IncreaseBasisPoints);
        if (ratio is null)
        {
            if (row.UnroundedValue is not { } total) return null;
            var shares = Sum(flat, total, attributes, catalog, sources);
            return shares is null ? null : new([], 0, shares, total, total) { IsPercentValue = row.Unit == CombatStatUnit.Percent, IsSum = true };
        }
        if (!Names.TryGetValue(ratio.NativeId, out var ratioStat) || flat.Any(input => !Names.ContainsKey(input.NativeId))) return null;
        var parts = flat.Select(input => new CharacterStatFlatPart(Names[input.NativeId], input.RawValue!.Value * input.Coefficient)
        {
            Origins = sources is null ? [] : Sum([input], input.RawValue!.Value * input.Coefficient, attributes, catalog, sources) ?? []
        }).ToArray();
        var sum = parts.Sum(part => part.Amount);
        var percent = ratio.RawValue!.Value / 100m;
        return new(parts, sum, Shares(ratioStat, percent, sum, attributes, catalog, sources?.Invoke(ratioStat, ratio.NativeId)), percent, sum * (100 + percent) / 100);
    }

    /// <summary>The parts of a plain sum of transmitted stats. Null when a stat has no name or when nothing beyond the remainder is known.</summary>
    private static List<CharacterStatIncreasePart>? Sum(IReadOnlyList<CharacterDisplayStatDependency> inputs, decimal total,
        IReadOnlyDictionary<string, CharacterDisplayStatRow> attributes, CombatEffectCatalog catalog, Func<string, ushort, IEnumerable<CharacterStatSource>>? sources)
    {
        var parts = new List<CharacterStatIncreasePart>();
        decimal expected = 0;
        foreach (var input in inputs)
        {
            if (NameOf(input.NativeId) is not { } stat) return null;
            var scale = InHundredths(stat, catalog) ? 100 : 1;
            var amount = input.RawValue!.Value / (decimal)scale;
            expected += amount * input.Coefficient;
            parts.AddRange(Shares(stat, amount, null, attributes, catalog, sources?.Invoke(stat, input.NativeId))
                .Where(part => (part.AttributeId is not null || part.Kind is not null) && part.Percent != 0)
                .Select(part => part with
                {
                    Percent = part.Percent * input.Coefficient, Amount = part.Amount * input.Coefficient, Raw = [(stat, part.Percent * scale)],
                    Sources = [.. part.Sources.Select(source => source with { Percent = source.Percent * input.Coefficient, StatId = inputs.Count > 1 ? stat : null })]
                }));
        }
        // A total in another unit than its inputs cannot be split.
        if (expected != total || parts.Count == 0) return null;
        var merged = parts.GroupBy(part => (part.AttributeId, part.Kind)).Select(group => group.First() with
        {
            Percent = group.Sum(part => part.Percent), Amount = group.Sum(part => part.Amount), Raw = [.. group.SelectMany(part => part.Raw)],
            Sources = [.. group.SelectMany(part => part.Sources).OrderByDescending(source => Math.Abs(source.Percent))]
        }).OrderBy(part => part.AttributeId is null).ThenBy(part => part.Kind).ToList();
        if (total - merged.Sum(part => part.Percent) is not 0 and var rest) merged.Add(new(null, null, rest, rest));
        return merged;
    }

    private static List<CharacterStatIncreasePart> Shares(string stat, decimal total, decimal? baseValue,
        IReadOnlyDictionary<string, CharacterDisplayStatRow> attributes, CombatEffectCatalog catalog, IEnumerable<CharacterStatSource>? sources)
    {
        decimal Amount(decimal percent) => baseValue is { } value ? value * percent / 100 : percent;
        var result = new List<CharacterStatIncreasePart>();
        // Same order as the page: primary attributes first, then the gods.
        foreach (var curve in catalog.CurvesRaising(stat).OrderBy(curve => !DisplayIds.ContainsKey(curve.PrimaryStatId)))
        {
            var id = DisplayIds.GetValueOrDefault(curve.PrimaryStatId, curve.PrimaryStatId);
            // An attribute without a current value stays inside the remainder instead of counting as zero.
            if (!attributes.TryGetValue(id, out var attribute) || attribute.Value is not { } points || points != decimal.Truncate(points)) continue;
            var percent = points == 0 ? 0 : catalog.GetPrimaryLevel(curve.PrimaryStatId, (int)points)?.Effects
                .Where(effect => effect.StatId == stat).Sum(effect => effect.RawValue) / 100m;
            if (percent is { } known) result.Add(new(id, points, known, Amount(known)));
        }
        foreach (var kind in (sources ?? []).GroupBy(source => source.Kind).OrderBy(group => group.Key))
        {
            var share = kind.Sum(source => source.Percent);
            result.Add(new(null, null, share, Amount(share)) { Kind = kind.Key, Sources = [.. kind.OrderByDescending(source => source.Percent)] });
        }
        var rest = total - result.Sum(part => part.Percent);
        if (rest != 0) result.Add(new(null, null, rest, Amount(rest)));
        return result;
    }
}
