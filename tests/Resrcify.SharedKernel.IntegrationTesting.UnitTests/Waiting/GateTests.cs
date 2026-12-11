using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.IntegrationTesting.Waiting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.IntegrationTesting.UnitTests.Waiting;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class GateTests
{
    [Fact]
    public void PassAsync_ShouldReturnAtOnce_WhileNothingIsHeld()
    {
        var gate = new Gate();

        gate.PassAsync(TestContext.Current.CancellationToken).IsCompletedSuccessfully.ShouldBeTrue();
        gate.WaitUntilHeldAsync().IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Hold_ShouldHoldEveryCall_UntilReleased()
    {
        var gate = new Gate();
        gate.Hold();

        var first = gate.PassAsync(TestContext.Current.CancellationToken);
        var second = gate.PassAsync(TestContext.Current.CancellationToken);
        await gate.WaitUntilHeldAsync();

        first.IsCompleted.ShouldBeFalse();
        second.IsCompleted.ShouldBeFalse();
        gate.HeldCount.ShouldBe(2);

        gate.Release();
        await Task.WhenAll(first, second);
        gate.HeldCount.ShouldBe(0);
        gate.PassAsync(TestContext.Current.CancellationToken).IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Fact]
    public async Task HoldNext_ShouldHoldOnlyTheNextCall()
    {
        var gate = new Gate();
        gate.HoldNext();

        var held = gate.PassAsync(TestContext.Current.CancellationToken);
        var after = gate.PassAsync(TestContext.Current.CancellationToken);
        await gate.WaitUntilHeldAsync();

        after.IsCompletedSuccessfully.ShouldBeTrue();
        held.IsCompleted.ShouldBeFalse();

        gate.Release();
        await held;
    }

    [Fact]
    public async Task WaitUntilHeldAsync_ShouldWaitForACallSinceTheLastHold()
    {
        var gate = new Gate();
        gate.HoldNext();
        var first = gate.PassAsync(TestContext.Current.CancellationToken);
        await gate.WaitUntilHeldAsync();
        gate.Release();
        await first;

        gate.HoldNext();
        var held = gate.WaitUntilHeldAsync();
        held.IsCompleted.ShouldBeFalse();
        var second = gate.PassAsync(TestContext.Current.CancellationToken);

        await held;
        gate.Release();
        await second;
    }

    [Fact]
    public async Task AHeldCall_ShouldStopWaiting_WhenCancelled()
    {
        var gate = new Gate();
        gate.Hold();
        using var cancellation = new CancellationTokenSource();

        var held = gate.PassAsync(cancellation.Token);
        await gate.WaitUntilHeldAsync();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => held);
        gate.HeldCount.ShouldBe(0);
    }
}
