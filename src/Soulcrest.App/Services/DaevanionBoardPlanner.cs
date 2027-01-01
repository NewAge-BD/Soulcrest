using System.Globalization;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Services;

/// <summary>Boards that share one kind of board points.</summary>
public sealed record BoardPlanGroup(string Id, IReadOnlyList<DaevanionBoard> Boards, IReadOnlyList<DaevanionBoard> Locked)
{
    public bool Open => Boards.Count > 0;
}

public sealed record BoardPlanState
{
    public BoardPlanGroup Group { get; init; } = new("", [], []);
    /// <summary>Null until the first route for the current inputs is ready.</summary>
    public DaevanionStatPlan? Plan { get; init; }
    public bool Busy { get; init; }
    /// <summary>The route belongs to the current inputs; maxima may still be missing.</summary>
    public bool Current { get; init; }
    public bool Failed { get; init; }
    /// <summary>Entered, detected or last detected points; null means unknown and therefore unlimited.</summary>
    public int? Points { get; init; }
    /// <summary>Most nodes of a stat, for the whole group (board null) or for one board.</summary>
    public IReadOnlyDictionary<(string Stat, int? Board), int> Maxima { get; init; } = new Dictionary<(string, int?), int>();
    public bool HasInputs { get; init; }
    /// <summary>Skills the current route was calculated for, with the nodes the Skill Planner needs; 0 when only wanted here.</summary>
    public IReadOnlyDictionary<int, int> Skills { get; init; } = new Dictionary<int, int>();
    /// <summary>A node on the route of a skill that is wanted here or by the Skill Planner; other skill nodes only lie on the way.</summary>
    public bool Planned(DaevanionNode node) => Plan?.NodeIds.Contains(node.Id) == true
        && node.Effects.Any(e => e.SkillId is int id && Skills.ContainsKey(id));
    public int Missing => Plan is { } plan ? Math.Max(0, plan.Cost - (Points ?? DaevanionBoardPlanner.PointLimit(Group.Id))) : 0;
    /// <summary>The player changed the route by hand; targets are kept but do not count until it is calculated again.</summary>
    public bool Manual { get; init; }
    /// <summary>Steps by hand that can be taken back.</summary>
    public int UndoSteps { get; init; }
}

/// <summary>
/// User request 2026-12-22: wanted stat nodes per board group, always below the Skill Planner's board levels.
/// Inputs are stored per character and class; routes and maxima are only calculated while the planner is shown.
/// User request 2026-12-30: Target and Live Gear have a board each. Points and level belong to the character and count for both.
/// </summary>
public sealed class DaevanionBoardPlanner : IDisposable
{
    public static IReadOnlyList<string> GroupIds { get; } = ["normal", "ariel", "azphel", "marchutan"];
    public static int PointLimit(string group) => group == "marchutan" ? MarchutanBoard.MaximumPoints : 9999;

    private sealed class Inputs
    {
        /// <summary>Wanted nodes per <see cref="DaevanionStatPlanner.KeyOf"/>: stats and, since 2026-12-24, skills.</summary>
        public Dictionary<string, Dictionary<string, int>> Stats { get; set; } = [];
        /// <summary>Single skill nodes from versions before 2026-12-24; they become wanted numbers once the skill levels are known.</summary>
        public Dictionary<string, HashSet<int>> Nodes { get; set; } = [];
        /// <summary>Entered by hand, wins over detected points.</summary>
        public Dictionary<string, int> Points { get; set; } = [];
        /// <summary>Last detected own points, so that planning works without the running game.</summary>
        public Dictionary<string, int> Seen { get; set; } = [];
        /// <summary>Routes changed by hand since 2026-12-24; such a group is not calculated any more.</summary>
        public Dictionary<string, HashSet<int>> Manual { get; set; } = [];
        /// <summary>Last recognized character level; keeps locked boards locked without the running game.</summary>
        public int? Level { get; set; }
    }

