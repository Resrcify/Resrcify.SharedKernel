using System;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Abstractions.Resilience;
using Resrcify.SharedKernel.Mediator.Behaviors;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Mediator.Modules;

/// <summary>
/// <see cref="TransactionPipelineBehavior{TRequest, TResponse}"/> in an app hosting modules: the transaction is the one of
/// the unit of work of the module that owns the request when that module has its own database, else the app's single
/// one. <c>AddMediator</c> registers it in place of the standard one when the app's modules are registered before it.
/// </summary>
internal sealed class ModuleTransactionPipelineBehavior<TRequest, TResponse>
    : TransactionPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, ITransactionalCommand
    where TResponse : IResultState<TResponse>
{
    public ModuleTransactionPipelineBehavior(
        IServiceProvider services,
        ModuleScope modules,
        ILoggerFactory loggers,
        ITransientFailureClassifier? transientFailures = null)
        : base(
            ModuleUnitOfWork.For<TRequest>(services, modules),
            loggers.CreateLogger<TransactionPipelineBehavior<TRequest, TResponse>>(),
            transientFailures)
    {
        // The standard behavior's log category, so a service's log filters see the same lines.
    }
}
