using System.Diagnostics;
using Soulcrest.App.Capture;

namespace Soulcrest.App.Services;

public sealed partial class MapTrackingService
{
    /// <summary>Identity and original time of one captured frame, for the overlay context evidence.</summary>
    internal readonly record struct CaptureFrame(long CapturedAt, long FrameId, long CaptureSessionId, DateTimeOffset OriginalAt)
    {
        internal static CaptureFrame Current()
        {
            var stamp = GameCaptureService.GrabbedFrameAt; var now = Stopwatch.GetTimestamp();
            return new(stamp, GameCaptureService.GrabbedTiming.SourceFrameId, GameCaptureService.GrabbedTiming.CaptureSessionId,
                stamp > 0 && stamp <= now ? DateTimeOffset.UtcNow - Stopwatch.GetElapsedTime(stamp, now) : default);
        }
    }
}
