using Soulcrest.App.Overlay;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>User decision 2027-01-01: the daily, limit and rank bars follow every tenth booking; a reached goal rests.</summary>
public sealed class OverlayProgressPaceTests
{
    private const string Profile = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", Other = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private DateTimeOffset _now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private UnifiedLootOverlayState _state = UnifiedLootOverlayState.Empty;
    private AbyssRankOverlaySnapshot _rank = AbyssRankOverlaySnapshot.Empty;

    [Fact]
    public void TheBarMovesWithEveryTenthBookingAndNeverBetween()
    {
        using var source = Source();
        Book(600_000, 1);
        var first = source.Capture(language: "en").DailyProgress;
        Assert.Equal("600,000 / 1,000,000", first.Value);
        for (var booking = 2; booking <= 10; booking++)
        {
            Book(600_000 + booking * 1_000, booking);
            Assert.Equal(first, source.Capture(language: "en").DailyProgress);
        }
        Book(611_000, 11);
        var second = source.Capture(language: "en").DailyProgress;
        Assert.Equal("611,000 / 1,000,000", second.Value);
        Assert.Equal(.611, second.Fraction!.Value, 9);
        // Blue and green part belong to the same step.
        Assert.Equal(second.Fraction.Value, second.SessionStartFraction!.Value + second.SessionFraction!.Value, 9);
        Book(612_000, 12);
        Assert.Equal(second, source.Capture(language: "en").DailyProgress);
    }

    [Fact]
    public void OnlyTheBarWaitsWhileTotalsStayExactInEveryLanguage()
    {
        using var source = Source();
        Book(600_000, 1); source.Capture();
        Book(605_000, 4);
        var english = source.Capture(language: "en"); var german = source.Capture(language: "de");
        Assert.Equal(605_000, english.DailyKina);
        Assert.Equal("205,000", english.Metrics["bound-kina"].Value);
        Assert.Equal("600,000 / 1,000,000", english.DailyProgress.Value);
        Assert.Equal("600.000 / 1.000.000", german.DailyProgress.Value);
    }

    [Fact]
    public void AQuietSpellShowsTheLastBookings()
    {
        using var source = Source();
        Book(600_000, 1); source.Capture();
        Book(603_000, 4);
        _now += OverlayProgressPaces.Settle - TimeSpan.FromSeconds(1);
        Assert.Equal(.6, source.Capture().DailyProgress.Fraction);
        _now += TimeSpan.FromSeconds(1);
        Assert.Equal(.603, source.Capture().DailyProgress.Fraction);
    }

    [Theory]
    [InlineData(1_000_000)]
    [InlineData(1_000_500)]
    public void TheReachedGoalIsShownAtOnceAndThenRests(long reached)
    {
        using var source = Source();
        Book(999_000, 1); source.Capture();
        Book(reached, 2);
        var done = source.Capture(language: "en").DailyProgress;
        Assert.Equal(("1,000,000 / 1,000,000", "Daily limit reached", 1d), (done.Value, done.Detail, done.Fraction));
        // No green part means no endless animation.
        Assert.Null(done.SessionFraction);
        for (var booking = 3; booking < 30; booking++)
        {
            Book(reached + booking * 1_000, booking); _now += TimeSpan.FromSeconds(booking);
            Assert.Equal(done, source.Capture(language: "en").DailyProgress);
        }
    }

    [Fact]
    public void ANewAuthorityNeverWaitsForTenBookings()
    {
        using var source = Source();
        Book(600_000, 5); source.Capture();
        Book(20_000, 6);
        Assert.Equal(.02, source.Capture().DailyProgress.Fraction);
        Book(25_000, 1);
        Assert.Equal(.025, source.Capture().DailyProgress.Fraction);
        Book(26_000, 2); _state = _state with { Session = _state.Session! with { Id = "next-session" } };
        Assert.Equal(.026, source.Capture().DailyProgress.Fraction);
        Book(27_000, 3); _state = _state with { DailyConfirmed = false };
        Assert.Equal((.027, "Saved daily total"), (source.Capture(language: "en").DailyProgress.Fraction!.Value, source.Capture(language: "en").DailyProgress.Detail));
        Book(28_000, 4, Other);
        Assert.Equal(.028, source.Capture().DailyProgress.Fraction);
        _now = new(2026, 11, 3, 7, 0, 0, TimeSpan.Zero);
        Assert.Null(source.Capture().DailyProgress.Fraction);
        Book(1_000, 5, Other);
        Assert.Equal(.001, source.Capture().DailyProgress.Fraction);
    }

    [Fact]
    public void AReachedGoalEndsWithTheFarmDay()
    {
        using var source = Source();
        Book(1_000_000, 1);
        Assert.Equal(1, source.Capture().DailyProgress.Fraction);
        _now = new(2026, 11, 3, 7, 0, 0, TimeSpan.Zero);
        Assert.Null(source.Capture().DailyProgress.Fraction);
        Book(2_000, 2);
        Assert.Equal(.002, source.Capture().DailyProgress.Fraction);
    }

