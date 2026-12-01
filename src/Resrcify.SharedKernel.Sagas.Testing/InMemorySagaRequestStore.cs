using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Testing;

/// <summary>
/// The harness' requests: what the saga waits for, with the expired ones it takes back during a message only removed
/// when the message is saved (as the database's would be).
/// </summary>
internal sealed class InMemorySagaRequestStore
{
    private readonly List<SagaPendingRequest> _requests = [];
    private readonly List<SagaPendingRequest> _taken = [];

    public IReadOnlyList<SagaPendingRequest> All => _requests;

    /// <summary>A store for one message.</summary>
    public ISagaRequestStore Begin()
    {
        _taken.Clear();
        return new MessageView(this);
    }

    /// <summary>The message was saved: the requests it took back go, the ones it sent come (or start again).</summary>
    public void Commit(IEnumerable<SagaPendingRequest> sent)
    {
        foreach (var request in _taken)
            _requests.Remove(request);
        _taken.Clear();
        foreach (var request in sent)
        {
            _requests.RemoveAll(existing => existing.Kind == request.Kind && existing.ItemKey == request.ItemKey);
            _requests.Add(request);
        }
    }

    /// <summary>The message wasn't saved: nothing it took back goes.</summary>
    public void Discard()
        => _taken.Clear();

    public bool Remove(string kind, string itemKey)
        => _requests.RemoveAll(request => request.Kind == kind && request.ItemKey == itemKey) > 0;

    private sealed class MessageView(InMemorySagaRequestStore store)
        : ISagaRequestStore
    {
        public Task<int> CountInFlightAsync(
            Guid sagaId,
            string kind,
            DateTime nowUtc,
            IReadOnlyCollection<string> exceptItemKeys,
            CancellationToken cancellationToken)
            => Task.FromResult(store._requests.Count(request =>
                request.Kind == kind &&
                request.DeadlineOnUtc > nowUtc &&
                !store._taken.Contains(request) &&
                !exceptItemKeys.Contains(request.ItemKey)));

        public Task<IReadOnlyList<string>> TakeExpiredAsync(
            Guid sagaId,
            string kind,
            DateTime nowUtc,
            int max,
            CancellationToken cancellationToken)
        {
            var expired = store._requests
                .Where(request => request.Kind == kind && request.DeadlineOnUtc <= nowUtc && !store._taken.Contains(request))
                .OrderBy(request => request.DeadlineOnUtc)
                .Take(max)
                .ToList();
            store._taken.AddRange(expired);
            return Task.FromResult<IReadOnlyList<string>>([.. expired.Select(request => request.ItemKey)]);
        }
    }
}
