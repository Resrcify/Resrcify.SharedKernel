using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Sagas.Requests;

/// <summary>Hands a failed request of one kind to its reply handler, in the reply's DI scope.</summary>
internal delegate Task SagaFailureDispatch(
    IServiceProvider provider,
    SagaReplyAddress address,
    Error[] errors,
    CancellationToken cancellationToken);

/// <summary>The response type of each request kind, and where a failure of that kind goes.</summary>
internal sealed class SagaReplyKinds
{
    private readonly Dictionary<string, (Type Response, SagaFailureDispatch Dispatch)> _kinds = [with(StringComparer.Ordinal)];

    public void Add(string kind, Type responseType, SagaFailureDispatch dispatch)
    {
        if (_kinds.TryGetValue(kind, out var existing) && existing.Response != responseType)
            throw new InvalidOperationException(
                $"Request kind {kind} is answered with {existing.Response.Name}; it can't also be answered with {responseType.Name}.");
        _kinds[kind] = (responseType, dispatch);
    }

    public SagaFailureDispatch? FailureDispatchOf(string kind)
        => _kinds.TryGetValue(kind, out var entry) ? entry.Dispatch : null;
}