    [Fact]
    public void AnUnmovedBarNeverWalksThroughTheSession()
    {
        var paces = new OverlayProgressPaces();
        var walks = 0;
        void Next(long total, long sequence)
        {
            Book(total, sequence);
            paces.Daily(_state, "session", true, _now, () => { walks++; return total >= 1_000_000 ? null : 500; }, contributes: true);
        }
        for (var booking = 1; booking <= 100; booking++)
            for (var refresh = 0; refresh < 5; refresh++) Next(600_000 + booking, booking);
        Assert.Equal(10, walks);
        for (var booking = 101; booking <= 200; booking++) Next(1_000_000, booking);
        Assert.Equal(11, walks);
    }

    /// <summary>These sessions never have a green part, so a missing one must not count as still to come.</summary>
    [Theory]
    [InlineData("abyss")]
    [InlineData("lifeskill")]
    [InlineData("none")]
    [InlineData("saved")]
    public void ABarWithoutAGreenPartKeepsTheSamePace(string kind)
    {
        using var source = Source();
        void Next(int booking)
        {
            Book(400_000 + booking * 1_000, booking);
            _state = kind switch
            {
                "abyss" => _state with { Session = _state.Session! with { Kind = LootTrackerSessionKind.Abyss } },
                "lifeskill" => _state with { Session = _state.Session! with { Kind = LootTrackerSessionKind.Lifeskill } },
                "none" => _state with { Session = null },
                _ => _state with { DailyConfirmed = false },
            };
        }
        var moves = new List<double?>();
        for (var booking = 1; booking <= 31; booking++)
        {
            Next(booking);
            var bar = source.Capture().DailyProgress;
            Assert.Null(bar.SessionFraction);
            if (moves.Count == 0 || moves[^1] != bar.Fraction) moves.Add(bar.Fraction);
        }
        Assert.Equal(new double?[] { .401, .411, .421, .431 }, moves);
    }

    [Fact]
    public void TheFirstGreenPartOfASessionIsShownAtOnce()
    {
        using var source = Source();
        Book(600_000, 1); _state = _state with { Session = _state.Session! with { TimelineEvents = [] } };
        Assert.Null(source.Capture().DailyProgress.SessionFraction);
        Book(601_000, 2);
        Assert.NotNull(source.Capture().DailyProgress.SessionFraction);
    }

    [Fact]
    public void TheRankBarMovesWithEveryTenthChangeOfTheTotal()
    {
        using var source = Source();
        Rank(500_000);
        Assert.Equal(500_000, source.Capture().Abyss.RankPoints);
        for (var change = 1; change <= 9; change++)
        {
            Rank(500_000 + change * 10);
            // Repeated publications and AP facts advance the shared sequence without a new total.
            for (var repeat = 0; repeat < 5; repeat++)
            {
                _rank = _rank with { RankObservationSequence = _rank.RankObservationSequence + 7, SessionNetRankPoints = change * 10 };
                var abyss = source.Capture().Abyss;
                Assert.Equal((500_000L, change * 10L), (abyss.RankPoints!.Value, abyss.SessionNetRankPoints!.Value));
            }
        }
        Rank(500_100);
        Assert.Equal(500_100, source.Capture().Abyss.RankPoints);
        Rank(500_110);
        Assert.Equal(500_100, source.Capture().Abyss.RankPoints);
        _now += OverlayProgressPaces.Settle;
        Assert.Equal(500_110, source.Capture().Abyss.RankPoints);
    }

    [Fact]
    public void LossesNewStagesAndNewBindingsReachTheRankBarAtOnce()
    {
        using var source = Source();
        void Shown(long points) => Assert.Equal(points, source.Capture().Abyss.RankPoints);
        var stage = AbyssRankCatalog.Default.Stages.Select(item => item.Threshold).Order().First(threshold => threshold > 1_000);
        Rank(stage - 50); Shown(stage - 50);
        Rank(stage - 90); Shown(stage - 90);
        Rank(stage - 80); Shown(stage - 90);
        Rank(stage); Shown(stage);
        Rank(stage + 1); Shown(stage);
        _rank = _rank with { Confirmed = false }; Shown(stage + 1);
        Rank(stage + 2, binding: 2); Shown(stage + 2);
        Rank(stage + 3, binding: 2); Shown(stage + 2);
        Rank(stage + 4, binding: 2, profile: Other); Shown(stage + 4);
        _rank = _rank with { WorldContextVisible = false };
        Assert.Same(AbyssRankOverlaySnapshot.Empty, source.Capture().Abyss);
    }

