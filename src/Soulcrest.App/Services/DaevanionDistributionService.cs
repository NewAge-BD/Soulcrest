using System.Collections.Immutable;
using System.Text.Json;
using Soulcrest.App.Network;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

/// <summary>Current steps for one board group. Without <see cref="Steps"/> the own board state is not certain.</summary>
public sealed record DaevanionDistributionView(string Group, bool On, long Revision, DaevanionDistribution? Steps,
    IReadOnlyList<(DaevanionBoard Board, int? Open)> Boards)
{
    public bool Paused => Steps is null;
    /// <summary>The nodes were taken over from an earlier start of Soulcrest and only confirmed by the spent points.</summary>
    public bool Remembered { get; init; }
    public DaevanionNode? Node(int id) => Boards.SelectMany(b => b.Board.Nodes).FirstOrDefault(n => n.Id == id);
    public DaevanionBoard? BoardOf(int id) => Boards.Select(b => b.Board).FirstOrDefault(b => b.Nodes.Any(n => n.Id == id));
    public int CostOf(int id) => BoardOf(id) is { } board ? DaevanionRuleCatalog.NodesOf(board).First(n => n.Node.Id == id).Cost : 0;

    public static string Label(DaevanionNode node, string language) => string.Join(" / ", node.Effects.Select(e =>
        (e.SkillId is int skill ? DaevanionCatalog.Default.GetSkill(skill)?.Name.For(language) : e.ShortLabel.For(language))
        + " " + e.DisplayAmount.For(language)));
}

/// <summary>
/// User request 2026-12-22: guides the player through a route of the Board Planner. The route is frozen per character
/// when the player starts it. Only observed own nodes move it forward; nothing is ever sent to the game.
/// </summary>
public sealed class DaevanionDistributionService : IDisposable
{
    // The spent points arrive 50 to 200 ms before the node itself (own recordings 2026-11-03).
    internal static readonly TimeSpan Settling = TimeSpan.FromSeconds(1.5);

    private sealed class Route
    {
        public int[] Nodes { get; set; } = [];
        public int[] First { get; set; } = [];
        /// <summary>Points the route was planned with, used only while the own total is unknown.</summary>
        public int? Points { get; set; }
    }
    private sealed class Plan
    {
        public bool On { get; set; } = true;
        public Dictionary<string, Route> Groups { get; set; } = [];
    }
    private sealed record Facts(ImmutableHashSet<int>? Active, int? Free, long Saved, bool Remembered);

    private readonly CharacterCombatStateService _character;
    private readonly INetworkCharacterCombatSource _network;
    private readonly Func<DateTimeOffset> _clock;
    private readonly string? _path;
    private readonly object _gate = new();
    private readonly System.Threading.Timer _settled;
    private readonly Dictionary<(string Key, string Group, int? Shown), (Facts Facts, DaevanionDistributionView View)> _views = [];
    private readonly Dictionary<(string Key, string Group), (ImmutableHashSet<int> Active, int? Free)> _certain = [];
    private Dictionary<string, Plan> _plans = [];
    private (object? Boards, object? Points, string? Profile) _seen;
    private long _saved, _revision;
    private bool _disposed;

    public event Action? Changed;
    public bool StorageError { get; private set; }
    public int Targets { get { lock (_gate) return _plans.Values.Sum(p => p.Groups.Count); } }

    public DaevanionDistributionService(CharacterCombatStateService character, INetworkCharacterCombatSource network,
        string? path = null, Func<DateTimeOffset>? clock = null)
    {
        _character = character; _network = network; _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _settled = new(_ => Raise());
        _path = path;
        if (path is not null && File.Exists(path))
            try
            {
                var saved = JsonSerializer.Deserialize<Dictionary<string, Plan>>(File.ReadAllText(path));
                if (saved is null || saved.Values.Any(p => p?.Groups is null || p.Groups.Values.Any(r => r?.Nodes is null || r.First is null)))
                    throw new InvalidDataException();
                _plans = saved;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                // Never replace a file we could not read.
                _path = null;
                StorageError = true;
            }
        character.Changed += Follow;
        network.Changed += Follow;
    }

    /// <summary>Freezes the current route of the planner as the target, or updates an existing one.</summary>
    public bool Start(DaevanionBoardPlanner planner, string group) => Start(planner.PlanKey, planner.State(group), show: true);

