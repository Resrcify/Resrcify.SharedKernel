using System;

namespace Resrcify.SharedKernel.Sagas.Data;

/// <summary>
/// A scheduled timeout: its outbox message's id (sent with the timeout, so one replaced or cancelled after it went out
/// is recognised and ignored) and when it is due.
/// </summary>
/// <param name="Id">The id of the outbox message that delivers the timeout.</param>
/// <param name="DueOnUtc">When it is due.</param>
public sealed record SagaTimeoutTicket(
    Guid Id,
    DateTime DueOnUtc);
