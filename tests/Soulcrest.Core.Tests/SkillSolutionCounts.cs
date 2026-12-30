using Soulcrest.Core.Combat;

namespace Soulcrest.Core.Tests;

internal static class SkillSolutionCounts
{
    /// <summary>Skill levels a plan takes from soulbinds, over all skills.</summary>
    internal static int Bindings(this SkillSolution solution) => solution.Levels.Values.Sum(level => level.Gear);
}