    private sealed class Saved
    {
        public bool GuideHidden { get; set; }
        public bool Overlay { get; set; } = true;
        public Dictionary<string, Inputs> Plans { get; set; } = [];
        /// <summary>Boards for Live Gear, from their first own change on. They hold no points and no level.</summary>
        public Dictionary<string, Inputs> Live { get; set; } = [];
    }

    /// <summary>Everything calculated for one of the two boards; it stays when the player looks at the other one.</summary>
    private sealed class Side
    {
        public readonly Dictionary<string, Work> Work = GroupIds.ToDictionary(id => id, _ => new Work());
        public Dictionary<int, DaevanionSkillDemand> Skills = [];
        public Dictionary<int, (int Total, int Board)> Levels = [];
        /// <summary>The skill levels are being calculated or unknown; the normal route would belong to old ones.</summary>
        public bool Pending;
    }

    private sealed class Work
    {
        public DaevanionStatPlanner? Planner;
        public string Signature = "";
        /// <summary>The inputs the shown route belongs to, also when its maxima were never asked for.</summary>
        public string RouteSignature = "";
        public string Skills = "";
        public CancellationTokenSource? Cancel;
        /// <summary>Nobody looks any more, but the guidance in the game still waits for this route; its maxima are not needed.</summary>
        public bool RouteOnly;
        public BoardPlanState State = new();
        public readonly Dictionary<string, IReadOnlySet<int>> Routes = [];
        /// <summary>The last calculated route, also while a route by hand is shown.</summary>
        public DaevanionStatPlan? Calculated;
        /// <summary>Earlier routes by hand; null stands for the calculated one.</summary>
        public readonly Stack<HashSet<int>?> Undo = [];
    }

    private readonly string? _path;
    private readonly Saved _saved = new();
    private readonly object _gate = new();
    private Side _target = new(), _liveSide = new();
    private Side Shown() => _live ? _liveSide : _target;
    private Side Other() => _live ? _target : _liveSide;
    private Dictionary<string, Work> _work => Shown().Work;
    private readonly SemaphoreSlim _solvers = new(Math.Clamp(Environment.ProcessorCount / 4, 1, 3));
    private string _key = "", _job = "";
    private bool _disposed, _live;
    /// <summary>The board that is not shown gets a route as well, for the comparison in the switch.</summary>
    private bool _comparing;

    public event Action? Changed;
    /// <summary>User request 2026-12-30: the finished route after an own change in Live Gear, with the key of its plan.</summary>
    public event Action<string, BoardPlanState>? LiveRouteChanged;
    private readonly HashSet<string> _changedLive = [];
    private readonly Dictionary<string, int> _seenEdits = [];
    // Until the inputs of a change have reached the calculation, the known routes are the old ones.
    private int _changing;
    /// <summary>Groups changed in Live Gear whose route is not finished yet.</summary>
    public int WaitingLiveRoutes { get { lock (_gate) return _changedLive.Count; } }
    public bool StorageError { get; private set; }
    public bool OverlayVisible => _saved.Overlay;
    /// <summary>User request 2026-12-25: an introduction that is open until the player closes it.</summary>
    public bool GuideVisible => !_saved.GuideHidden;
    public string ClassId => _job;
    public string PlanKey => _key;
    /// <summary>The board for Live Gear is shown and edited.</summary>
    public bool Live => _live;
    /// <summary>Until its first change the Live board shows the inputs of the target board.</summary>
    public bool HasLiveBoard { get { lock (_gate) return _saved.Live.ContainsKey(_key); } }
    /// <summary>Live Gear is chosen, but no gear of this character is known.</summary>
    public bool GearMissing { get; private set; }

