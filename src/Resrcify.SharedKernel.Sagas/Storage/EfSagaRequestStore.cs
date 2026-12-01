using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Storage;

/// <summary>The requests sagas wait for, in <typeparamref name="TDbContext"/>'s <c>SagaRequests</c>.</summary>
internal sealed class EfSagaRequestStore<TDbContext>(TDbContext context)
    : ISagaRequestStore
    where TDbContext : DbContext
{
    public Task<int> CountInFlightAsync(
        Guid sagaId,
        string kind,
        DateTime nowUtc,
        IReadOnlyCollection<string> exceptItemKeys,
        CancellationToken cancellationToken)
        => context.Set<SagaRequest>()
            .CountAsync(
                request => request.SagaId == sagaId &&
                    request.Kind == kind &&
                    request.DeadlineOnUtc > nowUtc &&
                    !exceptItemKeys.Contains(request.ItemKey),
                cancellationToken);

    // Removed through the change tracker, so they go in the saga's save (and come back if it fails).
    public async Task<IReadOnlyList<string>> TakeExpiredAsync(
        Guid sagaId,
        string kind,
        DateTime nowUtc,
        int max,
        CancellationToken cancellationToken)
    {
        // Those taken already in this message are removed in the change tracker only: not taken twice.
        var taken = context.ChangeTracker
            .Entries<SagaRequest>()
            .Where(entry => entry.State == EntityState.Deleted && entry.Entity.SagaId == sagaId && entry.Entity.Kind == kind)
            .Select(entry => entry.Entity.ItemKey)
            .ToList();
        var expired = await context.Set<SagaRequest>()
            .Where(request =>
                request.SagaId == sagaId &&
                request.Kind == kind &&
                request.DeadlineOnUtc <= nowUtc &&
                !taken.Contains(request.ItemKey))
            .OrderBy(request => request.DeadlineOnUtc)
            .Take(max)
            .ToListAsync(cancellationToken);
        context.RemoveRange(expired);
        return [.. expired.Select(request => request.ItemKey)];
    }
}
