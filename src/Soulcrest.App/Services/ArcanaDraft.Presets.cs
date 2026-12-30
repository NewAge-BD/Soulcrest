using System.Text.Json;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App.Services;

/// <summary>A named copy of one character's own plan: skills, soulbinds, Arcana sets and accessory targets.</summary>
public sealed record PlannerPreset(string Id, string Name, string ClassId, SkillBuild Build,
    Dictionary<string, string> Sets, Dictionary<string, string[]> AccessoryTargets, DateTimeOffset SavedAt,
    Dictionary<int, decimal>? Cooldowns = null, decimal? CooldownReduction = null,
    Dictionary<int, int>? Stigma = null);

/// <summary>User request 2026-12-22: the plan and any number of presets belong to one character profile.</summary>
public sealed partial class ArcanaDraft
{
    public const int PresetLimit = 20;
    public const int PresetNameLimit = 40;
    private readonly Dictionary<string, List<PlannerPreset>> _presets = [];
    private readonly Dictionary<string, string> _activePresets = [];
    private string _key = "";
    /// <summary>Lets other planners keep their inputs with the same character and class.</summary>
    public string PlanKey => _key;

    /// <summary>Own plans use "profile/class"; the plain class key is the older shared plan and the manual class preview.</summary>
    private string KeyFor(string job) => _owner is { } owner && owner.Job == job ? owner.Profile + "/" + job : job;
    private static string KeyClass(string key) => key[(key.LastIndexOf('/') + 1)..];
    /// <summary>The older shared class plan stays the starting point until this character has an own one.</summary>
    private T? Own<T>(Dictionary<string, T> values) where T : class =>
        values.GetValueOrDefault(_key) ?? values.GetValueOrDefault(ClassId);
    private Dictionary<string, string>? Sets => Own(_sets);

    public const decimal MaximumCooldown = 3600;
    private readonly Dictionary<string, Dictionary<int, decimal>> _cooldowns = [];
    /// <summary>User request 2026-12-24: cooldowns in seconds the player entered. Since 2026-12-25 the cards have no field for them; saved values are only kept.</summary>
    public IReadOnlyDictionary<int, decimal> Cooldowns => Own(_cooldowns) ?? [];

    /// <summary>
    /// Saves the cooldown of a skill with the plan and at once in the selected preset, whose other values stay as they are.
    /// Null removes it; false leaves everything unchanged.
    /// </summary>
    public bool SetCooldown(int skill, decimal? seconds)
    {
        if (!DaevanionCatalog.Default.Skills.Any(s => s.Id == skill && s.ClassId == ClassId) || seconds is < 0 or > MaximumCooldown) return false;
        Dictionary<int, decimal> With(IReadOnlyDictionary<int, decimal>? old)
        {
            var next = new Dictionary<int, decimal>(old ?? new Dictionary<int, decimal>());
            if (seconds is { } value) next[skill] = Math.Round(value, 2); else next.Remove(skill);
            return next;
        }
        _cooldowns[_key] = With(Cooldowns);
        if (PresetProfile is { } profile && ActivePreset is { } active) Replace(profile, active with { Cooldowns = With(active.Cooldowns) });
        return Commit();
    }

    public const decimal MaximumCooldownReduction = 100;
    // A null entry means the player removed the value, so an older shared class plan does not bring it back.
    private readonly Dictionary<string, decimal?> _cooldownReductions = [];
    /// <summary>User request 2026-12-24: the player's own cooldown reduction in percent. Null uses the value of the character.</summary>
    public decimal? CooldownReduction => UseLiveGear && _liveCooldownReductions.TryGetValue(_key, out var live) ? live : PlannedCooldownReduction;
    /// <summary>The value of the target plan and its presets, also while Live Gear is shown.</summary>
    private decimal? PlannedCooldownReduction => _cooldownReductions.TryGetValue(_key, out var own) ? own : _cooldownReductions.GetValueOrDefault(ClassId);
    /// <summary>Saved like the cooldowns of the skills. A negative value makes them longer, 0 keeps the base values.</summary>
    public bool SetCooldownReduction(decimal? percent)
    {
        if (percent is < -MaximumCooldownReduction or > MaximumCooldownReduction) return false;
        if (percent is { } value) percent = Math.Round(value, 2);
        if (UseLiveGear)
        {
            _liveCooldownReductions[_key] = percent;
            return Commit();
        }
        _cooldownReductions[_key] = percent;
        if (PresetProfile is { } profile && ActivePreset is { } active) Replace(profile, active with { CooldownReduction = percent });
        return Commit();
    }

