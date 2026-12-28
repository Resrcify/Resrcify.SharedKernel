using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Resrcify.SharedKernel.Sagas.Diagnostics;
using Resrcify.SharedKernel.Sagas.Storage;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Fixtures;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Models;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Sagas.Outbox;
using Resrcify.SharedKernel.Sagas.Requests;
using Resrcify.SharedKernel.Sagas.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Rebus.Exceptions;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Runtime;

/// <summary>
/// The order saga on the real pipeline: Rebus' saga pipeline, the EF storage on Postgres, the outbox and a SharedKernel
/// responder, on an in-memory bus and a fake clock.
/// </summary>
public sealed class SagaPipelineTests(PostgresFixture postgres)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly Guid OrderId = Guid.Parse("4c3a9b1e-2f6d-4b8a-9e21-7d5f0a1c3b42");

    private SagaTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await SagaTestHost.CreateAsync(postgres);
        await _host.StartAsync();
    }

    public async ValueTask DisposeAsync()
        => await _host.DisposeAsync();

    private DateTime Now => _host.Time.GetUtcNow().UtcDateTime;

    [Fact]
    public async Task Start_StoresTheSaga_ItsCorrelationTransitionAndTheWorkItsActionDid_InOneSave()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));

        var saga = await _host.WaitForSagaAsync(saga => saga.State == "Placed");

        var correlation = await _host.ReadAsync(context => context.Correlations.SingleAsync());
        correlation.ShouldSatisfyAllConditions(
            () => correlation.SagaType.ShouldBe("order"),
            () => correlation.Property.ShouldBe(nameof(OrderData.OrderId)),
            () => correlation.Value.ShouldBe(OrderId.ToString("D")),
            () => correlation.SagaId.ShouldBe(saga.Id));
        var transition = await _host.ReadAsync(context => context.Transitions.SingleAsync());
        transition.FromState.ShouldBeNull();
        transition.ToState.ShouldBe("Placed");
        transition.Message.ShouldBe(nameof(OrderPlaced));
        (await _host.ReadAsync(context => context.Shipments.SingleAsync())).OrderId.ShouldBe(OrderId);
        saga.Data.ShouldContain("\"state\":\"Placed\"");
    }

    [Fact]
    public async Task Start_FindsTheSagaAlreadyStarted_WhenItsStartingMessageComesAgain()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");

        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.SendAsync(new CancelOrder(OrderId));
        await _host.WaitForSagaAsync(saga => saga.IsFinished);

        (await _host.ReadAsync(context => context.Sagas.CountAsync())).ShouldBe(1);
        (await _host.ReadAsync(context => context.Shipments.CountAsync())).ShouldBe(1);
    }

    [Fact]
    public async Task SendLocal_GoesOutThroughTheOutbox_OnceTheSaveCommitted()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        (await _host.ReadAsync(context => context.OutboxMessages.CountAsync(message => message.Type == typeof(SagaMessagesDue).FullName)))
            .ShouldBe(2);   // the ReserveStock send, the PaymentDue timeout

        await _host.DrainOutboxAsync();

        await _host.WaitForSagaAsync(saga => saga.Data.Contains("\"reserved\":true", StringComparison.Ordinal));
    }

    /// <summary>
    /// A message correlated by the saga's id alone (its own <c>SendLocal</c>, as a timeout is) keeps the correlations
    /// other messages need: the order's payment still finds it.
    /// </summary>
    [Fact]
    public async Task AMessageOfTheSagaItself_KeepsTheOtherMessagesCorrelations()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        await _host.DrainOutboxAsync();
        await _host.WaitForSagaAsync(saga => saga.Data.Contains("\"reserved\":true", StringComparison.Ordinal));

        await _host.SendAsync(new PaymentReceived(OrderId, 100));

        await _host.WaitForSagaAsync(saga => saga.State == "Paid");
        (await _host.ReadAsync(context => context.Correlations.SingleAsync())).Property.ShouldBe(nameof(OrderData.OrderId));
    }

    [Fact]
    public async Task Schedule_DeliversTheTimeout_OnlyOnceItIsDue()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        await _host.DrainOutboxAsync();
        await _host.WaitForSagaAsync(saga => saga.Data.Contains("\"reserved\":true", StringComparison.Ordinal));

        var timeout = await _host.ReadAsync(context => context.OutboxMessages.SingleAsync(message => message.NextAttemptOnUtc != null));
        timeout.NextAttemptOnUtc.ShouldBe(Now.AddHours(1));
        timeout.ProcessedOnUtc.ShouldBeNull();

        _host.Time.Advance(TimeSpan.FromHours(2));
        await _host.DrainOutboxAsync();

        var saga = await _host.WaitForSagaAsync(saga => saga.IsFinished);
        saga.State.ShouldBe("Cancelled");
        (await _host.ReadAsync(context => context.Transitions.OrderBy(entry => entry.Id).Select(entry => entry.Message).ToListAsync()))
            .ShouldBe([nameof(OrderPlaced), nameof(PaymentDue)]);
    }

    [Fact]
    public async Task Schedule_WritesATimeoutThatOccursAtItsDueTime_ItsMessageNamedWithoutItsVersion()
    {
        // Aged (the outbox's backlog) and ordered from its due time; resolvable by another release (a rollback).
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddDays(7)));
        var timeout = await _host.WaitForAsync(
            context => context.OutboxMessages.FirstOrDefaultAsync(message => message.NextAttemptOnUtc != null),
            message => message is not null);

        timeout!.OccurredOnUtc.ShouldBe(timeout.NextAttemptOnUtc!.Value);
        timeout.OccurredOnUtc.ShouldBeGreaterThan(Now.AddDays(6));
        var inner = $"{typeof(PaymentDue).FullName}, {typeof(PaymentDue).Assembly.GetName().Name}";
        timeout.Content.ShouldContain($"\"{inner}\"");
    }

    /// <summary>
    /// A timeout that went out and was never taken (its delivery failed every try while the database was down: it went
    /// to the error queue) is sent again by the monitor once <c>RedeliverTimeoutsAfter</c> past its due time, with the
    /// same ticket, and the saga takes it.
    /// </summary>
    [Fact]
    public async Task ALostTimeout_Should_BeSentAgain_AndTakenByItsSaga()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        // The timeout goes out and is lost on the way: its outbox message processed (before its due time, so the
        // outbox doesn't send it meanwhile), nothing taken; then its due time passes, and two minutes more.
        var lost = await MarkTheTimeoutSentAsync();
        _host.Time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(3));

        await Monitor.RunRoundAsync(CancellationToken.None);
        await _host.DrainOutboxAsync();

        var saga = await _host.WaitForSagaAsync(saga => saga.State == "Cancelled");
        saga.IsFinished.ShouldBeTrue();
        (await _host.ReadAsync(context => context.OutboxMessages.SingleAsync(message => message.Id == lost)))
            .ProcessedOnUtc.ShouldNotBeNull();
        _host.Services.GetFakeLogCollector().GetSnapshot().ShouldContain(record =>
            record.Level == LogLevel.Warning && record.Message.Contains("was never taken: sent again", StringComparison.Ordinal));
    }

    /// <summary>
    /// A timeout sent again as many times as the cap and never taken isn't sent again: the monitor gives up on it with an
    /// Error, and leaves the saga to the stuck count.
    /// </summary>
    [Fact]
    public async Task ALostTimeout_Should_NotBeSentAgain_PastTheCap()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        var lost = await MarkTheTimeoutSentAsync();
        await _host.ReadAsync(context => context.Timeouts
            .ExecuteUpdateAsync(set => set.SetProperty(timeout => timeout.Redeliveries, new SagaOptions().MaxTimeoutRedeliveries)));
        _host.Time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(3));

        await Monitor.RunRoundAsync(CancellationToken.None);

        (await _host.ReadAsync(context => context.OutboxMessages.SingleAsync(message => message.Id == lost)))
            .ProcessedOnUtc.ShouldNotBeNull();
        (await _host.WaitForSagaAsync(saga => saga.State == "Placed")).IsFinished.ShouldBeFalse();
    }

    /// <summary>
    /// A timeout scheduled by a release whose message type has since moved to another namespace (or assembly) is still
    /// delivered: the outbox finds the type by its class name.
    /// </summary>
    [Fact]
    public async Task ATimeoutWhoseTypeMoved_Should_StillBeDelivered()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        var fullName = typeof(PaymentDue).FullName!;
        await _host.ReadAsync(context => context.OutboxMessages
            .Where(message => message.NextAttemptOnUtc != null)
            .ExecuteUpdateAsync(set => set.SetProperty(
                message => message.Content,
                message => message.Content.Replace(fullName, "Orders.Before.TheMove.PaymentDue"))));

        _host.Time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        await _host.DrainOutboxAsync();

        (await _host.WaitForSagaAsync(saga => saga.State == "Cancelled")).IsFinished.ShouldBeTrue();
    }

    /// <summary>A stopped saga isn't deleted with the finished ones: its correlation keeps a new one from starting.</summary>
    [Fact]
    public async Task AStoppedSaga_Should_OutliveTheRetention()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        var saga = await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        await using (var scope = _host.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<Resrcify.SharedKernel.Abstractions.Sagas.ISagaAdministration>()
                .StopAsync(saga.Id, "kept", TestContext.Current.CancellationToken);
        _host.Time.Advance(new SagaOptions().RetainFinishedFor + TimeSpan.FromDays(1));

        await Monitor.RunRoundAsync(CancellationToken.None);

        (await _host.ReadAsync(context => context.Sagas.CountAsync(row => row.Id == saga.Id))).ShouldBe(1);
    }

    /// <summary>A timeout not due long enough, or one its saga no longer holds, is not sent again.</summary>
    [Fact]
    public async Task ATimeoutNotLost_Should_NotBeSentAgain()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        var sent = await MarkTheTimeoutSentAsync();

        // Due a minute ago: within RedeliverTimeoutsAfter, maybe still on its way.
        _host.Time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));
        await Monitor.RunRoundAsync(CancellationToken.None);
        (await _host.ReadAsync(context => context.OutboxMessages.SingleAsync(message => message.Id == sent)))
            .ProcessedOnUtc.ShouldNotBeNull();

        // Paid meanwhile: the saga no longer holds the timeout (unscheduled), so it is no timeout of its to send again.
        await _host.SendAsync(new PaymentReceived(OrderId, 100));
        await _host.WaitForSagaAsync(saga => saga.State == "Paid");
        _host.Time.Advance(TimeSpan.FromMinutes(5));
        await Monitor.RunRoundAsync(CancellationToken.None);
        (await _host.ReadAsync(context => context.OutboxMessages.SingleAsync(message => message.Id == sent)))
            .ProcessedOnUtc.ShouldNotBeNull();
        _host.Services.GetFakeLogCollector().GetSnapshot()
            .ShouldNotContain(record => record.Message.Contains("was never taken", StringComparison.Ordinal));
    }

    /// <summary>
    /// A round whose redelivery fails (the outbox can't be written) records no count, so the count ages and the health
    /// check reports it as it reports a monitor that stopped; the next round that goes through records it again.
    /// </summary>
    [Fact]
    public async Task ARoundWhoseRedeliveryFails_Should_RecordNoCount()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        await MarkTheTimeoutSentAsync();
        await Monitor.RunRoundAsync(CancellationToken.None);
        var counted = Monitor.Census.ShouldNotBeNull().MeasuredOnUtc;

        // The outbox goes before the clock moves: moving it wakes the hosted monitor too, and its round must fail as well.
        await _host.ReadAsync(context => context.Database.ExecuteSqlRawAsync("""ALTER TABLE "OutboxMessages" RENAME TO "OutboxMessagesAway" """));
        _host.Time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(3));
        await Monitor.RunRoundAsync(CancellationToken.None);
        Monitor.Census.ShouldNotBeNull().MeasuredOnUtc.ShouldBe(counted);

        await _host.ReadAsync(context => context.Database.ExecuteSqlRawAsync("""ALTER TABLE "OutboxMessagesAway" RENAME TO "OutboxMessages" """));
        await Monitor.RunRoundAsync(CancellationToken.None);
        Monitor.Census.ShouldNotBeNull().MeasuredOnUtc.ShouldBe(_host.Time.GetUtcNow().UtcDateTime);
    }

    private SagaMonitor<TestDbContext> Monitor
        => _host.Services.GetRequiredService<SagaMonitor<TestDbContext>>();

    // The saga's timeout's outbox message marked processed, as if it went out: its id.
    private async Task<Guid> MarkTheTimeoutSentAsync()
        => await _host.ReadAsync(async context =>
        {
            var timeout = await context.OutboxMessages.SingleAsync(message => message.NextAttemptOnUtc != null && message.ProcessedOnUtc == null);
            await context.OutboxMessages
                .Where(message => message.Id == timeout.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(message => message.ProcessedOnUtc, (DateTime?)_host.Time.GetUtcNow().UtcDateTime));
            return timeout.Id;
        });

    [Fact]
    public async Task Unschedule_MarksTheTimeoutsOutboxMessageProcessed()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");

        await _host.SendAsync(new PaymentReceived(OrderId, 100));
        await _host.WaitForSagaAsync(saga => saga.State == "Paid");

        var timeout = await _host.ReadAsync(context => context.OutboxMessages.SingleAsync(message => message.NextAttemptOnUtc != null));
        timeout.ProcessedOnUtc.ShouldBe(Now);
        _host.Time.Advance(TimeSpan.FromHours(2));
        await _host.DrainOutboxAsync();
        (await _host.WaitForSagaAsync(saga => saga.State == "Paid")).IsFinished.ShouldBeFalse();
    }

    [Fact]
    public async Task ConcurrentMessages_AreAllApplied_ThroughTheRevisionCheck()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");

        await Task.WhenAll(
            _host.SendAsync(new PaymentReceived(OrderId, 40)),
            _host.SendAsync(new PaymentReceived(OrderId, 40)),
            _host.SendAsync(new PaymentReceived(OrderId, 40)));

        var saga = await _host.WaitForSagaAsync(saga => saga.State == "Paid");
        saga.Data.ShouldContain("\"paid\":120");
        saga.Revision.ShouldBe(3);
    }

    [Fact]
    public async Task AMessageOfABusySaga_WaitsForTheOneHandled_InsteadOfConflictingWithIt()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        var hold = _host.Services.GetRequiredService<HoldGate>();
        var locks = _host.Services.GetRequiredService<SagaInstanceLocks>();

        await _host.SendAsync(new HoldOrder(OrderId));
        await hold.Entered.Task.WaitAsync(SagaTestHost.WaitLimit, TestContext.Current.CancellationToken);
        await _host.SendAsync(new PaymentReceived(OrderId, 40));
        // The payment waits for the held order (without the lock it would be handled now, and the hold's save conflict).
        await _host.WaitForAsync(_ => Task.FromResult(locks.Waiting), waiting => waiting == 1);
        hold.LetGo.SetResult();

        var saga = await _host.WaitForSagaAsync(saga => saga.Data.Contains("\"paid\":40", StringComparison.Ordinal));
        saga.Data.ShouldContain("\"changes\":1");
        saga.Revision.ShouldBe(2);
        _host.Services.GetFakeLogCollector().GetSnapshot()
            .ShouldNotContain(record => record.Exception is ConcurrencyException);
        await _host.WaitForAsync(_ => Task.FromResult(locks.Held), held => held == 0);
    }

    /// <summary>
    /// With <c>LockAcrossInstances()</c>, a busy saga's message waits as it does in-process (the database lock taken after
    /// it), the saga runs through, and no lock connection is left once the messages are handled.
    /// </summary>
    [Fact]
    public async Task WithTheLockAcrossInstances_ABusySagasMessage_Should_WaitAndThenBeHandled()
    {
        await using var host = await SagaTestHost.CreateAsync(postgres, lockAcrossInstances: true);
        await host.StartAsync();
        await host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await host.WaitForSagaAsync(saga => saga.State == "Placed");
        var hold = host.Services.GetRequiredService<HoldGate>();
        var locks = host.Services.GetRequiredService<SagaInstanceLocks>();

        await host.SendAsync(new HoldOrder(OrderId));
        await hold.Entered.Task.WaitAsync(SagaTestHost.WaitLimit, TestContext.Current.CancellationToken);
        await host.SendAsync(new PaymentReceived(OrderId, 40));
        await host.WaitForAsync(_ => Task.FromResult(locks.Waiting), waiting => waiting == 1);
        hold.LetGo.SetResult();

        var saga = await host.WaitForSagaAsync(saga => saga.Data.Contains("\"paid\":40", StringComparison.Ordinal));
        saga.Data.ShouldContain("\"changes\":1");
        host.Services.GetFakeLogCollector().GetSnapshot()
            .ShouldNotContain(record => record.Exception is ConcurrencyException);
        await host.WaitForAsync(_ => Task.FromResult(locks.Held), held => held == 0);
    }

    [Fact]
    public async Task AConflictStillPossible_IsTriedAgain_AndFindsTheSagaAsItIsNow()
    {
        // A write outside the saga's messages (another replica's): the revision check catches it, Rebus tries again.
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");

        await _host.SendAsync(new ChangeOrder(OrderId));

        await _host.WaitForSagaAsync(saga => saga.Data.Contains("\"changes\":1", StringComparison.Ordinal));
        _host.Services.GetFakeLogCollector().GetSnapshot()
            .ShouldContain(record => record.Level == LogLevel.Warning && record.Exception is ConcurrencyException);
    }

    [Fact]
    public async Task Request_IsAnsweredByTheResponder_AndTheReplyHandlerSettlesIt()
    {
        await PayAsync();

        await _host.SendAsync(new CheckStock(OrderId, "sku-7"));
        await _host.WaitForAsync(context => context.Requests.CountAsync(), count => count == 1);
        await _host.DrainOutboxAsync();

        var reading = await _host.WaitForAsync(context => context.StockReadings.FirstOrDefaultAsync(), reading => reading is not null);
        reading!.Sku.ShouldBe("sku-7");
        reading.Level.ShouldBe(5);
        reading.Late.ShouldBeFalse();
        (await _host.ReadAsync(context => context.Requests.CountAsync())).ShouldBe(0);
    }

    [Fact]
    public async Task AReplyToAnEarlierAsk_IsLate_AndLeavesTheNewerAskWaiting()
    {
        // The item asked for again: only the reply carrying the newer ask's ticket settles it.
        await PayAsync();
        await _host.SendAsync(new CheckStock(OrderId, "sku-7"));
        var request = await _host.WaitForAsync(context => context.Requests.SingleOrDefaultAsync(), pending => pending is not null);
        var earlierAsk = new SagaReplyAddress(request!.SagaId, OrderSaga.StockKind, "sku-7", Guid.NewGuid());
        var thisAsk = earlierAsk with { Ticket = request.Ticket };

        await _host.ReadAsync(context => SettleAsync(context, earlierAsk));
        (await _host.ReadAsync(context => context.Requests.CountAsync())).ShouldBe(1);
        await _host.ReadAsync(context => SettleAsync(context, thisAsk));

        (await _host.ReadAsync(context => context.Requests.CountAsync())).ShouldBe(0);
        (await _host.ReadAsync(context => context.StockReadings.OrderBy(reading => reading.Late).Select(reading => reading.Late).ToListAsync()))
            .ShouldBe([false, true]);
    }

    private static async Task<bool> SettleAsync(TestDbContext context, SagaReplyAddress address)
    {
        await SagaReplies.HandleAsync(
            context,
            new StockReplyHandler(context),
            address,
            Result.Success(new StockLevel(address.ItemKey, 5)),
            default);
        return true;
    }

    [Fact]
    public async Task Request_ThatFails_GoesToTheReplyHandlerOfItsKind()
    {
        await PayAsync();

        await _host.SendAsync(new CheckStock(OrderId, "missing"));
        await _host.WaitForAsync(context => context.Requests.CountAsync(), count => count == 1);
        await _host.DrainOutboxAsync();

        var reading = await _host.WaitForAsync(context => context.StockReadings.FirstOrDefaultAsync(), reading => reading is not null);
        reading!.Error.ShouldBe("Stock.Missing");
        reading.Level.ShouldBeNull();
    }

    [Fact]
    public async Task Monitor_CountsTheSagas_AndTheHealthCheckReportsTheStuck()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddDays(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        var monitor = _host.Services.GetRequiredService<SagaMonitor<TestDbContext>>();
        var health = _host.Services.GetRequiredService<HealthCheckService>();

        await monitor.RunRoundAsync(TestContext.Current.CancellationToken);
        monitor.Census!.Instances.ShouldHaveSingleItem().ShouldBe(new SagaCensus.StateCount("order", "Placed", 1));
        (await health.CheckHealthAsync(TestContext.Current.CancellationToken)).Status.ShouldBe(HealthStatus.Healthy);

        _host.Time.Advance(TimeSpan.FromHours(3));
        await monitor.RunRoundAsync(TestContext.Current.CancellationToken);

        monitor.Census.Stuck.Where(stuck => stuck.Count > 0).ShouldHaveSingleItem().ShouldBe(new SagaCensus.StuckCount("order", 1));
        (await health.CheckHealthAsync(TestContext.Current.CancellationToken)).Status.ShouldBe(HealthStatus.Degraded);
    }

    [Fact]
    public async Task Monitor_DeletesFinishedSagasPastTheirRetention_WithTheirRows()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        await _host.SendAsync(new CancelOrder(OrderId));
        await _host.WaitForSagaAsync(saga => saga.IsFinished);
        var monitor = _host.Services.GetRequiredService<SagaMonitor<TestDbContext>>();

        _host.Time.Advance(TimeSpan.FromDays(31));
        await monitor.RunRoundAsync(TestContext.Current.CancellationToken);

        (await _host.ReadAsync(context => context.Sagas.CountAsync())).ShouldBe(0);
        (await _host.ReadAsync(context => context.Transitions.CountAsync())).ShouldBe(0);
        (await _host.ReadAsync(context => context.Correlations.CountAsync())).ShouldBe(0);
    }

    [Fact]
    public async Task Sender_StartsASaga_OnceTheCallersSaveCommitted()
    {
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ISagaSender>().SendLocal(new OrderPlaced(OrderId, Now.AddHours(1)));
            await scope.ServiceProvider.GetRequiredService<TestDbContext>().SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await _host.DrainOutboxAsync();

        var saga = await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        (await _host.ReadAsync(context => context.Correlations.SingleAsync())).SagaId.ShouldBe(saga.Id);
    }

    [Fact]
    public async Task Sender_SendsNothing_WhenTheCallerDoesNotSave()
    {
        await using (var scope = _host.Services.CreateAsyncScope())
            scope.ServiceProvider.GetRequiredService<ISagaSender>().SendLocal(new OrderPlaced(OrderId, Now.AddHours(1)));

        await _host.DrainOutboxAsync();

        (await _host.ReadAsync(context => context.OutboxMessages.CountAsync())).ShouldBe(0);
        (await _host.ReadAsync(context => context.Sagas.CountAsync())).ShouldBe(0);
    }

    private async Task PayAsync()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        await _host.WaitForSagaAsync(saga => saga.State == "Placed");
        await _host.SendAsync(new PaymentReceived(OrderId, 100));
        await _host.WaitForSagaAsync(saga => saga.State == "Paid");
    }
}
