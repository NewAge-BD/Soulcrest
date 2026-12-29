using System.Diagnostics;
using System.Text.Json;
using Soulcrest.Core.Pantheon;

namespace Soulcrest.App.Services;

/// <summary>Wanted God Stats per character and the best placement for them (user request 2026-12-29).</summary>
public sealed class PantheonPlanService
{
    private const long MaximumFileBytes = 4L << 20;
    private const int MaximumGoal = 999;
    private sealed record Choice(Dictionary<string, int> Goals, bool OwnedOnly = false);
    private sealed record Inputs(string Profile, string Faction, bool OwnedOnly, string Goals, string Owned, string Placed);

    /// <summary>Counts only; no character, item or goal names.</summary>
    public sealed record Summary(bool Reachable, int Goals, int Pool, int Chosen, bool OwnedOnly, double ElapsedMs);
    public Summary? Health => Volatile.Read(ref _health);
    private Summary? _health;

    private sealed record Edit(string Stat, int Value, int Previous);
    /// <summary>What the view shows. The previous numbers stay while the same character is calculated again.</summary>
    private sealed record State(PantheonPlan? Plan, bool Failed, bool Calculating);

    private readonly object _gate = new(), _saveGate = new();
    private readonly string? _path;
    private readonly bool _background;
    private readonly Dictionary<string, Choice> _choices = new(StringComparer.Ordinal);
    // Entered since the last answer, in order. Each one is limited by the goals before it.
    private readonly List<Edit> _edits = [];
    private PantheonSnapshot _snapshot = PantheonSnapshot.Empty;
    private string _faction = "", _profile = "";
    private Inputs? _solved;
    private CancellationTokenSource? _run;
    private State _state = new(null, false, false);
    private volatile bool _storageError;
    public bool StorageError => _storageError;

    /// <summary>Raised on a worker thread after a calculation in the background.</summary>
    public event Action? Changed;

    /// <summary>Replaced in tests to reach the failure path.</summary>
    internal Func<IReadOnlyList<PantheonDecor>, IReadOnlyDictionary<string, int>, IReadOnlySet<int>, IReadOnlySet<int>, CancellationToken, PantheonPlan> Solver { get; set; }
        = (pool, goals, owned, placed, token) => PantheonPlanner.Solve(pool, goals, owned, placed, token);

    /// <summary>The solver gave no answer; goals can still be changed and the calculation repeated.</summary>
    public bool Failed { get { lock (_gate) return _state.Failed; } }
    public bool Calculating { get { lock (_gate) return _state.Calculating; } }

    /// <summary>Each faction has its own decorations, so nothing is calculated without one.</summary>
    public bool IsFactionKnown { get { lock (_gate) return _faction.Length > 0; } }

    /// <summary>Null while the faction is unknown, before the first answer and after a failure.</summary>
    public PantheonPlan? Plan { get { lock (_gate) return _state.Plan; } }

    /// <summary>What every stat reaches without any goal, from the same item selection.</summary>
    public IReadOnlyDictionary<string, int> OpenLimits { get; private set; } = new Dictionary<string, int>();
    public IReadOnlyDictionary<string, int> Goals { get { lock (_gate) return Current.Goals; } }
    public bool OwnedOnly { get { lock (_gate) return OwnedOnlyNow; } }
    private bool OwnedOnlyNow => Current.OwnedOnly && _snapshot.IsOwnershipKnown;
    private Choice Current => _choices.GetValueOrDefault(_profile) ?? new([]);

    /// <param name="background">Calculates on a worker thread and reports through <see cref="Changed"/>.</param>
    public PantheonPlanService(string? path = null, bool background = false)
    {
        _background = background;
        if (path is null) return;
        try
        {
            if (File.Exists(path))
            {
                if (new FileInfo(path).Length > MaximumFileBytes) throw new InvalidDataException();
                foreach (var (profile, choice) in JsonSerializer.Deserialize<Dictionary<string, Choice?>>(File.ReadAllText(path)) ?? [])
                    if (choice?.Goals is { } goals)
                        _choices[profile] = choice with
                        {
                            Goals = goals.Where(goal => PantheonPlanner.Stats.Contains(goal.Key) && goal.Value is > 0 and <= MaximumGoal).ToDictionary()
                        };
            }
            _path = path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            // Never replace a file we could not read.
            _storageError = true;
        }
    }

