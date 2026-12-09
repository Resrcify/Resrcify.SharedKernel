using System;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Mediator;

namespace Resrcify.SharedKernel.IntegrationTesting.Requests;

/// <summary>Records each request in <see cref="HandledRequests"/> as it enters and as it finishes.</summary>
internal sealed class RecordHandledRequestBehavior<TRequest, TResponse>(HandledRequests handled)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);
        handled.Entered(request);
        TResponse response;
        try
        {
            response = await next(cancellationToken);
        }
        catch (Exception exception)
        {
            handled.Left(request, response: null, exception);
            throw;
        }

        handled.Left(request, response, exception: null);
        return response;
    }
}

/// <summary>The same recorder for a request whose handler answers with a <see cref="ValueTask{TResult}"/>.</summary>
internal sealed class RecordHandledValueTaskRequestBehavior<TRequest, TResponse>(HandledRequests handled)
    : IValueTaskPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async ValueTask<TResponse> Handle(
        TRequest request,
        ValueTaskRequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);
        handled.Entered(request);
        TResponse response;
        try
        {
            response = await next(cancellationToken);
        }
        catch (Exception exception)
        {
            handled.Left(request, response: null, exception);
            throw;
        }

        handled.Left(request, response, exception: null);
        return response;
    }
}
