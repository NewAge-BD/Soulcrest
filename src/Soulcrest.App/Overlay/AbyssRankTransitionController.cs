using Soulcrest.App.Services;

namespace Soulcrest.App.Overlay;

/// <summary>
/// Qualified rank observation that may start, redirect or end the rank sound.
/// Sequence and observation time belong to the same transient own-character binding.
/// </summary>
public sealed record AbyssRankMotionInput(string? ProfileId, long? BindingGeneration,
    long RankObservationSequence, DateTimeOffset? ObservedAt, long? RankPoints,
    bool Confirmed = true, bool CharacterBound = true, bool TrackingActive = true, bool Visible = true,
    long ContinuityRevision = 0);

/// <summary>
/// Pure state machine of a rank change. New targets replace pending targets; a step in progress
/// reaches its neighbouring stage before changing direction. All times are monotonic milliseconds.
/// </summary>
public sealed class AbyssRankTransitionController(bool reducedMotion = false)
{
    private AbyssRankMotionInput? _baseline;
    private Transition? _transition;
    private MorphCommit? _lastMorphCommit;
    private double _lastTimeMs;

    public bool ReducedMotion { get; } = reducedMotion;
    public bool IsAnimating => _transition is not null;
    public long? LatestConfirmedPoints { get; private set; }
    public int? CurrentStageIndex { get; private set; }

    public void Observe(AbyssRankMotionInput input, double monotonicMs)
    {
        ArgumentNullException.ThrowIfNull(input);
        var now = ReadClock(monotonicMs);
        if (!Qualified(input))
        {
            Cancel();
            return;
        }

        if (_baseline is null || !SameContext(_baseline, input))
        {
            AdoptBaseline(input);
            return;
        }

        // Visibility changes never replay the hidden interval, even if the first visible
        // observation also contains a newer confirmed total.
        if (!input.Visible || !_baseline.Visible)
        {
            StopTransition();
            if ((input.RankObservationSequence > _baseline.RankObservationSequence
                    || input.RankObservationSequence == _baseline.RankObservationSequence && input.RankPoints == _baseline.RankPoints)
                && input.ObservedAt >= _baseline.ObservedAt)
                AdoptBaseline(input);
            else
            {
                _baseline = _baseline with { Visible = input.Visible };
                CurrentStageIndex = StageIndex(LatestConfirmedPoints!.Value);
            }
            return;
        }

        Advance(now);
        if (input.RankObservationSequence <= _baseline.RankObservationSequence) return;
        if (input.ObservedAt < _baseline.ObservedAt)
        {
            // A time regression revokes continuity. The next qualified observation is a baseline.
            Cancel();
            return;
        }

        var previousPoints = LatestConfirmedPoints!.Value;
        _baseline = input;
        LatestConfirmedPoints = input.RankPoints;
        if (_transition is null)
        {
            if (StageIndex(previousPoints) != StageIndex(input.RankPoints!.Value))
                Start(previousPoints, input.RankPoints.Value, now);
            else CurrentStageIndex = StageIndex(input.RankPoints.Value);
            return;
        }

        var elapsed = Math.Max(0, now - _transition.StartedAtMs);
        if (!ReducedMotion && !_transition.Centered && _transition.ReturnOnlyDurationMs is null
            && StageIndex(input.RankPoints!.Value) == StageIndex(_transition.FromPoints)
            && elapsed < AbyssRankMotionTimeline.GetMorphStartMs(_transition.FromPoints, _transition.ToPoints))
        {
            // The stage has not changed yet. Turn back instead of completing a now-obsolete
            // step and immediately undoing it.
            _transition = new(_transition.FromPoints, input.RankPoints.Value, now)
            { ReturnOnlyDurationMs = 120 + 120 * AbyssRankMotionTimeline.DepartureProgress(_transition.FromPoints, _transition.ToPoints, elapsed) };
            _lastMorphCommit = null;
        }
        else if (StageIndex(_transition.ToPoints) == StageIndex(input.RankPoints!.Value))
            _transition.ToPoints = input.RankPoints.Value;
        else if (_lastMorphCommit is { } commit && commit.AtMs == now)
            RedirectAtCommit(commit);
    }

    /// <summary>Null means no rank change is in progress.</summary>
    public AbyssRankMotionFrame? Sample(double monotonicMs)
    {
        var now = ReadClock(monotonicMs);
        Advance(now);
        if (_transition is not { } transition) return null;
        var (from, to) = transition.ReturnOnlyDurationMs is not null
            ? (StageIndex(transition.FromPoints), StageIndex(transition.FromPoints))
            : AbyssRankMotionTimeline.StagesAt(transition.FromPoints, transition.ToPoints,
                now - transition.StartedAtMs, ReducedMotion);
        return new(from, to, LatestConfirmedPoints!.Value);
    }

    /// <summary>Forget continuity as well as motion, so the next observation cannot replay an old change.</summary>
    public void Cancel()
    {
        StopTransition();
        _baseline = null;
        LatestConfirmedPoints = null;
        CurrentStageIndex = null;
    }

