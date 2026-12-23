using System;
using System.Threading.RateLimiting;
using Resrcify.SharedKernel.MessageBus.Abstractions;

namespace Resrcify.SharedKernel.MessageBus.RateLimitedQueues;

/// <summary>
/// The default limiter: a token bucket refilled at <see cref="RateLimitedQueueOptions.PerSecond"/>, holding up to
/// <see cref="RateLimitedQueueOptions.Burst"/>. Requests beyond that wait for a token, so a burst drains at the
/// configured rate. In any one second at most <c>PerSecond + Burst</c> go through (or <c>PerSecond</c> plus one
/// refill step, if that is larger than <c>Burst</c>).
/// </summary>
/// <remarks>
/// <para>
/// That holds where the tokens are taken. Tokens come a refill step at a time (5 at 90/s), and the calls of one
/// step reach the upstream spread a little, which can shift one step into the next second there (measured: 105 at
/// 90/s + 10). To stay within an upstream's limit, leave one step of headroom: <c>PerSecond + Burst + step</c> at
/// most the limit (90 + 5 for 100/s).
/// </para>
/// <para>
/// <see cref="Instance"/> refills on .NET's <see cref="TokenBucketRateLimiter"/>, a timer of real time. Made with a
/// <see cref="TimeProvider"/> (the container's), the strategy gives the same bucket on that clock instead
/// (<see cref="ClockTokenBucketRateLimiter"/>), so a test can drive the rate with <c>FakeTimeProvider</c>:
/// <code>
/// services.AddOptions&lt;RateLimitedQueueOptions&gt;(RateLimitedQueueOptions.NameFor&lt;ProductRequest&gt;())
///     .Configure&lt;TimeProvider&gt;((options, time) =&gt; options.RateLimiter = new TokenBucketRateLimiterStrategy(time));
/// </code>
/// </para>
/// </remarks>
public sealed class TokenBucketRateLimiterStrategy : IRateLimiterStrategy
{
    /// <summary>
    /// The shortest refill step. Timers are coarse (about 15.6 ms on Windows), so refilling one token every
    /// 1/PerSecond seconds undershoots at high rates (11 ms steps at 90/s gave ~70/s); refilling several tokens
    /// per step of at least this long keeps the rate exact.
    /// </summary>
    public static readonly TimeSpan MinimumRefillStep = TimeSpan.FromMilliseconds(50);

    private readonly TimeProvider? _time;

    /// <summary>The strategy whose buckets refill on a timer of real time, as <see cref="Instance"/>'s.</summary>
    public TokenBucketRateLimiterStrategy()
    {
    }

    /// <summary>The strategy whose buckets refill on <paramref name="time"/> (<see cref="ClockTokenBucketRateLimiter"/>).</summary>
    /// <param name="time">The clock: the container's <see cref="TimeProvider"/>.</param>
    public TokenBucketRateLimiterStrategy(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
    }

    /// <summary>The default: buckets that refill on a timer of real time.</summary>
    public static TokenBucketRateLimiterStrategy Instance { get; } = new();

    public RateLimiter CreateLimiter(string queueName, RateLimitedQueueOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return _time is null
            ? new TokenBucketRateLimiter(CreateOptions(options))
            : new ClockTokenBucketRateLimiter(options.PerSecond, options.Burst, _time);
    }

    /// <summary>
    /// The bucket for <paramref name="options"/>: refilled a step of at least <see cref="MinimumRefillStep"/> at a
    /// time (one token per step when that is already slower), averaging <see cref="RateLimitedQueueOptions.PerSecond"/>,
    /// and replenished automatically.
    /// </summary>
    internal static TokenBucketRateLimiterOptions CreateOptions(RateLimitedQueueOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var tokensPerStep = Math.Max(1, (int)Math.Ceiling(options.PerSecond * MinimumRefillStep.TotalSeconds));
        return new TokenBucketRateLimiterOptions
        {
            // At least one step's worth, or the refill would overflow the bucket and the rate drop.
            TokenLimit = Math.Max(options.Burst, tokensPerStep),
            TokensPerPeriod = tokensPerStep,
            ReplenishmentPeriod = TimeSpan.FromSeconds((double)tokensPerStep / options.PerSecond),
            QueueLimit = 100_000,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true,
        };
    }
}
