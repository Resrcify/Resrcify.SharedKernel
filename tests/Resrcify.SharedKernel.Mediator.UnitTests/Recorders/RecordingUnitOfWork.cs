using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Mediator.UnitTests.Recorders;

/// <summary>A unit of work that writes what it is asked to do, with its name, to the log.</summary>
internal sealed class RecordingUnitOfWork(
    string name,
    CallLog log)
    : IUnitOfWork
{
    public Task CompleteAsync(CancellationToken cancellationToken = default)
    {
        log.Add($"saved by {name}");
        return Task.CompletedTask;
    }

    public Task<Result> TryCompleteAsync(CancellationToken cancellationToken = default)
    {
        log.Add($"saved by {name}");
        return Task.FromResult(Result.Success());
    }

    public Task<TResponse> ExecuteAsync<TResponse>(
        Func<CancellationToken, Task<TResponse>> operation,
        CancellationToken cancellationToken = default)
        where TResponse : IResultState<TResponse>
        => operation(cancellationToken);

    public Task BeginTransactionAsync(
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        TimeSpan? commandTimeout = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task CommitTransactionAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task RollbackTransactionAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        TimeSpan? commandTimeout = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<TResponse> ExecuteInTransactionAsync<TResponse>(
        Func<CancellationToken, Task<TResponse>> operation,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        TimeSpan? commandTimeout = null,
        CancellationToken cancellationToken = default)
        where TResponse : IResultState<TResponse>
    {
        log.Add($"transaction by {name}");
        return operation(cancellationToken);
    }

    public void Dispose()
    {
        // Nothing to release.
    }
}
