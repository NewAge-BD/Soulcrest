using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Services;

/// <summary>
/// User request 2026-12-25: the Skill Planner can calculate with the worn gear and the owned Arcana cards. This mode has its
/// own result and own inputs. The target plan, its overlays, presets and the target board never read or change with it.
/// </summary>
public sealed partial class ArcanaDraft
{
    /// <summary>Worn gear and owned cards by character profile and class; null while nothing was observed.</summary>
    public Func<string, string, LiveEquipment?>? LiveEquipmentOf { get; init; }
    public bool UseLiveGear { get; private set; }
    private readonly Dictionary<string, Dictionary<int, SkillInput>> _liveSkills = [];
    // User report 2026-12-25: Stigma and cooldown entries made here must not reach the target plan either.
    private readonly Dictionary<string, Dictionary<int, int>> _liveStigma = [];
    private readonly Dictionary<string, decimal?> _liveCooldownReductions = [];
    /// <summary>Slots the player gave to the planner. They belong to this one item and to what was bound there.</summary>
    internal sealed record FreedSlots(int ItemId, string[] Slots);
    private readonly Dictionary<string, Dictionary<string, FreedSlots>> _liveFreeSlots = [];
    private readonly Dictionary<string, Dictionary<ArcanaCard, string>> _liveSets = [];
    // The chosen card of a place by its key. An upgrade changes the key and FollowUpgrades moves it; a sold card no longer matches.
    private readonly Dictionary<string, Dictionary<ArcanaCard, string>> _liveCards = [];
    private IReadOnlyList<OwnedArcanaCard> _liveOwned = [];
    private readonly Dictionary<int, int> _liveMaxima = [];
    private CancellationTokenSource? _liveWork;
    private sealed record LiveRequest(string Key, IReadOnlyDictionary<int, SkillInput> Inputs, LiveEquipment? Equipment, (ArcanaCard Card, string Key)[] Picks);
    private LiveRequest? _liveRequest;
    /// <summary>The request <see cref="LiveSolution"/> answers; another chosen card is asked for before its plan is ready.</summary>
    private LiveRequest? _liveAnswered;
    // Character updates arrive often; an unfinished calculation waits for a changed input or the next visit.
    private bool _liveFailed;
    internal Func<string, IReadOnlyDictionary<int, SkillInput>, LiveEquipment, CancellationToken, LiveSkillSolution?> LiveBest { get; init; } = LiveSkillPlanner.Solve;
    internal Func<string, IReadOnlyDictionary<int, SkillInput>, LiveEquipment, LiveSkillSolution, int, CancellationToken, int> LiveMaximum { get; init; } = LiveSkillPlanner.Maximum;
    internal Func<string, IReadOnlyDictionary<int, SkillInput>, LiveEquipment, LiveSkillSolution, CancellationToken, HashSet<OwnedArcanaCard>> LiveFitting { get; init; } = LiveSkillPlanner.Remaining;
    private const string Incomplete = "Berechnung unvollständig. Bitte erneut versuchen.";
    public LiveSkillSolution? LiveSolution { get; private set; }
    // The plan without the chosen cards; everything else on the page follows it.
    private LiveSkillSolution? _liveBest;
    /// <summary>The inputs <see cref="LiveSolution"/> answers; newer ones may still be calculated.</summary>
    private IReadOnlyDictionary<int, SkillInput>? _liveSolved;
    public LiveEquipment? LiveGear => _liveRequest is { } request && request.Key == _key ? request.Equipment : null;
    public IReadOnlyDictionary<int, int> LiveMaxima => _liveMaxima;
    private readonly Dictionary<int, LiveLimit> _liveLimits = [];
    /// <summary>User request 2026-12-29: skills that would get higher without some reached targets, and which targets these are.</summary>
    public IReadOnlyDictionary<int, LiveLimit> LiveLimits => _liveLimits;
    private readonly Dictionary<int, IReadOnlyDictionary<int, SkillInput>> _livePreferred = [];
    /// <summary>For each open target that others hold back: all inputs as they would be after <see cref="PreferLive"/>.</summary>
    public IReadOnlyDictionary<int, IReadOnlyDictionary<int, SkillInput>> LivePreferred => _livePreferred;
    public static readonly int[] Milestones = [12, 16, 20];
    private readonly Dictionary<(int Skill, int Level), (LiveLimit Limit, IReadOnlyDictionary<int, SkillInput> After)> _liveMilestones = [];
    /// <summary>User request 2026-12-30: what a milestone of an active skill costs while other targets hold it back.</summary>
    public IReadOnlyDictionary<(int Skill, int Level), (LiveLimit Limit, IReadOnlyDictionary<int, SkillInput> After)> LiveMilestones => _liveMilestones;
    /// <summary>User request 2026-12-30: owned cards by place that still fit the reached targets, highest upgrade first. The last answer
    /// stays until the next one, so that the page does not jump.</summary>
    public IReadOnlyDictionary<ArcanaCard, OwnedArcanaCard[]> LiveRemaining { get; private set; } = new Dictionary<ArcanaCard, OwnedArcanaCard[]>();
    // Nothing of the current request is left to calculate; what failed waits for a changed input or the next visit.
    internal bool LiveComplete { get; private set; }
    public bool LiveChecking { get; private set; }
    public string? LiveProblem { get; private set; }

