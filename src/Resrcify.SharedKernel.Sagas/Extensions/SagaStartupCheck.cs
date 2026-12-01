using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.MessageBus.Configuration;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Extensions;

/// <summary>
/// Fails the host's start when the sagas can't run: the bus has no input queue (their replies and timeouts come back
/// there), or a state machine doesn't validate (each saga is resolved in a scope and its definition validated).
/// </summary>
internal sealed class SagaStartupCheck(
    IServiceProvider provider,
    MessageBusSettings settings,
    SagaTypeRegistry registry)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (settings.InputQueue is null)
            throw new InvalidOperationException(
                "The sagas need the bus' input queue (WithInputQueue): their replies and timeouts come back to it.");

        var problems = new List<string>();
        await using (var scope = provider.CreateAsyncScope())
            foreach (var saga in registry.All)
                problems.AddRange(ProblemsOf(scope.ServiceProvider, saga).Select(problem => $"{saga.Name}: {problem}"));
        if (problems.Count > 0)
            throw new InvalidOperationException("A saga's state machine is invalid: " + string.Join(" ", problems));
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;

    private static IReadOnlyList<string> ProblemsOf(IServiceProvider provider, SagaTypeInfo saga)
    {
        var instance = provider.GetRequiredService(saga.SagaType);
        var definition = saga.SagaType.GetMethod("Describe", BindingFlags.Public | BindingFlags.Instance)!.Invoke(instance, null)!;
        var validate = definition.GetType().GetMethod("Validate", BindingFlags.Public | BindingFlags.Instance)!;
        return (IReadOnlyList<string>)validate.Invoke(definition, null)!;
    }
}
