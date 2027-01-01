namespace Soulcrest.App.Services;

/// <summary>One qualified visual position and its local map/world authority revisions; no game run or entity identifiers.</summary>
public sealed record RecorderPositionSnapshot(PlayerPosition Position, long MapGeneration,
    long? WorldGeneration, long? BindingGeneration, DateTimeOffset DetectedAt, int Inliers, double? MatchError);

public sealed partial class MapTrackingService
{
    /// <summary>
    /// Copies fresh position, quality and revisions under the existing World -> map lock order. Recordings only
    /// read along: they never start or hold the tracking, and without it there is no position (user decision 2027-01-01).
    /// World-map browsing, old image holds, loads, gaps and unsupported contexts supply no position.
    /// </summary>
    public bool TryGetRecorderPositionSnapshot(out RecorderPositionSnapshot snapshot)
    {
        RecorderPositionSnapshot? result = null;
        var source = _worldContext?.Snapshot;
        bool Capture()
        {
            lock (_flowGate)
            {
                if (!CanUsePlayerPosition || Position is not { } position || DetectedMap is not { } detected
                    || !double.IsFinite(position.X) || !double.IsFinite(position.Y) || position.X < 0 || position.Y < 0)
                    return false;
                var placement = Placement is { WorldMap: false } current && current.MapId == position.MapId
                    && current.ContextGeneration == position.ContextGeneration ? current : null;
                // Own authority is independent of the optional map-definition catalogue. Public
                // builds still have a verified own generation while their map fix is visual.
                var ownAuthority = settings.Current.LootTrackingEnabled && source?.Status == WorldContextStatus.Confirmed;
                result = new(position, ContextGeneration, ownAuthority ? source?.Generation : null,
                    ownAuthority ? source?.BindingGeneration : null, detected.At, placement?.Fix.Inliers ?? 0,
                    placement?.Fix.Error is { } matchError && double.IsFinite(matchError) ? matchError : null);
                return true;
            }
        }
        var accepted = source is null ? Capture() : _worldContext!.TryApplyWhileCurrent(source, Capture);
        snapshot = result!;
        return accepted;
    }
}