    /// <summary>Live values were entered for this character; every group without an own entry shows the one of the target plan.</summary>
    public bool HasLiveInputs => _liveSkills.ContainsKey(_key) || _liveStigma.ContainsKey(_key) || _liveCooldownReductions.ContainsKey(_key);
    /// <summary>Target levels, ranks and boards. Gear and Arcana are facts in this mode and never fixed by hand.</summary>
    public IReadOnlyDictionary<int, SkillInput> LiveInputs => _liveSkills.GetValueOrDefault(_key) ?? Build.Skills
        .Select(s => (s.Key, Input: s.Value with { Arcana = null, Gear = null })).Where(s => s.Input != new SkillInput())
        .ToDictionary(s => s.Key, s => s.Input);

    public void SelectGearMode(bool live)
    {
        if (UseLiveGear == live) return;
        UseLiveGear = live;
        if (live) { StopComparison(); FollowLiveGear(); }
        else
        {
            // A finished live plan stays as the other side of the comparison.
            var (request, solution) = LiveChecking || !ReferenceEquals(_liveRequest, _liveAnswered) ? (null, null) : (_liveRequest, LiveSolution);
            StopLive();
            if (solution is not null) (_compareRequest, _compared) = (request, solution);
            FollowLiveGear();
            if (_section == "arcana") _showMaxima = false;
            if (_showMaxima) ShowMaxima();
        }
        Commit();
    }

    private readonly Dictionary<string, int> _liveEdits = [];
    /// <summary>Own changes in Live Gear since the start of the app; new gear alone does not count.</summary>
    public int LiveEdits => _liveEdits.GetValueOrDefault(_key);
    private void CountLiveEdit() => _liveEdits[_key] = LiveEdits + 1;

    public void EditLive(int id, SkillInput input)
    {
        var known = LiveInputs;
        // Before the first answer nobody knows what is reached. The saved order says it, so every target keeps its place.
        if (LiveSolution is not { } solution || _liveSolved is not { } solved)
        {
            var kept = known.Where(s => s.Key != id || input != new SkillInput()).ToDictionary(s => s.Key, s => s.Key == id ? input : s.Value);
            if (input != new SkillInput()) kept.TryAdd(id, input);
            SetLiveInputs(kept);
            return;
        }
        // The calculation follows this order, also after a restart: reached targets first, so no entry takes one of them away, then the
        // changed skill, then what is still open. A target the last answer did not know yet counts as an earlier one.
        bool Reached(KeyValuePair<int, SkillInput> s) => s.Value.Target is not { } target ||
            solved.GetValueOrDefault(s.Key)?.Target != target || solution.Levels.GetValueOrDefault(s.Key)?.Total >= target;
        var others = known.Where(s => s.Key != id).ToArray();
        var next = new Dictionary<int, SkillInput>(others.Where(Reached));
        if (input != new SkillInput()) next.Add(id, input);
        foreach (var (key, open) in others.Where(s => !Reached(s))) next.Add(key, open);
        SetLiveInputs(next);
    }

