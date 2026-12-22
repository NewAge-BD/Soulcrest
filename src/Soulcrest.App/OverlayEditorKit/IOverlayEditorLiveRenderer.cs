using System.Drawing;

namespace Soulcrest.App.OverlayEditorKit;

public interface IOverlayEditorLiveRenderer
{
    IOverlayEditorLiveRenderSession CreateSession();
}

/// <summary>One stable, UI-thread-owned browser surface per visible editor window.</summary>
public interface IOverlayEditorLiveRenderSession : IDisposable
{
    Task<Bitmap> UpdateAndCaptureAsync(OverlayInstance window, OverlaySnapshot snapshot, CancellationToken cancellationToken = default);
    /// <summary>True while changed pixels arrive through <see cref="AnimationFrame"/> without polling.</summary>
    bool StreamsAnimations => false;
    /// <summary>Physical window size for <see cref="AnimationFrame"/>; regular updates keep the logical size.</summary>
    Size? AnimationSize { get => null; set { } }
    /// <summary>UI-thread callback for the last completed update. The image is valid during the callback only.</summary>
    event Action<Bitmap>? AnimationFrame { add { } remove { } }
}

public sealed class OverlayEditorLiveRenderer(IServiceProvider services) : IOverlayEditorLiveRenderer
{
    public IOverlayEditorLiveRenderSession CreateSession() => new Session(services);

    private sealed class Session(IServiceProvider services) : IOverlayEditorLiveRenderSession
    {
        private readonly OverlayEditorBitmapRenderer _renderer = new(services, pauseAnimations: false, drawLockWidget: false);
        public bool StreamsAnimations => _renderer.StreamsAnimations;
        public Size? AnimationSize { get => _renderer.AnimationSize; set => _renderer.AnimationSize = value; }
        public event Action<Bitmap>? AnimationFrame { add => _renderer.AnimationFrame += value; remove => _renderer.AnimationFrame -= value; }
        public Task<Bitmap> UpdateAndCaptureAsync(OverlayInstance window, OverlaySnapshot snapshot, CancellationToken cancellationToken = default) =>
            _renderer.RenderAsync(window, snapshot, cancellationToken);
        public void Dispose() => _renderer.Dispose();
    }
}
