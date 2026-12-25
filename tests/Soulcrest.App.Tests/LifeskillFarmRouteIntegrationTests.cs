using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class LifeskillFarmRouteIntegrationTests
{
    [Fact]
    public void GrowingFarmRouteKeepsOrderedDistinctNodesIncludingFailures()
    {
        LootTrackerGatherVisit[] visits = [Visit("one", 1000), Visit("three", 1400),
            Visit("two", 1200, succeeded: false), Visit("three-again", 1400)];
        var session = FarmSession(visits) with
        {
            // A previously supplied travelled path must never take precedence over farm points.
            RouteSegments = [new("sample-map", "Sample map", [new(10, 10), new(20, 20)])],
        };
        Assert.Equal([1000d, 1200d, 1400d], session.FarmRoutePoints.Select(point => point.X));
        Assert.Equal([1, 1, 2], session.FarmRoutePoints.Select(point => point.VisitCount));
        Assert.Equal(1, session.FarmRoutePoints[1].FailureCount);
    }

    private static LootTrackerSession FarmSession(IEnumerable<LootTrackerGatherVisit> visits)
    {
        var captured = visits.ToArray();
        return new()
        {
            Kind = LootTrackerSessionKind.Lifeskill, Status = LootTrackerSessionStatus.Completed,
            FarmRouteVersion = 1, GatherVisits = [.. captured], FarmRoutePoints = LifeskillFarmRouteBuilder.Build(captured),
        };
    }

    private static LootTrackerGatherVisit Visit(string id, double x, bool succeeded = true) =>
        new(id, 0, "sample-map", "Sample map", x, 1000, x, 1000,
            DateTimeOffset.Parse("2026-10-25T12:00:00Z"), succeeded, "Sample resource");
}