    /// <summary>Null while another class is only previewed; presets always belong to a character.</summary>
    public string? PresetProfile => _owner is { } owner && owner.Job == ClassId ? owner.Profile : null;
    public IReadOnlyList<PlannerPreset> Presets => PresetProfile is { } profile && _presets.TryGetValue(profile, out var list)
        ? list.Where(preset => preset.ClassId == ClassId).ToArray() : [];
    public PlannerPreset? ActivePreset => PresetProfile is { } profile && _activePresets.TryGetValue(profile, out var id)
        ? Presets.FirstOrDefault(preset => preset.Id == id) : null;
    public bool PresetChanged => ActivePreset is { } preset && PresetProfile is { } profile &&
        Fingerprint(preset) != Current(profile);

    /// <summary>The current plan holds inputs that no preset of this character contains; loading a preset would lose them.</summary>
    public bool PlanUnsaved
    {
        get
        {
            if (PresetProfile is not { } profile) return false;
            var current = Current(profile);
            return current != Fingerprint(new([], []), [], [], null, new Dictionary<int, int>()) &&
                Presets.All(preset => Fingerprint(preset) != current);
        }
    }

    public const int MaximumMilestone = 20;
    /// <summary>User request 2026-12-22: the active skills a preset plans at level 20 or higher, in catalogue order.
    /// Without a target only the fixed sources count.</summary>
    public static IReadOnlyList<(int Id, int Level)> PlannedMaximumSkills(PlannerPreset preset) =>
        DaevanionCatalog.Default.Skills.Where(skill => skill.ClassId == preset.ClassId && skill.Kind == DaevanionSkillKind.Active)
            .Select(skill => (skill.Id, Level: Planned(preset.Build.For(skill.Id)))).Where(row => row.Level >= MaximumMilestone).ToArray();
    private static int Planned(SkillInput pin) => pin.Target ?? 1 + (pin.Ranks ?? 0) + (pin.Board ?? 0) + (pin.Arcana ?? 0) + (pin.Gear ?? 0);

    public bool PresetNameAvailable(string? name, string? exceptId = null) => name?.Trim() is { Length: > 0 and <= PresetNameLimit } text
        && Presets.All(preset => preset.Id == exceptId || !string.Equals(preset.Name, text, StringComparison.OrdinalIgnoreCase));

    public bool AddPreset(string? name)
    {
        if (PresetProfile is not { } profile || Checking || Presets.Count >= PresetLimit || !PresetNameAvailable(name)) return false;
        var preset = Capture(profile, Guid.NewGuid().ToString("N"), name!.Trim());
        if (!_presets.TryGetValue(profile, out var list)) _presets[profile] = list = [];
        list.Add(preset);
        _activePresets[profile] = preset.Id;
        return Commit();
    }

    /// <summary>Overwrites the active preset with the current plan.</summary>
    public bool UpdatePreset()
    {
        if (PresetProfile is not { } profile || Checking || ActivePreset is not { } active) return false;
        Replace(profile, Capture(profile, active.Id, active.Name));
        return Commit();
    }

    public bool RenamePreset(string? name)
    {
        if (PresetProfile is not { } profile || ActivePreset is not { } active || !PresetNameAvailable(name, active.Id)) return false;
        Replace(profile, active with { Name = name!.Trim() });
        return Commit();
    }

    /// <summary>Removes only the saved copy; the current plan stays.</summary>
    public bool DeletePreset()
    {
        if (PresetProfile is not { } profile || ActivePreset is not { } active) return false;
        _presets[profile].RemoveAll(preset => preset.Id == active.Id);
        _activePresets.Remove(profile);
        return Commit();
    }