    /// <summary>User request 2026-12-30: own changes in Live Gear start the guidance and keep its target up to date.</summary>
    public void FollowLive(DaevanionBoardPlanner planner)
    {
        if (_planner is not null) _planner.LiveRouteChanged -= StartLive;
        _planner = planner;
        planner.LiveRouteChanged += StartLive;
    }
    private DaevanionBoardPlanner? _planner;
    // A guidance the player has hidden in the game stays hidden.
    private void StartLive(string key, BoardPlanState state)
    {
        if (state.HasInputs) Start(key, state, show: false);
        // Without any wish left the old route is no target any more.
        else End(key, state.Group.Id, keepHidden: true);
    }

    private bool Start(string key, BoardPlanState state, bool show)
    {
        if (key.Length == 0 || !state.Current || state.Plan is not { } route || !state.HasInputs) return false;
        lock (_gate)
        {
            if (_disposed) return false;
            int[] nodes = [.. route.NodeIds.Order()], first = [.. state.Group.Boards.SelectMany(b => b.Nodes).Where(state.Planned).Select(n => n.Id).Order()];
            if (!show && _plans.GetValueOrDefault(key)?.Groups.GetValueOrDefault(state.Group.Id) is { } same
                && same.Points == state.Points && same.Nodes.SequenceEqual(nodes) && same.First.SequenceEqual(first)) return true;
            var plan = Edit(key);
            if (show) plan.On = true;
            plan.Groups[state.Group.Id] = new() { Nodes = nodes, Points = state.Points, First = first };
        }
        Commit();
        return true;
    }

    public bool Started(string key, string group) { lock (_gate) return Find(key)?.Plan.Groups.ContainsKey(group) == true; }
    public bool Matches(string key, string group, IReadOnlySet<int> route)
    { lock (_gate) return Find(key)?.Plan.Groups.GetValueOrDefault(group) is { } saved && route.SetEquals(saved.Nodes); }

    public void End(string key, string group) => End(key, group, keepHidden: false);

    private void End(string key, string group, bool keepHidden)
    {
        lock (_gate)
        {
            if (Find(key)?.Plan.Groups.ContainsKey(group) != true) return;
            var plan = Edit(key);
            plan.Groups.Remove(group);
            // An empty own plan stays while a shared one exists; otherwise the ended guidance would come back from there.
            if (plan.Groups.Count == 0 && (plan.On || !keepHidden) && (JobOf(key) == key || !_plans.ContainsKey(JobOf(key)))) _plans.Remove(key);
        }
        Commit();
    }

    /// <summary>Shows or hides the guidance in the game and keeps the target.</summary>
    public void Toggle(string key)
    {
        lock (_gate)
        {
            if (Find(key) is null) return;
            var plan = Edit(key);
            plan.On = !plan.On;
        }
        Commit();
    }

    /// <summary>Key of the character being played, in the form of the planners.</summary>
    public string? OwnKey()
    {
        var evidence = _network.CombatSnapshot;
        return evidence.ClassId is { Length: > 0 } job && _character.ResolveCurrentOwnProfileId(evidence) is { } profile ? profile + "/" + job : null;
    }

    public DaevanionDistributionView? ForOverlay(OwnCharacterContext own, DaevanionBoard board) =>
        ReferenceEquals(_network.CombatSnapshot.Character, own) && own.Identity.ClassId == board.ClassId && OwnKey() is { } key
            ? View(key, DaevanionBoardPlanner.GroupOf(board.FamilyId), board.Id) : null;

