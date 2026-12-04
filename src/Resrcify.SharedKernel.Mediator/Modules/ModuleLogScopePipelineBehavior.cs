using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Modules;

namespace Resrcify.SharedKernel.Mediator.Modules;

/// <summary>
/// In an app hosting modules, runs a request of a module inside a logging scope naming the module
/// (<see cref="ModuleTelemetry.LogProperty"/>), so every line its behaviors and its handler log carries it.
/// <c>AddMediator</c> registers it as the outermost behavior when the app's modules are registered before it.
/// </summary>
internal sealed class ModuleLogScopePipelineBehavior<TRequest, TResponse>(
    ModuleScope modules,
    ILogger<ModuleLogScopePipelineBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (modules.ModuleOf(typeof(TRequest)) is not { } module)
            return await next(cancellationToken);

        using (logger.BeginScope(new Dictionary<string, object?> { [ModuleTelemetry.LogProperty] = module.Name }))
            return await next(cancellationToken);
    }
}
