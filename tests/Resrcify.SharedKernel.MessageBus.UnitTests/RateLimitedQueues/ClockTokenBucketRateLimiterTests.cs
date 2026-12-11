using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Resrcify.SharedKernel.MessageBus.RateLimitedQueues;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.MessageBus.UnitTests.RateLimitedQueues;

/// <summary>
/// The token bucket on a clock: the rate and burst of the strategy's timer bucket, refilled only as the clock moves.
/// Every test runs on a stopped clock that it moves itself.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
[SuppressMessage(
    "Reliability",
    "CA2025:Ensure tasks using 'IDisposable' instances complete before the instances are disposed",
    Justification = "The tests leave callers waiting in line on purpose, and dispose the bucket under them to see what it answers them.")]
public sealed class ClockTokenBucketRateLimiterTests
{
    // Long enough for any correct run to finish a step; only a hang reaches it.
    private static readonly TimeSpan HangLimit = TimeSpan.FromMinutes(1);

    [Theory]
    [InlineData(90, 5)]
    [InlineData(18, 1)]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(10, 20)]
    [InlineData(1000, 3)]
    public void TheBucket_ShouldHaveTheTimerBucketsBurstAndStep(
        int perSecond,
        int burst)
    {
        var options = TokenBucketRateLimiterStrategy.CreateOptions(new RateLimitedQueueOptions { PerSecond = perSecond, Burst = burst });

        using var bucket = new ClockTokenBucketRateLimiter(perSecond, burst, new FakeTimeProvider());

        bucket.Step.ShouldBe(options.ReplenishmentPeriod);
        bucket.TokensPerStep.ShouldBe(options.TokensPerPeriod);
        bucket.TokenLimit.ShouldBe(options.TokenLimit);
        bucket.GetStatistics()!.CurrentAvailablePermits.ShouldBe(bucket.TokenLimit);
    }

    [Fact]
    public async Task TheBucket_ShouldNotRefill_WhileTheClockStandsStill()
    {
        using var bucket = new ClockTokenBucketRateLimiter(2, 1, new FakeTimeProvider());
        Drain(bucket);

        // More than a step (0.5 s) of real time, a lower bound: a timer bucket would have refilled by then.
        await Task.Delay(TimeSpan.FromSeconds(0.7), TestContext.Current.CancellationToken);

        using var lease = bucket.AttemptAcquire();
        lease.IsAcquired.ShouldBeFalse("only the clock refills the bucket");
    }

    [Fact]
    public void TheBucket_ShouldRefill_ForTheStepsTheClockPassed_WithNoOneWaiting()
    {
        var clock = new FakeTimeProvider();
        using var bucket = new ClockTokenBucketRateLimiter(18, 1, clock);
        Drain(bucket);

        clock.Advance(bucket.Step);

        using var lease = bucket.AttemptAcquire();
        lease.IsAcquired.ShouldBeTrue();
        using var next = bucket.AttemptAcquire();
        next.IsAcquired.ShouldBeFalse();
    }

    [Theory]
    [InlineData(90, 5)]
    [InlineData(18, 1)]
    [InlineData(250, 10)]
    public void TheBucket_ShouldGrantTheRate_StepByStep(
        int perSecond,
        int burst)
    {
        var clock = new FakeTimeProvider();
        using var bucket = new ClockTokenBucketRateLimiter(perSecond, burst, clock);
        var granted = Drain(bucket);

        var steps = (int)(TimeSpan.FromSeconds(2) / bucket.Step);
        for (var step = 0; step < steps; step++)
        {
            clock.Advance(bucket.Step);
            var refilled = Drain(bucket);
            refilled.ShouldBe(bucket.TokensPerStep, $"at step {step + 1}");
            granted += refilled;
        }

        granted.ShouldBe(bucket.TokenLimit + steps * bucket.TokensPerStep);
    }

    [Fact]
    public void ALongPause_ShouldRefillAFullBucketAtMost()
    {
        var clock = new FakeTimeProvider();
        using var bucket = new ClockTokenBucketRateLimiter(90, 5, clock);
        Drain(bucket);

        clock.Advance(TimeSpan.FromSeconds(10));

        Drain(bucket).ShouldBe(bucket.TokenLimit, "the steps a full bucket could not hold are lost");
    }

    [Fact]
    public async Task AWaitingCaller_ShouldGetItsToken_WhenTheClockReachesTheNextStep()
    {
        var clock = new FakeTimeProvider();
        using var bucket = new ClockTokenBucketRateLimiter(2, 1, clock);
        Drain(bucket);

        var waiting = WaitForToken(bucket);
        clock.Advance(bucket.Step - TimeSpan.FromMilliseconds(1));
        waiting.IsCompleted.ShouldBeFalse();
        clock.Advance(TimeSpan.FromMilliseconds(1));

        using var lease = await waiting.WaitAsync(HangLimit, TestContext.Current.CancellationToken);
        lease.IsAcquired.ShouldBeTrue();
    }

    [Fact]
    public async Task CallersInLine_ShouldBeServedOldestFirst()
    {
        var clock = new FakeTimeProvider();
        using var bucket = new ClockTokenBucketRateLimiter(2, 1, clock);
        Drain(bucket);
        var first = WaitForToken(bucket);
        var second = WaitForToken(bucket);

        clock.Advance(bucket.Step);
        using var firstLease = await first.WaitAsync(HangLimit, TestContext.Current.CancellationToken);

        firstLease.IsAcquired.ShouldBeTrue();
        second.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public void AttemptAcquire_ShouldNotJumpTheLine()
    {
        var clock = new FakeTimeProvider();
        using var bucket = new ClockTokenBucketRateLimiter(2, 1, clock);
        Drain(bucket);
        var waiting = WaitForToken(bucket);

        using var lease = bucket.AttemptAcquire();
        waiting.IsCompleted.ShouldBeFalse();

        lease.IsAcquired.ShouldBeFalse();
    }

    [Fact]
    public async Task Disposing_ShouldRefuseTheWaitingCallers()
    {
        var bucket = new ClockTokenBucketRateLimiter(2, 1, new FakeTimeProvider());
        Drain(bucket);
        var waiting = WaitForToken(bucket);

        await bucket.DisposeAsync();

        using var lease = await waiting.WaitAsync(HangLimit, TestContext.Current.CancellationToken);
        lease.IsAcquired.ShouldBeFalse();
    }

    [Fact]
    public void TheBucket_ShouldRefuseARateOrBurstThatMakesNoSense()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new ClockTokenBucketRateLimiter(0, 1, new FakeTimeProvider()));
        Should.Throw<ArgumentOutOfRangeException>(() => new ClockTokenBucketRateLimiter(1, -1, new FakeTimeProvider()));
    }

    [Fact]
    public void TheStrategy_ShouldGiveTheClockBucket_WhenMadeWithAClock()
    {
        var clock = new FakeTimeProvider();
        var strategy = new TokenBucketRateLimiterStrategy(clock);

        using var limiter = strategy.CreateLimiter("queue", new RateLimitedQueueOptions { PerSecond = 2, Burst = 1 });

        var bucket = limiter.ShouldBeOfType<ClockTokenBucketRateLimiter>();
        Drain(bucket);
        clock.Advance(bucket.Step);
        Drain(bucket).ShouldBe(1);
    }

    [Fact]
    public void ASharedBucket_ShouldRefillOnTheClockGiven()
    {
        var clock = new FakeTimeProvider();
        var shared = SharedRateLimiterStrategy.TokenBucket(2, 1, clock);
        var options = new RateLimitedQueueOptions();

        using var first = shared.CreateLimiter("first", options);
        using var second = shared.CreateLimiter("second", options);

        Drain(first).ShouldBe(1);
        Drain(second).ShouldBe(0, "the queues share one bucket");
        clock.Advance(TimeSpan.FromSeconds(0.5));
        Drain(second).ShouldBe(1);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5_555, 1)]
    [InlineData(10_000, 1)]
    [InlineData(10_001, 2)]
    [InlineData(555_555, 56)]
    [InlineData(0, 1)]
    public void TheWaitToAStep_ShouldBeWholeMillisecondsRoundedUp_AndAtLeastOne(
        long ticks,
        int milliseconds)
        => ClockTokenBucketRateLimiter.WholeMillisecondsUp(TimeSpan.FromTicks(ticks)).ShouldBe(TimeSpan.FromMilliseconds(milliseconds));

    /// <summary>Asks for one token, waiting in line for it.</summary>
    private static Task<RateLimitLease> WaitForToken(RateLimiter bucket)
        => bucket.AcquireAsync(1).AsTask();

    /// <summary>Takes every token the bucket holds now; how many.</summary>
    private static int Drain(RateLimiter bucket)
    {
        var taken = new List<RateLimitLease>();
        while (bucket.AttemptAcquire() is { IsAcquired: true } lease)
            taken.Add(lease);

        foreach (var lease in taken)
            lease.Dispose();
        return taken.Count;
    }
}
