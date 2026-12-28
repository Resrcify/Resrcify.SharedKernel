using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Mediator.UnitTests.Recorders;

namespace Resrcify.SharedKernel.Mediator.UnitTests.SampleBehaviors;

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

// Stand-ins for behaviors a module places among the standard ones (ModulePipelineTests): an app's game calls put a
// guest login after validation and a client version check inside the non-concurrent lock; its man-in-the-middle puts its
// logging and its per-call behaviors inside the unit of work.
internal sealed class GuestAuthBehavior<TRequest, TResponse>(CallLog log)
    : NamedBehavior<TRequest, TResponse>(log, "guest auth")
    where TRequest : notnull;

internal sealed class ClientVersionBehavior<TRequest, TResponse>(CallLog log)
    : NamedBehavior<TRequest, TResponse>(log, "client version")
    where TRequest : notnull;

internal sealed class InterceptBehavior<TRequest, TResponse>(CallLog log)
    : NamedBehavior<TRequest, TResponse>(log, "intercept")
    where TRequest : notnull;

internal sealed class FirstCallBehavior<TRequest, TResponse>(CallLog log)
    : NamedBehavior<TRequest, TResponse>(log, "first call")
    where TRequest : notnull;

internal sealed class SecondCallBehavior<TRequest, TResponse>(CallLog log)
    : NamedBehavior<TRequest, TResponse>(log, "second call")
    where TRequest : notnull;
