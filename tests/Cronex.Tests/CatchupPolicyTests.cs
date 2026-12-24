using Shouldly;
using Xunit;

namespace Cronex.Tests;

/// <summary>
/// Misfire/catchup policy tests.
/// A per-minute trigger left unticked for 5 minutes has 5 missed occurrences by the time the next
/// tick happens; these tests pin down what each `catchup` policy does with that backlog.
/// </summary>
public class CatchupPolicyTests
{
    [Fact]
    public async Task Default_NoCatchupOption_FiresEveryMissedOccurrence_OnePerTick()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var scheduler = new CronexScheduler(tp);

        var fireCount = 0;
        scheduler.Register("test", "* * * * *", (ctx, ct) =>
        {
            fireCount++;
            return Task.CompletedTask;
        });

        // Fall 5 occurrences behind, then tick 5 times without further advancing — matches the
        // pre-existing "all" behavior exactly (regression guard for the default).
        tp.Advance(TimeSpan.FromMinutes(5));
        for (var i = 0; i < 5; i++)
            await scheduler.TickAsync(TestContext.Current.CancellationToken);

        fireCount.ShouldBe(5);
    }

    [Fact]
    public async Task CatchupSkip_DiscardsBacklog_FiresNothingForMissedOccurrences()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var scheduler = new CronexScheduler(tp);

        var fireCount = 0;
        string? skipReason = null;
        scheduler.TriggerSkipped += (_, reason) => skipReason = reason;
        scheduler.Register("test", "* * * * * {catchup:skip}", (ctx, ct) =>
        {
            fireCount++;
            return Task.CompletedTask;
        });

        tp.Advance(TimeSpan.FromMinutes(5));
        for (var i = 0; i < 5; i++)
            await scheduler.TickAsync(TestContext.Current.CancellationToken);

        fireCount.ShouldBe(0);
        skipReason.ShouldBe("catchup skip");
    }

    [Fact]
    public async Task CatchupSkip_ResumesNormallyAtNextOccurrenceAfterBacklog()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var scheduler = new CronexScheduler(tp);

        var fireCount = 0;
        scheduler.Register("test", "* * * * * {catchup:skip}", (ctx, ct) =>
        {
            fireCount++;
            return Task.CompletedTask;
        });

        tp.Advance(TimeSpan.FromMinutes(5)); // backlog of 5
        await scheduler.TickAsync(TestContext.Current.CancellationToken); // discards the backlog, jumps NextFireTime to t+6m
        fireCount.ShouldBe(0);

        tp.Advance(TimeSpan.FromMinutes(1)); // now t+6m — the next real occurrence
        await scheduler.TickAsync(TestContext.Current.CancellationToken);
        fireCount.ShouldBe(1);
    }

    [Fact]
    public async Task CatchupOnce_FiresExactlyOnce_ForTheMostRecentMissedOccurrence()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var tp = new FakeTimeProvider(start);
        await using var scheduler = new CronexScheduler(tp);

        var fireCount = 0;
        DateTimeOffset? lastScheduledTime = null;
        scheduler.Register("test", "* * * * * {catchup:once}", (ctx, ct) =>
        {
            fireCount++;
            lastScheduledTime = ctx.ScheduledTime;
            return Task.CompletedTask;
        });

        tp.Advance(TimeSpan.FromMinutes(5)); // occurrences at +1m..+5m are all missed
        for (var i = 0; i < 5; i++)
            await scheduler.TickAsync(TestContext.Current.CancellationToken);

        fireCount.ShouldBe(1); // only the latest, not all 5
        lastScheduledTime.ShouldBe(start.AddMinutes(5));
    }

    [Fact]
    public async Task InvalidCatchupOption_ErrorE016()
    {
        var result = ExpressionValidator.Validate("* * * * * {catchup:bogus}");
        result.Errors.ShouldContain(e => e.Code == "E016");
    }

    [Fact]
    public void ScheduleOptions_CatchupRoundTrips()
    {
        var options = ScheduleOptions.Parse("catchup:skip");
        options.Catchup.ShouldBe(CatchupPolicy.Skip);
        options.ToString().ShouldBe("catchup:skip");
    }

    [Fact]
    public async Task WhenNotBehind_CatchupPolicyHasNoEffect()
    {
        // Only one occurrence due at a time — "all" vs. "skip" vs. "once" should be indistinguishable.
        var tp = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var scheduler = new CronexScheduler(tp);

        var fired = false;
        scheduler.Register("test", "* * * * * {catchup:skip}", (ctx, ct) =>
        {
            fired = true;
            return Task.CompletedTask;
        });

        tp.Advance(TimeSpan.FromMinutes(1)); // exactly one occurrence due, no backlog
        await scheduler.TickAsync(TestContext.Current.CancellationToken);

        fired.ShouldBeTrue();
    }

    // A backlog that spans a clock change (02:00 -> 03:00 in New York): the walk to the present has to
    // come out on the other side of it.
    [Theory]
    [InlineData("0 * * * * {catchup:skip}", true, 0)]
    [InlineData("0 * * * * {catchup:once}", true, 1)]
    [InlineData("0 * * * *", false, 0)]
    public async Task Backlog_AcrossSpringForward_IsWalkedToThePresent(string body, bool enabled, int expectedFires)
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2027, 3, 14, 4, 30, 0, TimeSpan.Zero));
        await using var scheduler = new CronexScheduler(tp);
        var fireCount = 0;
        scheduler.Register("test", $"TZ=America/New_York {body}", (ctx, ct) =>
        {
            Interlocked.Increment(ref fireCount);
            return Task.CompletedTask;
        });
        scheduler.SetEnabled("test", enabled);

        tp.Advance(TimeSpan.FromHours(6)); // 06:30 on the new clock
        var tick = Task.Run(() => scheduler.TickAsync(TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        await tick.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await scheduler.WaitForIdleAsync(TestContext.Current.CancellationToken);

        fireCount.ShouldBe(expectedFires);
        scheduler.GetTrigger("test")!.NextFireTime.ShouldBe(new DateTimeOffset(2027, 3, 14, 11, 0, 0, TimeSpan.Zero));
    }
}
