using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.Requests;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Models;

internal enum OrderState
{
    None,
    Placed,
    Paid,
    Cancelled,
}

internal sealed class OrderData : SagaData<OrderState>
{
    public Guid OrderId { get; set; }

    public decimal Paid { get; set; }

    public bool Reserved { get; set; }

    public int Changes { get; set; }
}

internal sealed record OrderPlaced(Guid OrderId, DateTime PayBy);

internal sealed record ReserveStock(Guid OrderId);

internal sealed record PaymentReceived(Guid OrderId, decimal Amount);

internal sealed record PaymentDue(Guid OrderId);

internal sealed record CheckStock(Guid OrderId, string Sku);

internal sealed record CancelOrder(Guid OrderId);

/// <summary>Changes the order; its first delivery finds the saga changed meanwhile (<see cref="ConflictOnce"/>).</summary>
internal sealed record ChangeOrder(Guid OrderId);

/// <summary>Makes the first <see cref="ChangeOrder"/> conflict: the saga's row changes before its save.</summary>
internal sealed class ConflictOnce
{
    private int _left = 1;

    public bool TryTake()
        => Interlocked.Exchange(ref _left, 0) == 1;
}

/// <summary>Holds the order: its handler waits for <see cref="HoldGate"/>, so a test can send another message meanwhile.</summary>
internal sealed record HoldOrder(Guid OrderId);

/// <summary>Where a <see cref="HoldOrder"/> handler is: entered, and waiting to be let go.</summary>
internal sealed class HoldGate
{
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource LetGo { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

/// <summary>A request a SharedKernel responder (a rate-limited queue in the test host) answers.</summary>
internal sealed record AskForStock(string Sku);

internal sealed record StockLevel(string Sku, int Level);

/// <summary>
/// An order on the real pipeline: its start writes a shipment through the message's DbContext, sends itself a message
/// (through the outbox) and schedules a payment timeout; paid, it asks a responder for stock.
/// </summary>
internal sealed class OrderSaga(TestDbContext context, ConflictOnce conflict, HoldGate hold)
    : StateMachineSaga<OrderData, OrderState>
{
    public const string StockKind = "stock";

    protected override void Define(SagaDefinition<OrderData, OrderState> saga)
    {
        saga.Correlate<OrderPlaced>(message => message.OrderId, data => data.OrderId);
        saga.Correlate<PaymentReceived>(message => message.OrderId, data => data.OrderId);
        saga.Correlate<CheckStock>(message => message.OrderId, data => data.OrderId);
        saga.Correlate<CancelOrder>(message => message.OrderId, data => data.OrderId);
        saga.Correlate<ChangeOrder>(message => message.OrderId, data => data.OrderId);
        saga.Correlate<HoldOrder>(message => message.OrderId, data => data.OrderId);

        saga.Initially(
            saga.When<OrderPlaced>()
                .Then((order, message) =>
                {
                    context.Shipments.Add(new Shipment { Id = Guid.NewGuid(), OrderId = message.OrderId });
                    order.Schedule(new PaymentDue(message.OrderId), message.PayBy);
                    order.SendLocal(new ReserveStock(message.OrderId));
                })
                .TransitionTo(OrderState.Placed));

        saga.During(OrderState.Placed,
            saga.When<OrderPlaced>().Ignore(),
            saga.When<ReserveStock>().Then((order, _) => order.Data.Reserved = true),
            saga.When<HoldOrder>().Then(async (order, _, cancellationToken) =>
            {
                hold.Entered.TrySetResult();
                await hold.LetGo.Task.WaitAsync(cancellationToken);
                order.Data.Changes++;
            }),
            saga.When<ChangeOrder>().Then((order, _) =>
            {
                // Another message's save, landing first: the saga's revision moves on under this one.
                if (conflict.TryTake())
                    context.Sagas
                        .Where(stored => stored.Id == order.SagaId)
                        .ExecuteUpdate(stored => stored.SetProperty(row => row.Revision, row => row.Revision + 1));
                order.Data.Changes++;
            }),
            saga.When<PaymentReceived>()
                .Then((order, message) =>
                {
                    order.Data.Paid += message.Amount;
                    if (order.Data.Paid < 100)
                        return;
                    order.Unschedule<PaymentDue>();
                    order.TransitionTo(OrderState.Paid);
                })
                .MayTransitionTo(OrderState.Paid),
            saga.When<PaymentDue>().TransitionTo(OrderState.Cancelled).Finish());

        saga.During(OrderState.Paid,
            saga.When<CheckStock>()
                .Then((order, message) => order.Request(StockKind, message.Sku, new AskForStock(message.Sku), TimeSpan.FromMinutes(1))));

        saga.DuringAny(
            saga.When<CancelOrder>().TransitionTo(OrderState.Cancelled).Finish());
    }
}

/// <summary>Answers a stock request; a sku named "missing" is not found (a failure the responder answers).</summary>
internal sealed class StockResponder
    : IRequestResponder<AskForStock, StockLevel>
{
    public Task<Result<StockLevel>> HandleAsync(AskForStock request, CancellationToken cancellationToken = default)
        => Task.FromResult(request.Sku == "missing"
            ? Result.Failure<StockLevel>(Error.NotFound("Stock.Missing", $"No stock of {request.Sku}."))
            : Result.Success(new StockLevel(request.Sku, request.Sku.Length)));
}

/// <summary>Writes every reply it gets, so a test can read what came back.</summary>
internal sealed class StockReplyHandler(TestDbContext context)
    : ISagaReplyHandler<StockLevel>
{
    public Task HandleAsync(SagaReply<StockLevel> reply, CancellationToken cancellationToken)
    {
        context.StockReadings.Add(new StockReading
        {
            Id = Guid.NewGuid(),
            SagaId = reply.SagaId,
            Sku = reply.ItemKey,
            Level = reply.Result.IsSuccess ? reply.Result.Value.Level : null,
            Error = reply.Result.IsFailure ? reply.Result.Errors[0].Code : null,
            Late = reply.IsLate,
        });
        return Task.CompletedTask;
    }
}
