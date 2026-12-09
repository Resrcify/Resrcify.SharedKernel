using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Web.Endpoints;

/// <summary>
/// The jobs the job-run endpoint (<c>MapJobRuns</c>) runs, each one of the service's <typeparamref name="TJob"/> values
/// and the command it sends: the command the scheduled job sends, so a run asked for goes through the same pipeline as a
/// scheduled one (its non-concurrent lock included). One job, one command.
/// </summary>
/// <typeparam name="TRequest">The endpoint's request body, which a command may be made from.</typeparam>
/// <typeparam name="TJob">The service's enum of jobs.</typeparam>
public sealed class RunnableJobs<TRequest, TJob>
    where TRequest : class
    where TJob : struct, Enum
{
    private readonly Dictionary<TJob, Func<ISender, TRequest, IServiceProvider, CancellationToken, Task<Result>>> _jobs = [];

    private readonly List<TJob> _order = [];

    /// <summary>The jobs, in the order they were added.</summary>
    public IReadOnlyList<TJob> Jobs
        => _order;

    /// <summary>Runs <paramref name="job"/> by sending a new <typeparamref name="TCommand"/>.</summary>
    /// <param name="job">The job, as the request names it.</param>
    public RunnableJobs<TRequest, TJob> Add<TCommand>(TJob job)
        where TCommand : IRequest<Result>, new()
        => Add(job, (sender, _, _, cancellationToken) => sender.Send(new TCommand(), cancellationToken));

    /// <summary>
    /// Runs <paramref name="job"/> by sending the <typeparamref name="TCommand"/> <paramref name="createCommand"/> makes from
    /// the request's body (a date it names, say).
    /// </summary>
    /// <param name="job">The job, as the request names it.</param>
    /// <param name="createCommand">Makes the command from the request.</param>
    public RunnableJobs<TRequest, TJob> Add<TCommand>(
        TJob job,
        Func<TRequest, TCommand> createCommand)
        where TCommand : IRequest<Result>
    {
        ArgumentNullException.ThrowIfNull(createCommand);
        return Add(job, (sender, request, _, cancellationToken) => sender.Send(createCommand(request), cancellationToken));
    }

    /// <summary>
    /// Runs <paramref name="job"/> by sending the <typeparamref name="TCommand"/> <paramref name="createCommand"/> makes from
    /// the request's body and its services (a clock, a repository).
    /// </summary>
    /// <param name="job">The job, as the request names it.</param>
    /// <param name="createCommand">Makes the command from the request and the request's services.</param>
    public RunnableJobs<TRequest, TJob> Add<TCommand>(
        TJob job,
        Func<TRequest, IServiceProvider, TCommand> createCommand)
        where TCommand : IRequest<Result>
    {
        ArgumentNullException.ThrowIfNull(createCommand);
        return Add(
            job,
            (sender, request, services, cancellationToken) => sender.Send(createCommand(request, services), cancellationToken));
    }

    /// <summary>
    /// Runs <paramref name="job"/> by sending a new <typeparamref name="TCommand"/> returning
    /// <typeparamref name="TResponse"/> (a <c>Result&lt;T&gt;</c>); the value isn't answered, only whether it succeeded.
    /// </summary>
    /// <param name="job">The job, as the request names it.</param>
    public RunnableJobs<TRequest, TJob> Add<TCommand, TResponse>(TJob job)
        where TCommand : IRequest<TResponse>, new()
        where TResponse : IResultState<TResponse>
        => Add(job, async (sender, _, _, cancellationToken) => await sender.Send<TResponse>(new TCommand(), cancellationToken) switch
        {
            { IsSuccess: true } => Result.Success(),
            var failed => Result.Failure(failed.Errors),
        });

    /// <summary>Sends the command of <paramref name="job"/>; <see langword="null"/> when there is no such job.</summary>
    internal Task<Result>? Run(
        TJob job,
        TRequest request,
        IServiceProvider services,
        CancellationToken cancellationToken)
        => _jobs.TryGetValue(job, out var run)
            ? run(services.GetRequiredService<ISender>(), request, services, cancellationToken)
            : null;

    private RunnableJobs<TRequest, TJob> Add(
        TJob job,
        Func<ISender, TRequest, IServiceProvider, CancellationToken, Task<Result>> run)
    {
        if (!_jobs.TryAdd(job, run))
            throw new ArgumentException($"The job {job} is added already: one job, one command.", nameof(job));

        _order.Add(job);
        return this;
    }
}
