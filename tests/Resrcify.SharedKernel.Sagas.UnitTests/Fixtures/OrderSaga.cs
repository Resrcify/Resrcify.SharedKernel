using System;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Fixtures;

internal enum OrderState
{
    None,
    Placed,
    Paid,
    Shipped,
    Cancelled,
}

internal sealed class OrderData : SagaData<OrderState>
{
    public Guid OrderId { get; set; }

    public int Reminders { get; set; }

    public decimal Paid { get; set; }
}

internal sealed record OrderPlaced(Guid OrderId, DateTime PayBy);

internal sealed record PaymentReceived(Guid OrderId, decimal Amount);

internal sealed record OrderShipped(Guid OrderId);

internal sealed record CancelOrder(Guid OrderId);

internal sealed record PaymentDue(Guid OrderId);

internal sealed record Remind(Guid OrderId);

internal sealed record AskForStock(string Sku);

internal sealed record Pump(int Round = 0);

/// <summary>
/// An order: placed (a payment timeout and a reminder), paid in full or in parts (an action decides), shipped and
/// finished, or cancelled. Covers every rule kind the dispatcher has.
/// </summary>
internal sealed class OrderSaga : StateMachineSaga<OrderData, OrderState>
{
    public const string StockKind = "stock";

    protected override void Define(SagaDefinition<OrderData, OrderState> saga)
    {
        saga.Correlate<OrderPlaced>(message => message.OrderId, data => data.OrderId);
        saga.Correlate<PaymentReceived>(message => message.OrderId, data => data.OrderId);
        saga.Correlate<OrderShipped>(message => message.OrderId, data => data.OrderId);
        saga.Correlate<CancelOrder>(message => message.OrderId, data => data.OrderId);

        saga.Initially(
            saga.When<OrderPlaced>()
                .Then((context, message) =>
                {
                    context.Schedule(new PaymentDue(message.OrderId), message.PayBy);
                    context.Schedule(new Remind(message.OrderId), TimeSpan.FromHours(1));
                })
                .TransitionTo(OrderState.Placed));

        saga.During(OrderState.Placed,
            saga.When<OrderPlaced>().Ignore(),
            saga.When<Remind>()
                .Then((context, _) =>
                {
                    context.Data.Reminders++;
                    context.Schedule(new Remind(context.Data.OrderId), TimeSpan.FromHours(1));
                }),
            saga.When<PaymentReceived>()
                .Then((context, message) =>
                {
                    context.Data.Paid += message.Amount;
                    if (context.Data.Paid >= 100)
                    {
                        context.Unschedule<PaymentDue>();
                        context.Unschedule<Remind>();
                        context.TransitionTo(OrderState.Paid);
                    }
                })
                .MayTransitionTo(OrderState.Paid),
            saga.When<PaymentDue>()
                .Then((context, _) => context.Send(new CancelOrder(context.Data.OrderId)))
                .TransitionTo(OrderState.Cancelled)
                .Finish());

        saga.During(OrderState.Paid,
            saga.When<Pump>()
                .Then(async (context, _, cancellationToken) =>
                {
                    foreach (var sku in await context.TakeExpiredAsync(StockKind, cancellationToken: cancellationToken))
                        context.Request(StockKind, sku, new AskForStock(sku), TimeSpan.FromMinutes(5));
                    var free = await context.FreeSlotsAsync(StockKind, 2, cancellationToken);
                    for (var i = 0; i < free; i++)
                        context.Request(StockKind, $"sku-{context.Data.Reminders++}", new AskForStock("new"), TimeSpan.FromMinutes(5));
                }),
            saga.When<OrderShipped>()
                .Then((context, message) => context.Publish(message))
                .TransitionTo(OrderState.Shipped)
                .Finish());

        saga.DuringAny(
            saga.When<CancelOrder>()
                .TransitionTo(OrderState.Cancelled)
                .Finish());
    }
}

/// <summary>A saga whose action moves it to a state its rule doesn't declare.</summary>
internal sealed class UndeclaredTransitionSaga : StateMachineSaga<OrderData, OrderState>
{
    protected override void Define(SagaDefinition<OrderData, OrderState> saga)
    {
        saga.Correlate<OrderPlaced>(message => message.OrderId, data => data.OrderId);
        saga.Initially(
            saga.When<OrderPlaced>()
                .Then((context, _) => context.TransitionTo(OrderState.Shipped))
                .MayTransitionTo(OrderState.Paid));
        saga.During(OrderState.Paid,
            saga.When<CancelOrder>().TransitionTo(OrderState.Cancelled).Finish());
    }
}
