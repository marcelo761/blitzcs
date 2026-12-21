using System.Diagnostics;

namespace Blitz3DCS.Runtime;

/// <summary>Managed periodic timers implementing the Blitz3D CreateTimer, WaitTimer, and FreeTimer contract.</summary>
public static class LegacyTimers
{
    private static readonly TimerRegistry DefaultTimers = new(Stopwatch.GetTimestamp, Stopwatch.Frequency);

    /// <summary>Creates a periodic timer running at <paramref name="hertz"/> ticks per second and returns its positive handle.</summary>
    public static int CreateTimer(int hertz) => DefaultTimers.CreateTimer(hertz);

    /// <summary>Waits until at least one timer tick has elapsed since creation or the previous wait, returning all elapsed ticks.</summary>
    public static int WaitTimer(int timer) => DefaultTimers.WaitTimer(timer);

    /// <summary>Releases a timer handle. Zero, unknown, and already-freed handles are ignored.</summary>
    public static void FreeTimer(int timer) => DefaultTimers.FreeTimer(timer);

    internal static int LiveTimerCountForTesting => DefaultTimers.LiveTimerCount;

    internal readonly record struct TickEvaluation(
        int ReadyTicks,
        long NextDeliveredTicks,
        long RemainingTimestampTicks,
        int WaitMilliseconds);

    private readonly record struct CoreEvaluation(
        int ReadyTicks,
        UInt128 NextDeliveredTicks,
        UInt128 RemainingTimestampTicks,
        int WaitMilliseconds);

    internal static TickEvaluation EvaluateTick(long elapsedTimestampTicks, long frequency, int hertz, long deliveredTicks)
    {
        if (frequency <= 0)
            throw new ArgumentOutOfRangeException(nameof(frequency), "Clock frequency must be greater than 0.");
        if (hertz <= 0)
            throw new ArgumentOutOfRangeException(nameof(hertz), "Timer rate must be greater than 0.");
        if (deliveredTicks < 0)
            throw new ArgumentOutOfRangeException(nameof(deliveredTicks), "Delivered ticks cannot be negative.");

        UInt128 elapsed = elapsedTimestampTicks > 0 ? (ulong)elapsedTimestampTicks : UInt128.Zero;
        var core = EvaluateTickCore(elapsed, (ulong)frequency, hertz, (ulong)deliveredTicks);
        var nextDelivered = core.NextDeliveredTicks > (ulong)long.MaxValue ? long.MaxValue : (long)core.NextDeliveredTicks;
        var remaining = core.RemainingTimestampTicks > (ulong)long.MaxValue ? long.MaxValue : (long)core.RemainingTimestampTicks;
        return new TickEvaluation(core.ReadyTicks, nextDelivered, remaining, core.WaitMilliseconds);
    }

    private static CoreEvaluation EvaluateTickCore(UInt128 elapsed, UInt128 frequency, int hertz, UInt128 delivered)
    {
        UInt128 rate = (uint)hertz;
        var totalTicks = (elapsed * rate) / frequency;
        if (totalTicks > delivered)
        {
            var pending = totalTicks - delivered;
            var ready = pending > (uint)int.MaxValue ? int.MaxValue : (int)pending;
            return new CoreEvaluation(ready, totalTicks, UInt128.Zero, 0);
        }

        var nextTick = delivered + UInt128.One;
        var dueElapsed = (nextTick * frequency + (rate - UInt128.One)) / rate;
        var remaining = dueElapsed > elapsed ? dueElapsed - elapsed : UInt128.One;
        var waitMilliseconds = CeilingMilliseconds(remaining, frequency);
        return new CoreEvaluation(0, delivered, remaining, waitMilliseconds);
    }

