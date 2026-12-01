using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Rebus.Transport;
using Resrcify.SharedKernel.Sagas.Storage;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Storage;

public sealed class SagaInstanceLocksTests : IDisposable
{
    private static readonly string Saga = SagaInstanceLocks.ForId("order", Guid.Parse("4c3a9b1e-2f6d-4b8a-9e21-7d5f0a1c3b42"));

    private readonly SagaInstanceLocks _locks = new();

    private readonly List<RebusTransactionScope> _messages = [];

    public void Dispose()
    {
        foreach (var message in _messages)
            message.Dispose();
    }

    /// <summary>A message's handling: its transaction context, ended by <see cref="End"/> (or the test's end).</summary>
    private ITransactionContext Message()
    {
        var scope = new RebusTransactionScope();
        _messages.Add(scope);
        return scope.TransactionContext;
    }

    private void End(ITransactionContext message)
        => _messages.Find(scope => scope.TransactionContext == message)!.Dispose();

    [Fact]
    public async Task ASecondMessage_WaitsUntilTheFirstMessagesHandlingEnds()
    {
        var first = Message();
        await _locks.AcquireAsync(first, Saga, CancellationToken.None);

        var waiting = _locks.AcquireAsync(Message(), Saga, CancellationToken.None);

        waiting.IsCompleted.ShouldBeFalse();
        _locks.Waiting.ShouldBe(1);
        End(first);
        await waiting;
        _locks.Waiting.ShouldBe(0);
    }

    [Fact]
    public async Task AMessage_TakesALockItHoldsAgain_WithoutWaitingForItself()
    {
        var message = Message();

        await _locks.AcquireAsync(message, Saga, CancellationToken.None);
        await _locks.AcquireAsync(message, Saga, CancellationToken.None);

        _locks.Held.ShouldBe(1);
        _locks.Waiting.ShouldBe(0);
    }

    [Fact]
    public async Task EveryLock_IsGone_OnceTheMessagesHandlingEnded()
    {
        var message = Message();
        await _locks.AcquireAsync(message, SagaInstanceLocks.ForCorrelation("order", "OrderId", "7"), CancellationToken.None);
        await _locks.AcquireAsync(message, Saga, CancellationToken.None);
        _locks.Held.ShouldBe(2);

        End(message);

        _locks.Held.ShouldBe(0);
    }

    [Fact]
    public async Task ALockReleasedEarly_LetsTheNextMessageIn_BeforeTheHandlingEnds()
    {
        var first = Message();
        await _locks.AcquireAsync(first, Saga, CancellationToken.None);
        var waiting = _locks.AcquireAsync(Message(), Saga, CancellationToken.None);

        _locks.ReleaseEarly(first, Saga);

        await waiting;
        _locks.Held.ShouldBe(1);
    }

    [Fact]
    public async Task AWaitCancelled_LeavesNothingBehind()
    {
        await _locks.AcquireAsync(Message(), Saga, CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var waiting = _locks.AcquireAsync(Message(), Saga, cancellation.Token);

        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => waiting);
        _locks.Waiting.ShouldBe(0);
        _locks.Held.ShouldBe(1);
    }
}
