using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.Sagas.Testing;
using Resrcify.SharedKernel.Sagas.UnitTests.Fixtures;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Runtime;

public sealed class SagaDispatcherTests
{
    private static readonly Guid OrderId = Guid.Parse("7d0f2c0e-5f7b-4f61-9a36-0c4c1a3b9e11");

    private readonly SagaTestHarness<OrderSaga, OrderData, OrderState> _harness = new(new OrderSaga(), name: "order");

    private DateTime Now => _harness.Time.GetUtcNow().UtcDateTime;

    [Fact]
    public async Task HandleAsync_StartsTheSaga_WithTheCorrelationValueOfItsStartingMessage()
    {
        var outcome = await PlaceAsync();

        outcome.ShouldBe("handled");
        _harness.State.ShouldBe(OrderState.Placed);
        _harness.Data!.OrderId.ShouldBe(OrderId);
        _harness.StateEnteredOnUtc.ShouldBe(Now);
        _harness.Transitions.ShouldHaveSingleItem().ShouldBe(new SagaTransitionRecord(null, "Placed", "OrderPlaced", false, Now));
    }

    [Fact]
    public async Task HandleAsync_StartsNothing_WhenTheFirstMessageDoesNotStartTheSaga()
    {
        var outcome = await _harness.HandleAsync(
            new PaymentReceived(OrderId, 10),
            cancellationToken: TestContext.Current.CancellationToken);

        outcome.ShouldBe("unexpected");
        _harness.Data.ShouldBeNull();
    }

