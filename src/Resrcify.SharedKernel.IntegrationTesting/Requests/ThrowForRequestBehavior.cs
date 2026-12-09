using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Mediator;

namespace Resrcify.SharedKernel.IntegrationTesting.Requests;

/// <summary>The request types made to throw (<c>ThrowFor</c>), each with what it throws.</summary>
internal sealed class ThrowingRequests
{
    private readonly ConcurrentDictionary<Type, Func<object, Exception>> _exceptions = new();

    public void Add<TRequest>(Func<TRequest, Exception> exception)
        where TRequest : notnull
        => _exceptions[typeof(TRequest)] = request => exception((TRequest)request);

    public Exception? For(object request)
        => _exceptions.TryGetValue(request.GetType(), out var exception)
            ? exception(request)
            : null;
}

/// <summary>Throws for a request made to throw, in place of its handler; passes every other one on.</summary>
internal sealed class ThrowForRequestBehavior<TRequest, TResponse>(ThrowingRequests throwing)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);
        return throwing.For(request) is { } exception
            ? Task.FromException<TResponse>(exception)
            : next(cancellationToken);
    }
}

/// <summary>The same for a request whose handler answers with a <see cref="ValueTask{TResult}"/>.</summary>
internal sealed class ThrowForValueTaskRequestBehavior<TRequest, TResponse>(ThrowingRequests throwing)
    : IValueTaskPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public ValueTask<TResponse> Handle(
        TRequest request,
        ValueTaskRequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);
        return throwing.For(request) is { } exception
            ? ValueTask.FromException<TResponse>(exception)
            : next(cancellationToken);
    }
}
