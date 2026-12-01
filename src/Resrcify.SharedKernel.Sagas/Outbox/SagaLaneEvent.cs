using System;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;

namespace Resrcify.SharedKernel.Sagas.Outbox;

/// <summary>
/// Puts the sagas' messages (<see cref="SagaMessagesDue"/>) in the outbox's <see cref="SagaMessagesDue.LaneName"/> lane:
/// the package's own registration, so a service's <c>OutboxLaneEvent</c> for the type moves it to another lane.
/// </summary>
internal sealed record SagaLaneEvent : IOutboxLaneEvent
{
    public string Lane => SagaMessagesDue.LaneName;

    public Type EventType => typeof(SagaMessagesDue);
}
