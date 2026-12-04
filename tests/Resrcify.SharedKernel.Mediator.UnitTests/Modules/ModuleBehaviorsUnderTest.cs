using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Mediator;

namespace Resrcify.SharedKernel.Mediator.UnitTests.Modules;

/// <summary>A behavior that writes its name to the log, then runs the rest of the pipeline.</summary>
internal abstract class NamedBehavior<TRequest, TResponse>(
    CallLog log,
    string name)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        log.Add(name);
        return next(cancellationToken);
    }
}

internal sealed class HostBehavior<TRequest, TResponse>(CallLog log)
    : NamedBehavior<TRequest, TResponse>(log, "host")
    where TRequest : notnull;

internal sealed class SecondHostBehavior<TRequest, TResponse>(CallLog log)
    : NamedBehavior<TRequest, TResponse>(log, "second host")
    where TRequest : notnull;

internal sealed class OrdersBehavior<TRequest, TResponse>(CallLog log)
    : NamedBehavior<TRequest, TResponse>(log, "orders")
    where TRequest : notnull;

internal sealed class BillingBehavior<TRequest, TResponse>(CallLog log)
    : NamedBehavior<TRequest, TResponse>(log, "billing")
    where TRequest : notnull;