    public DaevanionBoardPlanner(string? path = null)
    {
        _path = path;
        if (path is null || !File.Exists(path)) return;
        try
        {
            var saved = System.Text.Json.JsonSerializer.Deserialize<Saved>(File.ReadAllText(path));
            if (saved?.Plans is null || saved.Live is null || saved.Plans.Values.Concat(saved.Live.Values).Any(p => p?.Stats is null || p.Nodes is null || p.Points is null || p.Seen is null || p.Manual is null ||
                p.Stats.Values.Any(s => s is null) || p.Manual.Values.Any(m => m is null) || p.Nodes.Values.Any(n => n is null))) throw new InvalidDataException();
            _saved = saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or System.Text.Json.JsonException)
        {
            // Never replace a file we could not read.
            _path = null;
            StorageError = true;
        }
    }

    public BoardPlanState State(string group) { lock (_gate) return Shown(_work[group].State); }

    // While the Skill Planner checks a change, the normal route may belong to levels that are about to be replaced.
    private BoardPlanState Shown(BoardPlanState state) => Shown(Shown(), state);
    private static BoardPlanState Shown(Side side, BoardPlanState state) =>
        side.Pending && !state.Manual && state.Group.Id == "normal" ? state with { Current = false } : state;

    /// <summary>A group of the target or the Live board, whichever is shown; null until its route belongs to the current inputs.</summary>
    public BoardPlanState? Finished(string group, bool live)
    {
        lock (_gate)
        {
            if (live == _live ? GearMissing : !_comparing) return null;
            var side = live ? _liveSide : _target;
            var state = Shown(side, side.Work[group].State);
            return state is { Current: true, Plan: not null } || state.Group.Boards.Count == 0 ? state : null;
        }
    }

    public BoardPlanState? StateOf(DaevanionBoard board)
    {
        lock (_gate) return _work.Values.Select(w => Shown(w.State)).FirstOrDefault(s => s.Group.Boards.Any(b => b.Id == board.Id));
    }

    public static string GroupOf(string family) => family is "ariel" or "azphel" or "marchutan" ? family : "normal";

    public int? Target(string group, string stat) { lock (_gate) return Own()?.Stats.GetValueOrDefault(group)?.TryGetValue(stat, out int n) == true ? n : null; }
    public int? EnteredPoints(string group) { lock (_gate) return Character()?.Points.TryGetValue(group, out int n) == true ? n : null; }
    public int? DetectedPoints(string group) { lock (_gate) return Character()?.Seen.TryGetValue(group, out int n) == true ? n : null; }
    public int Targets { get { lock (_gate) return Own()?.Stats.Values.Sum(s => s.Keys.Count(k => DaevanionStatPlanner.SkillOf(k) is null)) ?? 0; } }
    public int SkillTargets { get { lock (_gate) return Own()?.Stats.Values.Sum(s => s.Keys.Count(k => DaevanionStatPlanner.SkillOf(k) is not null)) ?? 0; } }
    public bool HasTargets(string group) { lock (_gate) return Own() is { } own && (own.Stats.GetValueOrDefault(group)?.Count > 0 || own.Nodes.GetValueOrDefault(group)?.Count > 0); }

    // The plain class key is the plan made before a character was recognized, as in the Skill Planner.
    private Inputs? Own() => Own(_live);
    private Inputs? Own(bool live) => live && _saved.Live.TryGetValue(_key, out var own) ? own : Target();
    private Inputs? Target() => _saved.Plans.GetValueOrDefault(_key) ?? _saved.Plans.GetValueOrDefault(_job);
    // Points and level belong to one character and are never taken from the shared class plan.
    private Inputs? Character() => _saved.Plans.GetValueOrDefault(_key);
    private Inputs EditCharacter() => Edit(_saved.Plans);
    private Inputs Edit() => Edit(_live ? _saved.Live : _saved.Plans);
    private Inputs Edit(Dictionary<string, Inputs> plans)
    {
        if (plans.TryGetValue(_key, out var own)) return own;
        var shared = Target();
        return plans[_key] = new()
        {
            Stats = shared?.Stats.ToDictionary(s => s.Key, s => new Dictionary<string, int>(s.Value)) ?? [],
            Nodes = shared?.Nodes.ToDictionary(n => n.Key, n => n.Value.ToHashSet()) ?? [],
            Manual = shared?.Manual.ToDictionary(m => m.Key, m => m.Value.ToHashSet()) ?? []
        };
    }

