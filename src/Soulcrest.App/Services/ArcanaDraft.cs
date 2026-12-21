using System.Diagnostics;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Services;

public sealed partial class ArcanaDraft
{
    public sealed record Summary(bool Valid, int Cards, int Skills, int Goals, double ElapsedMs);
    public Summary? Health => Volatile.Read(ref _health);
    private Summary? _health;
    private sealed record SavedDraft(string Selection, Dictionary<string, Dictionary<int, int>> Drafts,
        Dictionary<string, Dictionary<string, string>>? Sets = null, bool OverlayEnabled = true, bool PanelOverlayEnabled = true,
        Dictionary<string, SkillBuild>? Builds = null, Dictionary<string, string[]>? AccessoryTargets = null);
    private Dictionary<string, string[]> _accessoryTargets = [];
    public string[]? AccessoryTargets(string key) => _accessoryTargets.GetValueOrDefault(key);
    public void SetAccessoryTargets(string key, string[] values)
    {
        if (values.Where(v => v.Length > 0).GroupBy(v => v).Any(g => g.Count() > 1)) return;
        _accessoryTargets[key] = values;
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
            if (new FileInfo(path).Length > 1048576) throw new InvalidDataException();
            var saved = System.Text.Json.JsonSerializer.Deserialize<SavedDraft>(File.ReadAllText(path));
            if (saved?.Drafts == null) throw new InvalidDataException();
            _builds = saved.Builds ?? [];
            _accessoryTargets = saved.AccessoryTargets ?? [];
            if (_builds.Values.Any(b => b?.Skills == null || b.Gear == null ||
                b.Skills.Values.Any(s => s == null) || b.Gear.Values.Any(g => g?.Lines == null)))
            {
                _builds.Clear();
                throw new InvalidDataException();
            }
            OverlayEnabled = saved.OverlayEnabled;
            PanelOverlayEnabled = saved.PanelOverlayEnabled;
            foreach (var item in DaevanionCatalog.Default.Classes)
            {
                if (saved.Sets?.GetValueOrDefault(item.Id) is { } choices)
                    _sets[item.Id] = choices;
                if (saved.Selection == item.Id) Selection = item.Id;
                if (saved.Drafts.TryGetValue(item.Id, out var goals) && goals != null &&
                    new ArcanaCalculator(item.Id).Calculate(goals) != null)
                    _drafts[item.Id] = goals;
            }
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
            JsonFile.Save(_path, new SavedDraft(Selection, _drafts, _sets, OverlayEnabled, PanelOverlayEnabled, _builds, _accessoryTargets));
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
    public IReadOnlyDictionary<int, int> Goals => _drafts[ClassId];

    private (string Profile, long Generation, string Job)? _owner;

    public void FollowCharacter(string? profile, long generation, string? job)
    {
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
        if (ClassId != id)
        {
            ClassId = id;
            _calculator = new(id);
            ChangePlannerClass(id);
        }
        if (changed) Save();
    }

    public ArcanaSet SelectedSet(ArcanaCard card)
    {
        var id = _sets.GetValueOrDefault(ClassId)?.GetValueOrDefault(card.ToString());
        var options = ArcanaSet.For(card);
        return options.FirstOrDefault(option => option.Id == id) ?? options[0];
    }

    public void SelectSet(ArcanaCard card, string? id)
    {
        if (ClassId.Length == 0 || id is null || !ArcanaSet.For(card).Any(option => option.Id == id)) return;
        if (!_sets.TryGetValue(ClassId, out var choices)) _sets[ClassId] = choices = [];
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
        _drafts[ClassId] = goals;
        Plan = plan;
        if (persist) Save();
        return true;
    }
}