    /// <summary>User request 2026-12-29: the answer yes to the question on the page. The skill takes its level, the targets named there drop
    /// to what still fits, every other reached one stays.</summary>
    public void PreferLive(int id)
    {
        if (!LiveChecking && _livePreferred.GetValueOrDefault(id) is { } next) SetLiveInputs(new(next));
    }

    public void ClearLive() => SetLiveInputs([]);

    /// <summary>User request 2026-12-29: lets the planner choose the skill of one worn slot, or keeps what is bound there again.</summary>
    public void FreeSlot(string piece, string slot, bool free)
    {
        if (LiveGear?.Pieces.FirstOrDefault(p => p.Key == piece) is not { } worn || worn.Slots.FirstOrDefault(s => s.Id == slot) is not { } known || known.Free == free) return;
        if (!_liveFreeSlots.TryGetValue(_key, out var pieces)) _liveFreeSlots[_key] = pieces = [];
        var slots = worn.Slots.Where(s => s.Id == slot ? free : s.Free).Select(s => s.Id).ToArray();
        if (slots.Length > 0) pieces[piece] = new(worn.ItemId, slots); else pieces.Remove(piece);
        CountLiveEdit();
        FollowLiveGear();
        Commit();
    }

    /// <summary>User request 2026-12-29: the set effect a card must have in the live calculation; null while every owned card counts.</summary>
    public string? LiveSet(ArcanaCard card) => _liveSets.GetValueOrDefault(_key)?.GetValueOrDefault(card);
    /// <summary>Readable owned cards of one kind and set, also those the choice leaves out.</summary>
    public int OwnedCards(ArcanaCard card, string set) => _liveOwned.Count(c => c.Card == card && c.Set == set && !c.Unread);

    public void SelectLiveSet(ArcanaCard card, string? set)
    {
        if (string.IsNullOrEmpty(set)) set = null;
        if (ClassId.Length == 0 || LiveSet(card) == set || set is not null && ArcanaSet.For(card).All(s => s.Id != set)) return;
        if (!_liveSets.TryGetValue(_key, out var sets)) _liveSets[_key] = sets = [];
        if (set is null) sets.Remove(card); else sets[card] = set;
        if (sets.Count == 0) _liveSets.Remove(_key);
        _liveCards.GetValueOrDefault(_key)?.Remove(card);
        CountLiveEdit();
        FollowLiveGear();
        Commit();
    }

    /// <summary>The card the player chose for this place; null while the planner chooses.</summary>
    public OwnedArcanaCard? LiveCard(ArcanaCard card) => _liveCards.GetValueOrDefault(_key)?.GetValueOrDefault(card) is { } key &&
        (LiveSet(card) is not { } set || key.StartsWith(set + ":", StringComparison.Ordinal)) ? _liveOwned.FirstOrDefault(c => c.Card == card && c.Key == key) : null;
    /// <summary>A chosen card that was upgraded in the game stays chosen. Of two equal cards the wish follows the one that just changed;
    /// a sold card leaves its wish behind.</summary>
    private void FollowUpgrades(IReadOnlyList<OwnedArcanaCard> before)
    {
        if (_liveCards.GetValueOrDefault(_key) is not { } chosen || ReferenceEquals(before, _liveOwned)) return;
        bool moved = false;
        foreach (var (card, key) in chosen.ToArray())
        {
            int Count(IReadOnlyList<OwnedArcanaCard> cards, string wanted) => cards.Count(c => c.Card == card && c.Key == wanted);
            int now = Count(_liveOwned, key);
            if (now > 0 && now >= Count(before, key)) continue;
            // Without an earlier list, after a start, the closest upgraded card counts.
            if (_liveOwned.Where(c => c.Card == card && c.Raises(key) && (before.Count == 0 || Count(_liveOwned, c.Key) > Count(before, c.Key)))
                .MinBy(c => c.Lines.Sum(l => l.Level)) is not { } upgraded) continue;
            chosen[card] = upgraded.Key;
            moved = true;
        }
        if (moved) Save();
    }
    public int OwnedCards(ArcanaCard card) => _liveOwned.Count(c => c.Card == card && !c.Unread);

