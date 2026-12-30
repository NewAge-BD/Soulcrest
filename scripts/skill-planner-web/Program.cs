using System.Text.Encodings.Web;
using System.Text.Json;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;

// Writes the data of the standalone web planner from the same catalogs and rules the app uses, and reference answers of
// the app's solvers for the JavaScript tests: dotnet run --project scripts/skill-planner-web -- <catalog.json> [<reference.json>]
if (args.Length is < 1 or > 2) { Console.Error.WriteLine("Usage: <catalog.json> [<reference.json>]"); return 2; }
var json = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
File.WriteAllText(args[0], JsonSerializer.Serialize(Catalog(), json) + "\n");
if (args.Length == 2) File.WriteAllText(args[1], JsonSerializer.Serialize(References(), json) + "\n");
return 0;

static string[] Text(DaevanionText text) => [text.De, text.En];

static object Catalog()
{
    var catalog = DaevanionCatalog.Default;
    var jobs = catalog.Classes.Where(c => ArcanaPools.ForClass(c.Id).Count > 0).ToArray();
    // Equal nodes repeat on every board, so a node only names its kind.
    var kinds = new List<object>();
    var kindIndex = new Dictionary<string, int>();
    int Kind(DaevanionNode node, int cost)
    {
        var kind = new
        {
            frame = node.FrameAssetId["ut_fwindow_daevanion_node_".Length..^"_sprite".Length], cost,
            title = Text(node.Title),
            key = DaevanionStatPlanner.KeyOf(node), stat = DaevanionStatPlanner.KindOf(node),
            effects = node.Effects.Select(e => new { stat = e.StatId, skill = e.SkillId, amount = e.Amount, text = Text(e.DisplayAmount), label = Text(e.ShortLabel) })
        };
        var id = JsonSerializer.Serialize(kind);
        if (!kindIndex.TryGetValue(id, out int index)) { kindIndex[id] = index = kinds.Count; kinds.Add(kind); }
        return index;
    }
    object Board(DaevanionBoard board, int level) => new
    {
        id = board.Id, family = board.FamilyId, name = Text(board.Name), level,
        nodes = DaevanionRuleCatalog.NodesOf(board).Select(n => new[] { n.Node.Id, n.Node.Row, n.Node.Column, Kind(n.Node, n.Cost) }).ToArray()
    };
    var classes = jobs.Select(job =>
    {
        var pool = ArcanaPools.ForClass(job.Id);
        var rules = DaevanionRuleCatalog.Default.ForClass(job.Id);
        return new
        {
            id = job.Id, name = Text(job.Name),
            skills = catalog.Skills.Where(s => s.ClassId == job.Id).Select(s => new
            {
                id = s.Id, name = Text(s.Name), active = s.Kind == DaevanionSkillKind.Active,
                card = (int)pool[s.Id], icon = catalog.GetAsset(s.ImageAssetId)!.Path
            }),
            boards = rules.Select(b => Board(b.Board, b.MinimumLevel)).Append(Board(MarchutanBoard.For(rules[0].Board), 0)).ToArray()
        };
    }).ToArray();
    object Score((int Score, bool Estimated)? step) => step is { } known ? new object[] { known.Score, known.Estimated } : null!;
    var absent = Absent();
    var types = SkillGear.Items.Select(i => i.Type).Distinct().Order(StringComparer.Ordinal).ToArray();
    return new
    {
        version = 1, budget = SkillPlanner.Budget, costs = Enumerable.Range(0, 10).Select(SkillPlanner.Cost),
        marchutanPoints = MarchutanBoard.MaximumPoints,
        stats = catalog.Stats.ToDictionary(s => s.Id, s => Text(s.Name)),
        cardStats = Enum.GetValues<ArcanaCard>().SelectMany(ArcanaSet.For).SelectMany(s => new[] { s.Stat, s.SecondStat }).OfType<string>().Distinct()
            .ToDictionary(id => id, id => new[] { CombatEffectCatalog.Default.StatLabel(id, "de"), CombatEffectCatalog.Default.StatLabel(id, "en") }),
        marchutanStats = MarchutanBoard.Stats.ToDictionary(s => s.Id, s => Text(s.Name)),
        scores = new[] { DaevanionSkillKind.Passive, DaevanionSkillKind.Active }.Select(kind => new
        {
            steps = Enumerable.Range(0, 42).Select(level => level < 2 ? null! : Score(CombatScoreWeights.SkillStepOrEstimate(kind, level))),
            totals = Enumerable.Range(0, 42).Select(level => CombatScoreWeights.SkillTotal(kind, level)).Select(t => new object[] { t.Score, t.Estimated, t.Complete })
        }),
        cards = Enum.GetValues<ArcanaCard>().Select(card => new
        {
            id = card.ToString(),
            sets = ArcanaSet.For(card).Select(s => new { id = s.Id, name = s.Name, stats = new[] { s.Stat, s.SecondStat }.OfType<string>(), points = s.PointsPerStatAtPlusFive, image = s.Image(card) })
        }),
        active = SkillGear.Active, passive = SkillGear.Passive, attributes = SkillGear.Attributes, pools = SkillGear.Pools,
        weights = types.ToDictionary(t => t, t => Weights(t)),
        items = SkillGear.Items.Where(i => !absent.Contains(i.Ids[0])).Select(i => new object[] { i.Type, i.Job, i.Name, i.Grade, i.Slots, i.Level, i.Icon }),
        kinds, classes
    };
}