    private static int CeilingMilliseconds(UInt128 remainingTimestampTicks, UInt128 frequency)
    {
        var wholeSeconds = remainingTimestampTicks / frequency;
        if (wholeSeconds > (uint)(int.MaxValue / 1000))
            return int.MaxValue;

        var remainderTicks = remainingTimestampTicks % frequency;
        var subSecondMilliseconds = (remainderTicks * 1000u + (frequency - UInt128.One)) / frequency;
        var totalMilliseconds = wholeSeconds * 1000u + subSecondMilliseconds;
        if (totalMilliseconds <= UInt128.One)
            return 1;
        return totalMilliseconds >= (uint)int.MaxValue ? int.MaxValue : (int)totalMilliseconds;
    }

    internal sealed class TimerRegistry
    {
        private readonly object _gate = new();
        private readonly Dictionary<int, TimerState> _timers = [];
        private readonly Func<long> _getTimestamp;
        private readonly long _frequency;
        private readonly Action<int>? _sleep;
        private int _nextHandle = 0x20000;

        public TimerRegistry(Func<long> getTimestamp, long frequency, Action<int>? sleep = null)
        {
            ArgumentNullException.ThrowIfNull(getTimestamp);
            if (frequency <= 0)
                throw new ArgumentOutOfRangeException(nameof(frequency), "Clock frequency must be greater than 0.");

            _getTimestamp = getTimestamp;
            _frequency = frequency;
            _sleep = sleep;
        }

        public int LiveTimerCount
        {
            get
            {
                lock (_gate) return _timers.Count;
            }
        }

        public int CreateTimer(int hertz)
        {
            if (hertz <= 0)
                throw new ArgumentOutOfRangeException(nameof(hertz), "Timer rate must be greater than 0.");

            var startTimestamp = _getTimestamp();
            lock (_gate)
            {
                var handle = NextHandle();
                _timers.Add(handle, new TimerState(hertz, startTimestamp));
                return handle;
            }
        }

        public int WaitTimer(int timer)
        {
            TimerState? state;
            lock (_gate)
            {
                if (!_timers.TryGetValue(timer, out state))
                    throw new ArgumentException("Timer does not exist.", nameof(timer));
            }

            var sleep = _sleep;
            while (true)
            {
                int waitMilliseconds;
                lock (state.Gate)
                {
                    if (state.Freed)
                        throw new ArgumentException("Timer does not exist.", nameof(timer));

                    var now = _getTimestamp();
                    if (now < state.LastTimestamp)
                        now = state.LastTimestamp;
                    else
                        state.LastTimestamp = now;

                    UInt128 elapsed = unchecked((ulong)now - (ulong)state.StartTimestamp);
                    var evaluation = EvaluateTickCore(elapsed, (ulong)_frequency, state.Hertz, state.DeliveredTicks);
                    if (evaluation.ReadyTicks > 0)
                    {
                        state.DeliveredTicks = evaluation.NextDeliveredTicks;
                        return evaluation.ReadyTicks;
                    }

                    if (sleep is null)
                    {
                        Monitor.Wait(state.Gate, evaluation.WaitMilliseconds);
                        continue;
                    }

                    waitMilliseconds = evaluation.WaitMilliseconds;
                }

                sleep(waitMilliseconds);
            }
        }

        public void FreeTimer(int timer)
        {
            if (timer == 0) return;

            TimerState? state;
            lock (_gate)
            {
                if (!_timers.Remove(timer, out state)) return;
            }

            lock (state.Gate)
            {
                state.Freed = true;
                Monitor.PulseAll(state.Gate);
            }
        }

        private int NextHandle() => _nextHandle == int.MaxValue
            ? throw new InvalidOperationException("Timer handle space is exhausted.")
            : _nextHandle++;
    }

    private sealed class TimerState(int hertz, long startTimestamp)
    {
        public object Gate { get; } = new();
        public int Hertz { get; } = hertz;
        public long StartTimestamp { get; } = startTimestamp;
        public long LastTimestamp { get; set; } = startTimestamp;
        public UInt128 DeliveredTicks { get; set; }
        public bool Freed { get; set; }
    }
}
