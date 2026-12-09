using System;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Abstractions.Resilience;
using Resrcify.SharedKernel.Mediator.Behaviors;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Mediator.Modules;

/// <summary>
/// <see cref="UnitOfWorkPipelineBehavior{TRequest, TResponse}"/> in an app hosting modules: it saves through the unit of
/// work of the module that owns the request when that module has its own database, else the app's single one.
/// <c>AddMediator</c> registers it in place of the standard one when the app's modules are registered before it.
/// </summary>
internal sealed class ModuleUnitOfWorkPipelineBehavior<TRequest, TResponse>
    : UnitOfWorkPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IBaseCommand
    where TResponse : IResultState<TResponse>
{
    public ModuleUnitOfWorkPipelineBehavior(
        IServiceProvider services,
        ModuleScope modules,
        ILoggerFactory loggers,
        UnitOfWorkPipelineOptions? options = null,
        ITransientFailureClassifier? transientFailures = null)
        : base(
            ModuleUnitOfWork.For<TRequest>(services, modules),
            loggers.CreateLogger<UnitOfWorkPipelineBehavior<TRequest, TResponse>>(),
            options,
            transientFailures)
    {
        // The standard behavior's log category, so a service's log filters see the same lines.
    }
}
