using System.Collections.ObjectModel;
using Soulcrest.App.Network;

namespace Soulcrest.App.Services;

/// <summary>
/// Anonymous projections of existing host state. The supplied provider must only return already
/// constructed instances (DiagnosticServiceRegistry); diagnosis must never resolve the live DI container.
/// No contributor starts a source, refreshes a store or serializes a production snapshot.
/// </summary>
public static partial class DiagnosticContributors
{
    /// <summary>In the order in which the diagnosis lists them.</summary>
    private static readonly Area[] Areas =
    [
        SystemReader.Features, MapReader.Features, ProgressReader.Features, LootReader.Features, CombatReader.Features,
        CraftingReader.Features, OverlayReader.Features
    ];

    internal static IReadOnlyList<DiagnosticFeature> DeclaredFeatures { get; } = Array.AsReadOnly(Areas.SelectMany(area => area.Declared).ToArray());

    public static IReadOnlyList<IDiagnosticContributor> Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return Areas.Select(area => (IDiagnosticContributor)new AreaContributor(services, area)).ToArray();
    }

    private sealed class AreaContributor(IServiceProvider services, Area area) : IDiagnosticContributor
    {
        public IReadOnlySet<string> FeatureIds { get; } = area.Declared.Select(feature => feature.Id).ToHashSet(StringComparer.Ordinal);

        public DiagnosticResult Collect(string featureId) => FeatureIds.Contains(featureId) ? area.Collect(services, featureId)
            : throw new ArgumentException("Unknown diagnostic feature.", nameof(featureId));
    }

    private abstract class Area
    {
        public List<DiagnosticFeature> Declared { get; } = [];
        public abstract DiagnosticResult Collect(IServiceProvider services, string featureId);
    }

    /// <summary>One line per feature: id, group, label, diagnosis, required features.</summary>
    private sealed class Area<TReader>(Func<IServiceProvider, string, TReader> open) : Area, IEnumerable<DiagnosticFeature> where TReader : Reader
    {
        private readonly Dictionary<string, Func<TReader, DiagnosticResult>> _collect = new(StringComparer.Ordinal);

        public void Add(string id, string group, string label, Func<TReader, DiagnosticResult> collect, params string[] dependencies)
        {
            _collect.Add(id, collect);
            Declared.Add(new(id, group, label, Array.AsReadOnly(dependencies)));
        }

        public override DiagnosticResult Collect(IServiceProvider services, string featureId) => _collect[featureId](open(services, featureId));

        public IEnumerator<DiagnosticFeature> GetEnumerator() => Declared.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static string Summary(DiagnosticStatus status) => status switch
    {
        DiagnosticStatus.Healthy => "Zustand verfügbar, keine Auffälligkeit erkannt.",
        DiagnosticStatus.Warning => "Unvollständige oder veraltete Daten; Details prüfen.",
        DiagnosticStatus.Error => "Ein Fehler wurde erkannt; Details prüfen.",
        DiagnosticStatus.Disabled => "Diese Funktion ist ausgeschaltet.",
        DiagnosticStatus.Waiting => "Die Funktion wartet auf passende Daten.",
        _ => "Für diese Funktion ist noch kein laufender Dienst verfügbar."
    };

    private static DiagnosticResult AnonymousState(string id, DiagnosticStatus status, DateTimeOffset now,
        params (string Key, object? Value)[] facts) => new(id, status, now.ToUniversalTime(), Summary(status),
            new ReadOnlyDictionary<string, object?>(facts.ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal)));

    private abstract class Reader(IServiceProvider services, string featureId)
    {
        protected string FeatureId => featureId;
        protected T? Existing<T>() where T : class => services.GetService(typeof(T)) as T;
        protected AppSettings? Settings => Existing<SettingsService>()?.Current;

        protected DiagnosticResult Result(DiagnosticStatus status, params (string Key, object? Value)[] facts) =>
            new(FeatureId, status, DateTimeOffset.UtcNow, Summary(status), new ReadOnlyDictionary<string, object?>(facts.ToDictionary(fact => fact.Key,
                fact => fact.Value is double number && !double.IsFinite(number) ? null : fact.Value, StringComparer.Ordinal)));

        protected DiagnosticResult Missing() => Result(DiagnosticStatus.Unavailable, ("serviceAvailable", false));
        protected static string EnumValue<T>(T value) where T : struct, Enum => Enum.IsDefined(value) ? value.ToString() : "Unknown";
        protected static string Language(string? value) => value is "en" or "de" or "auto" or "" ? value : "other";
        protected static DiagnosticStatus DomainStatus<T>(NetworkCombatDomain<T> domain) where T : class => domain.Status switch
        {
            NetworkCombatSourceStatus.Conflict => DiagnosticStatus.Error,
            NetworkCombatSourceStatus.Stale or NetworkCombatSourceStatus.Partial => DiagnosticStatus.Warning,
            NetworkCombatSourceStatus.Complete when domain.IsFresh && domain.Value is not null => DiagnosticStatus.Healthy,
            _ => DiagnosticStatus.Waiting
        };
        protected DiagnosticResult Domain<T>(NetworkCombatDomain<T> domain, params (string, object?)[] facts) where T : class =>
            Result(DomainStatus(domain), [("sourceStatus", EnumValue(domain.Status)), ("fresh", domain.IsFresh),
                ("hasValue", domain.Value is not null), ("observedAtUtc", domain.ObservedAt?.ToUniversalTime()), .. facts]);
    }
}