    /// <summary>Null without a target. Another character than the one being played is always paused.</summary>
    public DaevanionDistributionView? View(string key, string group, int? shown = null)
    {
        var evidence = _network.CombatSnapshot;
        bool own = OwnKey() == key;
        var total = own ? Total(group) : null;
        lock (_gate)
        {
            if (_disposed || Find(key) is not { } found || found.Plan.Groups.GetValueOrDefault(group) is not { } route) return null;
            var job = JobOf(key);
            var boards = Boards(job, group);
            ImmutableHashSet<int>? active = null;
            int? free = null;
            if (own && evidence.DaevanionBoards is { IsFresh: true, Value: { } state } && evidence.DaevanionPoints is { IsFresh: true, Value: { } points }
                && boards.Length > 0)
            {
                // The cost check also proves that a board missing in the list has no nodes.
                if (DaevanionPoints.Matches(state.Boards, points, boards[0].Id))
                {
                    active = [.. boards.SelectMany(b => state.Boards.GetValueOrDefault(b.Id) ?? [])];
                    if ((total ?? route.Points) is int all && points.Used.TryGetValue(DaevanionPoints.TypeOf(boards[0].FamilyId), out var used) && all >= used)
                        free = all - used;
                    _certain[(key, group)] = (active, free);
                }
                else if (_certain.TryGetValue((key, group), out var last)
                    && Later(evidence.DaevanionBoards.ObservedAt, evidence.DaevanionPoints.ObservedAt) is { } at && _clock() - at < Settling)
                {
                    // The new points belong to a node that is not known yet. Nodes and free points only fit together.
                    (active, free) = last;
                    _settled.Change(Settling, Timeout.InfiniteTimeSpan);
                }
            }
            if (active is null) _certain.Remove((key, group));
            // Equal sets must stay the same view, otherwise the overlay would redraw on every network message.
            var facts = new Facts(active, free, _saved, active is not null && evidence.DaevanionBoards.Source == NetworkLootService.RememberedBoards);
            var id = (key, group, shown);
            if (_views.TryGetValue(id, out var cached) && cached.Facts.Saved == facts.Saved && cached.Facts.Free == free && cached.Facts.Remembered == facts.Remembered
                && (ReferenceEquals(cached.Facts.Active, active) || active is not null && cached.Facts.Active?.SetEquals(active) == true)) return cached.View;
            var steps = active is null ? null : DaevanionDistribution.Calculate(boards, route.Nodes.ToHashSet(), active, free, route.First.ToHashSet(), shown);
            var view = new DaevanionDistributionView(group, found.Plan.On, ++_revision, steps, [.. boards.Select(b => (b,
                steps is null ? (int?)null : b.Nodes.Count(n => steps.Purchases.Contains(n.Id)) + b.Nodes.Count(n => steps.Refunds.Contains(n.Id))))]) { Remembered = facts.Remembered };
            _views[id] = (facts, view);
            return view;
        }
    }

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is null || b > a ? b : a;

    private static DaevanionBoard[] Boards(string job, string group)
    {
        var all = DaevanionCatalog.Default.Boards.Where(b => b.ClassId == job).OrderBy(b => b.Id).ToArray();
        return all.Length == 0 ? [] : group == "marchutan" ? [MarchutanBoard.For(all[0])]
            : [.. all.Where(b => DaevanionBoardPlanner.GroupOf(b.FamilyId) == group)];
    }

    private int? Total(string group)
    {
        var snapshot = _character.Snapshot;
        int? Pool(DaevanionBudgetPool pool) => DaevanionLiveInputResolver.OwnedPoints(snapshot.PointPools.FirstOrDefault(p => p.Pool == pool));
        return group switch
        {
            "normal" => Pool(DaevanionBudgetPool.Normal), "ariel" => Pool(DaevanionBudgetPool.Ariel),
            "azphel" => Pool(DaevanionBudgetPool.Azphel), _ => snapshot.MarchutanPoints
        };
    }

    // A route planned before the character was recognized is stored under its class, as in the planners.
    private (string Key, Plan Plan)? Find(string key)
    {
        if (_plans.TryGetValue(key, out var own)) return (key, own);
        var job = JobOf(key);
        return _plans.TryGetValue(job, out var shared) ? (job, shared) : null;
    }

    private static string JobOf(string key) => key[(key.LastIndexOf('/') + 1)..];

    // A change belongs to this character only, so it starts from a copy of the shared plan.
    private Plan Edit(string key)
    {
        if (_plans.TryGetValue(key, out var own)) return own;
        var shared = Find(key)?.Plan;
        return _plans[key] = new() { On = shared?.On ?? true, Groups = shared is null ? [] : new(shared.Groups) };
    }

    private void Follow()
    {
        var evidence = _network.CombatSnapshot;
        var next = ((object?)evidence.DaevanionBoards, (object?)evidence.DaevanionPoints, _character.Snapshot.ProfileId);
        lock (_gate)
        {
            if (_disposed || ReferenceEquals(_seen.Boards, next.Item1) && ReferenceEquals(_seen.Points, next.Item2) && _seen.Profile == next.ProfileId) return;
            _seen = next;
            if (_plans.Count == 0) return;
        }
        Raise();
    }

    private void Commit()
    {
        lock (_gate)
        {
            _saved++;
            _views.Clear();
            if (_path is not null)
                try { JsonFile.Save(_path, _plans); StorageError = false; }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { StorageError = true; }
        }
        Raise();
    }

    private void Raise() { if (!Volatile.Read(ref _disposed)) SafeEvent.Raise(Changed, "Daevanion-Verteilung"); }

    public void Dispose()
    {
        _character.Changed -= Follow; _network.Changed -= Follow;
        if (_planner is not null) _planner.LiveRouteChanged -= StartLive;
        lock (_gate) { _disposed = true; _views.Clear(); }
        _settled.Dispose();
    }
}