    /// <summary>Nodes the Skill Planner needs of a skill; a wanted number only counts above it.</summary>
    private int Needed(string group, int skill) => group == "normal" ? _skills.GetValueOrDefault(skill)?.Level ?? 0 : 0;

    /// <summary>Wants a number of nodes of a stat or, by <see cref="DaevanionStatPlanner.SkillKey"/>, of a skill in total.</summary>
    public void SetTarget(string group, string stat, int? count)
    {
        lock (_gate)
        {
            var work = _work[group];
            var stats = Edit().Stats;
            if (!stats.TryGetValue(group, out var values)) stats[group] = values = [];
            if (count is not > 0 || DaevanionStatPlanner.SkillOf(stat) is int skill && count <= Needed(group, skill)) values.Remove(stat);
            else
            {
                int limit = work.State.Maxima.TryGetValue((stat, null), out int most) ? most : work.Planner?.Available(stat) ?? 0;
                if (limit <= 0) values.Remove(stat); else values[stat] = Math.Min(count.Value, limit);
            }
        }
        Commit(group);
    }

    public void SetPoints(string group, int? points)
    {
        lock (_gate)
            if (points is >= 0) EditCharacter().Points[group] = Math.Min(points.Value, PointLimit(group)); else EditCharacter().Points.Remove(group);
        Commit(group);
    }

    public void Clear(string group)
    {
        lock (_gate) { Edit().Stats.Remove(group); Edit().Nodes.Remove(group); }
        Commit(group);
    }

    public int ManualRoutes { get { lock (_gate) return Own()?.Manual.Count ?? 0; } }

    /// <summary>
    /// Adds a node with the cheapest way to it, or removes it with everything that loses its connection. The first step takes
    /// over the shown route; from then on the group keeps the route by hand until <see cref="CalculateAgain"/>.
    /// </summary>
    public void EditNode(string group, int node, bool add)
    {
        lock (_gate)
        {
            var work = _work[group];
            // Nothing is shown yet while the first route is calculated.
            if (work.Planner is not { } planner || work.State is { HasInputs: true, Plan: null }) return;
            var before = planner.Manual(work.State is { HasInputs: true, Plan: { } shown } ? shown.NodeIds : new HashSet<int>()).NodeIds;
            var after = planner.Manual(add ? planner.With(before, node) : before.Where(id => id != node).ToHashSet()).NodeIds;
            if (after.Count == before.Count) return;
            var manual = Edit().Manual;
            work.Undo.Push(manual.GetValueOrDefault(group));
            manual[group] = after.ToHashSet();
        }
        Commit(group);
    }

    /// <summary>Takes back the last step by hand; before the first one the group was calculated.</summary>
    public void UndoNode(string group)
    {
        lock (_gate)
        {
            if (!_work[group].Undo.TryPop(out var before)) return;
            if (before is null) Edit().Manual.Remove(group); else Edit().Manual[group] = before;
        }
        Commit(group);
    }

    /// <summary>Discards the route by hand; the kept targets count again.</summary>
    public void CalculateAgain(string group)
    {
        lock (_gate)
        {
            _work[group].Undo.Clear();
            Edit().Manual.Remove(group);
        }
        Commit(group);
    }

    public void ToggleGuide()
    {
        lock (_gate) _saved.GuideHidden = !_saved.GuideHidden;
        Save();
        Changed?.Invoke();
    }

    public void ToggleOverlay()
    {
        lock (_gate) _saved.Overlay = !_saved.Overlay;
        Save();
        Changed?.Invoke();
    }

    private void Commit(string group)
    {
        lock (_gate)
        {
            if (_live) _changedLive.Add(group);
            _changing++;
        }
        try { Save(); Refresh(group); RefreshOther(group); }
        finally { lock (_gate) _changing--; }
        Changed?.Invoke();
        ReportLive();
    }

