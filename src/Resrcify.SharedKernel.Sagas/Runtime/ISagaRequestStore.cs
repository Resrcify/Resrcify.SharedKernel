using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>The requests a saga is waiting for (<c>SagaRequests</c>, or the test harness' list).</summary>
internal interface ISagaRequestStore
{
    /// <summary>The saga's requests of <paramref name="kind"/> still within their deadline, but those of <paramref name="exceptItemKeys"/>.</summary>
    Task<int> CountInFlightAsync(
        Guid sagaId,
        string kind,
        DateTime nowUtc,
        IReadOnlyCollection<string> exceptItemKeys,
        CancellationToken cancellationToken);

    /// <summary>
    /// The item keys of the saga's requests of <paramref name="kind"/> whose deadline has passed, oldest deadline first,
    /// at most <paramref name="max"/>; they are no longer waited for (removed, in the saga's save).
    /// </summary>
    Task<IReadOnlyList<string>> TakeExpiredAsync(
        Guid sagaId,
        string kind,
        DateTime nowUtc,
        int max,
        CancellationToken cancellationToken);
}
