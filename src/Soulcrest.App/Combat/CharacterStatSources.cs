using System.Globalization;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;
using Soulcrest.Core.Pantheon;

namespace Soulcrest.App.Combat;

/// <summary>
/// Reads what the known sources of a character add to one value, in the unit it is shown in. Only observed or saved facts are used; a source that is not known
/// is simply absent, so its share stays in the unassigned remainder.
/// </summary>
public sealed record CharacterStatSources(CharacterCombatSnapshot Snapshot, IReadOnlyList<CharacterEquipmentItem> Gear,
    IReadOnlyCollection<int> OwnedTitles, IReadOnlyCollection<int> OwnedWings, GenusInsightSnapshot Genus)
{
    /// <summary>Arcana cards share the equipment message; their slots start here.</summary>
    public const int FirstArcanaSlot = 41;
    public PantheonSnapshot Pantheon { get; init; } = PantheonSnapshot.Empty;
    public CombatPetsSnapshot Pets { get; init; } = CombatPetsSnapshot.Empty;
    /// <summary>Points of the last known worn Arcana cards, used while the cards themselves are not observed.</summary>
    public IReadOnlyList<(string StatId, decimal Points)> SavedArcana { get; init; } = [];
    /// <summary>The set of every worn Arcana card, once per card.</summary>
    public IReadOnlyList<string> ArcanaSets { get; init; } = [];

    // The permanent part of the set effects in the unit of the stat.
    private static readonly (string Set, int Cards, string StatId, decimal Amount)[] SetEffects =
    [
        ("vigor", 2, "PvEAddDamage", 60), ("vigor", 4, "PvEAddDamage", 150), ("magic", 4, "PvEDamageDefense", 1000), ("punishment", 2, "PvEDecreaseDamage", 5),
        ("punishment", 4, "PvEAddDamage", 100), ("punishment", 4, "BossNpcAmplifyDamage", 5), ("protection", 2, "Restoration", 5),
        ("protection", 4, "AbnormalResistance", 10), ("indomitability", 2, "PvPDecreaseDamage", 5), ("indomitability", 4, "CriticalResist", 1000)
    ];

    /// <summary>
    /// What the effects of the worn Arcana sets add to a value. None of it counts for the combat score: own cards taken off with and without
    /// losing an effect cost the same (2027-01-01). Some effects only work above a share of HP or MP, and saved values can be older than the worn
    /// cards, so an effect is only there if the transmitted value holds it: what no other source explains is closer to the effect than to nothing.
    /// </summary>
    public decimal SetEffect(string statId)
    {
        var effect = ArcanaSets.Count == 0 ? 0 : SetEffects
            .Where(row => row.StatId == statId && ArcanaSets.Count(set => set == row.Set) >= row.Cards).Sum(row => row.Amount);
        if (effect == 0 || Snapshot.NativeStats?.Value is not { } values) return effect;
        var (nativeId, raw) = values.FirstOrDefault(value => CharacterStatBreakdown.NameOf(value.Key) == statId);
        if (nativeId == 0) return 0;
        var scale = CharacterStatBreakdown.InHundredths(statId, CombatEffectCatalog.Default) ? 100m : 1;
        var curves = values.Sum(value => CharacterStatScores.NameOf(value.Key) is { } name
            ? CombatEffectCatalog.Default.GetPrimaryLevel(name, value.Value)?.Effects.Where(row => row.StatId == statId).Sum(row => (decimal)row.RawValue) ?? 0 : 0);
        return 2 * ((raw - curves) / scale - Others(statId, nativeId).Sum(source => source.Percent)) >= effect ? effect : 0;
    }

    /// <summary>What the worn weapon scores beyond its displayed attack, with the share of the appearance collection; null while it is not known.</summary>
    public decimal? WeaponBonus => Gear.FirstOrDefault(item => item.Detail.EquipSlot == 1) is { } weapon ? WeaponScoreBonus.Of(weapon.ItemId, WeaponCollection(weapon.ItemId)) : null;

    /// <summary>The part of <see cref="WeaponBonus"/> that the appearance collection gives; the rest belongs to the weapon itself.</summary>
    public decimal? CollectedWeaponBonus => WeaponBonus is { } bonus && Gear.First(item => item.Detail.EquipSlot == 1) is var weapon && WeaponCollection(weapon.ItemId) is var share
        ? bonus * share / (1 + share) : null;

    /// <summary>
    /// What a piece in a slot gives this character on top of its fixed values: the share of the appearance collection, and for a weapon what it
    /// scores beyond its displayed attack. The collection belongs to the slot or weapon type, so another piece gets it as well.
    /// </summary>
    internal IEnumerable<(string StatId, decimal Raw)> OnTop(int itemId, int level, byte slot)
    {
        if (GearStats.Default.Fixed(itemId, level) is not { } stats) yield break;
        foreach (var stat in stats.Keys)
            if (Collected(itemId, slot, stat) is not 0 and var collected) yield return (stat, collected);
        if (stats.TryGetValue("WeaponMinDamage", out var low)) yield return (CombatScoreFormula.WeaponBonus, WeaponScoreBonus.Of(itemId, WeaponCollection(itemId)) ?? low * WeaponScoreBonus.Unknown);
    }

    /// <summary>Boards whose active nodes are known. The game may list only some of them.</summary>
    public IReadOnlySet<int> KnownBoards { get; init; } = new HashSet<int>();
    /// <summary>The lists of owned titles and wings were read or saved, so an empty one really is empty.</summary>
    public bool AreCollectionsKnown { get; init; }
    /// <summary>The wings the stat values were read with: zero without wings, null when unknown. Saved values may still contain others than the ones worn now.</summary>
    public int? ValuesWing { get; init; } = Known(Snapshot.EquippedWing)?.WingId;

    private static readonly HashSet<string> PetStats = [.. CombatPetsPresentation.Genera
        .SelectMany(genus => CombatPetOwnedEffectCatalog.Effects(genus, CombatPetOwnedEffectCatalog.MaximumLevel)!).Select(effect => effect.StatId)];
    private static readonly HashSet<string> PantheonStats = [.. PantheonCatalog.Default.Items.SelectMany(item => item.Effects).Select(effect => effect.StatId)];

    /// <summary>
    /// Everything that can give this stat was read or saved. Only then is a part without a source a temporary effect; otherwise it may just as
    /// well belong to the source that is missing. Skills are not needed: their share does not count either.
    /// </summary>
    public bool AreSourcesKnown(string statId) => (Gear.Count > 0 || Snapshot.IsFresh && Known(Snapshot.Equipment) is not null) && AreCollectionsKnown
        && Known(Snapshot.Titles) is not null && Known(Snapshot.EquippedWing)?.WingId is not null && AreBoardsKnown(statId)
        && (Genus.AppliedEffectsStatus == CombatKnowledgeStatus.Complete || Soulcrest.Core.GenusInsight.GenusInsightCatalog.Default.FindStat(statId) is null)
        && (!PetStats.Contains(statId) || Pets.OwnedEffects.Where(effect => effect.Key.StatId == statId).ToArray() is { Length: > 0 } pets && pets.All(effect => effect.Status == CombatKnowledgeStatus.Complete))
        && (Pantheon.AreEffectsKnown || !PantheonStats.Contains(statId)) && (statId != "MPUseIncrease" || AreSourcesKnown("MPUseDecrease"));

    private bool AreBoardsKnown(string statId) => Snapshot.ClassId is { } job && Boards.Where(board => board.ClassId == job)
        .All(board => KnownBoards.Contains(board.Id) || !NodesByStat[statId].Any(node => node.Board == board.Id));

    /// <summary>
    /// The state the sources of saved values are read from: what the live character reports, otherwise what was saved with the values.
    /// The result only explains and rates the shown values; it is never live evidence, so it stays not fresh as a whole.
    /// </summary>
    internal static CharacterCombatSnapshot WithSaved(CharacterCombatSnapshot live, CharacterCombatSnapshot saved)
    {
        static NetworkCombatDomain<T> Pick<T>(NetworkCombatDomain<T> live, NetworkCombatDomain<T> saved) where T : class =>
            Known(live) is not null || saved.Value is null ? live : saved with { IsFresh = true, Status = NetworkCombatSourceStatus.Complete };
        var skills = live.SkillStatus == NetworkCombatSourceStatus.Complete || saved.SkillStatus == NetworkCombatSourceStatus.Unknown;
        return live with
        {
            ClassId = saved.ClassId, CharacterLevel = saved.CharacterLevel, NativeStats = saved.NativeStats,
            Titles = Pick(live.Titles, saved.Titles), EquippedWing = Pick(live.EquippedWing, saved.EquippedWing),
            ActivatedBoards = Pick(live.ActivatedBoards, saved.ActivatedBoards), Equipment = Pick(live.Equipment, saved.Equipment),
            Skills = skills ? live.Skills : saved.Skills, SkillStatus = skills ? live.SkillStatus : NetworkCombatSourceStatus.Complete
        };
    }

    // The seventh board of every class is kept apart from the catalog of the CP optimizer.
    private static readonly DaevanionBoard[] Boards = [.. DaevanionCatalog.Default.Boards.GroupBy(board => board.ClassId)
        .SelectMany(boards => boards.Append(MarchutanBoard.For(boards.First())))];
    // Looked up by stat: the Stat Overview asks for almost 200 values, and searching a whole collection for each of them blocked the UI.
    private static readonly ILookup<string, (int Id, decimal Percent)> TitlesByStat = CombatEffectCatalog.Default.SourceEffects
        .Where(source => source is { SourceKind: CombatSourceKind.TitleOwned, Channel: "Owned" })
        // Titles with the same effects share one catalog entry and are its aliases.
        .SelectMany(source => source.Aliases.Prepend(source.SourceId).Distinct(StringComparer.Ordinal).Where(id => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .SelectMany(id => source.Effects.GroupBy(effect => effect.StatId).Select(stat => (stat.Key, Id: int.Parse(id, CultureInfo.InvariantCulture), Percent: stat.Sum(effect => effect.Value)))))
        .Where(row => row.Percent != 0).ToLookup(row => row.Key, row => (row.Id, row.Percent), StringComparer.Ordinal);
    private static readonly ILookup<string, (int Id, decimal Percent)> WingsByStat = CombatWingDisplayCatalog.Default.Entries
        .SelectMany(wing => (wing.Value.OwnedEffects ?? []).GroupBy(effect => effect.StatId).Select(stat => (stat.Key, Id: wing.Key, Percent: stat.Sum(effect => effect.Value ?? 0))))
        .Where(row => row.Percent != 0).ToLookup(row => row.Key, row => (row.Id, row.Percent), StringComparer.Ordinal);
    private static readonly ILookup<string, (int Board, int Node, decimal Amount)> NodesByStat = Boards
        .SelectMany(board => board.Nodes.SelectMany(node => node.Effects.Where(effect => effect.Kind == DaevanionEffectKind.StatBonus && NodeStat(effect.StatId) is not null)
            .Select(effect => (Stat: NodeStat(effect.StatId)!, Board: board.Id, Node: node.Id, Amount: decimal.Parse(effect.Amount, CultureInfo.InvariantCulture)))))
        .ToLookup(row => row.Stat, row => (row.Board, row.Node, row.Amount), StringComparer.Ordinal);
    // Conditional in the client data, but always part of own complete stat lists (2027-01-01). Cleric: a buff that multiplies the passive by 1.5 raised both
    // values by exactly half of them. Elementalist: the values rose with the level of the passive by exactly its table.
    private static readonly HashSet<(int SkillId, string StatId)> AlwaysActive =
    [
        (17780000, "AmplifyCriticalDamage"), (17780000, "Accuracy"), (16710000, "PvEAmplifyDamage"), (16710000, "PvPAmplifyDamage"), (16710000, "Perfect")
    ];

    public static CharacterStatSources Empty { get; } = new(CharacterCombatSnapshot.Empty, [], [], [], GenusInsightSnapshot.Empty);

    public static CharacterStatSources Create(CharacterCombatSnapshot snapshot, IReadOnlyList<CharacterEquipmentItem> gear,
        ProfileTitleSnapshot? savedTitles, ProfileWingSnapshot? savedWings, GenusInsightSnapshot genus) => new(snapshot, gear,
            Known(snapshot.TitleOwnership) ?? savedTitles?.OwnedTitleIds ?? [],
            (Known(snapshot.WingOwnership)?.Wings ?? savedWings?.Wings)?.Keys.ToArray() ?? [], genus)
        {
            KnownBoards = Known(snapshot.ActivatedBoards) is { } boards ? DaevanionPoints.WithEmpty(boards.Boards, Known(snapshot.NativePoints), snapshot.ClassId).Keys.ToHashSet() : [],
            AreCollectionsKnown = Complete(snapshot.TitleOwnership, savedTitles) && Complete(snapshot.WingOwnership, savedWings)
        };

    // A partial live list is used before a saved one, so it decides alone.
    private static bool Complete<T>(NetworkCombatDomain<T> live, object? saved) where T : class =>
        Known(live) is null ? saved is not null : live.Status == NetworkCombatSourceStatus.Complete;

    /// <summary>The game lists lower mana costs as an own bonus but transmits only the increase.</summary>
    public IEnumerable<CharacterStatSource> For(string statId, ushort nativeId) => statId != "MPUseIncrease" ? Direct(statId, nativeId)
        : Direct(statId, nativeId).Concat(Direct("MPUseDecrease", 0).Select(source => source with { Percent = -source.Percent }));

    private IEnumerable<CharacterStatSource> Direct(string statId, ushort nativeId) => SetEffect(statId) is not 0 and var effect
        ? Others(statId, nativeId).Append(new(CharacterStatSourceKind.ArcanaSet, null, effect)) : Others(statId, nativeId);

    /// <summary>Every source except the effects of the Arcana sets.</summary>
    private IEnumerable<CharacterStatSource> Others(string statId, ushort nativeId)
    {
        var catalog = CombatEffectCatalog.Default;
        // The gear table answers in hundredths of the transmitted number.
        var scale = CharacterStatBreakdown.InHundredths(statId, catalog) ? 1 : 100;
        if (Snapshot.CharacterLevel is { } level && catalog.BaseLevelTable.FirstOrDefault(row => row.ClassId == Snapshot.ClassId && row.Level == level) is { } own
            && own.Effects.Where(effect => effect.StatId == statId).Sum(effect => effect.Value) is not 0 and var growth)
            yield return new(CharacterStatSourceKind.Level, null, growth);
        if (FixedValue(statId) is not 0 and var given) yield return new(CharacterStatSourceKind.Base, null, given);
        foreach (var item in Gear)
            if (GearStats.Default.Of(item, statId, nativeId) is not 0 and var percent)
                yield return new(CharacterStatSourceKind.Gear, item.ItemId, percent * scale);
        foreach (var item in Gear)
            if (Collected(item.ItemId, item.Detail.EquipSlot, statId) is not 0 and var collected) yield return new(CharacterStatSourceKind.Collection, item.ItemId, collected);
        // One decoration the catalog does not know must not hide the others.
        foreach (var decor in Pantheon.Slots.Select(slot => slot.DecorId is { } id ? PantheonCatalog.Default.Find(id) : null))
            if (decor?.Effects.Where(effect => effect.StatId == statId).Sum(effect => (decimal)effect.Amount) is { } points and not 0)
                yield return new(CharacterStatSourceKind.Pantheon, decor.Id, points);
        if (Pets.OwnedEffects.Where(effect => effect.Key.StatId == statId).Sum(effect => effect.Value ?? effect.KnownSubtotal ?? 0) is not 0 and var pets)
            yield return new(CharacterStatSourceKind.Pets, null, pets);
        foreach (var (skill, value) in Passives(statId)) yield return new(CharacterStatSourceKind.PassiveSkill, skill, value);
        if (Known(Snapshot.Titles) is { } titles)
            foreach (var id in titles.EquippedByCategory.Values)
                if (Title(catalog, CombatSourceKind.TitleEquipped, id, "Equipped", statId) is not 0 and var percent)
                    yield return new(CharacterStatSourceKind.WornTitle, id, percent);
        foreach (var (id, percent) in TitlesByStat[statId])
            if (OwnedTitles.Contains(id)) yield return new(CharacterStatSourceKind.OwnedTitle, id, percent);
        if (Known(Snapshot.EquippedWing)?.WingId is { } worn && Wing(CombatWingDisplayCatalog.Default.Find(worn)?.EquippedEffects, statId) is not 0 and var wingPercent)
            yield return new(CharacterStatSourceKind.WornWing, worn, wingPercent);
        foreach (var (id, percent) in WingsByStat[statId])
            if (OwnedWings.Contains(id)) yield return new(CharacterStatSourceKind.OwnedWing, id, percent);
        if (Genus.AppliedEffects.FirstOrDefault(effect => effect.StatId == statId)?.Value is { } genus and not 0)
            yield return new(CharacterStatSourceKind.Genus, null, genus);
        if (Known(Snapshot.ActivatedBoards) is { } boards)
            foreach (var board in NodesByStat[statId].GroupBy(node => node.Board))
                if (boards.Boards.TryGetValue(board.Key, out var active) && board.Where(node => active.Contains(node.Node)).Sum(node => node.Amount) is not 0 and var percent)
                    yield return new(CharacterStatSourceKind.Daevanion, board.Key, percent);
    }

    /// <summary>Points of a main stat or god attribute by source, strongest first. What no known source explains is missing here.</summary>
    public IReadOnlyList<CharacterStatSource> Points(string statId, ushort nativeId)
    {
        var points = new List<CharacterStatSource>();
        void Add(CharacterStatSourceKind kind, int? id, decimal amount) { if (amount != 0) points.Add(new(kind, id, amount)); }
        if (Known(Snapshot.Equipment) is { } worn)
            foreach (var card in worn.Items.Where(item => item.Detail.EquipSlot >= FirstArcanaSlot))
                // The transmitted card value already includes its base from the gear table.
                Add(CharacterStatSourceKind.Arcana, card.ItemId, card.Detail.ArcanaMainStats.IsDefault ? 0 : card.Detail.ArcanaMainStats.Where(stat => stat.StatType == nativeId).Sum(stat => stat.Value));
        else Add(CharacterStatSourceKind.Arcana, null, SavedArcana.Where(card => card.StatId == statId).Sum(card => card.Points));
        points.AddRange(For(statId, nativeId));
        return [.. points.OrderBy(source => source.Kind).ThenByDescending(source => source.Percent)];
    }

    /// <summary>Points every recorded character has without any source: after gear, cards and decorations exactly these remain. Zero for main stats.</summary>
    public static int BasePoints(string statId) => statId switch
    {
        "Illusion" or "Wisdom" => 5,
        "Justice" or "Freedom" or "Life" or "Time" or "Destruction" or "Death" or "Destiny" or "Space" => 6,
        _ => 0
    };

    /// <summary>What remained unchanged in every own recording once all sources were subtracted; the client tables do not name it.</summary>
    private static decimal FixedValue(string statId) => statId switch
    {
        "BattleHPRegen" => 5, "RestHPRegen" => 10, "BattleMPRegen" => 25, "RestMPRegen" => 250, "BattleSPRegen" => 50, "RestSPRegen" => 200,
        "BattleFPRegen" => 20, "RestFPRegen" => 40, "BackAttackCritical" => 100, _ => 0
    };

    /// <summary>
    /// The appearance collection raises the unenchanted base value of the worn piece, rounded down per value. Its transmitted percentages are
    /// proven per slot by own recordings; among weapons for bow, spellbook, orb and mace.
    /// </summary>
    private decimal Collected(int itemId, byte slot, string statId)
    {
        ushort? id = (slot, statId) switch
        {
            (3, "ArmorDefense") => 500, (5, "ArmorDefense") => 501, (6, "ArmorDefense") => 502, (7, "ArmorDefense") => 503, (8, "ArmorDefense") => 504,
            (19, "ArmorDefense") => 506, (4, "ArmorDefense") => 507, (10, "WeaponFixingDamage") => 508, (10, "ArmorDefense") => 509,
            (11 or 12, "WeaponFixingDamage") => 510, (11 or 12, "ArmorDefense") => 511,
            (1, "WeaponDamage" or "WeaponMinDamage") => WeaponCollectionId(itemId), _ => null
        };
        return Rate(id) is not 0 and var rate && GearStats.Default.Fixed(itemId, 0)?.GetValueOrDefault(statId) is { } start ? start * rate / 10000 : 0;
    }

    private int Rate(ushort? id) => id is { } raw && Snapshot.NativeStats?.Value is { } values ? values.GetValueOrDefault(raw) : 0;
    private static ushort? WeaponCollectionId(int itemId) => WeaponScoreBonus.Kind(itemId) switch { 4 => 494, 5 => 495, 6 => 498, 7 => 496, _ => null };
    private decimal WeaponCollection(int itemId) => Rate(WeaponCollectionId(itemId)) / 10000m;

    /// <summary>What the passive skills add to a stat at their current level, in its display unit; empty while the levels are not known.</summary>
    public IEnumerable<(int SkillId, decimal Value)> Passives(string statId)
    {
        if (Snapshot.SkillStatus != NetworkCombatSourceStatus.Complete) yield break;
        foreach (var rule in CombatEffectCatalog.Default.PassiveEffects.Where(rule => rule.StatId == statId && (rule.HasUnconditionalPassiveChain || AlwaysActive.Contains((rule.SkillId, statId)))
                     && rule.Operation == CombatEffectOperation.Flat).DistinctBy(rule => rule.SkillId))
            if (Snapshot.Skills.TryGetValue(rule.SkillId, out var skill) && skill.TotalLevel > 0 && rule.ValueAt(skill.TotalLevel) is { } value and not 0)
                yield return (rule.SkillId, value);
    }

    // The seventh board names its stats as the game shows them.
    internal static string? NodeStat(string? id) => id switch
    {
        "Weapon Damage Boost" => "AmplifyWeaponDamage", "Weapon Damage Tolerance" => "DecreaseWeaponDamage", "HP Increase" => "MaxHPRatio",
        "Regeneration" => "Restoration", "Regeneration Penetration" => "IgnoreRestoration", "Endurance" => "IronWall", "Endurance Penetration" => "IgnoreIronWall",
        "Critical Hit Resist" => "CriticalResist", "Critical Hit" => "Critical", "Attack" => "FixingDamage", "HP" => "HPMax",
        _ => id
    };

    public static string? BoardFamily(int id) => Boards.FirstOrDefault(board => board.Id == id)?.FamilyId;
    public static string BoardName(int id, string language) => Boards.First(board => board.Id == id).Name.For(language);

    internal static T? Known<T>(NetworkCombatDomain<T> domain) where T : class =>
        domain is { IsFresh: true, Status: NetworkCombatSourceStatus.Complete or NetworkCombatSourceStatus.Partial } ? domain.Value : null;
    private static decimal Title(CombatEffectCatalog catalog, CombatSourceKind kind, int id, string channel, string statId) =>
        catalog.GetSource(kind, id.ToString(CultureInfo.InvariantCulture), channel)?.Effects.Where(effect => effect.StatId == statId).Sum(effect => effect.Value) ?? 0;
    private static decimal Wing(IReadOnlyList<CombatTitleDisplayEffect>? effects, string statId) =>
        effects?.Where(effect => effect.StatId == statId).Sum(effect => effect.Value ?? 0) ?? 0;
}
