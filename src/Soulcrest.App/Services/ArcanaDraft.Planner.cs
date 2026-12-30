using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Services;

public sealed partial class ArcanaDraft
{
    private readonly Dictionary<string, Dictionary<int, int>> _legacy = [];
    private readonly Dictionary<string, SkillBuild> _builds = [];
    private CancellationTokenSource? _work;
    private SkillBuild? _pending;
    private bool _showMaxima, _showArcana;
    private readonly Dictionary<int, int> _arcanaMaxima = [];
    public int? ArcanaMaximum(int id) => !Build.Skills.Values.Any(s => s.Target.HasValue)
        ? Plan.Allowed[id][^1] : _arcanaMaxima.TryGetValue(id, out var value) ? value : null;
    public sealed record Alternative(int Id, string Label, int Value, SkillBuild Build);
    public Alternative? Suggestion { get; private set; }
    public Task ApplySuggestion() => Suggestion == null ? Task.CompletedTask : Submit(Suggestion.Build);
    private readonly Dictionary<int, int> _maxima = [];
    public event Action? Changed;
    public SkillSolution? Solution { get; private set; }
    public (int Used, int Capacity) SoulbindBudget(string[] pieces)
    {
        int used = 0, capacity = 0;
        var build = Build;
        foreach (var piece in pieces)
        {
            if (!build.Gear.TryGetValue(piece, out var binding)) continue;
            capacity += binding.All.Count(line => line == "" || int.TryParse(line, out _));
            used += Solution?.Gear.GetValueOrDefault(piece)?.Count(id => id > 0) ?? 0;
        }
        return (used, capacity);
    }

    /// <summary>Only automatic slots give the calculator soulbinds to assign; fixed skills just count.</summary>
    public bool HasAutomaticSlots => Editing.Gear.Values.Any(gear => gear.All.Contains(""));

    public bool Checking => _pending != null;
    public IReadOnlyDictionary<int, int> Maxima => _maxima;
    public bool CanImport => _legacy.GetValueOrDefault(ClassId)?.Count > 0;
    public string? Problem { get; private set; }
    public int Revision { get; private set; }
    public SkillBuild Build => Own(_builds) ?? new(
        Goals.ToDictionary(x => x.Key, x => new SkillInput(Arcana: x.Value)), []);
    public SkillBuild Editing => _pending ?? Build;
    public Dictionary<int, int> BoardResult { get; private set; } = [];
    /// <summary>Planned board levels as a comparable value; a new card distribution alone leaves it unchanged.</summary>
    public string BoardDemand => Solution is not { } solution ? "" : ClassId + ":" + string.Join(",", Build.Skills
        .Where(s => s.Value.Target.HasValue || s.Value.Board.HasValue).OrderBy(s => s.Key)
        .Select(s => $"{s.Key}={solution.Levels[s.Key].Board}"));
    public IEnumerable<int> BoardDifferences => BoardResult.Keys.Where(id =>
        Solution != null && Build.For(id) is { } pin && (pin.Board.HasValue || pin.Target.HasValue)
        && Solution.Levels[id].Board != BoardResult[id]);

    private void ChangePlannerClass(string job)
    {
        _work?.Cancel();
        _pending = null;
        Solution = null;
        Problem = null;
        _maxima.Clear();
        _arcanaMaxima.Clear();
        Suggestion = null;
        BoardResult = [];
        _worn = _aligned = null;
        _alignTimeouts = 0;
        // Levels of another class must not stay visible for one repaint.
        StopLive();
        LiveProblem = null;
        Revision++;
        if (Own(_builds) is { } saved)
        {
            // Do not display a partial plan while reloading a class.
            Apply([], persist: false);
            _ = Submit(saved, restoring: true);
        }
        else
        {
            Apply(Own(_drafts) ?? [], persist: false);
            if (_showMaxima && !UseLiveGear) _ = Submit(Build);
        }
    }

    public void FocusSection(string section)
    {
        if (section != "arcana") _showArcana = false;
        if (section != "skill-planner") _showMaxima = false;
    }

    public void ShowArcanaMaxima()
    {
        _showArcana = true;
        if (!Checking && _arcanaMaxima.Count < Plan.Allowed.Count && Build.Skills.Values.Any(s => s.Target.HasValue))
            _ = Submit(Build);
    }

