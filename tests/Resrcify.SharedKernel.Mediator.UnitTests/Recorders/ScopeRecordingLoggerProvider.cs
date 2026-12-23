using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Modules;

namespace Resrcify.SharedKernel.Mediator.UnitTests.Recorders;

/// <summary>Records each line logged with the module its logging scopes name (<see cref="ModuleTelemetry.LogProperty"/>).</summary>
internal sealed class ScopeRecordingLoggerProvider
    : ILoggerProvider,
    ISupportExternalScope
{
    private readonly ConcurrentQueue<(string Message, string? Module)> _lines = new();
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public ILogger CreateLogger(string categoryName)
        => new Recorder(this);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider)
        => _scopes = scopeProvider;

    /// <summary>The module named for each line logged as <paramref name="message"/> (<see langword="null"/>: none).</summary>
    public List<string?> ModulesOf(string message)
        => [.. _lines.Where(line => line.Message == message).Select(line => line.Module)];

    public void Dispose()
    {
        // Nothing to release.
    }

    private void Record(string message)
    {
        string? module = null;
        _scopes.ForEachScope(
            (scope, _) =>
            {
                if (scope is IEnumerable<KeyValuePair<string, object?>> properties)
                    module ??= properties
                        .Where(property => property.Key == ModuleTelemetry.LogProperty)
                        .Select(property => property.Value as string)
                        .FirstOrDefault();
            },
            (object?)null);
        _lines.Enqueue((message, module));
    }

    private sealed class Recorder(ScopeRecordingLoggerProvider provider)
        : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => provider._scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel)
            => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => provider.Record(formatter(state, exception));
    }
}

/// <summary>Logs <see cref="Message"/> once per request, from inside the pipeline.</summary>
internal static class ProbeBehavior
{
    public const string Message = "probe";
}

internal sealed class ProbeBehavior<TRequest, TResponse>(ILogger<ProbeBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation(ProbeBehavior.Message);
        return next(cancellationToken);
    }
}
