using OpenCvSharp;

namespace Soulcrest.App.Capture;

/// <summary>One picture of the game together with everything known about it. Owns the image.</summary>
/// <param name="FrameAt">When the picture came from the screen (Stopwatch timestamp, WGC frame arrival or the GDI copy), to measure
/// how far an overlay trails behind the game. 0 when it is not known.</param>
/// <param name="GameWindowOnly">The actual source: the game window alone, which never contains Soulcrest's overlays. A window session
/// can still fall back to GDI.</param>
public sealed record CapturedPicture(Mat Image, long FrameAt, bool GameWindowOnly) : IDisposable
{
    /// <summary>Stages of this grab; default for a GDI picture.</summary>
    internal CaptureTiming Timing { get; init; }

    public void Dispose() => Image.Dispose();
}
