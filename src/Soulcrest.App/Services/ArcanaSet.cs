using Soulcrest.Core.Combat;

namespace Soulcrest.App.Services;

public sealed record ArcanaSet(string Id, string Name, string Stat, string? SecondStat = null)
{
    // Unique +5 cards grant 20 + 5 or 20 + 10 points, split evenly on Scale.
    public int PointsPerStatAtPlusFive => SecondStat is not null ? 15 : Id is "vigor" or "magic" ? 25 : 30;

    // Unique cards 810x30001/2/5/6/7 in AION2 Hub. Scale starts at 810630005.
    private static readonly Dictionary<ArcanaCard, ArcanaSet[]> Options = new()
    {
        [ArcanaCard.Chalice] = Sets("Time", "Space", "Time"),
        [ArcanaCard.Parchment] = Sets("Life", "Destiny", "Destiny"),
        [ArcanaCard.Compass] = Sets("Freedom", "Death", "Freedom"),
        [ArcanaCard.Bell] = Sets("Justice", "Destruction", "Justice"),
        [ArcanaCard.Mirror] = Sets("Illusion", "Wisdom", "Wisdom"),
        [ArcanaCard.Scale] =
        [
            new("punishment", "Punishing Overture", "Destruction", "Destiny"),
            new("protection", "Protected Soul", "Justice", "Life"),
            new("indomitability", "Indomitable Dedication", "Life", "Destruction")
        ]
    };

    private static ArcanaSet[] Sets(string vigor, string magic, string indomitable) =>
    [
        new("vigor", "Primal Vigor", vigor),
        new("magic", "Magic Armor", magic),
        new("punishment", "Punishing Overture", magic),
        new("protection", "Protected Soul", vigor),
        new("indomitability", "Indomitable Dedication", indomitable)
    ];

    public static IReadOnlyList<ArcanaSet> For(ArcanaCard card) => Options[card];

    public string Image(ArcanaCard card)
    {
        var suffix = Id == "vigor" ? "" : "-" + Id;
        return $"combat-icons/arcana-{card.ToString().ToLowerInvariant()}{suffix}.png";
    }
}