    [Fact]
    public void TheLimitBarMovesWithEveryTenthChangeAndKeepsBothPartsOfOneStep()
    {
        using var source = Source();
        Limit(5_000_000, share: 0);
        var first = Bar(source);
        Assert.Equal(("5,000,000 / 7,000,000", "Confirmed total"), (first.Value, first.Detail));
        Assert.Null(first.SessionFraction);
        for (var change = 1; change <= 9; change++)
        {
            Limit(5_000_000 + change * 1_000, share: change * 1_000);
            for (var repeat = 0; repeat < 5; repeat++) Assert.Equal(first, Bar(source));
        }
        Limit(5_010_000, share: 10_000);
        var second = Bar(source);
        Assert.Equal("5,010,000 / 7,000,000", second.Value);
        Assert.Equal(10_000 / 7_000_000d, second.SessionFraction!.Value, 12);
        Assert.Equal(second.Fraction!.Value, second.SessionStartFraction!.Value + second.SessionFraction.Value, 12);
        Limit(5_011_000, share: 11_000);
        Assert.Equal(second, Bar(source));
        _now += OverlayProgressPaces.Settle;
        Assert.Equal("5,011,000 / 7,000,000", Bar(source).Value);
    }

    [Fact]
    public void AReachedLimitRestsUntilTheGameRaisesIt()
    {
        using var source = Source();
        Limit(6_999_000, share: 500); Bar(source);
        Limit(7_000_000, share: 1_500);
        var done = Bar(source);
        Assert.Equal(("7,000,000 / 7,000,000", "Limit reached", 1d), (done.Value, done.Detail, done.Fraction));
        for (var change = 1; change < 30; change++)
        {
            Limit(7_000_000 + change, share: 1_500 + change); _now += TimeSpan.FromSeconds(change);
            Assert.Equal(done, Bar(source));
        }
        Limit(7_000_030, share: 1_530, limit: 7_500_000);
        Assert.Equal(("7,000,030 / 7,500,000", "Confirmed total"), (Bar(source).Value, Bar(source).Detail));
    }

    [Fact]
    public void TheLimitBarFollowsANewAuthorityAtOnceAndNeverShowsAForeignCharacter()
    {
        using var source = Source();
        Limit(5_000_000, share: 100); Bar(source);
        Limit(5_000_001, share: 101, confirmed: false);
        var saved = Bar(source);
        // A saved total may miss gains, so it has no session part.
        Assert.Equal(("5,000,001 / 7,000,000", "Saved total", null), (saved.Value, saved.Detail, saved.SessionFraction));
        Limit(1_000, share: 0); Assert.Equal("1,000 / 7,000,000", Bar(source).Value);
        Limit(null, share: null); Assert.Equal(("— / 7,000,000", "Total unknown", null), (Bar(source).Value, Bar(source).Detail, Bar(source).Fraction));
        Limit(2_000, share: 0, profile: Other); Assert.Equal("2,000 / 7,000,000", Bar(source).Value);
        // Hidden outside the Abyss, the rank takes no limit with it.
        Assert.Same(AbyssRankOverlaySnapshot.Empty, source.Capture().Abyss);
        Book(600_000, 1);
        Assert.Equal(("—", "Total unknown", null), (Bar(source).Value, Bar(source).Detail, Bar(source).Fraction));
        _rank = AbyssRankOverlaySnapshot.Empty; Assert.Equal("—", Bar(source).Value);
    }

    private static OverlayDailyLimitProgress Bar(OverlayEditorPresentationSource source) => source.Capture(language: "en").AbyssLimitProgress!;

    private void Limit(long? farmed, long? share, long limit = 7_000_000, bool confirmed = true, string profile = Profile)
    {
        if (_state.Session is null && share is not null && profile == Profile) Book(600_000, 1);
        else if (profile != Profile) _state = UnifiedLootOverlayState.Empty;
        _rank = AbyssRankOverlaySnapshot.Empty with { PointLimit = new(profile, farmed, confirmed, _now, limit, share) };
    }

    private OverlayEditorPresentationSource Source() => new(() => _state, () => null, (_, _) => new(), () => new Lease(), new Clock(this), abyss: () => _rank);

    private void Rank(long points, long binding = 1, string profile = Profile) => _rank = new(points, CharacterBound: true, Confirmed: true)
    {
        WorldContextVisible = true, ProfileId = profile, BindingGeneration = binding, RankTrackingActive = true,
        RankObservationSequence = _rank.RankObservationSequence + 1, RankPointsObservedAt = _now,
    };

    private void Book(long total, long sequence, string profile = Profile)
    {
        var income = Math.Max(1, total - 400_000);
        var session = new LootTrackerSession
        {
            Id = "session", Character = new(profile, "Example"), StartedAt = _now.AddMinutes(-5), Elapsed = TimeSpan.FromMinutes(5),
            Status = LootTrackerSessionStatus.Live, KinaBound = income, TimelineVersion = 1,
            TimelineEvents = [new("kina", LootTrackerTimelineEventKind.KinaBound, _now, TimeSpan.FromMinutes(5))
                { Origin = LootTrackerActivityOrigin.Pve, Amount = income }],
        };
        _state = new(session, true, new(null, total, _now, sequence), new(profile, total, _now), true, _now);
    }

    private sealed class Lease : IDisposable { public void Dispose() { } }
    private sealed class Clock(OverlayProgressPaceTests owner) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => owner._now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