    [Fact]
    public async Task HandleAsync_IgnoresAMessageItsStateIgnores_AndSavesNothing()
    {
        await PlaceAsync();

        (await PlaceAsync()).ShouldBe("ignored");
        _harness.Transitions.Count.ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_LeavesTheDataAsItWas_WhenNoRuleNamesTheMessage()
    {
        await PlaceAsync();

        (await _harness.HandleAsync(
            new OrderShipped(OrderId),
            cancellationToken: TestContext.Current.CancellationToken)).ShouldBe("unexpected");
        _harness.State.ShouldBe(OrderState.Placed);
    }

    [Fact]
    public async Task HandleAsync_MovesOnlyWhereAnActionSays_WhenTheRuleMayTransition()
    {
        await PlaceAsync();

        await _harness.HandleAsync(new PaymentReceived(OrderId, 60), cancellationToken: TestContext.Current.CancellationToken);
        _harness.State.ShouldBe(OrderState.Placed);
        _harness.Data!.Paid.ShouldBe(60);

        await _harness.HandleAsync(new PaymentReceived(OrderId, 40), cancellationToken: TestContext.Current.CancellationToken);
        _harness.State.ShouldBe(OrderState.Paid);
        _harness.Transitions[^1].ShouldBe(new SagaTransitionRecord("Placed", "Paid", "PaymentReceived", false, Now));
    }

    [Fact]
    public async Task HandleAsync_Throws_WhenAnActionMovesToAStateItsRuleDoesNotDeclare()
    {
        var harness = new SagaTestHarness<UndeclaredTransitionSaga, OrderData, OrderState>(new UndeclaredTransitionSaga());

        await Should.ThrowAsync<InvalidOperationException>(() => harness.HandleAsync(new OrderPlaced(OrderId, DateTime.UtcNow)));
        harness.Data.ShouldBeNull();
    }

    [Fact]
    public async Task HandleAsync_AppliesADuringAnyRule_InAStateThatDoesNotNameTheMessage()
    {
        await PlaceAsync();

        await _harness.HandleAsync(new CancelOrder(OrderId), cancellationToken: TestContext.Current.CancellationToken);

        _harness.State.ShouldBe(OrderState.Cancelled);
        _harness.IsFinished.ShouldBeTrue();
    }

    [Fact]
    public async Task HandleAsync_IgnoresEverything_OnceTheSagaFinished()
    {
        await PlaceAsync();
        await _harness.HandleAsync(new CancelOrder(OrderId), cancellationToken: TestContext.Current.CancellationToken);

        (await _harness.HandleAsync(
            new PaymentReceived(OrderId, 100),
            cancellationToken: TestContext.Current.CancellationToken)).ShouldBe("finished");
        _harness.State.ShouldBe(OrderState.Cancelled);
    }

    [Fact]
    public async Task Finish_CancelsTheTimeoutsTheSagaWaitedFor()
    {
        await PlaceAsync();
        _harness.Timeouts.Count.ShouldBe(2);

        await _harness.HandleAsync(new CancelOrder(OrderId), cancellationToken: TestContext.Current.CancellationToken);

        _harness.Timeouts.ShouldBeEmpty();
        _harness.TimeoutTickets.ShouldBeEmpty();
    }

    [Fact]
    public async Task Schedule_DeliversTheTimeoutWhenDue_AndAScheduleAgainReplacesIt()
    {
        await PlaceAsync(payBy: TimeSpan.FromDays(3));

        await _harness.AdvanceAsync(TimeSpan.FromHours(2.5), TestContext.Current.CancellationToken);

        // Remind was due after 1 h and scheduled itself again each time: delivered twice, one pending.
        _harness.Data!.Reminders.ShouldBe(2);
        _harness.Timeouts.Count(timeout => timeout.Name == nameof(Remind)).ShouldBe(1);
        _harness.Timeouts.Single(timeout => timeout.Name == nameof(Remind)).DueOnUtc
            .ShouldBe(_harness.Time.GetUtcNow().UtcDateTime.AddHours(0.5));
    }

    [Fact]
    public async Task Schedule_FinishesTheSaga_WhenThePaymentTimeoutComesDue()
    {
        var due = Now.AddHours(1.5);
        await PlaceAsync(payBy: TimeSpan.FromHours(1.5));

        await _harness.AdvanceAsync(TimeSpan.FromHours(2), TestContext.Current.CancellationToken);

        _harness.State.ShouldBe(OrderState.Cancelled);
        _harness.IsFinished.ShouldBeTrue();
        _harness.SentOf<CancelOrder>().ShouldHaveSingleItem().OrderId.ShouldBe(OrderId);
        // Delivered at its due time, not at the end of the advance.
        _harness.Transitions[^1].ShouldBe(new SagaTransitionRecord("Placed", "Cancelled", "PaymentDue", true, due));
    }

    [Fact]
    public async Task Unschedule_KeepsATimeoutFromComing()
    {
        await PlaceAsync(payBy: TimeSpan.FromHours(1.5));
        await _harness.HandleAsync(new PaymentReceived(OrderId, 100), cancellationToken: TestContext.Current.CancellationToken);

        await _harness.AdvanceAsync(TimeSpan.FromDays(1), TestContext.Current.CancellationToken);

        _harness.State.ShouldBe(OrderState.Paid);
        _harness.Timeouts.ShouldBeEmpty();
    }

    [Fact]
    public async Task HandleAsync_IgnoresATimeoutWhoseTicketIsNoLongerTheOneScheduled()
    {
        await PlaceAsync();
        var first = _harness.Timeouts.Single(timeout => timeout.Name == nameof(Remind));
        await _harness.AdvanceAsync(TimeSpan.FromHours(1), TestContext.Current.CancellationToken);

        // The first Remind came again (a redelivery, or one cancelled after it went out): its ticket was used up.
        var outcome = await _harness.HandleAsync(new Remind(OrderId), first.Delivery.Headers, TestContext.Current.CancellationToken);

        outcome.ShouldBe("stale_timeout");
        _harness.Data!.Reminders.ShouldBe(1);
    }

    [Fact]
    public async Task Schedule_CarriesTheSagaAndTheTicket_OnTheTimeout()
    {
        await PlaceAsync();

        var remind = _harness.Timeouts.Single(timeout => timeout.Name == nameof(Remind));

        remind.Delivery.Delivery.ShouldBe(SagaDelivery.SendLocal);
        remind.Delivery.Headers[SagaHeaders.SagaId].ShouldBe(_harness.SagaId.ToString("D"));
        remind.Delivery.Headers[SagaHeaders.TimeoutTicket].ShouldBe(remind.Ticket.ToString("D"));
        _harness.TimeoutTickets[nameof(Remind)].Id.ShouldBe(remind.Ticket);
    }

    [Fact]
    public async Task Request_KeepsAtMostTheCapInFlight_AndHandsBackTheExpired()
    {
        await PayAsync();

        await _harness.HandleAsync(new Pump(), cancellationToken: TestContext.Current.CancellationToken);
        _harness.Requests.Select(request => request.ItemKey).ShouldBe(["sku-0", "sku-1"]);
        await _harness.HandleAsync(new Pump(), cancellationToken: TestContext.Current.CancellationToken);
        _harness.SentOf<AskForStock>().Count.ShouldBe(2);

        // One answered, the other's deadline passes: the next pump asks the expired again and fills the free slot.
        _harness.Answer(OrderSaga.StockKind, "sku-0").ShouldBeTrue();
        await _harness.AdvanceAsync(TimeSpan.FromMinutes(6), TestContext.Current.CancellationToken);
        await _harness.HandleAsync(new Pump(), cancellationToken: TestContext.Current.CancellationToken);

        _harness.Requests.Select(request => request.ItemKey).Order().ShouldBe(["sku-1", "sku-2"]);
        _harness.SentOf<AskForStock>().Select(request => request.Sku).ShouldBe(["new", "new", "sku-1", "new"]);
    }

    [Fact]
    public async Task Request_SendsTheScatterHeaders_WithTheRequestsDeadline()
    {
        await PayAsync();

        await _harness.HandleAsync(new Pump(), cancellationToken: TestContext.Current.CancellationToken);

        var headers = _harness.Sent.First(send => send.Message is AskForStock).Headers;
        headers["resrcify-scatter-batch-id"].ShouldBe(_harness.SagaId.ToString("D"));
        // The item key with the ask's ticket, which the waiting request holds: the reply names the ask it answers.
        var ticket = _harness.Requests.Single(request => request.ItemKey == "sku-0").Ticket;
        ticket.ShouldNotBe(Guid.Empty);
        headers["resrcify-scatter-item-key"].ShouldBe($"sku-0#{ticket:N}");
        headers["resrcify-scatter-kind"].ShouldBe(OrderSaga.StockKind);
        headers["rbs2-time-to-be-received"].ShouldBe("00:05:00");
    }

    [Fact]
    public async Task Publish_GoesOutAsAnEvent()
    {
        await PayAsync();

        await _harness.HandleAsync(new OrderShipped(OrderId), cancellationToken: TestContext.Current.CancellationToken);

        _harness.Sent[^1].ShouldBe(new SagaSend(SagaDelivery.Publish, new OrderShipped(OrderId), new Dictionary<string, string>()), SendComparer.Instance);
        _harness.IsFinished.ShouldBeTrue();
    }

    [Fact]
    public async Task Schedule_AtALocalTime_IsDueAtThatMomentInUtc()
    {
        var local = Now.AddHours(5).ToLocalTime();

        await _harness.HandleAsync(new OrderPlaced(OrderId, local), cancellationToken: TestContext.Current.CancellationToken);

        var due = _harness.Timeouts.Single(timeout => timeout.Delivery.Message is PaymentDue).DueOnUtc;
        due.ShouldBe(Now.AddHours(5));
        due.Kind.ShouldBe(DateTimeKind.Utc);
    }

    private Task<string> PlaceAsync(TimeSpan? payBy = null)
        => _harness.HandleAsync(new OrderPlaced(OrderId, Now + (payBy ?? TimeSpan.FromDays(1))));

    private async Task PayAsync()
    {
        await PlaceAsync();
        await _harness.HandleAsync(new PaymentReceived(OrderId, 100));
    }

    private sealed class SendComparer : IEqualityComparer<SagaSend>
    {
        public static SendComparer Instance { get; } = new();

        public bool Equals(SagaSend? x, SagaSend? y)
            => x is not null && y is not null &&
                x.Delivery == y.Delivery &&
                Equals(x.Message, y.Message) &&
                x.Headers.Count == y.Headers.Count;

        public int GetHashCode(SagaSend obj)
            => obj.Delivery.GetHashCode();
    }
}
