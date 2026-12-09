using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Web.Endpoints;

/// <summary>
/// The jobs the job-run endpoint (<c>MapJobRuns</c>) runs, each a name and the command it sends: the command the
/// scheduled job sends, so a run asked for goes through the same pipeline as a scheduled one (its non-concurrent lock
/// included). Names are matched ignoring case; one name, one command.
/// </summary>
public sealed class RunnableJobs
{
    private readonly Dictionary<string, Func<ISender, IServiceProvider, CancellationToken, Task<Result>>> _jobs =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly List<string> _names = [];

    /// <summary>The names, in the order they were added.</summary>
    public IReadOnlyList<string> Names
        => _names;

    /// <summary>Runs <paramref name="name"/> by sending a new <typeparamref name="TCommand"/>.</summary>
    /// <param name="name">The job's name, as the request names it (<c>UpdateGuilds</c>).</param>
    public RunnableJobs Add<TCommand>(string name)
        where TCommand : IRequest<Result>, new()
        => Add(name, (sender, _, cancellationToken) => sender.Send(new TCommand(), cancellationToken));

    /// <summary>Runs <paramref name="name"/> by sending the <typeparamref name="TCommand"/> <paramref name="createCommand"/> makes.</summary>
    /// <param name="name">The job's name, as the request names it.</param>
    /// <param name="createCommand">Makes the command from the request's services (a clock, a repository).</param>
    public RunnableJobs Add<TCommand>(
        string name,
        Func<IServiceProvider, TCommand> createCommand)
        where TCommand : IRequest<Result>
    {
        ArgumentNullException.ThrowIfNull(createCommand);
        return Add(name, (sender, services, cancellationToken) => sender.Send(createCommand(services), cancellationToken));
    }

    /// <summary>
    /// Runs <paramref name="name"/> by sending a new <typeparamref name="TCommand"/> returning
    /// <typeparamref name="TResponse"/> (a <c>Result&lt;T&gt;</c>); the value isn't answered, only whether it succeeded.
    /// </summary>
    /// <param name="name">The job's name, as the request names it.</param>
    public RunnableJobs Add<TCommand, TResponse>(string name)
        where TCommand : IRequest<TResponse>, new()
        where TResponse : Result
        => Add(name, async (sender, _, cancellationToken) => await sender.Send<TResponse>(new TCommand(), cancellationToken));

    /// <summary>Sends the command of <paramref name="name"/>; <see langword="null"/> when there is no such job.</summary>
    internal Task<Result>? Run(
        string name,
        IServiceProvider services,
        CancellationToken cancellationToken)
        => _jobs.TryGetValue(name, out var run)
            ? run(services.GetRequiredService<ISender>(), services, cancellationToken)
            : null;

    private RunnableJobs Add(
        string name,
        Func<ISender, IServiceProvider, CancellationToken, Task<Result>> run)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_jobs.TryAdd(name, run))
            throw new ArgumentException($"The job {name} is added already: one name, one command.", nameof(name));

        _names.Add(name);
        return this;
    }
}
