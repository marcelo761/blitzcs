using Blitz3DCS.Runtime;
using Xunit;

namespace BlitzCS.CLI.Tests;

public sealed class LegacyTimersTests
{
    private const long TenMegahertz = 10_000_000L;
    private const long TicksPerMillisecond = TenMegahertz / 1_000L;

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-60)]
    [InlineData(int.MinValue)]
    public void CreateTimer_rejects_nonpositive_rates(int hertz)
    {
        var registry = new LegacyTimers.TimerRegistry(() => 0L, TenMegahertz, _ => { });
        Assert.Throws<ArgumentOutOfRangeException>(() => registry.CreateTimer(hertz));
        Assert.Equal(0, registry.LiveTimerCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyTimers.CreateTimer(hertz));
    }

    [Fact]
    public void WaitTimer_rejects_invalid_and_freed_handles_and_FreeTimer_is_idempotent()
    {
        Assert.Throws<ArgumentException>(() => LegacyTimers.WaitTimer(0));
        Assert.Throws<ArgumentException>(() => LegacyTimers.WaitTimer(-1));
        Assert.Throws<ArgumentException>(() => LegacyTimers.WaitTimer(999_999));

        LegacyTimers.FreeTimer(0);
        LegacyTimers.FreeTimer(999_999);

        var first = LegacyTimers.CreateTimer(60);
        var second = 0;
        try
        {
            Assert.True(first > 0);
            LegacyTimers.FreeTimer(first);
            LegacyTimers.FreeTimer(first);
            Assert.Throws<ArgumentException>(() => LegacyTimers.WaitTimer(first));

            second = LegacyTimers.CreateTimer(60);
            Assert.True(second > 0);
            Assert.NotEqual(first, second);
        }
        finally
        {
            if (second != 0) LegacyTimers.FreeTimer(second);
        }
    }

    [Fact]
    public void WaitTimer_tracks_monotonic_schedule_without_drift_or_spin()
    {
        var now = 1_000_000L;
        var sleeps = new List<int>();
        var registry = new LegacyTimers.TimerRegistry(
            () => now,
            TenMegahertz,
            waitMs =>
            {
                sleeps.Add(waitMs);
                now += waitMs * TicksPerMillisecond;
            });

        var timer = registry.CreateTimer(60);
        var start = now;
        for (var i = 0; i < 60; i++)
            Assert.Equal(1, registry.WaitTimer(timer));

        Assert.Equal(60, sleeps.Count);
        Assert.All(sleeps, waitMs => Assert.True(waitMs >= 1));
        Assert.Equal(new[] { 17, 17, 16, 17, 17, 16 }, sleeps.Take(6));
        Assert.Equal(TenMegahertz, now - start);

        registry.FreeTimer(timer);
        Assert.Equal(0, registry.LiveTimerCount);
    }

    [Fact]
    public void WaitTimer_accumulates_missed_ticks_and_preserves_subperiod_phase()
    {
        var now = 0L;
        var sleeps = new List<int>();
        var registry = new LegacyTimers.TimerRegistry(
            () => now,
            TenMegahertz,
            waitMs =>
            {
                sleeps.Add(waitMs);
                now += waitMs * TicksPerMillisecond;
            });

        var timer = registry.CreateTimer(60);

        // Advance 58.3333 ms (3.5 periods at 60 Hz): 3 ticks have elapsed.
        now = 583_333L;
        Assert.Equal(3, registry.WaitTimer(timer));
        Assert.Empty(sleeps);

        // Tick 4 is due at 66.6667 ms (8.3334 ms remaining -> ceiling 9 ms).
        Assert.Equal(1, registry.WaitTimer(timer));
        Assert.Equal(new[] { 9 }, sleeps);
        Assert.Equal(583_333L + 9 * TicksPerMillisecond, now);
    }

    [Fact]
    public void WaitTimer_rewaits_without_spin_on_early_wakeup_and_counts_oversleep_ticks()
    {
        var now = 0L;
        var requestedSleeps = new List<int>();
        var actualAdvanceMs = new Queue<int>([10, 6, 1, 55]);
        var registry = new LegacyTimers.TimerRegistry(
            () => now,
            TenMegahertz,
            waitMs =>
            {
                requestedSleeps.Add(waitMs);
                now += actualAdvanceMs.Dequeue() * TicksPerMillisecond;
            });

        var timer = registry.CreateTimer(60);

        // Early wakeups at 10 ms (6.6667 ms left -> 7 ms) and 16 ms (0.6667 ms left -> 1 ms).
        Assert.Equal(1, registry.WaitTimer(timer));
        Assert.Equal(new[] { 17, 7, 1 }, requestedSleeps);

        // Next sleep requests 17 ms (for tick 2 at 33.3334 ms), but oversleeps 55 ms to 72 ms (tick 4).
        Assert.Equal(3, registry.WaitTimer(timer));
        Assert.Equal(new[] { 17, 7, 1, 17 }, requestedSleeps);
    }

    [Fact]
    public void WaitTimer_handles_rates_above_clock_frequency_without_spin_or_division_by_zero()
    {
        var now = 0L;
        var sleeps = new List<int>();
        var registry = new LegacyTimers.TimerRegistry(
            () => now,
            frequency: 1_000L,
            waitMs =>
            {
                sleeps.Add(waitMs);
                now += waitMs;
            });

        var timer = registry.CreateTimer(5_000);
        Assert.Equal(5, registry.WaitTimer(timer));
        Assert.Equal(5, registry.WaitTimer(timer));
        Assert.Equal(new[] { 1, 1 }, sleeps);
    }

    [Fact]
    public void WaitTimer_clamps_backwards_clock_glitches_and_detects_concurrent_free()
    {
        var readings = new Queue<long>([100_000L, 150_000L, 120_000L, 270_000L]);
        var sleeps = new List<int>();
        var registry = new LegacyTimers.TimerRegistry(
            () => readings.Dequeue(),
            TenMegahertz,
            waitMs => sleeps.Add(waitMs));

        var timer = registry.CreateTimer(60);
        Assert.Equal(1, registry.WaitTimer(timer));
        Assert.Equal(new[] { 12, 12 }, sleeps);

        LegacyTimers.TimerRegistry? midWaitRegistry = null;
        var midWaitHandle = 0;
        midWaitRegistry = new LegacyTimers.TimerRegistry(
            () => 0L,
            TenMegahertz,
            _ => midWaitRegistry!.FreeTimer(midWaitHandle));
        midWaitHandle = midWaitRegistry.CreateTimer(60);
        Assert.Throws<ArgumentException>(() => midWaitRegistry.WaitTimer(midWaitHandle));
    }

    [Fact]
    public void Multiple_timers_track_independent_rates_and_lifetimes()
    {
        var now = 0L;
        var registry = new LegacyTimers.TimerRegistry(
            () => now,
            TenMegahertz,
            waitMs => now += waitMs * TicksPerMillisecond);

        var fast = registry.CreateTimer(100);
        var slow = registry.CreateTimer(20);
        Assert.Equal(2, registry.LiveTimerCount);

        now = 100 * TicksPerMillisecond;
        Assert.Equal(10, registry.WaitTimer(fast));
        Assert.Equal(2, registry.WaitTimer(slow));

        registry.FreeTimer(fast);
        Assert.Equal(1, registry.LiveTimerCount);
        Assert.Throws<ArgumentException>(() => registry.WaitTimer(fast));

        now += 50 * TicksPerMillisecond;
        Assert.Equal(1, registry.WaitTimer(slow));
        registry.FreeTimer(slow);
        Assert.Equal(0, registry.LiveTimerCount);
    }

    [Fact]
    public void EvaluateTick_validates_inputs_computes_exact_boundaries_and_saturates_overflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyTimers.EvaluateTick(0, 0, 60, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyTimers.EvaluateTick(0, TenMegahertz, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyTimers.EvaluateTick(0, TenMegahertz, 60, -1));

        // Negative elapsed clamps to 0 and computes full first period.
        var clamped = LegacyTimers.EvaluateTick(-500, TenMegahertz, 60, 0);
        Assert.Equal(0, clamped.ReadyTicks);
        Assert.Equal(0, clamped.NextDeliveredTicks);
        Assert.Equal(166_667, clamped.RemainingTimestampTicks);
        Assert.Equal(17, clamped.WaitMilliseconds);

        // One timestamp tick before due -> still waits 1 ms (never 0 ms).
        var justBefore = LegacyTimers.EvaluateTick(166_666, TenMegahertz, 60, 0);
        Assert.Equal(0, justBefore.ReadyTicks);
        Assert.Equal(1, justBefore.RemainingTimestampTicks);
        Assert.Equal(1, justBefore.WaitMilliseconds);

        // Exact due timestamp -> ready with 0 wait.
        var exactDue = LegacyTimers.EvaluateTick(166_667, TenMegahertz, 60, 0);
        Assert.Equal(1, exactDue.ReadyTicks);
        Assert.Equal(1, exactDue.NextDeliveredTicks);
        Assert.Equal(0, exactDue.RemainingTimestampTicks);
        Assert.Equal(0, exactDue.WaitMilliseconds);

        // Large elapsed time exceeding int.MaxValue ticks saturates return count without overflow.
        var hugeElapsed = 3_000_000_000L * TenMegahertz;
        var saturated = LegacyTimers.EvaluateTick(hugeElapsed, TenMegahertz, 1, 0);
        Assert.Equal(int.MaxValue, saturated.ReadyTicks);
        Assert.Equal(3_000_000_000L, saturated.NextDeliveredTicks);
        Assert.Equal(0, saturated.WaitMilliseconds);
    }

    [Fact]
    public void Public_WaitTimer_advances_on_host_monotonic_clock()
    {
        var timer = LegacyTimers.CreateTimer(1_000);
        try
        {
            var ticks = LegacyTimers.WaitTimer(timer);
            Assert.True(ticks >= 1);
        }
        finally
        {
            LegacyTimers.FreeTimer(timer);
        }
    }
}
