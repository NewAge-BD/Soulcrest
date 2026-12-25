using System.Text.Json;

namespace Soulcrest.Core.Combat;

/// <summary>Anonymous counts of one gear type over a class's strongest characters. Rings and earrings count both pieces.</summary>
/// <param name="Bound">Worn pieces with soulbinds; the averages below refer to them.</param>
/// <param name="Lines">Average number of soulbinds.</param>
/// <param name="Skills">Average number of skill soulbinds.</param>
/// <param name="Extra">Share of the pieces with a used Philosopher slot.</param>
/// <param name="Stats">Attributes, most frequent first.</param>
public sealed record TopGearUsage(int Pieces, int Bound, IReadOnlyDictionary<string, int> Items,
    double Lines, double Skills, double Extra, IReadOnlyList<string> Stats);

/// <param name="Sampled">Size of the random sample the characters were chosen from; null when a ranking lists the class.</param>
public sealed record TopGearClass(int Players, int? Sampled, DateOnly Read, IReadOnlyDictionary<string, TopGearUsage> Types);

/// <param name="Share">Share of the worn pieces, 0 for an item nobody of them wears.</param>
public sealed record TopGearItem(SkillGearItem Item, double Share);

/// <summary>
/// Reads web/skill-planner/data/top-players.json, which the app shares with the web version. The rules are the same as in
/// web/skill-planner/js/gear.js; tests/fixtures/skill-planner-web/top-gear.json checks both.
/// </summary>
public sealed class TopGearCatalog(IReadOnlyDictionary<string, TopGearClass> classes)
{
    private static readonly Lazy<TopGearCatalog> Embedded = new(() =>
    {
        using var stream = typeof(TopGearCatalog).Assembly.GetManifestResourceStream("Soulcrest.TopPlayers.json")!;
        return Read(stream);
    });
    public static TopGearCatalog Default => Embedded.Value;
    public IReadOnlyDictionary<string, TopGearClass> Classes => classes;
    public TopGearClass? For(string job) => classes.GetValueOrDefault(job);
    private TopGearUsage? Usage(string job, string piece) => For(job)?.Types.GetValueOrDefault(piece.TrimEnd('1', '2'));

    public static TopGearCatalog Read(Stream json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        static DateOnly Date(JsonElement value) => DateOnly.ParseExact(value.GetString()!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return new(root.GetProperty("classes").EnumerateObject().ToDictionary(job => job.Name, job => new TopGearClass(
            job.Value.GetProperty("players").GetInt32(),
            job.Value.TryGetProperty("sampled", out var sampled) ? sampled.GetInt32() : null,
            Date(job.Value.TryGetProperty("read", out var own) ? own : root.GetProperty("read")),
            job.Value.GetProperty("types").EnumerateObject().ToDictionary(type => type.Name, type => new TopGearUsage(
                type.Value.GetProperty("pieces").GetInt32(), type.Value.GetProperty("bound").GetInt32(),
                type.Value.GetProperty("items").EnumerateObject().ToDictionary(i => i.Name, i => i.Value.GetInt32()),
                type.Value.GetProperty("lines").GetDouble(), type.Value.GetProperty("skills").GetDouble(), type.Value.GetProperty("extra").GetDouble(),
                // The file lists them by frequency.
                type.Value.GetProperty("stats").EnumerateObject().Select(s => s.Name).ToArray())))));
    }

    /// <summary>Items the class's strongest characters wear, most frequent first. Items the Global client does not contain are left out.</summary>
    public IReadOnlyList<TopGearItem> Worn(string job, string piece) => Usage(job, piece) is not { } used ? []
        : SkillGear.For(job, piece).Where(item => !item.Absent)
            .Select(item => new TopGearItem(item, used.Items.GetValueOrDefault(item.Name) / (double)Math.Max(1, used.Pieces)))
            .Where(row => row.Share > 0).OrderByDescending(row => row.Share).ThenByDescending(row => row.Item.Level).ToArray();

    /// <summary>
    /// Soulbinds as the class's strongest characters have them on average: as many automatic skill slots as they bind skills on
    /// this piece, the rest with their most frequent attributes. A chosen item stays; an empty piece gets the most worn one.
    /// </summary>
    /// <param name="philosopher">The Philosopher slot of this piece is in use.</param>
    /// <returns>Null when nothing is known about this piece.</returns>
    public GearBinding? Preset(string job, string piece, GearBinding gear, bool philosopher)
    {
        if (Usage(job, piece) is not { Bound: > 0 } used) return null;
        var item = SkillGear.For(job, piece).FirstOrDefault(i => i.Name == gear.Item) ?? Worn(job, piece).FirstOrDefault()?.Item;
        if (item is null) return null;
        bool extra = used.Extra >= .5 || philosopher;
        int total = item.Slots + (extra ? 1 : 0);
        int automatic = Math.Min(total, (int)Math.Floor(used.Skills / used.Lines * total + .5));
        var lines = used.Stats.Take(total - automatic).Concat(Enumerable.Repeat("", automatic)).ToList();
        while (lines.Count < total) lines.Add("-");
        return new(item.Name, lines.Take(item.Slots).ToArray(), extra ? lines[item.Slots] : null);
    }
}
