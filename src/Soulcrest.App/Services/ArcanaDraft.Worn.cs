using Soulcrest.Core.Combat;

namespace Soulcrest.App.Services;

/// <summary>User request 2026-12-22: equally good plans prefer what the character already wears.</summary>
public sealed partial class ArcanaDraft
{
    /// <summary>Saved worn cards by character profile and class; null while nothing was observed.</summary>
    public Func<string, string, IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>?>? WornCards { get; init; }
    /// <summary>Saved sets of the worn cards by character profile and class.</summary>
    public Func<string, string, IReadOnlyDictionary<ArcanaCard, string>?>? WornSets { get; init; }
    /// <summary>The detected set of a worn card; null while it is unknown. The chosen target sets stay untouched.</summary>
    public ArcanaSet? WornSet(ArcanaCard card) => _key.LastIndexOf('/') is > 0 and var split &&
        WornSets?.Invoke(_key[..split], _key[(split + 1)..])?.GetValueOrDefault(card) is { } id
        ? ArcanaSet.For(card).FirstOrDefault(set => set.Id == id) : null;
    /// <summary>The detected sets of all worn cards of a character, one per card, whatever class the planner shows.</summary>
    public IEnumerable<ArcanaSet> WornSetsOf(string? profile, string? job) => profile is null || job is null || WornSets?.Invoke(profile, job) is not { } worn ? []
        : Enum.GetValues<ArcanaCard>().Select(card => ArcanaSet.For(card).FirstOrDefault(set => set.Id == worn.GetValueOrDefault(card))).OfType<ArcanaSet>();
    /// <summary>All three Arcana sets by character profile and class; null until a login listed them.</summary>
    public Func<string, string, ArcanaLoadouts?>? Loadouts { get; init; }
    public ArcanaLoadouts? OwnLoadouts => _key.LastIndexOf('/') is > 0 and var at ? Loadouts?.Invoke(_key[..at], _key[(at + 1)..]) : null;
    // A chosen set stays in view until the character or its active set changes; then the view follows the game again.
    private (string Key, int? Active, int Set)? _view;
    /// <summary>The set shown by the cards; null shows the worn cards without a known set number.</summary>
    public int? ShownLoadout => OwnLoadouts is not { } own ? null
        : _view is { } view && view.Key == _key && view.Active == own.Active ? view.Set : own.Active;
    private ArcanaLoadout? Loadout => ShownLoadout is { } set ? OwnLoadouts?.Sets.GetValueOrDefault(set) : null;
    public void ShowLoadout(int? set)
    {
        _view = set is { } number && OwnLoadouts is { } own && own.Sets.ContainsKey(number) ? (_key, own.Active, number) : null;
        ShowCards(false);
    }
    public bool HasEquipped => OwnLoadouts != null || _worn is { Count: > 0 };
    public IReadOnlyDictionary<ArcanaCard, ArcanaLine[]> Equipped => Loadout?.Cards ?? _worn ?? new Dictionary<ArcanaCard, ArcanaLine[]>();
    /// <summary>False if the shown set is known to hold fewer than six cards.</summary>
    public bool EquippedMayBeUnread => Loadout is not { } loadout || loadout.Occupied > loadout.Cards.Count;
    public ArcanaSet? EquippedSet(ArcanaCard card) => Loadout is { } loadout
        ? ArcanaSet.For(card).FirstOrDefault(set => set.Id == loadout.Sets.GetValueOrDefault(card)) : WornSet(card);
    public ArcanaMatch? EquippedMatch => Equipped is { Count: > 0 } cards && Plan is { } plan ? EquippedArcana.Compare(plan.Cards, cards) : null;
    private IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? _worn;
    public IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? Worn => _worn;
    // The set the current plan was chosen for. It can lag behind the shown worn cards.
    private IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? _aligned;
    private sealed record Alignment(string Key, IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? Worn);
    private Alignment? _alignment;
    private int _alignTimeouts;
    public ArcanaMatch? Match => _worn is { } worn && Plan is { } plan ? EquippedArcana.Compare(plan.Cards, worn) : null;

    // A plain class key is the manual preview and belongs to no character.
    private IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? WornFor(string key) => key.LastIndexOf('/') is > 0 and var split
        ? WornCards?.Invoke(key[..split], key[(split + 1)..]) : null;

    /// <summary>Goals without a full skill plan use the same choice; null keeps the calculated cards.</summary>
    private static Dictionary<ArcanaCard, ArcanaLine[]>? Nearest(string job, IReadOnlyDictionary<int, int> goals,
        IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? worn)
    {
        if (worn is null) return null;
        try
        {
            return SkillPlanner.Solve(job, new(goals.ToDictionary(g => g.Key, g => new SkillInput(Arcana: g.Value)), []), worn: worn)?.Cards;
        }
        catch (SkillLimitException) { return null; }
    }

    private void FollowWornCards()
    {
        // A running calculation already reads the worn cards itself.
        var worn = WornFor(_key);
        if (Checking || EquippedArcana.Same(_aligned, worn) ||
            _alignment is { } running && running.Key == _key && EquippedArcana.Same(running.Worn, worn)) return;
        if (!EquippedArcana.Same(_worn, worn)) _alignTimeouts = 0;
        _ = AlignWithWornCards();
    }

    /// <summary>Repeats only the choice between equal plans. Inputs, maxima and the saved file stay untouched.</summary>
    private async Task AlignWithWornCards()
    {
        var (job, key, build, revision) = (ClassId, _key, Build, Revision);
        var worn = _worn = WornFor(key);
        var current = _alignment = new(key, worn);
        SkillSolution? solution = null;
        bool timeout = false;
        try { solution = await Task.Run(() => SkillPlanner.Solve(job, build, worn: worn)); }
        catch (SkillLimitException) { timeout = true; }
        // A newer alignment took over.
        if (!ReferenceEquals(_alignment, current)) return;
        _alignment = null;
        if (Checking || _key != key || Revision != revision)
        {
            // An edit in between, even a rejected one, drops this result. Repeat it for the plan that stayed.
            FollowWornCards();
            return;
        }
        // Three timeouts are enough for the same cards; the valid plan stays as it is.
        if (timeout && ++_alignTimeouts < 3) return;
        _aligned = worn;
        if (solution is null) return;
        Plan = Plan with { Cards = solution.Cards };
        if (Solution != null)
        {
            Solution = solution;
            _drafts[key] = GoalsOf(build, solution);
        }
        Changed?.Invoke();
    }
}
