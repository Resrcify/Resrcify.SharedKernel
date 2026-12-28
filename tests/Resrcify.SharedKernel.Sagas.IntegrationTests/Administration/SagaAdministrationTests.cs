using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Extensions;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Fixtures;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Models;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Administration;

/// <summary>
/// <see cref="ISagaAdministration"/> on the real pipeline: the order saga listed, shown and stopped; a stopped saga
/// ignores what comes after, its timeout no longer goes out.
/// </summary>
public sealed class SagaAdministrationTests(PostgresFixture postgres)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly Guid OrderId = Guid.Parse("7b0f4e2a-91c3-4d5e-8a6b-2c1d3e4f5a6b");

    private SagaTestHost _host = null!;

    private DateTime Now => _host.Time.GetUtcNow().UtcDateTime;

    public async ValueTask InitializeAsync()
    {
        _host = await SagaTestHost.CreateAsync(postgres);
        await _host.StartAsync();
    }

    public async ValueTask DisposeAsync()
        => await _host.DisposeAsync();

    [Fact]
    public async Task List_Should_ShowTheRunningSagas_AndPickTheIdleOnes()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        var saga = await _host.WaitForSagaAsync(stored => stored.State == "Placed");

        var running = await AdministrationAsync(administration => administration.ListAsync(new SagaFilter(Saga: "order")));
        var idle = await AdministrationAsync(administration => administration.ListAsync(new SagaFilter(IdleFor: TimeSpan.FromMinutes(30))));

        running.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            summary => summary.Id.ShouldBe(saga.Id),
            summary => summary.State.ShouldBe("Placed"),
            summary => summary.IsFinished.ShouldBeFalse());
        idle.ShouldBeEmpty();
        _host.Time.Advance(TimeSpan.FromMinutes(31));
        (await AdministrationAsync(administration => administration.ListAsync(new SagaFilter(IdleFor: TimeSpan.FromMinutes(30)))))
            .ShouldHaveSingleItem().Id.ShouldBe(saga.Id);
    }

    [Fact]
    public async Task Get_Should_ShowTheSagasDataTimeoutsAndTransitions()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        var saga = await _host.WaitForSagaAsync(stored => stored.State == "Placed");

        var details = (await AdministrationAsync(administration => administration.GetAsync(saga.Id))).Value;

        details.Summary.State.ShouldBe("Placed");
        details.Data.GetProperty("orderId").GetGuid().ShouldBe(OrderId);
        details.Timeouts.ShouldHaveSingleItem().DueOnUtc.ShouldBe(Now.AddHours(1));
        details.Transitions.ShouldHaveSingleItem().ToState.ShouldBe("Placed");
    }

    [Fact]
    public async Task Stop_Should_FinishTheSaga_CancelItsTimeout_AndRecordWhy()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        var saga = await _host.WaitForSagaAsync(stored => stored.State == "Placed");

        var stopped = await AdministrationAsync(administration => administration.StopAsync(saga.Id, "stuck since the outage"));

        stopped.IsSuccess.ShouldBeTrue();
        var stored = await _host.WaitForSagaAsync(row => row.IsFinished);
        stored.State.ShouldBe("Placed");
        stored.Data.ShouldContain("\"isFinished\":true");
        (await _host.ReadAsync(context => context.Transitions.OrderByDescending(transition => transition.Id).FirstAsync()))
            .ShouldSatisfyAllConditions(
                transition => transition.Message.ShouldBe("Stopped: stuck since the outage"),
                transition => transition.Finished.ShouldBeTrue());
        (await _host.ReadAsync(context => context.OutboxMessages.SingleAsync(message => message.NextAttemptOnUtc != null)))
            .ProcessedOnUtc.ShouldNotBeNull();

        // What comes after is ignored: the saga stays where it was stopped.
        await _host.SendAsync(new PaymentReceived(OrderId, 100));
        await _host.DrainOutboxAsync();
        (await _host.WaitForSagaAsync(row => row.IsFinished)).State.ShouldBe("Placed");
    }

    [Fact]
    public async Task AStopAndAResume_Should_BeSavedWithWhatTheServiceRecordedOfThem()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        var saga = await _host.WaitForSagaAsync(stored => stored.State == "Placed");
        var shipments = await ShipmentsAsync();

        await AdministrationAsync(administration => administration.StopAsync(saga.Id, "stuck"));
        var afterStop = await ShipmentsAsync();
        await AdministrationAsync(administration => administration.ResumeAsync(saga.Id, "fixed"));

        afterStop.ShouldBe(shipments + 1);
        (await ShipmentsAsync()).ShouldBe(shipments + 2);
    }

    [Fact]
    public async Task AStop_Should_NotHappen_WhenTheServiceRefusesIt()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        var saga = await _host.WaitForSagaAsync(stored => stored.State == "Placed");

        await Should.ThrowAsync<InvalidOperationException>(
            () => AdministrationAsync(administration => administration.StopAsync(saga.Id, SagaActionsRecorder.Fail)));

        (await _host.ReadAsync(context => context.Sagas.SingleAsync(row => row.Id == saga.Id))).IsFinished.ShouldBeFalse();
    }

    [Fact]
    public async Task Resume_Should_TakeUpWhereItStopped_SendingItsTimeoutAtItsTime()
    {
        var payBy = Now.AddHours(1);
        await _host.SendAsync(new OrderPlaced(OrderId, payBy));
        var saga = await _host.WaitForSagaAsync(stored => stored.State == "Placed");
        await AdministrationAsync(administration => administration.StopAsync(saga.Id, "stuck"));

        var resumed = await AdministrationAsync(administration => administration.ResumeAsync(saga.Id, "the outage is over"));

        resumed.Value.ShouldSatisfyAllConditions(
            summary => summary.IsFinished.ShouldBeFalse(),
            summary => summary.StoppedOnUtc.ShouldBeNull(),
            summary => summary.State.ShouldBe("Placed"));
        var timeout = await _host.ReadAsync(context => context.OutboxMessages.SingleAsync(message => message.NextAttemptOnUtc != null));
        timeout.ProcessedOnUtc.ShouldBeNull();
        timeout.NextAttemptOnUtc.ShouldBe(payBy);
        (await _host.ReadAsync(context => context.Transitions.OrderByDescending(transition => transition.Id).FirstAsync()))
            .Message.ShouldBe("Resumed: the outage is over");

        // It handles its messages again.
        await _host.SendAsync(new PaymentReceived(OrderId, 100));
        (await _host.WaitForSagaAsync(row => row.State == "Paid")).IsFinished.ShouldBeFalse();
    }

    [Fact]
    public async Task Resume_Should_Refuse_ASagaNotStopped_OneFinishedByItself_AndOneWhoseTimeoutIsGone()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        var running = await _host.WaitForSagaAsync(stored => stored.State == "Placed");
        var notStopped = await AdministrationAsync(administration => administration.ResumeAsync(running.Id, "why"));

        await AdministrationAsync(administration => administration.StopAsync(running.Id, "stuck"));
        await _host.ReadAsync(context => context.OutboxMessages.Where(message => message.NextAttemptOnUtc != null).ExecuteDeleteAsync());
        var timeoutGone = await AdministrationAsync(administration => administration.ResumeAsync(running.Id, "too late"));

        var other = Guid.NewGuid();
        await _host.SendAsync(new OrderPlaced(other, Now.AddHours(1)));
        await _host.SendAsync(new CancelOrder(other));
        await _host.WaitForAsync(context => context.Sagas.CountAsync(row => row.IsFinished && row.StoppedOnUtc == null), count => count == 1);
        var byItself = await _host.ReadAsync(context => context.Sagas.SingleAsync(row => row.IsFinished && row.StoppedOnUtc == null));
        var finishedByItself = await AdministrationAsync(administration => administration.ResumeAsync(byItself.Id, "why"));

        notStopped.Errors.ShouldHaveSingleItem().Code.ShouldBe("Saga.NotStopped");
        finishedByItself.Errors.ShouldHaveSingleItem().Code.ShouldBe("Saga.NotStopped");
        timeoutGone.Errors.ShouldHaveSingleItem().Code.ShouldBe("Saga.TimeoutsGone");
    }

    [Fact]
    public async Task Resume_Should_Refuse_ASagaInAStateTheMachineNoLongerHas()
    {
        var id = await SagaStoredStatesTests.StoreAsync(_host, state: "Shipped", isFinished: false);
        await AdministrationAsync(administration => administration.StopAsync(id, "Shipped was removed"));

        var resumed = await AdministrationAsync(administration => administration.ResumeAsync(id, "why"));

        resumed.Errors.ShouldHaveSingleItem().Code.ShouldBe("Saga.UnknownState");
    }

    private Task<int> ShipmentsAsync()
        => _host.ReadAsync(context => context.Shipments.CountAsync(shipment => shipment.OrderId == OrderId));

    [Fact]
    public async Task Stop_Should_StopASagaWhoseStateNoLongerReads()
    {
        var id = await SagaStoredStatesTests.StoreAsync(_host, state: "Shipped", isFinished: false);

        var stopped = await AdministrationAsync(administration => administration.StopAsync(id, "Shipped was removed"));

        stopped.Value.IsFinished.ShouldBeTrue();
        stopped.Value.State.ShouldBe("Shipped");
    }

    [Fact]
    public async Task Stop_Should_Refuse_WithoutAReason_ASagaNotThere_OrOneFinished()
    {
        await _host.SendAsync(new OrderPlaced(OrderId, Now.AddHours(1)));
        var saga = await _host.WaitForSagaAsync(stored => stored.State == "Placed");
        await AdministrationAsync(administration => administration.StopAsync(saga.Id, "once"));

        var noReason = await AdministrationAsync(administration => administration.StopAsync(saga.Id, " "));
        var notThere = await AdministrationAsync(administration => administration.StopAsync(Guid.NewGuid(), "why"));
        var again = await AdministrationAsync(administration => administration.StopAsync(saga.Id, "twice"));
        var tooLong = await AdministrationAsync(administration => administration.StopAsync(saga.Id, new string('x', ISagaAdministration.MaxReasonLength + 1)));

        noReason.Errors.ShouldHaveSingleItem().Type.ShouldBe(ErrorType.Validation);
        tooLong.Errors.ShouldHaveSingleItem().Code.ShouldBe("Saga.ReasonTooLong");
        notThere.Errors.ShouldHaveSingleItem().Type.ShouldBe(ErrorType.NotFound);
        again.Errors.ShouldHaveSingleItem().Code.ShouldBe("Saga.Finished");
    }

    [Fact]
    public async Task AStop_Should_NotTellTheData_OfASagaWhoseStateNoLongerReads()
    {
        var parcel = await SendParcelAsync();
        await _host.ReadAsync(context => context.Sagas.Where(saga => saga.Id == parcel)
            .ExecuteUpdateAsync(set => set.SetProperty(saga => saga.State, "Lost")));

        var stopped = await AdministrationAsync(administration => administration.StopAsync(parcel, "lost in the depot"));

        stopped.Value.IsFinished.ShouldBeTrue();
        (await ParcelEventsAsync()).ShouldNotContain(content => content.Contains("stopped while", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASagaWithoutItsDataRow_Should_StillBeShownAndStopped()
    {
        var parcel = await SendParcelAsync();
        await _host.ReadAsync(context => context.Parcels.ExecuteDeleteAsync());

        var shown = await AdministrationAsync(administration => administration.GetAsync(parcel));
        var stopped = await AdministrationAsync(administration => administration.StopAsync(parcel, "its data is gone"));

        shown.Value.Data.EnumerateObject().ShouldBeEmpty();
        stopped.Value.IsFinished.ShouldBeTrue();
    }

    // A parcel saga, sent and stored: its saga's id.
    private async Task<Guid> SendParcelAsync()
    {
        await _host.SendAsync(new ParcelSent(Guid.NewGuid(), "Main Street 1"));
        return await _host.WaitForAsync(
            context => context.Sagas.Where(saga => saga.SagaType == "parcel").Select(saga => saga.Id).SingleOrDefaultAsync(),
            id => id != Guid.Empty);
    }

    private Task<List<string>> ParcelEventsAsync()
        => _host.ReadAsync(context => context.OutboxMessages.AsNoTracking()
            .Where(message => message.Type.Contains(nameof(ParcelEvent)))
            .Select(message => message.Content)
            .ToListAsync());

    private async Task<T> AdministrationAsync<T>(Func<ISagaAdministration, Task<T>> act)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<ISagaAdministration>());
    }
}
