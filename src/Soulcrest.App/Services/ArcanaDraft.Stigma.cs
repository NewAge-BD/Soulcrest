using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

/// <summary>User request 2026-12-25: planned Stigma levels beside the skill plan. The solver never reads them.</summary>
public sealed partial class ArcanaDraft
{
    private readonly Dictionary<string, Dictionary<int, int>> _stigma = [];
    private readonly Dictionary<string, Dictionary<int, int>> _ownStigma = [];

    /// <summary>Levels the player entered; every other skill follows the own character.</summary>
    public IReadOnlyDictionary<int, int> StigmaTargets => UseLiveGear && _liveStigma.TryGetValue(_key, out var live) ? live : PlannedStigma;
    /// <summary>The levels of the target plan and its presets, also while Live Gear is shown.</summary>
    public IReadOnlyDictionary<int, int> PlannedStigma => Own(_stigma) ?? [];
    /// <summary>Last observed own levels of this character and class; null until a complete skill list was received.</summary>
    public IReadOnlyDictionary<int, int>? OwnStigma => _ownStigma.GetValueOrDefault(_key);
    public int StigmaLevel(int skill) => StigmaLevel(skill, UseLiveGear);
    /// <summary>The level in one of the two modes, whichever is shown.</summary>
    public int StigmaLevel(int skill, bool live) => (live && _liveStigma.TryGetValue(_key, out var own) ? own : PlannedStigma).TryGetValue(skill, out var level)
        ? level : OwnStigma?.GetValueOrDefault(skill) ?? 0;
    public int StigmaShards => StigmaCatalog.Default.ForClass(ClassId).Sum(skill => StigmaCatalog.Default.Shards(StigmaLevel(skill.Id)));
    public int? OwnStigmaShards => OwnStigma?.Values.Sum(StigmaCatalog.Default.Shards);
    /// <summary>The highest level while every other skill keeps its level.</summary>
    public int StigmaMaximum(int skill) => StigmaCatalog.Default.Affordable(
        StigmaCatalog.MaximumShards - StigmaShards + StigmaCatalog.Default.Shards(StigmaLevel(skill)));

    /// <summary>Saved like the cooldowns of the skills. Null follows the character again; false leaves everything unchanged.</summary>
    public bool SetStigma(int skill, int? level)
    {
        if (StigmaCatalog.Default.ForClass(ClassId).All(s => s.Id != skill) || level < 0 || level > StigmaCatalog.Default.MaximumLevel
            || level > StigmaLevel(skill) && level > StigmaMaximum(skill)) return false;
        return ChangeStigma(old =>
        {
            var next = new Dictionary<int, int>(old);
            if (level is { } value) next[skill] = value; else next.Remove(skill);
            return next;
        });
    }

    public bool ClearStigma() => ChangeStigma(_ => []);

    private bool ChangeStigma(Func<IReadOnlyDictionary<int, int>, Dictionary<int, int>> change)
    {
        if (UseLiveGear)
        {
            _liveStigma[_key] = change(StigmaTargets);
            return Commit();
        }
        _stigma[_key] = change(PlannedStigma);
        if (PresetProfile is { } profile && ActivePreset is { } active)
            Replace(profile, active with { Stigma = change(active.Stigma ?? []) });
        return Commit();
    }

    /// <summary>
    /// Keeps the levels of a complete own skill list for the time without a login. Temporary bonuses cost no shards,
    /// so only the original level counts. A skill missing from the list stays missing here.
    /// </summary>
    public void ObserveStigma(string? profile, string? job, IReadOnlyDictionary<int, OwnSkillLevel> skills)
    {
        if (string.IsNullOrEmpty(profile) || string.IsNullOrEmpty(job)) return;
        var levels = StigmaCatalog.Default.ForClass(job).Where(skill => skills.ContainsKey(skill.Id))
            .ToDictionary(skill => skill.Id, skill => Math.Min(skills[skill.Id].OriginalLevel, StigmaCatalog.Default.MaximumLevel));
        var key = profile + "/" + job;
        if (_ownStigma.TryGetValue(key, out var old) && old.Count == levels.Count && !levels.Except(old).Any()) return;
        _ownStigma[key] = levels;
        Save();
    }

    /// <summary>Drops entries of a saved file that this class or game version does not have.</summary>
    private static Dictionary<int, int> KnownStigma(string job, IReadOnlyDictionary<int, int>? levels) => StigmaCatalog.Default.ForClass(job)
        .Where(skill => levels?.GetValueOrDefault(skill.Id, -1) is >= 0 and var level && level <= StigmaCatalog.Default.MaximumLevel)
        .ToDictionary(skill => skill.Id, skill => levels![skill.Id]);
}
