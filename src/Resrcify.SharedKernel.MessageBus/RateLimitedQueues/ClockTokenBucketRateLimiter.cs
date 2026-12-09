using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;

namespace Resrcify.SharedKernel.MessageBus.RateLimitedQueues;

/// <summary>
/// A token bucket refilled on a <see cref="TimeProvider"/>, so it can be tested on a controlled clock
/// (<c>FakeTimeProvider</c>) and follows the app's clock: the rate and burst of
/// <see cref="TokenBucketRateLimiterStrategy"/>'s bucket, refilled a step of at least
/// <see cref="TokenBucketRateLimiterStrategy.MinimumRefillStep"/> at a time (one token a step when that is already
/// slower), averaging the rate per second, holding up to the larger of the burst and one step's tokens. A caller that
/// finds it empty waits in line, oldest first.
/// </summary>
/// <remarks>
/// <para>
/// .NET's <see cref="TokenBucketRateLimiter"/> refills itself on a timer of real time, whatever clock the app runs on,
/// and can't be driven by another clock: refilled by hand (<see cref="TokenBucketRateLimiter.TryReplenish"/>) it
/// credits the <see cref="System.Diagnostics.Stopwatch"/> time since its last refill. This bucket counts the steps the
/// clock has passed whenever a token is asked for, and while a caller waits, a wait on the clock
/// (<see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/>) runs to each next step, rounded up to the
/// clock's next whole millisecond (that wait counts whole milliseconds). Nothing runs while no one waits.
/// </para>
/// <para>
/// As the timer does, a refill after a long pause adds a full bucket at most: the steps the bucket could not hold are
/// lost, never saved up into a burst larger than the bucket's. Disposing it refuses every caller still waiting.
/// </para>
/// </remarks>
public sealed class ClockTokenBucketRateLimiter
    : RateLimiter
{
    /// <summary>The most tokens that may wait in line (the strategy's queue limit); a caller past it is refused.</summary>
    private const int QueueLimit = 100_000;

    private static readonly RateLimitLease Acquired = new Lease(acquired: true);

    private static readonly RateLimitLease Refused = new Lease(acquired: false);

    private readonly TimeProvider _time;

    private readonly long _origin;

    /// <summary>The most steps one refill adds: a full bucket.</summary>
    private readonly long _stepsToFill;

    private readonly CancellationTokenSource _stopped = new();

    private readonly Lock _lock = new();

    private readonly LinkedList<Waiter> _waiting = new();

    private int _tokens;

    private int _waitingTokens;

    /// <summary>The steps since <see cref="_origin"/> already added to the bucket (or lost to a full one).</summary>
    private long _stepsCounted;

    /// <summary>When the bucket was last full with no one waiting (a timestamp of the clock); null while it is not.</summary>
    private long? _idleSince;

    private long _successfulLeases;

    private long _failedLeases;

    private bool _refilling;

    private bool _disposed;

    /// <param name="perSecond">The tokens added a second, at least one.</param>
    /// <param name="burst">The tokens it holds when full (one step's tokens if more); zero or more.</param>
    /// <param name="time">The clock it refills on: the container's <see cref="TimeProvider"/>.</param>
    public ClockTokenBucketRateLimiter(
        int perSecond,
        int burst,
        TimeProvider time)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(perSecond, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(burst);
        ArgumentNullException.ThrowIfNull(time);

        TokensPerStep = Math.Max(1, (int)Math.Ceiling(perSecond * TokenBucketRateLimiterStrategy.MinimumRefillStep.TotalSeconds));
        TokenLimit = Math.Max(burst, TokensPerStep);
        Step = TimeSpan.FromSeconds((double)TokensPerStep / perSecond);
        _time = time;
        _origin = time.GetTimestamp();
        _idleSince = _origin;
        _stepsToFill = (TokenLimit + TokensPerStep - 1) / TokensPerStep;
        _tokens = TokenLimit;
    }

    /// <summary>The tokens a step adds.</summary>
    public int TokensPerStep { get; }

    /// <summary>The tokens the bucket holds when full: the burst, or one step's tokens if more.</summary>
    public int TokenLimit { get; }

    /// <summary>How often (on the clock) a step's tokens are added.</summary>
    public TimeSpan Step { get; }

    public override TimeSpan? IdleDuration
    {
        get
        {
            lock (_lock)
                return _idleSince is { } since ? _time.GetElapsedTime(since) : null;
        }
    }

    public override RateLimiterStatistics? GetStatistics()
    {
        lock (_lock)
        {
            return new RateLimiterStatistics
            {
                CurrentAvailablePermits = _tokens,
                CurrentQueuedCount = _waitingTokens,
                TotalSuccessfulLeases = _successfulLeases,
                TotalFailedLeases = _failedLeases,
            };
        }
    }

    protected override RateLimitLease AttemptAcquireCore(int permitCount)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(permitCount, TokenLimit);

        List<Waiter>? served;
        RateLimitLease lease;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            served = RefillLocked();
            lease = _waiting.Count == 0 && TryTakeLocked(permitCount)
                ? Acquired
                : RefuseLocked();
        }

        Serve(served);
        return lease;
    }

    protected override ValueTask<RateLimitLease> AcquireAsyncCore(
        int permitCount,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(permitCount, TokenLimit);

        List<Waiter>? served;
        Waiter waiter;
        bool startRefilling;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            served = RefillLocked();
            if (_waiting.Count == 0 && TryTakeLocked(permitCount))
            {
                Serve(served);
                return new ValueTask<RateLimitLease>(Acquired);
            }

            if (_waitingTokens + permitCount > QueueLimit)
            {
                var refused = RefuseLocked();
                Serve(served);
                return new ValueTask<RateLimitLease>(refused);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                Serve(served);
                return ValueTask.FromCanceled<RateLimitLease>(cancellationToken);
            }

            waiter = new Waiter(permitCount);
            waiter.Node = _waiting.AddLast(waiter);
            _waitingTokens += permitCount;
            startRefilling = !_refilling;
            _refilling = true;
        }

        Serve(served);
        if (startRefilling)
            _ = RefillWhileWaitedForAsync();

        if (cancellationToken.CanBeCanceled)
        {
            waiter.Registration = cancellationToken.Register(
                () => GiveUp(waiter, cancellationToken));
            if (waiter.Task.IsCompleted)
                waiter.Registration.Unregister();
        }

        return new ValueTask<RateLimitLease>(waiter.Task);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Stop();

        base.Dispose(disposing);
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        Stop();
        await base.DisposeAsyncCore();
    }

    /// <summary>Ends the refills and refuses every caller still waiting, as .NET's token bucket does when disposed.</summary>
    private void Stop()
    {
        List<Waiter> refused;
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;
            refused = [.. _waiting];
            _waiting.Clear();
            _waitingTokens = 0;
            _failedLeases += refused.Count;
        }

        _stopped.Cancel();
        _stopped.Dispose();
        foreach (var waiter in refused)
        {
            waiter.Registration.Unregister();
            waiter.TrySetResult(Refused);
        }
    }

    /// <summary>
    /// Adds the tokens of the steps the clock has passed since the last refill (a full bucket at most) and serves the
    /// callers in line, oldest first, while the tokens last: those served, to be answered outside the lock.
    /// </summary>
    private List<Waiter>? RefillLocked()
    {
        var stepsPassed = _time.GetElapsedTime(_origin).Ticks / Step.Ticks;
        var steps = Math.Min(stepsPassed - _stepsCounted, _stepsToFill);
        _stepsCounted = stepsPassed;
        if (steps > 0)
            _tokens = (int)Math.Min(TokenLimit, _tokens + steps * TokensPerStep);

        List<Waiter>? served = null;
        while (_waiting.First is { } first && _tokens >= first.Value.Permits)
        {
            _waiting.RemoveFirst();
            _waitingTokens -= first.Value.Permits;
            _tokens -= first.Value.Permits;
            _successfulLeases++;
            (served ??= []).Add(first.Value);
        }

        MarkIdleLocked();
        return served;
    }

    private bool TryTakeLocked(int permitCount)
    {
        if (_tokens < permitCount || permitCount == 0 && _tokens == 0)
            return false;

        _tokens -= permitCount;
        _successfulLeases++;
        MarkIdleLocked();
        return true;
    }

    private RateLimitLease RefuseLocked()
    {
        _failedLeases++;
        return Refused;
    }

    private void MarkIdleLocked()
    {
        if (_tokens < TokenLimit || _waiting.Count > 0)
            _idleSince = null;
        else
            _idleSince ??= _time.GetTimestamp();
    }

    /// <summary>Answers the callers a refill served, outside the lock (their tasks may complete other code).</summary>
    private static void Serve(List<Waiter>? served)
    {
        if (served is null)
            return;

        foreach (var waiter in served)
        {
            waiter.Registration.Unregister();
            waiter.TrySetResult(Acquired);
        }
    }

    /// <summary>A caller that stopped waiting: taken out of line, unless a refill served it first.</summary>
    private void GiveUp(
        Waiter waiter,
        CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (waiter.Node?.List is null)
                return;

            _waiting.Remove(waiter.Node);
            _waitingTokens -= waiter.Permits;
            MarkIdleLocked();
        }

        waiter.TrySetCanceled(cancellationToken);
    }

    /// <summary>
    /// Waits on the clock to each next step and refills, for as long as a caller waits. It stops under the same lock a
    /// caller joins the line under, so a caller is never left waiting with no refill to come.
    /// </summary>
    private async Task RefillWhileWaitedForAsync()
    {
        try
        {
            while (true)
            {
                List<Waiter>? served;
                TimeSpan untilNextStep;
                bool stop;
                lock (_lock)
                {
                    served = RefillLocked();
                    stop = _disposed || _waiting.Count == 0;
                    if (stop)
                        _refilling = false;

                    untilNextStep = TimeSpan.FromTicks(Step.Ticks * (_stepsCounted + 1)) - _time.GetElapsedTime(_origin);
                }

                Serve(served);
                if (stop)
                    return;

                await Task.Delay(WholeMillisecondsUp(untilNextStep), _time, _stopped.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Disposed: the callers in line were refused.
        }
        catch (ObjectDisposedException)
        {
            // Disposed between two steps.
        }
    }

    /// <summary>
    /// The wait to the next step, rounded up to whole milliseconds and at least one: <c>Task.Delay</c> on a clock waits
    /// whole milliseconds and cuts the rest off, so an unrounded wait woke short of the step and then, with less than a
    /// millisecond to go, waited zero and ran round without the clock moving.
    /// </summary>
    internal static TimeSpan WholeMillisecondsUp(TimeSpan wait)
    {
        var milliseconds = (wait.Ticks + TimeSpan.TicksPerMillisecond - 1) / TimeSpan.TicksPerMillisecond;
        return TimeSpan.FromMilliseconds(Math.Max(1, milliseconds));
    }

    /// <summary>A caller in line for <see cref="Permits"/> tokens.</summary>
    private sealed class Waiter(int permits)
        : TaskCompletionSource<RateLimitLease>(TaskCreationOptions.RunContinuationsAsynchronously)
    {
        public int Permits { get; } = permits;

        public LinkedListNode<Waiter>? Node { get; set; }

        public CancellationTokenRegistration Registration { get; set; }
    }

    /// <summary>A token bucket's lease: holds no token to give back (a token is spent once taken).</summary>
    private sealed class Lease(bool acquired) : RateLimitLease
    {
        public override bool IsAcquired { get; } = acquired;

        public override IEnumerable<string> MetadataNames
            => [];

        public override bool TryGetMetadata(
            string metadataName,
            out object? metadata)
        {
            metadata = null;
            return false;
        }
    }
}