    internal void ReportLive()
    {
        List<BoardPlanState> ready = [];
        string key;
        lock (_gate)
        {
            if (_disposed || !_live || _changing > 0 || _changedLive.Count == 0) return;
            key = _key;
            foreach (var id in _changedLive.ToArray())
            {
                var state = Shown(_work[id].State);
                if (!state.Current || state.Plan is null) continue;
                _changedLive.Remove(id);
                ready.Add(state);
            }
        }
        foreach (var state in ready) LiveRouteChanged?.Invoke(key, state);
    }

    internal Action? Saving { get; set; }
    private void Save()
    {
        Saving?.Invoke();
        if (_path is null) return;
        try { lock (_gate) JsonFile.Save(_path, _saved); StorageError = false; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { StorageError = true; }
    }

    private Dictionary<int, DaevanionSkillDemand> _skills => Shown().Skills;
    private Dictionary<int, (int Total, int Board)> _levels => Shown().Levels;
    private bool _skillsPending => Shown().Pending;
    /// <summary>Planned total level of a skill and the part of it that comes from the boards.</summary>
    public (int Total, int Board)? Level(int skill) { lock (_gate) return _levels.TryGetValue(skill, out var level) ? level : null; }

    /// <summary>Takes over class, unlocked boards, own points and the board levels of the Skill Planner.</summary>
    public void Follow(ArcanaDraft draft, CharacterCombatSnapshot character)
    {
        if (_disposed || draft.ClassId.Length == 0) return;
        bool live = character.IsFresh && character.ClassId == draft.ClassId;
        bool save = false;
        lock (_gate)
        {
            bool changedPlan = _key != draft.PlanKey || _job != draft.ClassId;
            // Results of the other board stay, but nobody looks at a calculation that still runs there.
            if (changedPlan || _live != draft.UseLiveGear) Pause(keepLive: false);
            if (changedPlan) { StopOther(); (_target, _liveSide) = (new(), new()); _changedLive.Clear(); }
            _live = draft.UseLiveGear;
            _key = draft.PlanKey;
            _job = draft.ClassId;
            GearMissing = _live && draft.LiveGear is null;
            // Skill levels, cards and slots are chosen in the Skill Planner and only change the normal boards.
            if (_live && _seenEdits.GetValueOrDefault(_key) != draft.LiveEdits)
            {
                _seenEdits[_key] = draft.LiveEdits;
                _changedLive.Add("normal");
            }
            if (live && character.CharacterLevel is > 0 and var seenLevel && Character()?.Level != seenLevel)
            {
                EditCharacter().Level = seenLevel;
                save = true;
            }
            int level = Character()?.Level ?? int.MaxValue;
            // A pending skill change would only cause a route for levels that are about to be replaced.
            // Without a live answer the levels are unknown; zero nodes would look like a finished plan.
            void Take(Side side, bool liveSide)
            {
                side.Pending = liveSide ? draft.LiveResult is null : draft.Checking;
                if (side.Pending) return;
                var levels = liveSide ? draft.LiveResult?.Levels : draft.Solution?.Levels;
                side.Skills = (liveSide ? draft.LiveInputs : draft.Build.Skills)
                    .Where(s => s.Value.Target.HasValue || s.Value.Board.HasValue)
                    .ToDictionary(s => s.Key, s => new DaevanionSkillDemand(levels?.GetValueOrDefault(s.Key)?.Board ?? s.Value.Board ?? 0, s.Value.Board.HasValue));
                side.Levels = levels?.ToDictionary(l => l.Key, l => (l.Value.Total, l.Value.Board)) ?? [];
            }
            Take(Shown(), _live);
            // Without known gear there is no Live board to compare with.
            _comparing = draft.Comparing && !GearMissing && (_live || draft.LiveResult is not null);
            if (_comparing) Take(Other(), !_live); else StopOther();
            var rules = DaevanionRuleCatalog.Default.ForClass(_job);
            foreach (var id in GroupIds)
            {
                var all = id == "marchutan" ? [MarchutanBoard.For(rules[0].Board)]
                    : rules.Where(b => GroupOf(b.Board.FamilyId) == id).Select(b => b.Board).ToArray();
                var open = all.Where(b => rules.All(r => r.Board.Id != b.Id || r.MinimumLevel <= level)).ToArray();
                foreach (var work in new[] { _work[id], Other().Work[id] })
                {
                    if (work.State.Group.Id == id && open.Length == work.State.Group.Boards.Count) continue;
                    work.Cancel?.Cancel();
                    work.Signature = work.RouteSignature = "";
                    work.Routes.Clear();
                    work.Undo.Clear();
                    work.Calculated = null;
                    work.Planner = open.Length > 0 ? new(open) : null;
                    work.State = new() { Group = new(id, open, all.Except(open).ToArray()) };
                }
                int? Owned(DaevanionBudgetPool pool) =>
                    DaevanionPointPools.OwnedPoints(character.PointPools.FirstOrDefault(p => p.Pool == pool));
                int? owned = id switch
                {
                    "normal" => Owned(DaevanionBudgetPool.Normal), "ariel" => Owned(DaevanionBudgetPool.Ariel),
                    "azphel" => Owned(DaevanionBudgetPool.Azphel), _ => character.MarchutanPoints
                };
                if (live && open.Length > 0 && owned is int points &&
                    Character()?.Seen.GetValueOrDefault(id, -1) != points)
                {
                    EditCharacter().Seen[id] = points;
                    save = true;
                }
            }
            if (!_live && !_skillsPending && (draft.Solution != null || !draft.Build.Skills.Values.Any(s => s.Target.HasValue))) save |= TakeOverPicks();
            _changing++;
        }
        try
        {
            if (save) Save();
            if (GearMissing) return;
            foreach (var id in GroupIds) { Refresh(id); RefreshOther(id); }
        }
        finally { lock (_gate) _changing--; }
        ReportLive();
    }

    /// <summary>Formerly chosen single nodes came on top of the Skill Planner's; the same total stays wanted, on any board.</summary>
    private bool TakeOverPicks()
    {
        if (Own() is not { Nodes.Count: > 0 }) return false;
        var own = Edit();
        foreach (var (id, picked) in own.Nodes)
        {
            if (!_work.TryGetValue(id, out var work)) continue;
            foreach (var skill in work.State.Group.Boards.Concat(work.State.Group.Locked).SelectMany(b => b.Nodes)
                .GroupBy(n => n.Effects.FirstOrDefault(e => e.SkillId.HasValue)?.SkillId))
            {
                if (skill.Key is not int key || skill.Count(n => picked.Contains(n.Id)) is not (> 0 and var extra)) continue;
                if (!own.Stats.TryGetValue(id, out var values)) own.Stats[id] = values = [];
                values[DaevanionStatPlanner.SkillKey(key)] = Math.Min(skill.Count(), Needed(id, key) + extra);
            }
        }
        own.Nodes.Clear();
        return true;
    }

    /// <summary>Stops all calculations when nobody looks at the planner; finished routes stay. A route the guidance in the game
    /// waits for is still finished.</summary>
    public void Pause()
    {
        lock (_gate) { _comparing = false; StopOther(); }
        Pause(keepLive: true);
    }

    private void StopOther()
    {
        foreach (var work in Other().Work.Values.Where(work => work.State.Busy)) Stop(work);
    }

    private static void Stop(Work work)
    {
        work.Cancel?.Cancel();
        work.Signature = "";
        work.State = work.State with { Busy = false };
    }

    private void Pause(bool keepLive)
    {
        lock (_gate)
            foreach (var (id, work) in _work)
            {
                if (!work.State.Busy) continue;
                if (keepLive && _live && !work.State.Current && _changedLive.Contains(id))
                {
                    work.RouteOnly = true;
                    continue;
                }
                Stop(work);
            }
    }

    public void Retry(string group)
    {
        lock (_gate) _work[group].Signature = "";
        Refresh(group);
    }

    private void Refresh(string group) => Refresh(group, routeOnly: false);
    /// <summary>The route of the board nobody looks at; its maxima wait for the next look.</summary>
    private void RefreshOther(string group) { if (_comparing) Refresh(group, routeOnly: true); }

    private void Refresh(string group, bool routeOnly)
    {
        Work work;
        CancellationTokenSource source;
        DaevanionStatPlanner planner;
        Dictionary<int, DaevanionSkillDemand> skills;
        Dictionary<string, int> stats;
        List<IReadOnlySet<int>> starts = [];
        int budget;
        lock (_gate)
        {
            var side = routeOnly ? Other() : Shown();
            work = side.Work[group];
            if (_disposed || work.Planner is not { } current) return;
            planner = current;
            work.RouteOnly = routeOnly;
            var own = Own(routeOnly ? !_live : _live);
            var manual = own?.Manual.GetValueOrDefault(group);
            if (manual is null && group == "normal" && side.Pending) return;
            skills = group == "normal" ? side.Skills : [];
            stats = (own?.Stats.GetValueOrDefault(group) ?? []).Where(s => planner.Available(s.Key) > 0).ToDictionary();
            int? points = Character()?.Points.TryGetValue(group, out int entered) == true ? entered
                : Character()?.Seen.TryGetValue(group, out int seen) == true ? seen : null;
            var signature = _key + "|" + points + "|" + string.Join(",", skills.OrderBy(s => s.Key).Select(s => $"{s.Key}={s.Value.Level}{s.Value.Exact}"))
                + "|" + string.Join(",", stats.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => s.Key + "=" + s.Value))
                + (manual is null ? "" : "|" + string.Join(",", manual.Order()));
            if (work.Signature == signature || routeOnly && work.State is { Current: true, Busy: false } && work.RouteSignature == signature) return;
            work.Signature = signature;
            if (manual is not null)
            {
                work.RouteSignature = signature;
                work.Cancel?.Cancel();
                work.State = new()
                {
                    Group = work.State.Group, Plan = planner.Manual(manual, skills), Current = true, Points = points, HasInputs = true, Manual = true,
                    UndoSteps = work.Undo.Count, Skills = skills.Where(s => s.Value.Level > 0).ToDictionary(s => s.Key, s => s.Value.Level)
                };
                return;
            }
            budget = points ?? Math.Min(planner.MaximumCost, PointLimit(group));
            // The route behind a shown maximum guarantees that choosing this maximum works.
            if (work.Calculated is { } last)
            {
                starts.Add(last.NodeIds);
                starts.AddRange(stats.Where(s => s.Value > last.Count(s.Key)).Select(s => work.Routes.GetValueOrDefault(s.Key)).OfType<IReadOnlySet<int>>());
            }
            work.Routes.Clear();
            work.Cancel?.Cancel();
            work.Cancel = source = new();
            work.State = work.State with { Busy = true, Current = false, Failed = false, Manual = false, UndoSteps = 0, Points = points, Maxima = new Dictionary<(string, int?), int>(),
                HasInputs = stats.Count > 0 || skills.Values.Any(s => s.Level > 0) };
        }
        _ = Task.Run(() => Calculate(work, planner, skills, stats, budget, starts, source));
    }

