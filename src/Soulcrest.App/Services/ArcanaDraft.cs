using System.Diagnostics;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Services;

public sealed partial class ArcanaDraft
{
    public sealed record Summary(bool Valid, int Cards, int Skills, int Goals, double ElapsedMs);
    public Summary? Health => Volatile.Read(ref _health);
    private Summary? _health;

    // Last recognition step of the card overlay while the Equip tab was open, without names or images.
    public sealed record PanelSummary(string Stage, int Reads, int Misses, int Width, int Height, int Rows = 0, int Levels = 0, bool TargetGear = false);
    public PanelSummary? PanelHealth => Volatile.Read(ref _panelHealth);
    private PanelSummary? _panelHealth;
    internal void ReportPanel(string stage, int width, int height, int rows = 0, int levels = 0)
    {
        bool read = stage == "read";
        var last = PanelHealth;
        Volatile.Write(ref _panelHealth, new(stage, (last?.Reads ?? 0) + (read ? 1 : 0),
            (last?.Misses ?? 0) + (read ? 0 : 1), width, height, rows, levels));
    }
    /// <summary>Guards against a foreign file only; far above what every allowed preset of many characters needs.</summary>
    internal const long MaximumFileBytes = 64L << 20;
    private sealed record SavedDraft(string Selection, Dictionary<string, Dictionary<int, int>> Drafts,
        Dictionary<string, Dictionary<string, string>>? Sets = null, bool OverlayEnabled = true, bool PanelOverlayEnabled = true,
        Dictionary<string, SkillBuild>? Builds = null, Dictionary<string, string[]>? AccessoryTargets = null,
        Dictionary<string, List<PlannerPreset>>? Presets = null, Dictionary<string, string>? ActivePresets = null,
        bool ShowTargetBuild = false, bool SoulbindOverlayEnabled = true,
        Dictionary<string, Dictionary<int, decimal>>? Cooldowns = null, Dictionary<string, decimal?>? CooldownReductions = null,
        Dictionary<string, Dictionary<int, int>>? Stigma = null, Dictionary<string, Dictionary<int, int>>? OwnStigma = null,
        bool UseLiveGear = false, Dictionary<string, Dictionary<int, SkillInput>>? LiveSkills = null,
        Dictionary<string, Dictionary<int, int>>? LiveStigma = null, Dictionary<string, decimal?>? LiveCooldownReductions = null,
        Dictionary<string, Dictionary<string, FreedSlots>>? LiveFreeSlots = null,
        Dictionary<string, Dictionary<string, string>>? LiveSets = null, Dictionary<string, Dictionary<string, string>>? LiveCards = null);
    private Dictionary<string, string[]> _accessoryTargets = [];
    public string[]? AccessoryTargets(string key) => AccessoryKeys(key).Select(id => _accessoryTargets.GetValueOrDefault(id)).FirstOrDefault(values => values is not null);
    /// <summary>One model can have several item numbers. Its plan is saved under the first one; the others are only read, because older plans used them.</summary>
    private static string[] AccessoryKeys(string key) => key.LastIndexOf('/') is >= 0 and var at && int.TryParse(key.AsSpan(at + 1), out int id)
        && SkillGear.Identify(id) is { Ids.Length: > 1 } model ? [.. model.Ids.Select(other => $"{key[..at]}/{other}")] : [key];
    private void PlanAccessory(string key, string[] values)
    {
        var keys = AccessoryKeys(key);
        foreach (var other in keys) _accessoryTargets.Remove(other);
        _accessoryTargets[keys[0]] = values;
    }
    public void SetAccessoryTargets(string key, string[] values)
    {
        if (values.Where(v => v.Length > 0).GroupBy(v => v).Any(g => g.Count() > 1)) return;
        PlanAccessory(key, values);
        Save();
        Changed?.Invoke();
    }
    /// <summary>The target item of a slot without skill soulbinds. It lies beside the soulbinds of these pieces, so presets carry it as well.</summary>
    public (int ItemId, int Level)? AccessoryGoal(string slot) => _accessoryTargets.GetValueOrDefault(slot + GoalKey) is [var id, var level]
        && int.TryParse(id, out var item) && int.TryParse(level, out var wanted) ? (item, wanted) : null;
    /// <summary>Counted with every change, because the diagnosis reads it on another thread.</summary>
    public int AccessoryGoals => Volatile.Read(ref _accessoryGoals);
    private int _accessoryGoals;
    private void CountAccessoryGoals() => Volatile.Write(ref _accessoryGoals,
        _accessoryTargets.Count(row => row.Value.Length > 0 && row.Key.EndsWith(GoalKey, StringComparison.Ordinal)));
    private const string GoalKey = "/goal";