    /// <summary>The complete preset replaces the plan only after the planner accepted it.</summary>
    public Task LoadPreset(string id)
    {
        if (PresetProfile is not { } profile || Presets.FirstOrDefault(preset => preset.Id == id) is not { } preset)
            return Task.CompletedTask;
        var key = _key;
        return Submit(Copy(preset.Build), accepted: () =>
        {
            _sets[key] = new(preset.Sets);
            _cooldowns[key] = new(preset.Cooldowns ?? []);
            _cooldownReductions[key] = preset.CooldownReduction;
            _stigma[key] = KnownStigma(preset.ClassId, preset.Stigma);
            foreach (var old in AccessoriesOf(profile).Keys) _accessoryTargets.Remove(old);
            foreach (var (piece, values) in preset.AccessoryTargets) _accessoryTargets[piece] = [.. values];
            _activePresets[profile] = preset.Id;
        });
    }

    private PlannerPreset Capture(string profile, string id, string name) => new(id, name, ClassId, Copy(Build),
        new(Sets ?? []), AccessoriesOf(profile), DateTimeOffset.UtcNow, new(Cooldowns), PlannedCooldownReduction, new(PlannedStigma));

    private void Replace(string profile, PlannerPreset preset)
    {
        var list = _presets[profile];
        list[list.FindIndex(old => old.Id == preset.Id)] = preset;
    }

    private bool Commit()
    {
        Save();
        Changed?.Invoke();
        return !StorageError;
    }

    private Dictionary<string, string[]> AccessoriesOf(string profile) => _accessoryTargets
        .Where(pair => pair.Key.StartsWith(profile + "/", StringComparison.Ordinal))
        .ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());

    private static SkillBuild Copy(SkillBuild build) => build with { Skills = new(build.Skills), Gear = new(build.Gear) };

    private string Current(string profile) => Fingerprint(Build, Sets ?? [], AccessoriesOf(profile), PlannedCooldownReduction, PlannedStigma);
    // The entered cooldowns of single skills stay out: no page shows them any more, so a difference would be a warning nobody can clear.
    private static string Fingerprint(PlannerPreset preset) =>
        Fingerprint(preset.Build, preset.Sets, preset.AccessoryTargets, preset.CooldownReduction, preset.Stigma ?? []);
    private static string Fingerprint(SkillBuild build, Dictionary<string, string> sets, Dictionary<string, string[]> accessories,
        decimal? reduction, IReadOnlyDictionary<int, int> stigma) =>
        JsonSerializer.Serialize(new
        {
            Skills = build.Skills.Where(pair => pair.Value != new SkillInput()).OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value }),
            Gear = build.Gear.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new { pair.Key, pair.Value }),
            // Kept automatic soulbinds are part of the saved plan as well.
            Held = (build.Held ?? []).Where(pair => pair.Value?.Any(id => id > 0) == true).OrderBy(pair => pair.Key, StringComparer.Ordinal),
            Sets = sets.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            // 30 and 30.0 are the same reduction.
            Reduction = reduction?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            Stigma = stigma.OrderBy(pair => pair.Key),
            Accessories = accessories.Where(pair => pair.Value.Any(value => value.Length > 0)).OrderBy(pair => pair.Key, StringComparer.Ordinal),
        });

    private void LoadPresets(Dictionary<string, List<PlannerPreset>>? presets, Dictionary<string, string>? active, HashSet<string> classes)
    {
        foreach (var (profile, list) in presets ?? [])
        {
            // One unreadable preset must fail the whole file; dropping it would delete it with the next save.
            if (list == null || list.Any(p => p?.Id == null || p.Name == null || p.Sets == null || p.AccessoryTargets == null ||
                p.Build?.Skills == null || p.Build.Gear == null || !classes.Contains(p.ClassId) ||
                p.Build.Skills.Values.Any(s => s == null) || p.Build.Gear.Values.Any(g => g?.Lines == null)))
                throw new InvalidDataException();
            foreach (var preset in list)
                foreach (var (piece, binding) in preset.Build.Gear.ToArray())
                    preset.Build.Gear[piece] = SkillGear.Upgrade(preset.ClassId, piece, binding);
            _presets[profile] = list;
        }
        foreach (var (profile, id) in active ?? []) _activePresets[profile] = id;
    }
}
