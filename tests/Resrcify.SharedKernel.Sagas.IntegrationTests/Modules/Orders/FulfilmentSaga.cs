using System;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders;

internal enum FulfilmentState
{
    None,
    Picking,
    Done,
}

internal sealed class Fulfilment
    : SagaData<FulfilmentState>
{
    public Guid OrderId { get; set; }
}

internal sealed record StartFulfilment(Guid OrderId);

internal sealed record FulfilmentPicked(Guid OrderId);

/// <summary>The Orders module's saga: stored in the module's database, in its schema.</summary>
internal sealed class FulfilmentSaga
    : StateMachineSaga<Fulfilment, FulfilmentState>
{
    protected override void Define(SagaDefinition<Fulfilment, FulfilmentState> saga)
    {
        saga.Correlate<StartFulfilment>(message => message.OrderId, data => data.OrderId);
        saga.Correlate<FulfilmentPicked>(message => message.OrderId, data => data.OrderId);

        saga.Initially(
            saga.When<StartFulfilment>()
                .Then((context, message) => context.Data.OrderId = message.OrderId)
                .TransitionTo(FulfilmentState.Picking));

        saga.During(FulfilmentState.Picking,
            saga.When<FulfilmentPicked>()
                .TransitionTo(FulfilmentState.Done)
                .Finish());
    }
}