    private async Task Calculate(Work work, DaevanionStatPlanner planner, Dictionary<int, DaevanionSkillDemand> skills,
        Dictionary<string, int> stats, int budget, List<IReadOnlySet<int>> starts, CancellationTokenSource source)
    {
        var token = source.Token;
        bool Publish(Func<BoardPlanState, BoardPlanState> next)
        {
            lock (_gate)
            {
                if (token.IsCancellationRequested || work.Cancel != source) return false;
                work.State = next(work.State);
                if (work.State.Current) (work.Calculated, work.RouteSignature) = (work.State.Plan, work.Signature);
            }
            Changed?.Invoke();
            ReportLive();
            return true;
        }
        try
        {
            // Coalesce rapid +/- edits.
            await Task.Delay(120, token);
            var plan = planner.Plan(skills, stats, budget, starts, token);
            var wanted = stats.Keys.Select(DaevanionStatPlanner.SkillOf).OfType<int>().ToDictionary(id => id, _ => 0);
            foreach (var (id, demand) in skills) if (demand.Level > 0) wanted[id] = demand.Level;
            if (!Publish(s => s with { Plan = plan, Current = true, Skills = wanted })) return;
            lock (_gate)
                if (work.RouteOnly && work.Cancel == source)
                {
                    // As after a pause: the next look calculates the maxima.
                    work.RouteOnly = false;
                    work.Signature = "";
                    work.State = work.State with { Busy = false };
                    return;
                }
            var reached = stats.ToDictionary(s => s.Key, s => Math.Min(s.Value, plan.Count(s.Key)));
            var questions = planner.Boards.SelectMany(b => b.Nodes).Select(DaevanionStatPlanner.KindOf).OfType<string>().Distinct()
                .SelectMany(stat => planner.Boards.Count == 1 ? [(Stat: stat, Board: (int?)null)]
                    : planner.Boards.Where(b => planner.Available(stat, b.Id) > 0).Select(b => (Stat: stat, Board: (int?)b.Id)).Prepend((Stat: stat, Board: (int?)null)))
                .Concat(planner.Boards.SelectMany(b => b.Nodes).Select(DaevanionStatPlanner.KeyOf).OfType<string>().Distinct()
                    .Where(key => DaevanionStatPlanner.SkillOf(key).HasValue).Select(key => (Stat: key, Board: (int?)null)))
                .OrderBy(q => q.Board.HasValue).ToArray();
            if (plan.Cost > budget)
            {
                // Missing board points for skills never open room for stats; only what lies on the way is there.
                Publish(s => s with { Busy = false, Maxima = questions.ToDictionary(q => (q.Stat, q.Board), q => plan.Count(q.Stat, q.Board)) });
                return;
            }
            // Most nodes of a stat in the whole group on any route found so far, whichever question found it.
            var found = new Dictionary<string, int>();
            await Parallel.ForEachAsync(questions, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 3 }, async (question, stop) =>
            {
                await _solvers.WaitAsync(stop);
                try
                {
                    var (stat, board) = question;
                    var most = planner.Most(skills, reached, budget, stat, board, [plan.NodeIds], stop);
                    Publish(s =>
                    {
                        var maxima = new Dictionary<(string, int?), int>(s.Maxima);
                        maxima[question] = Math.Max(plan.Count(stat, board), most.Count(stat, board));
                        int total = most.Count(stat);
                        if (total > found.GetValueOrDefault(stat, plan.Count(stat)))
                        {
                            found[stat] = total;
                            work.Routes[stat] = most.NodeIds;
                        }
                        // A route found for one board can also be the best one for the whole group.
                        if (maxima.ContainsKey((stat, null))) maxima[(stat, null)] = found.GetValueOrDefault(stat, plan.Count(stat));
                        return s with { Maxima = maxima };
                    });
                }
                finally { _solvers.Release(); }
            });
            Publish(s => s with { Busy = false });
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Daevanion board planner: {0}", error.GetType().Name);
            Publish(s => s with { Busy = false, Failed = true });
        }
    }

    /// <summary>What the nodes of one card (<paramref name="kind"/>) give of one stat on the route.</summary>
    public static decimal Amount(BoardPlanState state, string kind, string? stat = null) => state.Plan is not { } plan ? 0 : state.Group.Boards
        .SelectMany(b => b.Nodes).Where(n => plan.NodeIds.Contains(n.Id) && DaevanionStatPlanner.KindOf(n) == kind)
        .SelectMany(n => n.Effects).Where(e => e.StatId == (stat ?? kind))
        .Sum(e => decimal.Parse(e.Amount, CultureInfo.InvariantCulture));

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var work in _target.Work.Values.Concat(_liveSide.Work.Values)) work.Cancel?.Cancel();
        }
    }
}
