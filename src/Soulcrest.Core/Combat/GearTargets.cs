namespace Soulcrest.Core.Combat;

/// <summary>Edits of the target soulbinds of one piece.</summary>
public static class GearTargets
{
    /// <summary>A saved "-" is a switched-off slot; without a saved choice the worn item decides.</summary>
    public static bool PhilosopherActive(GearBinding binding, bool worn) => binding.Philosopher switch
    {
        null => worn,
        "-" => false,
        _ => true
    };

    /// <summary>Sets the Philosopher target. A normal slot holding it takes over the previous one, so nothing is planned twice.</summary>
    public static GearBinding SetPhilosopher(GearBinding binding, string target)
    {
        if (target is "" or "-") return binding with { Philosopher = target };
        var previous = binding.Philosopher ?? "-";
        return binding with { Lines = binding.Lines.Select(line => line == target ? previous : line).ToArray(), Philosopher = target };
    }

    /// <summary>Removes all targets. The worn item then decides again about the Philosopher slot, unless it was switched off.</summary>
    public static GearBinding Clear(GearBinding binding) => binding with
    {
        Lines = Enumerable.Repeat("-", binding.Lines.Length).ToArray(),
        Philosopher = binding.Philosopher == "-" ? "-" : null,
        Dropped = null
    };
}