    /// <summary>The chosen card is part of the shown plan; a target that needs another card goes first.</summary>
    public bool LiveCardUsed(ArcanaCard card) => LiveCard(card) is { } own && LiveSolution?.Cards.GetValueOrDefault(card)?.Key == own.Key;

    /// <summary>User request 2026-12-30: shows the plan with this owned card. It is a wish and no limit: all owned cards still count for every
    /// target, maximum and milestone. The same card again, or null, lets the planner choose.</summary>
    public void SelectLiveCard(ArcanaCard card, OwnedArcanaCard? own)
    {
        var now = LiveCard(card);
        if (own is null ? now is null : own.Card != card || own.Unread || _liveOwned.All(c => c.Card != card || c.Key != own.Key)) return;
        // The newest choice comes last and wins if two do not fit together.
        var cards = (_liveCards.GetValueOrDefault(_key) ?? []).Where(c => c.Key != card).ToDictionary();
        if (own is not null && !(now?.Key == own.Key && LiveCardUsed(card))) cards[card] = own.Key;
        if (cards.Count == 0) _liveCards.Remove(_key); else _liveCards[_key] = cards;
        CountLiveEdit();
        FollowLiveGear();
        Commit();
    }

    /// <summary>The best plan with as many chosen cards as possible, the newest first. No target the best plan reaches is lost.</summary>
    private static LiveSkillSolution? WithPicks(string job, LiveRequest request, LiveEquipment equipment, LiveSkillSolution? best, CancellationToken token)
    {
        // Next to an unread card nobody knows which one is better.
        var picks = request.Picks.Where(p => equipment.Cards.All(c => c.Card != p.Card || !c.Unread)).Reverse().ToArray();
        if (best is null || picks.Length == 0) return best;
        var held = request.Inputs.Where(s => best.Levels[s.Key].Total >= s.Value.Target).ToArray();
        LiveSkillSolution? Try(IReadOnlyCollection<(ArcanaCard Card, string Key)> used)
        {
            var places = used.ToDictionary(p => p.Card, p => p.Key);
            try
            {
                var plan = LiveSkillPlanner.Solve(job, request.Inputs, equipment with { Cards = [.. equipment.Cards.Where(c => !places.TryGetValue(c.Card, out var key) || c.Key == key)] }, token);
                return plan is not null && held.All(s => plan.Levels[s.Key].Total >= s.Value.Target) ? plan : null;
            }
            // The best plan is proven, only the wish stays open.
            catch (SkillLimitException) when (!token.IsCancellationRequested) { return null; }
        }
        if (Try(picks) is { } all) return all;
        if (picks.Length == 1) return best;
        var (kept, shown) = (new List<(ArcanaCard, string)>(), best);
        foreach (var pick in picks)
        {
            if (Try([.. kept, pick]) is not { } plan) continue;
            kept.Add(pick);
            shown = plan;
        }
        return shown;
    }