// Items the current Global client does not contain cannot be worn, so the website does not offer them.
static HashSet<int> Absent()
{
    using var stream = typeof(SkillGear).Assembly.GetManifestResourceStream("Soulcrest.SkillGear.json")!;
    using var document = JsonDocument.Parse(stream);
    return [.. document.RootElement.GetProperty("Items").EnumerateArray().Where(i => i.TryGetProperty("Absent", out _)).Select(i => i.GetProperty("Ids")[0].GetInt32())];
}

// The catalog keeps the attribute weights private, so they are read from the same embedded file.
static Dictionary<string, decimal> Weights(string type)
{
    using var stream = typeof(SkillGear).Assembly.GetManifestResourceStream("Soulcrest.SkillGear.json")!;
    using var document = JsonDocument.Parse(stream);
    return document.RootElement.GetProperty("Weights").GetProperty(type).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDecimal());
}

static object References()
{
    var skills = new List<object>();
    var arcana = new List<object>();
    var boards = new List<object>();
    var jobs = DaevanionCatalog.Default.Classes.Select(c => c.Id).Where(id => ArcanaPools.ForClass(id).Count > 0).ToArray();
    for (int seed = 0; seed < 90; seed++)
    {
        var random = new Random(seed);
        var job = jobs[seed % jobs.Length];
        var ids = ArcanaPools.ForClass(job).Keys.ToArray();
        var build = SkillBuild.Empty;
        var targets = seed % 9 == 8 ? 22 : 2 + seed % 11;
        foreach (int id in ids.OrderBy(_ => random.Next()).Take(targets))
        {
            var pin = new SkillInput(Target: random.Next(3) == 0 ? 20 : random.Next(6, 19));
            if (random.Next(8) == 0) pin = pin with { Board = random.Next(5) };
            if (random.Next(8) == 0) pin = pin with { Ranks = random.Next(10) };
            if (random.Next(8) == 0) pin = pin with { Arcana = random.Next(9) };
            if (random.Next(12) == 0) pin = pin with { Gear = random.Next(3) };
            if (random.Next(15) == 0) pin = pin with { Target = null };
            build = build.Set(id, pin);
        }
        foreach (var piece in SkillGear.Active.Concat(SkillGear.Passive).Where(_ => random.Next(5) > 0))
        {
            var pool = ids.Where(id => (ArcanaPools.ForClass(job)[id] is ArcanaCard.Parchment or ArcanaCard.Compass) == SkillGear.Active.Contains(piece)).ToArray();
            var lines = Enumerable.Range(0, random.Next(1, 6)).Select(_ => random.Next(3) == 0 ? "-" : "").ToArray();
            if (random.Next(4) == 0) lines[0] = pool[random.Next(pool.Length)].ToString();
            build = build.Bind(piece, new("", lines, random.Next(3) == 0 ? "" : null));
        }
        if (seed % 6 == 5 && SkillPlanner.Solve(job, build) is { } before)
            build = build.Hold(before.Gear) is var held && held.Skills.Keys.FirstOrDefault() is > 0 and var first ? held.Set(first, new()) : build;
        SkillSolution? solution;
        try { solution = SkillPlanner.Solve(job, build); }
        catch (SkillLimitException) { continue; }
        Dictionary<int, int>? maxima = null, cards = null;
        if (solution is not null && seed % 3 == 0)
        {
            maxima = ids.ToDictionary(id => id, id => SkillPlanner.Solve(job, build, id)!.Levels[id].Total);
            cards = ids.ToDictionary(id => id, id => SkillPlanner.Solve(job, build, id, maximizeArcana: true)!.Levels[id].Arcana);
        }
        int? kept = solution is null ? null : solution.Gear.Sum(g => build.Held?.GetValueOrDefault(g.Key)?.Count(id => id > 0 && g.Value.Contains(id)) ?? 0);
        skills.Add(new { job, build = Web(build), gear = solution?.Levels.Values.Sum(level => level.Gear), kept, maxima, cards });
    }
    for (int seed = 0; seed < 27; seed++)
    {
        var random = new Random(1000 + seed);
        var job = jobs[seed % jobs.Length];
        var goals = ArcanaPools.ForClass(job).Keys.OrderBy(_ => random.Next()).Take(seed % 8).ToDictionary(id => id, _ => random.Next(0, 9));
        arcana.Add(new { job, goals, allowed = new ArcanaCalculator(job).Calculate(goals)?.Allowed });
    }
    for (int seed = 0; seed < 27; seed++)
    {
        var random = new Random(2000 + seed);
        var job = jobs[seed % jobs.Length];
        int level = seed % 3 == 0 ? 35 : 45;
        var levels = ArcanaPools.ForClass(job).Keys.OrderBy(_ => random.Next()).Take(2 + seed % 9).ToDictionary(id => id, _ => random.Next(1, level == 35 ? 4 : 5));
        // The smallest cost for at least these levels is never above the one for exactly these.
        boards.Add(new { job, level, levels, points = DaevanionMinimum.Points(job, levels, level) });
    }
    return new { skills, arcana, boards };
}

static object Web(SkillBuild build) => new
{
    skills = build.Skills.ToDictionary(s => s.Key, s => new Dictionary<string, int?> { ["target"] = s.Value.Target, ["ranks"] = s.Value.Ranks, ["board"] = s.Value.Board, ["arcana"] = s.Value.Arcana, ["gear"] = s.Value.Gear }
        .Where(p => p.Value.HasValue).ToDictionary(p => p.Key, p => p.Value)),
    gear = build.Gear.ToDictionary(g => g.Key, g => new { item = g.Value.Item, lines = g.Value.Lines, philosopher = g.Value.Philosopher }),
    held = build.Held
};