    public void ShowMaxima()
    {
        _showMaxima = true;
        // A search without an answer gets another try with every visit.
        if (_liveFailed) _liveRequest = null;
        _liveFailed = false;
        if (UseLiveGear) FollowLiveGear();
        else if (!Checking && _maxima.Count < Plan.Allowed.Count) _ = Submit(Build);
    }

    public Task Edit(int id, SkillInput input)
    {
        var next = Editing;
        // Removing one target by hand also frees the slots that were only kept for it.
        if (next.For(id).Target.HasValue && !input.Target.HasValue) next = next.Release(id);
        return Submit(next.Set(id, input));
    }
    public Task Bind(string piece, GearBinding binding) => Submit(Editing.Bind(piece, binding));

    public Task Import()
    {
        var next = Build;
        if (_legacy.TryGetValue(ClassId, out var values))
            foreach (var (id, value) in values)
                next = next.Set(id, next.For(id) with { Arcana = value });
        return Submit(next);
    }

    public Task ClearArcana()
    {
        var next = Editing;
        foreach (var (id, pin) in next.Skills)
            next = next.Set(id, pin with { Arcana = null });
        // Fixed soulbinds stay in the build anyway; the automatic ones are kept as they are shown now.
        if (Solution is { } shown) next = next.Hold(shown.Gear);
        return Submit(next);
    }