    /// <summary>Another chosen card changes only the shown plan; maxima, milestones and remaining cards do not depend on it.</summary>
    private async Task PickLive(LiveRequest request, LiveEquipment equipment, LiveSkillSolution best)
    {
        _liveRequest = request;
        var job = ClassId;
        var plan = await Task.Run(() => WithPicks(job, request, equipment, best, CancellationToken.None));
        if (!ReferenceEquals(_liveRequest, request) || !ReferenceEquals(_liveBest, best) || LiveChecking) return;
        LiveSolution = plan;
        _liveAnswered = request;
        CountLiveEdit();
        Changed?.Invoke();
    }

    /// <summary>A chosen set is strict: without an owned card of it the place stays empty instead of taking another set.</summary>
    private LiveEquipment? WithSets(LiveEquipment? equipment) => equipment is null || _liveSets.GetValueOrDefault(_key) is not { } sets ? equipment
        : equipment with { Cards = [.. equipment.Cards.Where(c => sets.GetValueOrDefault(c.Card) is not { } set || c.Set == set)] };

    public void FixAllSlots()
    {
        if (!_liveFreeSlots.Remove(_key)) return;
        CountLiveEdit();
        FollowLiveGear();
        Commit();
    }

    private LiveEquipment? WithFreeSlots(LiveEquipment? equipment)
    {
        if (equipment is null || !_liveFreeSlots.TryGetValue(_key, out var pieces) || pieces.Count == 0) return equipment;
        return equipment with
        {
            Pieces = [.. equipment.Pieces.Select(piece =>
            {
                // Another item in this place has its own slots; the choice returns with the item it was made for.
                if (pieces.GetValueOrDefault(piece.Key) is not { } saved || saved.ItemId != piece.ItemId) return piece;
                var slots = piece.Slots.Select(s => s with { Free = saved.Slots.Contains(s.Id) }).ToArray();
                // A rerolled soulbind is done and must not become free again when it returns some day.
                var left = slots.Where(s => s.Free).Select(s => s.Id).ToArray();
                if (left.Length == 0) pieces.Remove(piece.Key);
                else if (left.Length < saved.Slots.Length) pieces[piece.Key] = saved with { Slots = left };
                return piece with { Slots = slots };
            })]
        };
    }

    /// <summary>Follows the levels, Stigma levels and cooldown reduction of the target plan again.</summary>
    public void UseTargetLevels()
    {
        if (!HasLiveInputs) return;
        _liveSkills.Remove(_key);
        _liveStigma.Remove(_key);
        _liveCooldownReductions.Remove(_key);
        LiveProblem = null;
        CountLiveEdit();
        FollowLiveGear();
        Commit();
    }

    private void SetLiveInputs(Dictionary<int, SkillInput> next)
    {
        if (!LiveSkillPlanner.Valid(ClassId, next))
        {
            LiveProblem = "Änderung nicht möglich. Bitte Werte und Skillpunkte prüfen.";
            Changed?.Invoke();
            return;
        }
        LiveProblem = null;
        _liveSkills[_key] = next;
        CountLiveEdit();
        FollowLiveGear();
        Commit();
    }

    /// <summary>The live calculation ended without a plan; <see cref="ShowMaxima"/> tries it again.</summary>
    public bool LiveUnsolved => UseLiveGear && LiveGear is not null && !LiveChecking && LiveSolution is null;

    /// <summary>Board levels of the shown calculation for skills with a target or a fixed board; null while it is running and without a live plan.</summary>
    public Dictionary<int, int>? ShownBoards
    {
        get
        {
            if (UseLiveGear ? LiveChecking || LiveSolution is null : Checking) return null;
            var levels = UseLiveGear ? LiveSolution?.Levels : Solution?.Levels;
            return levels == null ? [] : (UseLiveGear ? LiveInputs : Build.Skills)
                .Where(s => s.Value.Target.HasValue || s.Value.Board.HasValue).ToDictionary(s => s.Key, s => levels[s.Key].Board);
        }
    }

