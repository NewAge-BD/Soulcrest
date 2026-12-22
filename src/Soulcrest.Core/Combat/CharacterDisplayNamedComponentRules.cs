using System.Collections.Frozen;

namespace Soulcrest.Core.Combat;

/// <summary>
/// Stats rows whose native number is known from the named stat order and own recordings.
/// Every number lies between independently confirmed neighbours. Display only, no combat-score authority.
/// </summary>
public static class CharacterDisplayNamedComponentRules
{
    private const ushort StatusChance = 158;
    private const ushort StatusResist = 159;

    private static readonly IReadOnlyList<string> NamedOrder = Array.AsReadOnly(new[]
    {
        "named-stat-order-bracketed-by-confirmed-neighbours-2026-12-22",
        "own-full-lists-and-panel-zero-rows-crosscheck-2026-12-22",
        "native-component-only-no-combat-score-authority"
    });
    // The panel showed 25 while exactly one transmitted number without a name carried 25.
    private static readonly IReadOnlyList<string> PanelMatch = Array.AsReadOnly(new[]
    {
        "own-panel-value-with-single-unassigned-native-number-2026-12-22",
        "native-component-only-no-combat-score-authority"
    });

    private static readonly (ushort Chance, ushort Resist, string Id, string En, string De)[] StatusEffects =
    [
        (148, 153, "Stun", "Stun", "Betäubung"), (381, 382, "KnockdownInstant", "Knockdown", "K. o."),
        (150, 155, "Aerial", "Airborne", "Luftbann"), (535, 536, "Fear", "Fear", "Furcht"),
        (451, 459, "Sleep", "Sleep", "Schlaf"), (539, 540, "Polymorph", "Polymorph", "Mutation"),
        (151, 156, "Taunt", "Taunt", "Provokation"), (543, 544, "BlockActive", "Seal", "Siegel"),
        (250, 251, "Frozen", "Frost", "Einfrieren"), (453, 461, "Paralysis", "Paralyze", "Lähmung"),
        (149, 154, "Hold", "Root", "Bann"), (458, 466, "Blind", "Blind", "Blindheit"),
        (457, 465, "Slow", "Lethargy", "Lethargie"), (456, 464, "Snare", "Slow", "Trägheit"),
        (454, 462, "Poison", "Poison", "Vergiftung"), (455, 463, "Bleed", "Bleed", "Blutung")
    ];

    private static readonly IReadOnlyList<CharacterDisplayForwardRule> All = Array.AsReadOnly(Build().ToArray());

    public static IReadOnlySet<string> OutputIds { get; } = All.Select(rule => rule.OutputId).ToFrozenSet(StringComparer.Ordinal);

    internal static IReadOnlyList<CharacterDisplayForwardRule> Create() => All;

    private static IEnumerable<CharacterDisplayForwardRule> Build()
    {
        // The panel adds the general value to each single effect: 1 % and 51.9 % in all rows of the
        // recorded panel, equal to the general values while no single value was transmitted.
        foreach (var effect in StatusEffects)
        {
            yield return Rule(effect.Id + "Accuracy", $"{effect.En} Chance", $"Treffer ({effect.De})", true, NamedOrder, StatusChance, effect.Chance);
            yield return Rule(effect.Id + "Resist", $"{effect.En} Resist", $"Widerstand ({effect.De})", true, NamedOrder, StatusResist, effect.Resist);
        }
        foreach (var (offset, id, en, de) in new (ushort, string, string, string)[]
            { (0, "Water", "Water", "Wasser"), (1, "Fire", "Fire", "Feuer"), (2, "Wind", "Wind", "Wind"), (3, "Earth", "Earth", "Erde") })
        {
            yield return Rule("AddDamage" + id, $"{en} Attack", $"Angriffskraft ({de})", false, NamedOrder, (ushort)(164 + offset));
            yield return Rule(id + "DamageDefense", $"{en} Defense", $"Verteidigung ({de})", false, NamedOrder, (ushort)(170 + offset));
            yield return Rule("Amplify" + id, $"{en} Boost", $"Verstärkung ({de})", true, NamedOrder, (ushort)(176 + offset));
            yield return Rule("Resist" + id, $"{en} Tolerance", $"Resistenz ({de})", true, NamedOrder, (ushort)(182 + offset));
        }
        yield return Rule("IntellectBlockPierce", "Cogni Block Penetration", "Block-Penetration (Cognia)", false, NamedOrder, 399);
        yield return Rule("FeralBlockPierce", "Fera Block Penetration", "Block-Penetration (Fera)", false, NamedOrder, 407);
        yield return Rule("NatureBlockPierce", "Natura Block Penetration", "Block-Penetration (Natura)", false, NamedOrder, 415);
        yield return Rule("TransBlockPierce", "Varian Block Penetration", "Block-Penetration (Varia)", false, NamedOrder, 423);
        yield return Rule("SprintSpeed", "Sprinting Speed", "Sprinttempo", true, NamedOrder, 241);
        yield return Rule("AmplifyAggro", "Enmity increase", "Aggro-Gewinn", true, NamedOrder, 236);
        yield return Rule("HealCostMpRate", "MP Gain increase", "MP-Gewinn +", true, NamedOrder, 516);
        yield return Rule("PvPBlock", "PvP Block", "Block (PvP)", false, PanelMatch, 569);
    }

    private static CharacterDisplayForwardRule Rule(string id, string en, string de, bool percent,
        IReadOnlyList<string> evidence, params ushort[] inputs)
    {
        var (divisor, places) = percent ? (100, 1) : (1, 0);
        var sum = string.Join(" + ", inputs.Select(input => $"raw[{input}]"));
        return new()
        {
            Id = "named-component-20261222-" + id.ToLowerInvariant(), OutputId = id, LabelStatId = id, LabelEn = en, LabelDe = de,
            ClientBuild = CharacterDisplayStatProjection.QualifiedClientBuild, Category = CharacterDisplayStatCategory.Sub,
            Unit = percent ? CombatStatUnit.Percent : CombatStatUnit.Points,
            FlatInputs = Array.AsReadOnly(inputs.Select(input => new CharacterDisplayStatTerm(input)).ToArray()),
            Divisor = divisor, DisplayDecimalPlaces = places, AllowNegative = percent, Rounding = CombatRounding.None,
            Qualification = ReferenceEquals(evidence, PanelMatch)
                ? CharacterDisplayStatQualification.ObservedMatch : CharacterDisplayStatQualification.TableInferred,
            Formula = inputs.Length == 1 ? $"roundEven({sum} / {divisor}, {places})" : $"roundEven(({sum}) / {divisor}, {places})",
            Evidence = evidence
        };
    }
}