    /// <summary>Follows the shown character. Unchanged facts never calculate again.</summary>
    public void Follow(PantheonSnapshot snapshot, string? faction)
    {
        var moved = false;
        lock (_gate)
        {
            // A read during a change of the source has no profile; that is not another character.
            var profile = string.IsNullOrEmpty(snapshot.ProfileId) ? _profile : snapshot.ProfileId;
            var known = faction is "elyos" or "asmodian" ? faction : "";
            // Goals entered before a character was known belong to the first one, unless it already has its own.
            if (profile.Length > 0 && _choices.Remove("", out var early))
            {
                if (!_choices.TryAdd(profile, early)) _edits.Clear();
                moved = true;
            }
            if (profile != _profile || known != _faction)
            {
                if (_profile.Length > 0 || known != _faction) _edits.Clear();
                _state = new(null, false, false);
            }
            _snapshot = snapshot; _profile = profile; _faction = known;
        }
        if (moved) Save();
        Calculate();
    }

    public void SetOwnedOnly(bool ownedOnly)
    {
        lock (_gate) _choices[_profile] = Current with { OwnedOnly = ownedOnly };
        Save();
        Calculate();
    }

    public void Reset()
    {
        lock (_gate) { _edits.Clear(); _choices[_profile] = Current with { Goals = [] }; }
        Save();
        Calculate();
    }

    /// <summary>Calculates the same goals once more after a failure.</summary>
    public void Retry()
    {
        lock (_gate) _solved = null;
        Calculate();
    }

    /// <summary>Sets a minimum value; more than the other goals allow becomes the highest possible value.</summary>
    public void SetGoal(string stat, int? value)
    {
        lock (_gate)
        {
            if (!PantheonPlanner.Stats.Contains(stat) || _faction.Length == 0) return;
            var previous = _edits.Find(edit => edit.Stat == stat)?.Previous ?? Current.Goals.GetValueOrDefault(stat);
            var goal = Math.Clamp(value ?? 0, 0, Math.Min(MaximumGoal, OpenLimits.GetValueOrDefault(stat)));
            _edits.RemoveAll(edit => edit.Stat == stat);
            _edits.Add(new(stat, goal, previous));
            _choices[_profile] = Current with { Goals = With(Current.Goals, stat, goal) };
        }
        Save();
        Calculate();
    }

    private static Dictionary<string, int> With(IReadOnlyDictionary<string, int> goals, string stat, int goal)
    {
        var next = goals.ToDictionary();
        if (goal == 0) next.Remove(stat); else next[stat] = goal;
        return next;
    }

    public void Maximize(string stat) { if (Limit(stat) is { } limit) SetGoal(stat, limit); }

    /// <summary>The next useful value. Stats found only on a colossus jump between the values of those items.</summary>
    public int Step(string stat, int direction)
    {
        PantheonDecor[] sources;
        int goal;
        lock (_gate)
        {
            goal = Current.Goals.GetValueOrDefault(stat);
            sources = Pool().Where(item => item.EffectAmount(stat) > 0).ToArray();
        }
        if (sources.Length == 0 || sources.Any(item => item.Category != PantheonDecorCategory.Colossus)) return Math.Max(0, goal + direction);
        var levels = sources.Select(item => item.EffectAmount(stat)).Append(0).Distinct().Order().ToArray();
        return direction > 0 ? levels.FirstOrDefault(level => level > goal, goal) : levels.LastOrDefault(level => level < goal, 0);
    }