    private void StopLive()
    {
        _liveWork?.Cancel();
        _liveWork = null;
        _liveRequest = null;
        LiveSolution = null;
        _liveBest = null;
        LiveChecking = false;
        _liveMaxima.Clear();
        _liveLimits.Clear();
        _livePreferred.Clear();
        _liveMilestones.Clear();
        LiveComplete = false;
        LiveRemaining = new Dictionary<ArcanaCard, OwnedArcanaCard[]>();
    }

    /// <summary>Repeats the calculation only if the character, its inputs, its gear or its cards changed.</summary>
    private void FollowLiveGear()
    {
        if (!UseLiveGear && !Comparing || ClassId.Length == 0) return;
        // A plain class key is the manual preview and has no gear.
        var equipment = WithFreeSlots(_key.LastIndexOf('/') is > 0 and var at ? LiveEquipmentOf?.Invoke(_key[..at], _key[(at + 1)..]) : null);
        var known = _liveOwned;
        _liveOwned = equipment?.Cards ?? [];
        FollowUpgrades((UseLiveGear ? _liveRequest : _compareRequest)?.Key == _key ? known : []);
        equipment = WithSets(equipment);
        var inputs = LiveInputs;
        var picks = (_liveCards.GetValueOrDefault(_key) ?? []).Keys.Select(LiveCard).OfType<OwnedArcanaCard>().Select(c => (c.Card, c.Key)).ToArray();
        if (!UseLiveGear)
        {
            Compare(new(_key, inputs, equipment, picks));
            return;
        }
        if (_liveRequest is { } last && last.Key == _key && last.Inputs.SequenceEqual(inputs) &&
            LiveEquipment.Same(last.Equipment, equipment) && (last.Picks.SequenceEqual(picks) || !LiveChecking && _liveBest is not null))
        {
            if (!last.Picks.SequenceEqual(picks)) _ = PickLive(last with { Picks = picks }, last.Equipment!, _liveBest!);
            if (!_showMaxima || _liveFailed || LiveChecking || _liveWork != null || LiveComplete || LiveSolution is null)
            {
                // A new card of another set changes only the choices.
                if (!OwnedArcanaCard.Same(known, _liveOwned)) Changed?.Invoke();
                return;
            }
        }
        else if (_liveRequest?.Key != _key)
        {
            StopLive();
            LiveProblem = null;
        }
        _ = CalculateLive(new(_key, inputs, equipment, picks));
    }

