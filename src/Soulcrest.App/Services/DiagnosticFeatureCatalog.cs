namespace Soulcrest.App.Services;

/// <summary>User request 2026-11-09: every product feature has a selectable, passive diagnosis.</summary>
public static class DiagnosticFeatureCatalog
{
    /// <summary>Every area declares its features next to their diagnosis (DiagnosticContributors).</summary>
    public static IReadOnlyList<DiagnosticFeature> All { get; } = DiagnosticContributors.DeclaredFeatures;

    public static IReadOnlyList<DiagnosticFeature> Resolve(IEnumerable<string> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        var byId = All.ToDictionary(feature => feature.Id, StringComparer.Ordinal);
        var included = new HashSet<string>(StringComparer.Ordinal);
        void Include(string id)
        {
            if (!byId.TryGetValue(id, out var feature)) throw new ArgumentException("Unknown diagnostic feature.", nameof(selected));
            if (!included.Add(id)) return;
            foreach (var dependency in feature.Dependencies) Include(dependency);
        }
        foreach (var id in selected) Include(id);
        return All.Where(feature => included.Contains(feature.Id)).ToArray();
    }
}
