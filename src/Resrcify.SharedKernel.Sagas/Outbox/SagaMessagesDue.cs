using System;
using System.Collections.Generic;
using Resrcify.SharedKernel.Abstractions.DomainDrivenDesign;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Outbox;

/// <summary>
/// The outbox message a saga's save writes: the messages it sends (one per handled message), or one timeout (due at its
/// <c>NextAttemptOnUtc</c>). Its handler sends them once the save has committed. Processed in the outbox's
/// <see cref="LaneName"/> lane.
/// </summary>
/// <param name="Id">The outbox message's id (a timeout's ticket).</param>
/// <param name="Saga">The saga's name.</param>
/// <param name="SagaId">The saga's id.</param>
/// <param name="Messages">The messages, in the order sent.</param>
public sealed record SagaMessagesDue(
    Guid Id,
    string Saga,
    Guid SagaId,
    IReadOnlyList<SagaMessagesDue.Message> Messages)
    : IDomainEvent
{
    /// <summary>The outbox lane the sagas' messages are processed in, apart from the service's other outbox messages.</summary>
    public const string LaneName = "sagas";

    /// <summary>
    /// One message: how it goes out, its CLR type (its full name and assembly), its body in the bus' JSON, its headers,
    /// and its class name, which finds the type again when a release moved it to another namespace or assembly (a class
    /// renamed is a new message, as on the bus).
    /// </summary>
    public sealed record Message(
        SagaDelivery Delivery,
        string Type,
        string Body,
        IReadOnlyDictionary<string, string> Headers,
        string? Name = null);
}