    /// <summary>Sets or removes a target item. The soulbinds planned for the shown item move to the new one.</summary>
    public void SetAccessoryGoal(string slot, (int ItemId, int Level)? goal, int shownItem, int nextItem)
    {
        if (goal is { } next) _accessoryTargets[slot + GoalKey] = [next.ItemId.ToString(), next.Level.ToString()];
        else _accessoryTargets.Remove(slot + GoalKey);
        if (shownItem != nextItem && AccessoryTargets($"{slot}/{shownItem}") is { } planned) PlanAccessory($"{slot}/{nextItem}", [.. planned]);
        CountAccessoryGoals();
        Save();
        Changed?.Invoke();
    }
    private readonly Dictionary<string, Dictionary<string, string>> _sets = [];
    private readonly string? _path;
    private readonly Dictionary<string, Dictionary<int, int>> _drafts = [];
    public bool StorageError { get; private set; }

    public ArcanaDraft(string? path = null, string? legacyPath = null)
    {
        if (legacyPath != null && File.Exists(legacyPath))
        {
            var legacy = new ArcanaDraft(legacyPath);
            _legacy = legacy._drafts;
            if (path != null && !File.Exists(path))
            {
                OverlayEnabled = legacy.OverlayEnabled;
                PanelOverlayEnabled = legacy.PanelOverlayEnabled;
                Selection = legacy.Selection;
                _sets = legacy._sets;
            }
        }
        if (path is null) return;
        _path = path;
        try
        {
            if (!File.Exists(path)) return;
            if (new FileInfo(path).Length > MaximumFileBytes) throw new InvalidDataException();
            var saved = System.Text.Json.JsonSerializer.Deserialize<SavedDraft>(File.ReadAllText(path));
            if (saved?.Drafts == null) throw new InvalidDataException();
            _builds = saved.Builds ?? [];
            _accessoryTargets = saved.AccessoryTargets ?? [];
            CountAccessoryGoals();
            if (_builds.Values.Any(b => b?.Skills == null || b.Gear == null ||
                b.Skills.Values.Any(s => s == null) || b.Gear.Values.Any(g => g?.Lines == null)))
            {
                _builds.Clear();
                throw new InvalidDataException();
            }
            foreach (var (key, build) in _builds)
                foreach (var (piece, binding) in build.Gear.ToArray())
                    build.Gear[piece] = SkillGear.Upgrade(KeyClass(key), piece, binding);
            OverlayEnabled = saved.OverlayEnabled;
            PanelOverlayEnabled = saved.PanelOverlayEnabled;
            SoulbindOverlayEnabled = saved.SoulbindOverlayEnabled;
            ShowTargetBuild = saved.ShowTargetBuild;
            UseLiveGear = saved.UseLiveGear;
            foreach (var (key, inputs) in saved.LiveSkills ?? [])
                if (inputs != null && LiveSkillPlanner.Valid(KeyClass(key), inputs)) _liveSkills[key] = inputs;
            var classes = DaevanionCatalog.Default.Classes.Select(c => c.Id).ToHashSet();
            foreach (var (key, levels) in saved.LiveStigma ?? [])
                if (classes.Contains(KeyClass(key))) _liveStigma[key] = KnownStigma(KeyClass(key), levels);
            foreach (var (key, pieces) in saved.LiveFreeSlots ?? [])
                if (classes.Contains(KeyClass(key)) && pieces != null)
                    _liveFreeSlots[key] = pieces.Where(p => p.Value?.Slots != null).ToDictionary(p => p.Key, p => p.Value);
            foreach (var (key, sets) in saved.LiveSets ?? [])
                if (classes.Contains(KeyClass(key)) && sets != null)
                {
                    var known = Enum.GetValues<ArcanaCard>().Where(c => ArcanaSet.For(c).Any(s => s.Id == sets.GetValueOrDefault(c.ToString())))
                        .ToDictionary(c => c, c => sets[c.ToString()]);
                    if (known.Count > 0) _liveSets[key] = known;
                }
            foreach (var (key, cards) in saved.LiveCards ?? [])
                if (classes.Contains(KeyClass(key)) && cards != null)
                {
                    // In the saved order: the newest choice is the last one.
                    var known = cards.Where(c => c.Value is { Length: > 0 }).Select(c => (Card: Enum.GetValues<ArcanaCard>().Cast<ArcanaCard?>().FirstOrDefault(k => k.ToString() == c.Key), Key: c.Value))
                        .Where(c => c.Card is not null).ToDictionary(c => c.Card!.Value, c => c.Key);
                    if (known.Count > 0) _liveCards[key] = known;
                }
            foreach (var (key, percent) in saved.LiveCooldownReductions ?? [])
                if (classes.Contains(KeyClass(key)) && percent is null or (>= -MaximumCooldownReduction and <= MaximumCooldownReduction)) _liveCooldownReductions[key] = percent;
            if (classes.Contains(saved.Selection ?? "")) Selection = saved.Selection!;
            foreach (var (key, choices) in saved.Sets ?? [])
                if (classes.Contains(KeyClass(key)) && choices != null) _sets[key] = choices;
            foreach (var (key, seconds) in saved.Cooldowns ?? [])
                if (classes.Contains(KeyClass(key)) && seconds != null) _cooldowns[key] = seconds;
            foreach (var (key, percent) in saved.CooldownReductions ?? [])
                if (classes.Contains(KeyClass(key)) && percent is null or >= -MaximumCooldownReduction and <= MaximumCooldownReduction) _cooldownReductions[key] = percent;
            foreach (var (key, levels) in saved.Stigma ?? [])
                if (classes.Contains(KeyClass(key))) _stigma[key] = KnownStigma(KeyClass(key), levels);
            foreach (var (key, levels) in saved.OwnStigma ?? [])
                if (classes.Contains(KeyClass(key))) _ownStigma[key] = KnownStigma(KeyClass(key), levels);
            foreach (var (key, goals) in saved.Drafts)
                if (classes.Contains(KeyClass(key)) && goals != null &&
                    new ArcanaCalculator(KeyClass(key)).Calculate(goals) != null)
                    _drafts[key] = goals;
            LoadPresets(saved.Presets, saved.ActivePresets, classes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            InvalidDataException or System.Text.Json.JsonException)
        {
            // Never replace a file we could not read.
            _path = null;
            StorageError = true;
        }
    }

    private void Save()
    {
        if (_path is null) return;
        try
        {
            JsonFile.Save(_path, new SavedDraft(Selection, _drafts, _sets, OverlayEnabled, PanelOverlayEnabled, _builds, _accessoryTargets, _presets, _activePresets, ShowTargetBuild, SoulbindOverlayEnabled, _cooldowns, _cooldownReductions, _stigma, _ownStigma, UseLiveGear, _liveSkills, _liveStigma, _liveCooldownReductions, _liveFreeSlots,
                _liveSets.ToDictionary(s => s.Key, s => s.Value.ToDictionary(c => c.Key.ToString(), c => c.Value)),
                _liveCards.ToDictionary(s => s.Key, s => s.Value.ToDictionary(c => c.Key.ToString(), c => c.Value))));
            StorageError = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StorageError = true;
        }
    }

    private ArcanaCalculator _calculator = null!;
    public string ClassId { get; private set; } = "";
    public string Selection { get; private set; } = "";
    public ArcanaPlan Plan { get; private set; } = null!;
    public IReadOnlyDictionary<int, int> Goals => Own(_drafts)!;

    private (string Profile, long Generation, string Job)? _owner;

    public void FollowCharacter(string? profile, long generation, string? job)
    {
        // A profile without a known class must not edit the previous character's plan.
        if (!string.IsNullOrEmpty(profile) && string.IsNullOrEmpty(job)) _owner = null;
        if (!string.IsNullOrEmpty(profile) && !string.IsNullOrEmpty(job) &&
            DaevanionCatalog.Default.Classes.Any(c => c.Id == job) && _owner != (profile, generation, job))
        {
            _owner = (profile, generation, job);
            // Manual class previews only last until the next character binding.
            Select("", job);
            return;
        }
        Select(Selection, job ?? ClassId);
    }

    public void Select(string selection, string? detected)
    {
        bool changed = Selection != selection;
        Selection = selection;
        var classes = DaevanionCatalog.Default.Classes;
        var requested = selection.Length == 0 ? detected : selection;
        var id = classes.FirstOrDefault(c => c.Id == requested)?.Id ?? classes.First().Id;
        var key = KeyFor(id);
        // The first recognized character continues the shared class plan; nothing has to be calculated again.
        if (ClassId == id && _key == id && !_builds.ContainsKey(key) && !_drafts.ContainsKey(key)) _key = key;
        if (ClassId != id || _key != key)
        {
            ClassId = id;
            _key = key;
            _calculator = new(id);
            ChangePlannerClass(id);
        }
        FollowWornCards();
        FollowLiveGear();
        if (changed) Save();
    }

    public ArcanaSet SelectedSet(ArcanaCard card)
    {
        var id = Sets?.GetValueOrDefault(card.ToString());
        var options = ArcanaSet.For(card);
        return options.FirstOrDefault(option => option.Id == id) ?? options[0];
    }

    public void SelectSet(ArcanaCard card, string? id)
    {
        if (ClassId.Length == 0 || id is null || !ArcanaSet.For(card).Any(option => option.Id == id)) return;
        if (!_sets.TryGetValue(_key, out var choices)) _sets[_key] = choices = new(Sets ?? []);
        choices[card.ToString()] = id;
        Save();
    }

    public bool OverlayEnabled { get; private set; } = true;

    public bool PanelOverlayEnabled { get; private set; } = true;

    public void TogglePanelOverlay()
    {
        PanelOverlayEnabled = !PanelOverlayEnabled;
        Save();
    }

    /// <summary>User request 2026-12-23: planned soulbinds in the game's Soul Binding menu.</summary>
    public bool SoulbindOverlayEnabled { get; private set; } = true;

    public void ToggleSoulbindOverlay()
    {
        SoulbindOverlayEnabled = !SoulbindOverlayEnabled;
        Save();
    }

    public PanelSummary? SoulbindHealth => Volatile.Read(ref _soulbindHealth);
    private PanelSummary? _soulbindHealth;
    internal void ReportSoulbind(string stage, int width, int height, int rows, bool target = false)
    {
        bool shown = stage is "shown" or "empty";
        var last = SoulbindHealth;
        Volatile.Write(ref _soulbindHealth, new(stage, (last?.Reads ?? 0) + (shown ? 1 : 0),
            (last?.Misses ?? 0) + (shown ? 0 : 1), width, height, rows, TargetGear: target));
    }

    /// <summary>The cards show the ideal plan instead of the worn cards. Changes the view only, never a plan.</summary>
    public bool ShowTargetBuild { get; private set; }

    public void ShowCards(bool targetBuild)
    {
        if (ShowTargetBuild == targetBuild) return;
        ShowTargetBuild = targetBuild;
        Save();
    }

    public void ToggleOverlay()
    {
        OverlayEnabled = !OverlayEnabled;
        Save();
    }

    public void Reset() => Apply([]);

    public int Step(int id, int delta) => Goals.TryGetValue(id, out var current)
        ? current + delta : delta > 0 ? 1 : 0;

    public bool Change(int id, string? text)
    {
        var next = new Dictionary<int, int>(Goals);
        if (!Plan.Allowed.TryGetValue(id, out var allowed)) return false;
        if (string.IsNullOrWhiteSpace(text)) next.Remove(id);
        else if (int.TryParse(text, out int level) && allowed.Contains(level)) next[id] = level;
        else return false;
        return Apply(next);
    }

    private bool Apply(Dictionary<int, int> goals, bool persist = true)
    {
        var start = Stopwatch.GetTimestamp();
        var plan = _calculator.Calculate(goals);
        Volatile.Write(ref _health, new Summary(plan != null, plan?.Cards.Count ?? 0,
            plan?.Allowed.Count ?? 0, goals.Count, Stopwatch.GetElapsedTime(start).TotalMilliseconds));
        if (plan is null) return false;
        _drafts[_key] = goals;
        Plan = plan;
        if (persist) Save();
        return true;
    }
}
