using System;
using System.Collections.Generic;

namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>
/// One message's saga work, shared by the saga's Rebus handler and the storage through the message's DI scope: the
/// clock, the request store and each saga's changes until they are saved.
/// </summary>
internal sealed class SagaRuntime(
    TimeProvider time,
    ISagaRequestStore requests)
{
    private readonly Dictionary<Guid, SagaChanges> _changes = [];

    public TimeProvider Time => time;

    public ISagaRequestStore Requests => requests;

    /// <summary>The changes of <paramref name="sagaId"/> made while handling this message.</summary>
    public SagaChanges ChangesFor(Guid sagaId)
    {
        if (!_changes.TryGetValue(sagaId, out var changes))
            _changes[sagaId] = changes = new SagaChanges();
        return changes;
    }

    /// <summary>The saga's changes, handed to whoever saves them (once).</summary>
    public SagaChanges TakeChanges(Guid sagaId)
    {
        if (!_changes.Remove(sagaId, out var changes))
            return new SagaChanges();
        return changes;
    }
}
