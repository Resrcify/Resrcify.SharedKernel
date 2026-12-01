using System;
using System.Collections.Generic;
using Resrcify.SharedKernel.Abstractions.Mediator;

namespace Resrcify.SharedKernel.Abstractions.Sagas;

/// <summary>
/// A saga was stopped by an operator (<see cref="ISagaAdministration.StopAsync"/>). Published, through the mediator,
/// before the stop is saved: a handler records it in the service's own aggregates (found by <paramref name="Correlations"/>)
/// in the same DbContext without saving, so it is saved with the stop, and a domain event it raises goes out through the
/// outbox. A handler that throws fails the stop.
/// </summary>
/// <param name="SagaId">The saga's id.</param>
/// <param name="Saga">Its saga's name (as <c>AddSaga</c> registered it).</param>
/// <param name="State">The state it stopped in.</param>
/// <param name="Reason">Why (the operator's words).</param>
/// <param name="Correlations">Its correlation values (data property → value as text), e.g. <c>EventId</c>.</param>
public sealed record SagaStopped(
    Guid SagaId,
    string Saga,
    string State,
    string Reason,
    IReadOnlyDictionary<string, string> Correlations)
    : INotification;

/// <summary>
/// A stopped saga was resumed by an operator (<see cref="ISagaAdministration.ResumeAsync"/>); published and saved as
/// <see cref="SagaStopped"/> is.
/// </summary>
/// <param name="SagaId">The saga's id.</param>
/// <param name="Saga">Its saga's name.</param>
/// <param name="State">The state it goes on in (the one it stopped in).</param>
/// <param name="Reason">Why (the operator's words).</param>
/// <param name="Correlations">Its correlation values (data property → value as text).</param>
public sealed record SagaResumed(
    Guid SagaId,
    string Saga,
    string State,
    string Reason,
    IReadOnlyDictionary<string, string> Correlations)
    : INotification;