    private static bool Qualified(AbyssRankMotionInput input) => input.Confirmed && input.CharacterBound
        && input.TrackingActive && !string.IsNullOrWhiteSpace(input.ProfileId) && input.BindingGeneration is > 0
        && input.RankObservationSequence > 0 && input.ObservedAt is { } at && at != default && input.RankPoints is >= 0;

    private static bool SameContext(AbyssRankMotionInput left, AbyssRankMotionInput right) =>
        StringComparer.Ordinal.Equals(left.ProfileId, right.ProfileId) && left.BindingGeneration == right.BindingGeneration
        && left.ContinuityRevision == right.ContinuityRevision;

    private void AdoptBaseline(AbyssRankMotionInput input)
    {
        StopTransition();
        _baseline = input;
        LatestConfirmedPoints = input.RankPoints;
        CurrentStageIndex = StageIndex(input.RankPoints!.Value);
    }

    private void Start(long fromPoints, long toPoints, double atMs)
    {
        _lastMorphCommit = null;
        _transition = new(fromPoints, toPoints, atMs);
        CurrentStageIndex = StageIndex(fromPoints);
    }

    private void StopTransition()
    {
        _transition = null;
        _lastMorphCommit = null;
    }

    private void Advance(double now)
    {
        while (_transition is { } transition)
        {
            var elapsed = Math.Max(0, now - transition.StartedAtMs);
            if (transition.ReturnOnlyDurationMs is { } returnDuration)
            {
                if (elapsed < returnDuration) return;
                var returnedAt = transition.StartedAtMs + returnDuration;
                var returnedPoints = transition.ToPoints;
                CurrentStageIndex = StageIndex(returnedPoints);
                StopTransition();
                if (LatestConfirmedPoints is not { } next || StageIndex(next) == CurrentStageIndex) return;
                Start(returnedPoints, next, returnedAt);
                continue;
            }
            var from = StageIndex(transition.FromPoints);
            var to = StageIndex(transition.ToPoints);
            var steps = Math.Abs(to - from);
            var redirected = false;
            while (transition.NextMorphCommit <= steps)
            {
                var offset = AbyssRankMotionTimeline.GetMorphCommitMs(transition.FromPoints, transition.ToPoints,
                    transition.NextMorphCommit, ReducedMotion);
                if (elapsed < offset) break;
                var direction = Math.Sign(to - from);
                var stage = from + direction * transition.NextMorphCommit;
                var commit = new MorphCommit(transition.StartedAtMs + offset, stage - direction, stage);
                _lastMorphCommit = commit;
                CurrentStageIndex = stage;
                transition.NextMorphCommit++;
                if (LatestConfirmedPoints is { } latest && StageIndex(latest) != to)
                {
                    RedirectAtCommit(commit);
                    redirected = true;
                    break;
                }
            }
            if (redirected) continue;
            var duration = AbyssRankMotionTimeline.GetDurationMs(transition.FromPoints, transition.ToPoints, ReducedMotion);
            if (elapsed < duration) return;
            var completedAt = transition.StartedAtMs + duration;
            CurrentStageIndex = to;
            StopTransition();
            if (LatestConfirmedPoints is not { } target || StageIndex(target) == to) return;
            // A new target received during the return begins from the settled stage.
            Start(transition.ToPoints, target, completedAt);
        }
    }

    private void RedirectAtCommit(MorphCommit commit)
    {
        if (LatestConfirmedPoints is not { } target) return;
        var stages = AbyssRankCatalog.Default.Stages;
        if (StageIndex(target) == commit.StageIndex)
        {
            var previous = stages[commit.PreviousStageIndex].Threshold;
            var returnStart = AbyssRankMotionTimeline.GetReturnStartMs(previous, target, ReducedMotion);
            _transition = new(previous, target, commit.AtMs - returnStart)
            { NextMorphCommit = 2, Centered = true };
        }
        else
        {
            var from = stages[commit.StageIndex].Threshold;
            var morphStart = AbyssRankMotionTimeline.GetMorphStartMs(from, target, ReducedMotion);
            _transition = new(from, target, commit.AtMs - morphStart)
            { Centered = true };
        }
        CurrentStageIndex = commit.StageIndex;
    }

    private double ReadClock(double milliseconds)
    {
        if (!double.IsFinite(milliseconds) || milliseconds < 0) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        _lastTimeMs = Math.Max(_lastTimeMs, milliseconds);
        return _lastTimeMs;
    }

    private static int StageIndex(long points) => AbyssRankMotionTimeline.StageIndex(points);

    private sealed class Transition(long fromPoints, long toPoints, double startedAtMs)
    {
        internal long FromPoints { get; } = fromPoints;
        internal long ToPoints { get; set; } = toPoints;
        internal double StartedAtMs { get; } = startedAtMs;
        internal int NextMorphCommit { get; set; } = 1;
        internal bool Centered { get; init; }
        /// <summary>Set when the change was withdrawn before its first step and only runs out.</summary>
        internal double? ReturnOnlyDurationMs { get; init; }
    }

    private sealed record MorphCommit(double AtMs, int PreviousStageIndex, int StageIndex);
}
