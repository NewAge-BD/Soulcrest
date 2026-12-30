using Google.OrTools.Sat;

namespace Soulcrest.Core.Combat;

/// <summary>One Arcana card the character owns, with its current levels. Only a worn card can be unreadable and then has no lines.</summary>
public sealed record OwnedArcanaCard(ArcanaCard Card, string? Set, ArcanaLine[] Lines, bool Worn)
{
    /// <summary>The upgrade level 0 to 5 the game reports; null for a card saved before 2026-12-30. The lines already contain it.</summary>
    public int? Enchant { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool Unread => Lines.Length == 0;
    /// <summary>What the card is worth for a plan. Two cards with the same key are interchangeable.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Key => Set + ":" + string.Join(",", Lines.OrderBy(l => l.SkillId).Select(l => l.SkillId + "+" + l.Level));
    /// <summary>This can be the card with that key after upgrades: the same set and skills, no lower level and at least one higher one.</summary>
    public bool Raises(string key)
    {
        if (Unread || key == Key || !key.StartsWith(Set + ":", StringComparison.Ordinal)) return false;
        var before = key[(key.IndexOf(':') + 1)..].Split(',').Select(l => l.Split('+')).ToArray();
        return before.Length == Lines.Length && before.All(l => l.Length == 2 && int.TryParse(l[0], out int skill) && int.TryParse(l[1], out int level) &&
            Lines.Any(now => now.SkillId == skill && now.Level >= level));
    }
    public static bool Same(IReadOnlyList<OwnedArcanaCard>? a, IReadOnlyList<OwnedArcanaCard>? b) => ReferenceEquals(a, b) ||
        a is not null && b is not null && a.Count == b.Count && a.Zip(b).All(p => p.First.Card == p.Second.Card &&
            p.First.Set == p.Second.Set && p.First.Enchant == p.Second.Enchant && p.First.Worn == p.Second.Worn && p.First.Lines.SequenceEqual(p.Second.Lines));
}

/// <summary>One soulbind slot of a worn piece. The ID names what is bound there, so a rerolled slot is a new, fixed one.</summary>
/// <param name="Skill">0 for an attribute or an empty slot.</param>
/// <param name="Free">User request 2026-12-29: the player would reroll this slot, so the planner may choose its skill.</param>
public sealed record LiveSlot(string Id, int Skill, int Level, bool Free = false)
{
    public const string EmptyPrefix = "-";
    [System.Text.Json.Serialization.JsonIgnore] public bool Empty => Id.StartsWith(EmptyPrefix, StringComparison.Ordinal);
}

public sealed record LivePiece(string Key, int ItemId, LiveSlot[] Slots)
{
    public static bool Same(LivePiece a, LivePiece b) => a.Key == b.Key && a.ItemId == b.ItemId && a.Slots.SequenceEqual(b.Slots);
}

/// <param name="Gear">Skill levels the worn gear grants right now.</param>
/// <param name="ActiveSoulbinds">Skill soulbinds on weapon, guard and rings.</param>
/// <param name="PassiveSoulbinds">Skill soulbinds on all other pieces.</param>
/// <param name="AllCards">False while only the cards of the Arcana sets are known, not the whole inventory.</param>
public sealed record LiveEquipment(IReadOnlyDictionary<int, int> Gear, IReadOnlyList<OwnedArcanaCard> Cards,
    int ActiveSoulbinds, int PassiveSoulbinds, bool AllCards, DateTimeOffset ObservedAt)
{
    /// <summary>The pieces with skill soulbinds. Their slots are facts unless they are free.</summary>
    public IReadOnlyList<LivePiece> Pieces { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public int FreeSlots => Pieces.Sum(p => p.Slots.Count(s => s.Free));

    /// <summary>The time alone never asks for a new calculation.</summary>
    public static bool Same(LiveEquipment? a, LiveEquipment? b) => ReferenceEquals(a, b) || a is not null && b is not null &&
        a.AllCards == b.AllCards && a.ActiveSoulbinds == b.ActiveSoulbinds && a.PassiveSoulbinds == b.PassiveSoulbinds &&
        a.Gear.Count == b.Gear.Count && !a.Gear.Except(b.Gear).Any() && OwnedArcanaCard.Same(a.Cards, b.Cards) &&
        a.Pieces.Count == b.Pieces.Count && a.Pieces.Zip(b.Pieces).All(p => LivePiece.Same(p.First, p.Second));
}

public sealed record LiveSkillSolution(Dictionary<int, SkillAllocation> Levels, Dictionary<ArcanaCard, OwnedArcanaCard> Cards)
{
    public int Points => Levels.Values.Sum(x => x.Cost);
    /// <summary>New skills by piece and slot ID. A free slot that is missing here keeps what is bound now.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Rerolls { get; init; } = new Dictionary<string, IReadOnlyDictionary<string, int>>();
}

/// <param name="Level">What the skill could reach without the targets that hold it back.</param>
/// <param name="Skills">The fewest reached targets that would have to give way.</param>
public sealed record LiveLimit(int Level, int[] Skills);

/// <summary>
/// User request 2026-12-25: the best plan with the gear worn now and the owned Arcana cards. Gear and card values are
/// facts here; only skill points, board levels, the choice of one owned card per slot and the slots the player freed are open.
/// </summary>
public static class LiveSkillPlanner
{
    private const string Parameters = "num_search_workers:1 random_seed:0 linearization_level:2 max_time_in_seconds:5";

    /// <summary>Targets may be out of reach, but the fixed ranks and boards have to be possible.</summary>
    public static bool Valid(string job, IReadOnlyDictionary<int, SkillInput> skills)
    {
        var pool = ArcanaPools.ForClass(job);
        return pool.Count > 0 && skills.All(s => pool.ContainsKey(s.Key) && s.Value is { } pin &&
            pin.Target is null or >= 1 and <= 40 && pin.Ranks is null or >= 0 and <= 9 && pin.Board is null or >= 0 and <= 4) &&
            skills.Values.Sum(pin => SkillPlanner.Cost(pin.Ranks ?? 0)) <= SkillPlanner.Budget;
    }

    /// <summary>
    /// User decision 2026-12-29: a target set earlier stays. The targets are reached in the order of the given inputs, a later one never
    /// takes a reached one away. Then come fewest missing levels, rerolled soulbinds, card changes and board levels.
    /// </summary>
    public static LiveSkillSolution? Solve(string job, IReadOnlyDictionary<int, SkillInput> skills, LiveEquipment equipment,
        CancellationToken token = default) => Run(job, skills, equipment, null, null, token);

    /// <summary>
    /// The highest level of one skill while every other target the plan reaches stays reached. Targets that are out of reach do not
    /// hold any card or point back.
    /// </summary>
    public static int Maximum(string job, IReadOnlyDictionary<int, SkillInput> skills, LiveEquipment equipment,
        LiveSkillSolution plan, int skill, CancellationToken token = default) =>
        Run(job, skills, equipment, plan, skill, token)!.Levels[skill].Total;

    /// <summary>The reached targets that keep a skill at its maximum; null if it could not get higher without them either.</summary>
    /// <param name="wanted">Asks for this level instead of the entered target.</param>
    public static LiveLimit? Limit(string job, IReadOnlyDictionary<int, SkillInput> skills, LiveEquipment equipment,
        LiveSkillSolution plan, int skill, int maximum, CancellationToken token = default, int? wanted = null)
    {
        var reached = skills.Where(s => s.Key != skill && plan.Levels[s.Key].Total >= s.Value.Target).ToArray();
        if (reached.Length == 0) return null;
        // An open target asks only for its own level, not for everything that would be possible.
        int goal = wanted ?? (skills.GetValueOrDefault(skill)?.Target is { } target && target > maximum ? target : 40);
        var free = Run(job, skills, equipment, plan, skill, token, goal)!;
        int level = Math.Min(goal, free.Levels[skill].Total);
        return level <= maximum ? null : new(level, [.. reached.Where(s => free.Levels[s.Key].Total < s.Value.Target).Select(s => s.Key)]);
    }

    /// <summary>
    /// User report 2026-12-30: the inputs after a skill took the level of its limit. The targets named there drop to the highest levels
    /// that still fit, every other reached target stays, and open ones follow last.
    /// </summary>
    public static Dictionary<int, SkillInput> Prefer(string job, IReadOnlyDictionary<int, SkillInput> skills, LiveEquipment equipment,
        LiveSkillSolution plan, int skill, LiveLimit limit, CancellationToken token = default)
    {
        bool Open(KeyValuePair<int, SkillInput> s) => plan.Levels[s.Key].Total < s.Value.Target;
        var next = new Dictionary<int, SkillInput> { [skill] = (skills.GetValueOrDefault(skill) ?? new()) with { Target = limit.Level } };
        foreach (var (id, input) in skills.Where(s => s.Key != skill && !Open(s)).OrderBy(s => limit.Skills.Contains(s.Key))) next.Add(id, input);
        var after = Solve(job, next, equipment, token)!;
        foreach (int id in limit.Skills) next[id] = next[id] with { Target = Math.Min(next[id].Target!.Value, after.Levels[id].Total) };
        foreach (var (id, input) in skills.Where(s => s.Key != skill && Open(s))) next.Add(id, input);
        return next;
    }

    /// <summary>User request 2026-12-30: the owned cards that can be used without losing a target the plan reaches.</summary>
    public static HashSet<OwnedArcanaCard> Remaining(string job, IReadOnlyDictionary<int, SkillInput> skills, LiveEquipment equipment,
        LiveSkillSolution plan, CancellationToken token = default)
    {
        var fitting = new HashSet<OwnedArcanaCard>(ReferenceEqualityComparer.Instance);
        if (skills.Any(s => plan.Levels[s.Key].Total >= s.Value.Target)) Run(job, skills, equipment, plan, null, token, fitting: fitting);
        else fitting.UnionWith(equipment.Cards);
        return fitting;
    }

    private static LiveSkillSolution? Run(string job, IReadOnlyDictionary<int, SkillInput> skills, LiveEquipment equipment,
        LiveSkillSolution? plan, int? maximize, CancellationToken token, int? release = null, HashSet<OwnedArcanaCard>? fitting = null)
    {
        token.ThrowIfCancellationRequested();
        if (!Valid(job, skills)) return null;
        var model = new CpModel();
        var picks = new List<(OwnedArcanaCard Card, BoolVar Used)>();
        var changes = new List<LinearExpr>();
        foreach (var group in equipment.Cards.GroupBy(c => c.Card))
        {
            // Nobody knows whether another card is better than an unread one, so that one stays.
            var options = (group.Any(c => c.Unread) ? group.Where(c => c.Unread).Take(1) : group).Select(card => (Card: card, Used: model.NewBoolVar(""))).ToArray();
            model.AddExactlyOne(options.Select(o => o.Used));
            // Every choice counts the same while nothing is worn in this slot.
            changes.AddRange(options.Where(o => !o.Card.Worn).Select(o => (LinearExpr)o.Used));
            picks.AddRange(options);
        }

        // A free slot either keeps its soulbind or takes a skill that the piece does not hold yet. As in the target plan, a new one gives one level.
        var binds = new List<(string Piece, string? Slot, int Skill, int Level, bool New, BoolVar Used)>();
        var released = new Dictionary<int, int>();
        foreach (var piece in equipment.Pieces)
        {
            var free = piece.Slots.Where(s => s.Free).ToArray();
            if (free.Length == 0) continue;
            var here = new List<BoolVar>();
            void Offer(int id, int level, string? slot)
            {
                var used = model.NewBoolVar("");
                here.Add(used);
                binds.Add((piece.Key, slot, id, level, slot is null, used));
            }
            foreach (var slot in free.Where(s => s.Skill > 0))
            {
                released[slot.Skill] = released.GetValueOrDefault(slot.Skill) + slot.Level;
                Offer(slot.Skill, slot.Level, slot.Id);
            }
            bool active = SkillGear.Active.Contains(piece.Key);
            foreach (var (id, group) in ArcanaPools.ForClass(job))
                if ((group is ArcanaCard.Parchment or ArcanaCard.Compass) == active && piece.Slots.All(s => s.Skill != id) &&
                    (maximize == id || skills.GetValueOrDefault(id)?.Target is not null)) Offer(id, 1, null);
            model.Add(LinearExpr.Sum(here) <= free.Length);
        }
        int Fixed(int id) => equipment.Gear.GetValueOrDefault(id) - released.GetValueOrDefault(id);

        var rows = new Dictionary<int, (IntVar Rank, IntVar Board, LinearExpr Level)>();
        var costs = new List<IntVar>();
        var missing = new List<IntVar>();
        var reached = new List<(int Id, BoolVar Met)>();
        foreach (int id in ArcanaPools.ForClass(job).Keys)
        {
            var pin = skills.GetValueOrDefault(id) ?? new();
            bool wanted = maximize == id || pin.Target.HasValue;
            var rank = model.NewIntVar(pin.Ranks ?? 0, pin.Ranks ?? (wanted ? 9 : 0), "");
            var board = model.NewIntVar(pin.Board ?? 0, pin.Board ?? (wanted ? 4 : 0), "");
            var arcana = LinearExpr.Sum(picks.Select(p => p.Card.Lines.Where(l => l.SkillId == id).Sum(l => l.Level) * p.Used));
            var level = rank + board + arcana + LinearExpr.Sum(binds.Where(b => b.Skill == id).Select(b => b.Level * b.Used)) + (1 + Fixed(id));
            var cost = model.NewIntVar(0, 21, "");
            // The same exact lines as in SkillPlanner.
            model.Add(cost >= rank);
            model.Add(cost >= 2 * rank - 3);
            model.Add(cost >= 4 * rank - 15);
            costs.Add(cost);
            rows[id] = (rank, board, level);
            if (pin.Target is not { } target || maximize == id) continue;
            if (plan is not null)
            {
                if (plan.Levels[id].Total < target) continue;
                if (release is null) { model.Add(level >= target); continue; }
                var kept = model.NewBoolVar("");
                model.Add(level >= target * kept);
                reached.Add((id, kept));
            }
            else
            {
                var gap = model.NewIntVar(0, target - 1, "");
                model.Add(gap >= target - level);
                missing.Add(gap);
                var met = model.NewBoolVar("");
                model.Add(gap <= (target - 1) * (1 - met));
                reached.Add((id, met));
            }
        }
        model.Add(LinearExpr.Sum(costs) <= SkillPlanner.Budget);
        if (fitting is not null)
        {
            // Every answer proves one more card in up to six places at once, the last one that no other card fits.
            while (picks.Where(p => !fitting.Contains(p.Card)).Select(p => p.Used).ToArray() is { Length: > 0 } unproven)
            {
                model.Maximize(LinearExpr.Sum(unproven));
                using var check = new CpSolver { StringParameters = Parameters };
                using var stop = token.Register(check.StopSearch);
                token.ThrowIfCancellationRequested();
                var status = check.Solve(model);
                token.ThrowIfCancellationRequested();
                if (status != CpSolverStatus.Optimal) throw new SkillLimitException($"Live skill planner: {status} for the remaining cards");
                if (check.ObjectiveValue < 0.5) break;
                fitting.UnionWith(picks.Where(p => check.BooleanValue(p.Used)).Select(p => p.Card));
            }
            return null;
        }
        // Three steps instead of one sum of weights: many equal targets would otherwise keep the solver from proving its answer in time.
        // Each step keeps the result of the one before. The last weights outweigh each other: 98 new soulbinds, 6 card changes, 54 card levels.
        // Ranks and boards are settled afterwards.
        var steps = new List<(LinearExpr Goal, bool Max)>();
        if (maximize is { } skill && release is { } goal)
        {
            var height = model.NewIntVar(0, goal, "");
            model.Add(height <= rows[skill].Level);
            steps.Add((height, true));
            steps.Add((LinearExpr.Sum(reached.Select(r => r.Met)), true));
        }
        else if (maximize is { } single) steps.Add((rows[single].Level, true));
        else
        {
            if (reached.Count > 0)
            {
                // Every target counts more than all behind it together.
                var order = skills.Keys.Reverse().Select((id, i) => (id, i)).ToDictionary(o => o.id, o => o.i);
                steps.Add((LinearExpr.Sum(reached.Select(r => (1L << order[r.Id]) * r.Met)), true));
                steps.Add((LinearExpr.Sum(missing), false));
            }
            steps.Add((700L * LinearExpr.Sum(binds.Where(b => b.New).Select(b => b.Used)) + 100L * LinearExpr.Sum(changes) -
                LinearExpr.Sum(picks.Select(p => p.Card.Lines.Sum(l => l.Level) * p.Used)), false));
        }
        using var solver = new CpSolver { StringParameters = Parameters };
        using var cancel = token.Register(solver.StopSearch);
        for (int step = 0; step < steps.Count; step++)
        {
            token.ThrowIfCancellationRequested();
            if (steps[step].Max) model.Maximize(steps[step].Goal); else model.Minimize(steps[step].Goal);
            var status = solver.Solve(model);
            token.ThrowIfCancellationRequested();
            if (status != CpSolverStatus.Optimal) throw new SkillLimitException($"Live skill planner: {status} in step {step}");
            if (step < steps.Count - 1) model.Add(steps[step].Goal == (long)Math.Round(solver.ObjectiveValue));
        }
        var cards = picks.Where(p => solver.BooleanValue(p.Used)).ToDictionary(p => p.Card.Card, p => p.Card);
        int Arcana(int id) => cards.Values.SelectMany(c => c.Lines).Where(l => l.SkillId == id).Sum(l => l.Level);
        var chosen = binds.Where(b => solver.BooleanValue(b.Used)).ToArray();
        if (maximize is not null)
            return new(rows.ToDictionary(r => r.Key, r => new SkillAllocation((int)solver.Value(r.Value.Rank),
                (int)solver.Value(r.Value.Board), Arcana(r.Key), Fixed(r.Key) + chosen.Where(b => b.Skill == r.Key).Sum(b => b.Level))), cards);
        var rerolls = new Dictionary<string, IReadOnlyDictionary<string, int>>();
        var gear = rows.Keys.ToDictionary(id => id, id => equipment.Gear.GetValueOrDefault(id));
        foreach (var piece in equipment.Pieces)
        {
            var added = chosen.Where(b => b.New && b.Piece == piece.Key).Select(b => b.Skill).Order().ToArray();
            if (added.Length == 0) continue;
            // Give up an empty slot first, then a skill the plan does not need, then an attribute. Everything else stays bound.
            // Two slots can hold the same skill, so the plan keeps slots and not skills.
            var needed = chosen.Where(b => !b.New && b.Piece == piece.Key).Select(b => b.Slot).ToHashSet();
            var slots = piece.Slots.Where(s => s.Free && !needed.Contains(s.Id))
                .OrderBy(s => s.Empty ? 0 : s.Skill == 0 ? 3 : skills.GetValueOrDefault(s.Skill)?.Target is null ? 1 : 2).Take(added.Length).ToArray();
            foreach (var slot in slots.Where(s => gear.ContainsKey(s.Skill))) gear[slot.Skill] -= slot.Level;
            foreach (int id in added) gear[id]++;
            rerolls[piece.Key] = slots.Zip(added).ToDictionary(p => p.First.Id, p => p.Second);
        }
        return new(Distribute(rows.Keys, skills, id => (Arcana(id), gear[id]), reached.Where(r => solver.BooleanValue(r.Met)).Select(r => r.Id).ToHashSet()), cards) { Rerolls = rerolls };
    }

    /// <summary>
    /// Ranks and boards for chosen cards. The targets the solver reaches get their ranks first, the rest shares what is left.
    /// Every further rank of a skill costs at least as much as the one before, so buying the cheapest useful rank first reaches the most levels, and spare points then replace the most board levels.
    /// </summary>
    private static Dictionary<int, SkillAllocation> Distribute(IEnumerable<int> ids, IReadOnlyDictionary<int, SkillInput> skills,
        Func<int, (int Arcana, int Gear)> facts, HashSet<int> reached)
    {
        var plan = new Dictionary<int, SkillAllocation>();
        foreach (int id in ids)
        {
            var pin = skills.GetValueOrDefault(id) ?? new();
            var (arcana, gear) = facts(id);
            int open = Math.Max(0, (pin.Target ?? 0) - 1 - arcana - gear - (pin.Ranks ?? 0));
            plan[id] = new(pin.Ranks ?? 0, pin.Board ?? Math.Min(4, open), arcana, gear);
        }
        int left = SkillPlanner.Budget - plan.Values.Sum(p => p.Cost);
        void Buy(Func<int, SkillAllocation, bool> useful, int boards)
        {
            while (plan.Where(p => p.Value.Ranks < 9 && skills.GetValueOrDefault(p.Key) is { Target: not null, Ranks: null } && useful(p.Key, p.Value))
                .Select(p => (Id: p.Key, Price: SkillPlanner.Cost(p.Value.Ranks + 1) - p.Value.Cost)).Where(p => p.Price <= left)
                .OrderBy(p => p.Price).ThenBy(p => p.Id).FirstOrDefault() is { Id: > 0 } next)
            {
                plan[next.Id] = plan[next.Id] with { Ranks = plan[next.Id].Ranks + 1, Board = plan[next.Id].Board - boards };
                left -= next.Price;
            }
        }
        Buy((id, row) => reached.Contains(id) && row.Total < skills[id].Target, 0);
        Buy((id, row) => row.Total < skills[id].Target, 0);
        Buy((id, row) => row.Board > 0 && skills[id].Board is null, 1);
        return plan;
    }
}