    public void CompareBoard(string job, IEnumerable<int> nodes)
    {
        if (ClassId != job || Solution == null) return;
        var ids = nodes.ToHashSet();
        var gains = DaevanionCatalog.Default.Boards.Where(b => b.ClassId == job)
            .SelectMany(b => b.Nodes).Where(n => ids.Contains(n.Id)).SelectMany(n => n.Effects)
            .Where(e => e.SkillId != null).GroupBy(e => e.SkillId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.LevelIncrement));
        BoardResult = Solution.Levels.Keys.ToDictionary(id => id, id => gains.GetValueOrDefault(id));
        Changed?.Invoke();
    }

    public Task UseBoard()
    {
        var next = Build;
        foreach (var (id, value) in BoardResult)
        {
            var pin = next.For(id);
            if (pin.Board is int locked && locked != value)
            {
                Suggestion = null;
                Problem = "Board-Fixierung lösen, bevor die Route übernommen wird.";
                Changed?.Invoke();
                return Task.CompletedTask;
            }
            if (pin.Target.HasValue && !pin.Board.HasValue)
                next = next.Set(id, pin with { Board = value });
        }
        return Submit(next);
    }

    // Suggest only a change proven feasible with all other user constraints intact.
    private static Alternative? Suggest(string job, SkillBuild before, SkillBuild next, CancellationToken token)
    {
        foreach (var (id, pin) in next.Skills.OrderBy(pair => before.For(pair.Key) == pair.Value))
        {
            if (!ArcanaPools.ForClass(job).ContainsKey(id)) continue;
            if (pin.Target is int target)
            {
                var best = SkillPlanner.Solve(job, next.Set(id, pin with { Target = null }), id, token);
                if (best != null && best.Levels[id].Total < target)
                {
                    var value = best.Levels[id].Total;
                    return new(id, "Ziellevel", value, next.Set(id, pin with { Target = value }));
                }
            }
            foreach (var (label, free) in new[] {
                ("Ränge", pin with { Ranks = null }), ("Board", pin with { Board = null }),
                ("Arcana", pin with { Arcana = null }), ("Gear", pin with { Gear = null }) })
            {
                if (free == pin || free == before.For(id) && before.Gear == next.Gear) continue;
                var alternative = next.Set(id, free);
                if (SkillPlanner.Solve(job, alternative, token: token) != null)
                    return new(id, label, -1, alternative);
            }
        }
        return null;
    }

    private static Dictionary<int, int> GoalsOf(SkillBuild build, SkillSolution solution)
    {
        var goals = new Dictionary<int, int>();
        foreach (var (id, pin) in build.Skills)
        {
            if (pin.Arcana is int value) goals[id] = value;
            else if (pin.Target.HasValue && solution.Levels[id].Arcana > 0) goals[id] = solution.Levels[id].Arcana;
        }
        return goals;
    }

    private (string Key, object? Build, object? Goals, ArcanaPlan Plan, IReadOnlyDictionary<int, int> Levels,
        IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? Worn, int Timeouts, long RetryAt, Dictionary<string, int[]>? Gear)? _livePlan;
    internal delegate SkillSolution? LiveSolver(string job, SkillBuild build, IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? worn);
    internal LiveSolver LiveSolve { get; init; } = (job, build, worn) => SkillPlanner.Solve(job, build, worn: worn);
    internal Func<long> LiveClock { get; init; } = () => Environment.TickCount64;

    /// <summary>
    /// The plan of the character being played, for the overlay. The page may show another saved profile meanwhile;
    /// that never changes the overlay, and the overlay never changes the page.
    /// </summary>
    public async Task<(ArcanaPlan Plan, IReadOnlyDictionary<int, int> Goals)> PlanFor(string? profile, string job)
    {
        var key = string.IsNullOrEmpty(profile) ? job : profile + "/" + job;
        if (ClassId == job && (_key == key || string.IsNullOrEmpty(profile)))
        {
            FollowWornCards();
            return (Plan, Goals);
        }
        var worn = WornFor(key);
        var build = _builds.GetValueOrDefault(key) ?? _builds.GetValueOrDefault(job);
        var goals = _drafts.GetValueOrDefault(key) ?? _drafts.GetValueOrDefault(job);
        // The same inputs as before; only the worn cards may differ.
        var last = _livePlan is { } saved && saved.Key == key && ReferenceEquals(saved.Build, build) && ReferenceEquals(saved.Goals, goals)
            ? saved : ((string, object?, object?, ArcanaPlan Plan, IReadOnlyDictionary<int, int> Levels,
                IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? Worn, int Timeouts, long RetryAt, Dictionary<string, int[]>? Gear)?)null;
        var sameCards = last is { } previous && EquippedArcana.Same(previous.Worn, worn);
        if (sameCards && (last!.Value.Timeouts == 0 || LiveClock() < last.Value.RetryAt)) return (last.Value.Plan, last.Value.Levels);
        var (plan, levels, timeout, gear) = await Task.Run<(ArcanaPlan, IReadOnlyDictionary<int, int>, bool, Dictionary<string, int[]>?)>(() =>
        {
            var calculator = new ArcanaCalculator(job);
            if (build is null)
            {
                var basis = calculator.Calculate(goals ?? [])!;
                return (Nearest(job, goals ?? [], worn) is { } cards ? basis with { Cards = cards } : basis, goals ?? [], false, null);
            }
            try
            {
                if (LiveSolve(job, build, worn) is { } solution)
                    return (new ArcanaPlan(solution.Cards, new Dictionary<int, int[]>()), GoalsOf(build, solution), false, solution.Gear);
            }
            catch (SkillLimitException)
            {
                // The game may load the processor. The last plan for these inputs stays valid whatever cards are worn.
                if (last is { } valid) return (valid.Plan, valid.Levels, true, valid.Gear);
                return (calculator.Calculate(new Dictionary<int, int>())!, new Dictionary<int, int>(), true, null);
            }
            return (calculator.Calculate(new Dictionary<int, int>())!, new Dictionary<int, int>(), false, null);
        });
        // A timeout is never the final answer: try again after 10 s, then at growing intervals up to 5 minutes.
        var timeouts = timeout ? (sameCards ? last!.Value.Timeouts : 0) + 1 : 0;
        var retryAt = timeout ? LiveClock() + Math.Min(300_000, 10_000L << Math.Min(timeouts - 1, 5)) : 0;
        _livePlan = (key, build, goals, plan, levels, worn, timeouts, retryAt, gear);
        return (plan, levels);
    }

    /// <summary>
    /// Planned soulbinds by piece of the character being played, as the Gear tab shows them. Empty without a plan,
    /// null while the character is changing. Without a solution the chosen targets stay and automatic slots are open.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, Components.GearPresentation.PiecePlan>?> SoulbindTargetsFor(string? profile, string job)
    {
        var key = string.IsNullOrEmpty(profile) ? job : profile + "/" + job;
        SkillBuild? build;
        Dictionary<string, int[]>? gear;
        if (ClassId == job && (_key == key || string.IsNullOrEmpty(profile))) (build, gear) = (Build, Solution?.Gear);
        else
        {
            await PlanFor(profile, job);
            if (_livePlan is not { } live || live.Key != key) return null;
            (build, gear) = (live.Build as SkillBuild, live.Gear);
        }
        if (build is null) return new Dictionary<string, Components.GearPresentation.PiecePlan>();
        return build.Gear.ToDictionary(piece => piece.Key,
            piece => Components.GearPresentation.Targets(piece.Value, gear is null ? null : gear.GetValueOrDefault(piece.Key) ?? []));
    }

    public async Task Submit(SkillBuild next, bool restoring = false, Action? accepted = null)
    {
        _work?.Cancel();
        using var source = new CancellationTokenSource();
        _work = source;
        var token = source.Token;
        var job = ClassId;
        var key = _key;
        var calculator = _calculator;
        var worn = WornFor(key);
        _pending = next;
        Suggestion = null;
        Problem = null;
        Changed?.Invoke();
        try
        {
            var previous = Build;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var (solution, allowed, suggestion) = await Task.Run(() =>
            {
                var result = SkillPlanner.Solve(job, next, token: token, worn: worn);
                var manual = next.Skills.Where(x => x.Value.Arcana.HasValue)
                    .ToDictionary(x => x.Key, x => x.Value.Arcana!.Value);
                return (result, result == null ? null : calculator.Calculate(manual)?.Allowed,
                    result == null && !restoring ? Suggest(job, previous, next, token) : null);
            }, token);
            token.ThrowIfCancellationRequested();
            _pending = null;
            Revision++;
            if (solution == null || allowed == null)
            {
                Problem = restoring ? "Gespeicherter Plan ist ungültig. Bitte Eingaben prüfen."
                    : "Änderung nicht möglich. Ziel anpassen, eine Fixierung lösen oder einen passenden Gear-Slot freigeben.";
                Suggestion = suggestion;
                // Without an own empty plan the older shared class plan would silently take its place.
                if (restoring && key != job && _builds.ContainsKey(key)) _builds[key] = new([], []);
                else if (restoring) _builds.Remove(job);
            }
            else
            {
                if (next.Skills.Count == 0 && next.Gear.Count == 0) BoardResult = [];
                _builds[key] = next;
                accepted?.Invoke();
                _worn = _aligned = worn;
                Solution = solution;
                Plan = new(solution.Cards, allowed);
                var goals = GoalsOf(next, solution);
                _drafts[key] = goals;
                _maxima.Clear();
                _arcanaMaxima.Clear();
                Volatile.Write(ref _health, new Summary(true, solution.Cards.Count, solution.Levels.Count,
                    goals.Count, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds));
                if (!restoring) Save();
            }
            // A rejected edit keeps the old plan, which may still wait for changed cards.
            FollowWornCards();
            FollowLiveGear();
            Changed?.Invoke();
            if (Solution == null) return;
            var current = Build;
            // Coalesce rapid +/- edits and stop the previous pass before rendering more limits.
            await Task.Delay(75, token);
            int updated = 0;
            foreach (int id in Solution.Levels.Keys)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (_showMaxima && !UseLiveGear && !_maxima.ContainsKey(id))
                    {
                        int maximum = await Task.Run(() => SkillPlanner.Solve(job, current, id, token)!.Levels[id].Total, token);
                        token.ThrowIfCancellationRequested();
                        _maxima[id] = maximum;
                        if (++updated % 4 == 1) Changed?.Invoke();
                    }
                    if (_showArcana && ArcanaMaximum(id) == null)
                    {
                        int maximum = await Task.Run(() => SkillPlanner.Solve(job, current, id, token, maximizeArcana: true)!.Levels[id].Arcana, token);
                        token.ThrowIfCancellationRequested();
                        _arcanaMaxima[id] = maximum;
                        if (++updated % 4 == 1) Changed?.Invoke();
                    }
                }
                catch (SkillLimitException)
                {
                    token.ThrowIfCancellationRequested();
                    Problem = "Berechnung unvollständig. Bitte erneut versuchen.";
                    Changed?.Invoke();
                }
            }
            if (updated > 0) Changed?.Invoke();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (InvalidOperationException) when (!token.IsCancellationRequested)
        {
            _pending = null;
            Problem = "Berechnung unvollständig. Bitte erneut versuchen.";
            FollowWornCards();
            Changed?.Invoke();
        }
        finally
        {
            if (_work == source) _work = null;
        }
    }
}