    private async Task CalculateLive(LiveRequest request)
    {
        _liveWork?.Cancel();
        _liveRequest = request;
        _liveFailed = false;
        _liveMaxima.Clear();
        _liveLimits.Clear();
        _livePreferred.Clear();
        _liveMilestones.Clear();
        LiveComplete = false;
        if (request.Equipment is not { } equipment)
        {
            StopLive();
            _liveRequest = request;
            Changed?.Invoke();
            return;
        }
        using var source = new CancellationTokenSource();
        _liveWork = source;
        var token = source.Token;
        var job = ClassId;
        LiveChecking = true;
        bool solved = false;
        Changed?.Invoke();
        try
        {
            var (solution, shown) = await Task.Run(() =>
            {
                var best = LiveBest(job, request.Inputs, equipment, token);
                return (best, WithPicks(job, request, equipment, best, token));
            }, token);
            token.ThrowIfCancellationRequested();
            LiveChecking = false;
            LiveSolution = shown;
            _liveAnswered = request;
            _liveBest = solution;
            _liveSolved = request.Inputs;
            solved = true;
            if (LiveProblem == Incomplete) LiveProblem = null;
            Changed?.Invoke();
            if (solution is null) return;
            // Coalesce rapid +/- edits like the target plan does.
            await Task.Delay(75, token);
            // Open targets first: their question should not wait for all other maxima.
            foreach (int id in solution.Levels.Keys.OrderBy(id => request.Inputs.GetValueOrDefault(id)?.Target > solution.Levels[id].Total ? 0 : 1))
            {
                if (!_showMaxima) return;
                try
                {
                    int maximum = await Task.Run(() => LiveMaximum(job, request.Inputs, equipment, solution, id, token), token);
                    token.ThrowIfCancellationRequested();
                    LiveLimit? limit = null;
                    Dictionary<int, SkillInput>? preferred = null;
                    try
                    {
                        limit = await Task.Run(() => LiveSkillPlanner.Limit(job, request.Inputs, equipment, solution, id, maximum, token), token);
                        if (limit is not null && request.Inputs.GetValueOrDefault(id)?.Target > maximum)
                            preferred = await Task.Run(() => LiveSkillPlanner.Prefer(job, request.Inputs, equipment, solution, id, limit, token), token);
                    }
                    catch (SkillLimitException) when (!token.IsCancellationRequested)
                    {
                        // The maximum itself is proven.
                        _liveFailed = true;
                        LiveProblem = Incomplete;
                    }
                    token.ThrowIfCancellationRequested();
                    if (limit is not null) _liveLimits[id] = limit;
                    if (preferred is not null) _livePreferred[id] = preferred;
                    _liveMaxima[id] = maximum;
                    if (_liveMaxima.Count % 4 == 1) Changed?.Invoke();
                }
                catch (SkillLimitException)
                {
                    // Only this maximum stays unknown; the levels and all other maxima are still proven.
                    token.ThrowIfCancellationRequested();
                    _liveFailed = true;
                    LiveProblem = Incomplete;
                    Changed?.Invoke();
                }
            }
            Changed?.Invoke();
            // After all maxima, so that no maximum waits for them.
            foreach (var (id, maximum) in _liveMaxima.ToArray())
            {
                if (DaevanionCatalog.Default.GetSkill(id)?.Kind != DaevanionSkillKind.Active) continue;
                bool open = _livePreferred.ContainsKey(id);
                foreach (int mark in Milestones)
                {
                    // Without an open target the limit is the highest possible level.
                    if (mark <= maximum || !open && !(_liveLimits.GetValueOrDefault(id)?.Level >= mark)) continue;
                    if (!_showMaxima) return;
                    try
                    {
                        if (await Task.Run(() => LiveSkillPlanner.Limit(job, request.Inputs, equipment, solution, id, maximum, token, mark), token) is not { } cost || cost.Level < mark) continue;
                        var after = await Task.Run(() => LiveSkillPlanner.Prefer(job, request.Inputs, equipment, solution, id, cost, token), token);
                        token.ThrowIfCancellationRequested();
                        _liveMilestones[(id, mark)] = (cost, after);
                    }
                    catch (SkillLimitException) when (!token.IsCancellationRequested)
                    {
                        // Only this preview is missing; the button still leads to the question.
                    }
                }
            }
            if (!_showMaxima) return;
            try
            {
                LiveRemaining = await Task.Run(() => LiveFitting(job, request.Inputs, equipment, solution, token).Where(c => !c.Unread).GroupBy(c => c.Card).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Enchant ?? -1).ThenByDescending(c => c.Lines.Sum(l => l.Level)).ToArray()), token);
            }
            catch (SkillLimitException) when (!token.IsCancellationRequested)
            {
                LiveRemaining = new Dictionary<ArcanaCard, OwnedArcanaCard[]>();
                _liveFailed = true;
                LiveProblem = Incomplete;
            }
            token.ThrowIfCancellationRequested();
            LiveComplete = true;
            Changed?.Invoke();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (InvalidOperationException) when (!token.IsCancellationRequested)
        {
            LiveChecking = false;
            _liveFailed = true;
            // Without a new plan the old levels would not belong to the shown inputs any more.
            if (!solved) LiveSolution = _liveBest = null;
            LiveProblem = Incomplete;
            Changed?.Invoke();
        }
        finally
        {
            if (_liveWork == source) _liveWork = null;
        }
    }
}
