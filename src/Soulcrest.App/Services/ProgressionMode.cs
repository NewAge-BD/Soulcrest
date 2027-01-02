using System.Globalization;

namespace Soulcrest.App.Services;

public enum ProgressionGroup { Target, Genus, Goal, Density }

/// <summary>One choice of the progression mode; <paramref name="Label"/> is the German UI text.</summary>
public sealed record ProgressionChoice(ProgressionGroup Group, string Id, string Label);

/// <summary>What is switched on right now, one bit per entry of <see cref="ProgressionMode.Choices"/>. Equal values need no new target and no new picture.</summary>
public readonly record struct ProgressionOptions(bool Enabled, int Chosen)
{
    public static ProgressionOptions Of(AppSettings settings)
    {
        var chosen = 0;
        for (var i = 0; i < ProgressionMode.Choices.Count; i++)
            if (ProgressionMode.IsChosen(settings, ProgressionMode.Choices[i])) chosen |= 1 << i;
        return new(settings.ProgressionEnabled, chosen);
    }

    public bool Has(int index) => (Chosen & 1 << index) != 0;

    public int Count(ProgressionGroup group)
    {
        var count = 0;
        for (var i = 0; i < ProgressionMode.Choices.Count; i++)
            if (ProgressionMode.Choices[i].Group == group && Has(i)) count++;
        return count;
    }

    /// <summary>Everything but the targets concerns pets and rests while pets are no target.</summary>
    public bool Available(int index) => ProgressionMode.Choices[index].Group == ProgressionGroup.Target
        || Has(ProgressionMode.IndexOf(ProgressionGroup.Target, "pets"));
}

/// <summary>
/// The choices of the progression mode and the only way to change them (user request 2027-01-01). The Map tab and the crest on
/// the minimap show and change the same values in <see cref="AppSettings"/>; the Map tab follows <see cref="SettingsService.Changed"/>.
/// </summary>
public static class ProgressionMode
{
    private const string Closest = "closest";

    /// <summary>In the order both places show them.</summary>
    public static IReadOnlyList<ProgressionChoice> Choices { get; } =
    [
        new(ProgressionGroup.Target, "pets", "Pets"),
        new(ProgressionGroup.Target, "dungeon", "Sealed Dungeons"),
        new(ProgressionGroup.Target, "stronghold", "Strongholds"),
        new(ProgressionGroup.Genus, "cogni", "Cogni"),
        new(ProgressionGroup.Genus, "natura", "Natura"),
        new(ProgressionGroup.Genus, "varian", "Varian"),
        new(ProgressionGroup.Genus, "fera", "Fera"),
        new(ProgressionGroup.Goal, "5", "5 Souls · freigeschaltet"),
        new(ProgressionGroup.Goal, "30", "30 Souls · Stufe 2"),
        new(ProgressionGroup.Goal, "105", "105 Souls · max"),
        new(ProgressionGroup.Goal, Closest, "Am nächsten an der vollen Stufe"),
        new(ProgressionGroup.Density, "density", "Höchste Mob-Dichte zuerst"),
    ];

    public static IReadOnlyList<ProgressionChoice> Targets { get; } = In(ProgressionGroup.Target);
    public static IReadOnlyList<ProgressionChoice> Genera { get; } = In(ProgressionGroup.Genus);
    public static IReadOnlyList<ProgressionChoice> Goals { get; } = In(ProgressionGroup.Goal);
    public static ProgressionChoice Density { get; } = In(ProgressionGroup.Density)[0];

    public static string GoalOf(AppSettings settings) => settings.ProgressionPetsClosest ? Closest
        : settings.ProgressionGoal.ToString(CultureInfo.InvariantCulture);

    public static bool IsChosen(AppSettings settings, ProgressionChoice choice) => choice.Group switch
    {
        ProgressionGroup.Target => settings.ProgressionIncludes(choice.Id),
        ProgressionGroup.Genus => settings.ProgressionIncludesGenus(choice.Id),
        ProgressionGroup.Goal => GoalOf(settings) == choice.Id,
        _ => settings.ProgressionPetsHighestDensity,
    };

    public static void Switch(SettingsService settings, bool enabled) => settings.Update(s => s.ProgressionEnabled = enabled);

    /// <summary>One goal replaces the other, so <paramref name="on"/> does not matter there.</summary>
    public static void Choose(SettingsService settings, ProgressionChoice choice, bool on = true) => settings.Update(s =>
    {
        switch (choice.Group)
        {
            case ProgressionGroup.Target: s.ProgressionKinds = With(s.ProgressionKinds, choice.Id, on); break;
            case ProgressionGroup.Genus: s.ProgressionPetGenera = With(s.ProgressionPetGenera, choice.Id, on); break;
            case ProgressionGroup.Density: s.ProgressionPetsHighestDensity = on; break;
            default:
                s.ProgressionPetsClosest = choice.Id == Closest;
                if (!s.ProgressionPetsClosest) s.ProgressionGoal = int.Parse(choice.Id, CultureInfo.InvariantCulture);
                break;
        }
    });

    internal static int IndexOf(ProgressionGroup group, string id)
    {
        for (var i = 0; i < Choices.Count; i++)
            if (Choices[i].Group == group && Choices[i].Id == id) return i;
        return -1;
    }

    private static ProgressionChoice[] In(ProgressionGroup group) => Choices.Where(choice => choice.Group == group).ToArray();
    private static string[] With(string[] values, string id, bool on) => on ? [.. values.Append(id).Distinct(StringComparer.Ordinal)] : [.. values.Where(value => value != id)];
}
