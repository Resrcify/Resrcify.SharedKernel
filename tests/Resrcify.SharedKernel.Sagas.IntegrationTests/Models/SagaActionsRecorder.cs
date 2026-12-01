using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Sagas;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Models;

/// <summary>
/// The service's side of a stop and a resume: records each as a shipment of its order (found by the saga's
/// correlation), in the stop's own DbContext without saving, so the tests see it saved with the stop. A reason of
/// <see cref="Fail"/> throws, to fail the stop.
/// </summary>
internal sealed class SagaActionsRecorder(TestDbContext context)
    : INotificationHandler<SagaStopped>,
    INotificationHandler<SagaResumed>
{
    public const string Fail = "fail in the service";

    public Task Handle(SagaStopped notification, CancellationToken cancellationToken)
        => Record(notification.Reason, notification.Correlations);

    public Task Handle(SagaResumed notification, CancellationToken cancellationToken)
        => Record(notification.Reason, notification.Correlations);

    // A saga stored by hand (no correlation) is stopped without a shipment.
    private Task Record(string reason, IReadOnlyDictionary<string, string> correlations)
    {
        if (reason == Fail)
            throw new InvalidOperationException("The service refused.");
        if (correlations.TryGetValue(nameof(OrderData.OrderId), out var orderId))
            context.Shipments.Add(new Shipment { Id = Guid.NewGuid(), OrderId = Guid.Parse(orderId) });
        return Task.CompletedTask;
    }
}