    /// <summary>Highest value beside the other goals; null while unknown or when the other goals do not fit together.</summary>
    public int? Limit(string stat) => Plan?.Limits.TryGetValue(stat, out var limit) == true ? limit : null;

    private PantheonDecor[] Pool() => PantheonCatalog.Default.Items.Where(item => item.IncludesFaction(_faction)
        && (!OwnedOnlyNow || _snapshot.OwnedIds.Contains(item.Id))).ToArray();

    private void Save()
    {
        if (_path is null) return;
        lock (_saveGate)
        {
            Dictionary<string, Choice> choices;
            lock (_gate) choices = new(_choices);
            try { JsonFile.Save(_path, choices); _storageError = false; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _storageError = true; }
        }
    }

    private Inputs Facts(IReadOnlySet<int> placed) => new(_profile, _faction, OwnedOnlyNow,
        string.Join(',', Current.Goals.OrderBy(goal => goal.Key, StringComparer.Ordinal)),
        string.Join(',', _snapshot.OwnedIds.Order()), string.Join(',', placed.Order()));

    private void Calculate()
    {
        Action work;
        lock (_gate)
        {
            if (_faction.Length == 0)
            {
                _run?.Cancel(); _run = null; _solved = null;
                _state = new(null, false, false);
                return;
            }
            var placed = _snapshot.Slots.Where(slot => slot is { IsKnown: true, DecorId: > 0 }).Select(slot => slot.DecorId!.Value).ToHashSet();
            var inputs = Facts(placed);
            if (_solved == inputs) return;
            _solved = inputs;
            _run?.Cancel();
            var run = _run = new();
            var pool = Pool();
            var (owned, ownedOnly, goals, edits) = (_snapshot.OwnedIds, OwnedOnlyNow, Current.Goals, _edits.ToArray());
            OpenLimits = PantheonPlanner.Stats.ToDictionary(stat => stat, stat => PantheonPlanner.OpenLimit(pool, stat));
            _state = _state with { Failed = false, Calculating = true };
            work = () => Work(run, pool, goals, edits, owned, placed, ownedOnly);
        }
        if (_background) _ = Task.Run(work); else work();
    }

    private void Work(CancellationTokenSource run, PantheonDecor[] pool, IReadOnlyDictionary<string, int> wanted, Edit[] edits,
        IReadOnlySet<int> owned, IReadOnlySet<int> placed, bool ownedOnly)
    {
        var start = Stopwatch.GetTimestamp();
        PantheonPlan? plan = null;
        var goals = wanted.ToDictionary();
        try
        {
            foreach (var edit in edits) goals = With(goals, edit.Stat, edit.Previous);
            foreach (var edit in edits)
            {
                // Goals that already conflict can only be lowered.
                var limit = edit.Value == 0 ? 0 : PantheonPlanner.Limit(pool, goals, edit.Stat, run.Token) ?? edit.Previous;
                goals = With(goals, edit.Stat, Math.Min(edit.Value, limit));
            }
            plan = Solver(pool, goals, owned, placed, run.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            // An unanswered calculation must never leave the view waiting.
            LogFile.Error("Pantheon planner", error);
            goals = wanted.ToDictionary();
        }
        var limited = false;
        lock (_gate)
        {
            if (_run != run) return;
            _run = null;
            if (plan is not null)
            {
                _edits.Clear();
                limited = goals.Count != wanted.Count || goals.Any(goal => wanted.GetValueOrDefault(goal.Key) != goal.Value);
                if (limited)
                {
                    _choices[_profile] = Current with { Goals = goals };
                    _solved = Facts(placed);
                }
                Volatile.Write(ref _health, new(plan.Reachable, goals.Count, pool.Length, plan.Items.Count, ownedOnly,
                    Stopwatch.GetElapsedTime(start).TotalMilliseconds));
            }
            _state = new(plan, plan is null, false);
        }
        if (limited) Save();
        SafeEvent.Raise(Changed, "Pantheon-Rechner");
    }
}
