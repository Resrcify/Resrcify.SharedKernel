using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Resrcify.SharedKernel.Abstractions.Mediator;

namespace Resrcify.SharedKernel.IntegrationTesting.Requests;

/// <summary>
/// A test host's mediator pipeline, seen and steered by the test: what it handled (<see cref="RecordHandledRequests"/>)
/// and a request made to throw (<see cref="ThrowFor{TRequest}(IServiceCollection, Exception)"/>). Call them from the
/// fixture's <c>ConfigureTestServices</c>, after the service's own registrations: the container's first pipeline
/// behavior is the outermost, its last the innermost.
/// </summary>
public static class RequestPipelineServiceCollectionExtensions
{
    /// <summary>
    /// Records what the host's mediator handles in <paramref name="handled"/>: outside every other behavior by default,
    /// so a command is recorded once its unit of work has committed; right around the handler with
    /// <see cref="HandledRequestsPosition.Innermost"/>. Requests whose handler answers with a <c>ValueTask</c> are
    /// recorded too.
    /// </summary>
    /// <example>
    /// <code>
    /// public HandledRequests Handled { get; } = new();
    ///
    /// protected override void ConfigureTestServices(IServiceCollection services)
    ///     =&gt; services.RecordHandledRequests(Handled);
    ///
    /// // In a test: the event's command finished, so its effect (or the lack of one) can be read.
    /// await host.Handled.WaitForAsync&lt;RenameProductCommand&gt;(command =&gt; command.ProductId == productId);
    /// </code>
    /// </example>
    public static IServiceCollection RecordHandledRequests(
        this IServiceCollection services,
        HandledRequests handled,
        HandledRequestsPosition position = HandledRequestsPosition.Outermost)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(handled);
        services.AddSingleton(handled);
        services.AddBehavior(typeof(IPipelineBehavior<,>), typeof(RecordHandledRequestBehavior<,>), position);
        services.AddBehavior(typeof(IValueTaskPipelineBehavior<,>), typeof(RecordHandledValueTaskRequestBehavior<,>), position);
        return services;
    }

    /// <summary>
    /// Makes every <typeparamref name="TRequest"/> the host's mediator handles throw <paramref name="exception"/>, as if
    /// its handler had: from inside every other behavior, so the service's own behaviors (its unit of work, its logging,
    /// its exception handling) meet it as they would a failing handler. The handler isn't called.
    /// </summary>
    /// <example>
    /// <code>
    /// services.ThrowFor&lt;GetPricesQuery&gt;(new TimeoutException("The database didn't answer."));
    /// </code>
    /// </example>
    public static IServiceCollection ThrowFor<TRequest>(
        this IServiceCollection services,
        Exception exception)
        where TRequest : notnull
    {
        ArgumentNullException.ThrowIfNull(exception);
        return services.ThrowFor<TRequest>(_ => exception);
    }

    /// <summary>
    /// Makes every <typeparamref name="TRequest"/> the host's mediator handles throw what <paramref name="exception"/>
    /// makes of it, as if its handler had (see <see cref="ThrowFor{TRequest}(IServiceCollection, Exception)"/>).
    /// </summary>
    public static IServiceCollection ThrowFor<TRequest>(
        this IServiceCollection services,
        Func<TRequest, Exception> exception)
        where TRequest : notnull
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(exception);
        var throwing = services
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<ThrowingRequests>()
            .FirstOrDefault();
        if (throwing is null)
        {
            throwing = new ThrowingRequests();
            services.AddSingleton(throwing);
            services.AddBehavior(typeof(IPipelineBehavior<,>), typeof(ThrowForRequestBehavior<,>), HandledRequestsPosition.Innermost);
            services.AddBehavior(typeof(IValueTaskPipelineBehavior<,>), typeof(ThrowForValueTaskRequestBehavior<,>), HandledRequestsPosition.Innermost);
        }

        throwing.Add(exception);
        return services;
    }

    private static void AddBehavior(
        this IServiceCollection services,
        Type behaviorInterface,
        Type behavior,
        HandledRequestsPosition position)
    {
        var descriptor = ServiceDescriptor.Transient(behaviorInterface, behavior);
        if (position == HandledRequestsPosition.Innermost)
        {
            services.Add(descriptor);
            return;
        }

        var first = services
            .Select((registered, index) => (registered, index))
            .FirstOrDefault(entry => IsBehavior(entry.registered.ServiceType, behaviorInterface));
        if (first.registered is null)
            services.Add(descriptor);
        else
            services.Insert(first.index, descriptor);
    }

    // The open interface, or a behavior registered for one request type.
    private static bool IsBehavior(
        Type serviceType,
        Type behaviorInterface)
        => serviceType == behaviorInterface
            || serviceType.IsGenericType && serviceType.GetGenericTypeDefinition() == behaviorInterface;
}
