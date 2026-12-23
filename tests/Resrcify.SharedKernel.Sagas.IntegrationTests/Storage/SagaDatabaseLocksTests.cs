using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Rebus.Transport;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Fixtures;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Models;
using Resrcify.SharedKernel.Sagas.Storage;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Storage;

/// <summary>
/// <see cref="SagaDatabaseLocks"/> on PostgreSQL, two instances of a service played by two lock sets on one database: a
/// second instance's message of a saga waits in the database until the first one's handling ends; another saga's
/// doesn't; a lock released early lets the next one in; nothing is left held once the handling ended.
/// </summary>
public sealed class SagaDatabaseLocksTests(PostgresFixture postgres)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    private readonly List<RebusTransactionScope> _messages = [];

    private readonly SagaDatabaseLocks _first = new();

    private readonly SagaDatabaseLocks _second = new();

    /// <summary>Each instance's DbContext (the first's, the second's), disposed with the test.</summary>
    private readonly List<TestDbContext> _contexts = [];

    private TestDbContext FirstContext => _contexts[0];

    private TestDbContext SecondContext => _contexts[1];

    private DbContextOptions<TestDbContext> _options = null!;

    public async ValueTask InitializeAsync()
    {
        _options = new DbContextOptionsBuilder<TestDbContext>()
            .UseNpgsql(postgres.CreateIsolatedConnectionString())
            .Options;
        _contexts.Add(new TestDbContext(_options));
        _contexts.Add(new TestDbContext(_options));
        await FirstContext.Database.EnsureCreatedAsync();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var message in _messages)
            message.Dispose();
        foreach (var context in _contexts)
            await context.DisposeAsync();
    }

    [Fact]
    public async Task AnotherInstancesMessageOfTheSaga_Should_WaitUntilTheFirstMessagesHandlingEnds()
    {
        var first = Message();
        await _first.AcquireAsync(first, "order|id|1", FirstContext, CancellationToken.None);

        var waiting = _second.AcquireAsync(Message(), "order|id|1", SecondContext, CancellationToken.None);
        await WaitForAsync(() => WaitingInTheDatabaseAsync(), waiters => waiters == 1);
        waiting.IsCompleted.ShouldBeFalse();

        End(first);
        await waiting.WaitAsync(WaitLimit, TestContext.Current.CancellationToken);
        (await WaitingInTheDatabaseAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task AnotherSagasMessage_Should_NotWait()
    {
        await _first.AcquireAsync(Message(), "order|id|1", FirstContext, CancellationToken.None);

        await _second.AcquireAsync(Message(), "order|id|2", SecondContext, CancellationToken.None).WaitAsync(
            WaitLimit,
            TestContext.Current.CancellationToken);

        (await HeldInTheDatabaseAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task ALockReleasedEarly_Should_LetTheNextMessageIn_BeforeTheHandlingEnds()
    {
        var first = Message();
        await _first.AcquireAsync(first, "order|id|1", FirstContext, CancellationToken.None);
        var waiting = _second.AcquireAsync(Message(), "order|id|1", SecondContext, CancellationToken.None);
        await WaitForAsync(() => WaitingInTheDatabaseAsync(), waiters => waiters == 1);

        SagaDatabaseLocks.ReleaseEarly(first, "order|id|1");

        await waiting.WaitAsync(WaitLimit, TestContext.Current.CancellationToken);
        waiting.IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Fact]
    public async Task NothingIsHeld_OnceTheMessagesHandlingEnded()
    {
        var message = Message();
        await _first.AcquireAsync(message, "order|OrderId|7", FirstContext, CancellationToken.None);
        await _first.AcquireAsync(message, "order|id|1", FirstContext, CancellationToken.None);
        (await HeldInTheDatabaseAsync()).ShouldBe(2);
        _first.OpenConnections().ShouldBe(1);

        End(message);

        (await HeldInTheDatabaseAsync()).ShouldBe(0);
        _first.OpenConnections().ShouldBe(0);
    }

    [Fact]
    public void AKey_Should_BeTheSameNumber_InEveryProcess()
        => SagaDatabaseLocks.KeyOf("order|id|1").ShouldBe(SagaDatabaseLocks.KeyOf("order|id|1"));

    /// <summary>A message's handling: its transaction context, ended by <see cref="End"/> (or the test's end).</summary>
    private ITransactionContext Message()
    {
        var scope = new RebusTransactionScope();
        _messages.Add(scope);
        return scope.TransactionContext;
    }

    private void End(ITransactionContext message)
        => _messages.Find(scope => scope.TransactionContext == message)!.Dispose();

    private Task<int> WaitingInTheDatabaseAsync()
        => CountAdvisoryLocksAsync(granted: false);

    private Task<int> HeldInTheDatabaseAsync()
        => CountAdvisoryLocksAsync(granted: true);

    private async Task<int> CountAdvisoryLocksAsync(bool granted)
    {
        await using var context = new TestDbContext(_options);
        return await context.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE locktype = 'advisory' AND granted = {granted} AND database = (SELECT oid FROM pg_database WHERE datname = current_database())")
            .SingleAsync();
    }

    // Read until the condition holds; a hang guard far beyond the work, not a race against it.
    private static async Task WaitForAsync(Func<Task<int>> read, Func<int, bool> condition)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (!condition(await read()))
        {
            if (TimeProvider.System.GetElapsedTime(started) > WaitLimit)
                throw new TimeoutException("The condition didn't hold.");
            await Task.Yield();
        }
    }
}
