using Soulcrest.Core.Combat;

namespace Soulcrest.App.Services;

/// <summary>
/// User request 2027-01-01: the switch between Target and Live Gear shows the combat score of both. The target plan is always known; the plan
/// for Live Gear is calculated here while the target plan is shown, without maxima and only as long as a switch that needs it is open.
/// </summary>
public sealed partial class ArcanaDraft
{
    private int _comparisons;
    private LiveRequest? _compareRequest;
    private LiveSkillSolution? _compared;
    private CancellationTokenSource? _compareWork;

    /// <summary>A switch that compares both plans is open.</summary>
    public bool Comparing => _comparisons > 0;
    /// <summary>The finished plan for Live Gear in both modes; null while it is calculated or nothing is known.</summary>
    public LiveSkillSolution? LiveResult => !UseLiveGear ? _compared : LiveChecking ? null : LiveSolution;

    /// <summary>A worn card could not be read, so nobody knows what the own cards give.</summary>
    public bool HasUnreadCards => _liveOwned.Any(card => card.Unread);

    /// <summary>Keeps the other plan up to date until it is disposed.</summary>
    public IDisposable CompareGear()
    {
        _comparisons++;
        FollowLiveGear();
        return new Comparison(this);
    }

    private sealed class Comparison(ArcanaDraft draft) : IDisposable
    {
        private ArcanaDraft? _draft = draft;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _draft, null) is not { } owner || --owner._comparisons > 0) return;
            // An unfinished or failed calculation gets another try with the next visit, a finished one stays.
            if (owner._compared is null) owner.StopComparison();
        }
    }

    private void StopComparison()
    {
        _compareWork?.Cancel();
        _compareWork = null;
        _compareRequest = null;
        _compared = null;
    }

    private void Compare(LiveRequest request)
    {
        if (_compareRequest is { } last && last.Key == request.Key && last.Inputs.SequenceEqual(request.Inputs) &&
            LiveEquipment.Same(last.Equipment, request.Equipment) && last.Picks.SequenceEqual(request.Picks)) return;
        bool shown = _compared is not null;
        StopComparison();
        _compareRequest = request;
        if (request.Equipment is { } equipment) _ = Compare(request, equipment);
        if (shown) Changed?.Invoke();
    }

    private async Task Compare(LiveRequest request, LiveEquipment equipment)
    {
        using var source = new CancellationTokenSource();
        _compareWork = source;
        var token = source.Token;
        var job = ClassId;
        try
        {
            // Coalesce rapid +/- edits; the plan in view goes first.
            await Task.Delay(150, token);
            var solution = await Task.Run(() => WithPicks(job, request, equipment, LiveBest(job, request.Inputs, equipment, token), token), token);
            token.ThrowIfCancellationRequested();
            _compared = solution;
            Changed?.Invoke();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        // Without an answer the switch shows no number; the next visit tries again.
        catch (InvalidOperationException) { }
        finally
        {
            if (_compareWork == source) _compareWork = null;
        }
    }
}
