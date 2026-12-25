namespace Soulcrest.App.Services;

/// <summary>Keeps the own Stigma levels of every complete skill list, also while the planner page is closed.</summary>
internal sealed class StigmaLevelRecorder : IDisposable
{
    private readonly OwnSkillStateService _skills;
    private readonly ArcanaDraft _draft;
    private readonly Action<Action> _onUiThread;
    private int _pending;
    private volatile bool _disposed;

    /// <param name="onUiThread">The draft belongs to the UI thread; network events arrive on others.</param>
    internal StigmaLevelRecorder(OwnSkillStateService skills, ArcanaDraft draft, Action<Action> onUiThread)
    {
        (_skills, _draft, _onUiThread) = (skills, draft, onUiThread);
        skills.Changed += Schedule;
        Schedule();
    }

    private void Schedule()
    {
        if (_disposed || Interlocked.Exchange(ref _pending, 1) != 0) return;
        try { _onUiThread(Record); }
        catch
        {
            // The next event must try again.
            Interlocked.Exchange(ref _pending, 0);
            throw;
        }
    }

    private void Record()
    {
        Interlocked.Exchange(ref _pending, 0);
        if (_disposed) return;
        // A partial, old or rejected list never replaces the saved levels.
        if (_skills.Snapshot is { IsKnown: true, IsFresh: true } own)
            _draft.ObserveStigma(own.ProfileId, own.ClassId, own.Skills);
    }

    public void Dispose()
    {
        _disposed = true;
        _skills.Changed -= Schedule;
    }
}
