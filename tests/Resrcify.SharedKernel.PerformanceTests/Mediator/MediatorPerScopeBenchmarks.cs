using System;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Mediator.Extensions;
using CustomAbstractions = Resrcify.SharedKernel.Abstractions.Mediator;

namespace Resrcify.SharedKernel.PerformanceTests.Mediator;

/// <summary>
/// A send the way a service does one: a new DI scope per request (an HTTP request, a message, a job run), the sender
/// resolved from it, five behaviors in the pipeline (as a service's logging, validation, transaction, unit of work and
/// caching). <see cref="MediatorComparisonBenchmarks"/> reuses one warm sender, which production rarely does: the
/// mediator is transient, so each scope gets a new one.
/// </summary>
[MemoryDiagnoser]
[RankColumn]
public class MediatorPerScopeBenchmarks : IDisposable
{
    private ServiceProvider _customProvider = default!;
    private CustomAbstractions.ISender _warmSender = default!;

    private readonly ScopedPing _customRequest = new(42);

    private bool _disposed;

    [GlobalSetup]
    public async Task GlobalSetup()
    {
        _customProvider = BuildCustomProvider();
        _warmSender = _customProvider.GetRequiredService<CustomAbstractions.ISender>();

        _ = await Custom_PerScope();
        _ = await Custom_Warm();
    }

    [Benchmark(Baseline = true)]
    public async Task<int> Custom_PerScope()
    {
        await using var scope = _customProvider.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<CustomAbstractions.ISender>();
        return await sender.Send(_customRequest, CancellationToken.None);
    }

    [Benchmark]
    public Task<int> Custom_Warm()
        => _warmSender.Send(_customRequest, CancellationToken.None);

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
            return;

        if (disposing)
        {
            _customProvider?.Dispose();
        }

        _disposed = true;
    }

    private static ServiceProvider BuildCustomProvider()
    {
        var services = new ServiceCollection();
        // No assembly scan: it would also register every other benchmark's open behaviors from this assembly.
        services.AddMediator(configure => configure
            .AddOpenBehavior(typeof(NoopBehavior1<,>))
            .AddOpenBehavior(typeof(NoopBehavior2<,>))
            .AddOpenBehavior(typeof(NoopBehavior3<,>))
            .AddOpenBehavior(typeof(NoopBehavior4<,>))
            .AddOpenBehavior(typeof(NoopBehavior5<,>)));
        services.AddTransient<CustomAbstractions.IRequestHandler<ScopedPing, int>, ScopedPingHandler>();
        return services.BuildServiceProvider();
    }

    private sealed record ScopedPing(int Value) : CustomAbstractions.IRequest<int>;

    private sealed class ScopedPingHandler : CustomAbstractions.IRequestHandler<ScopedPing, int>
    {
        public Task<int> Handle(ScopedPing request, CancellationToken cancellationToken)
            => Task.FromResult(request.Value);
    }

    private sealed class NoopBehavior1<TRequest, TResponse> : CustomAbstractions.IPipelineBehavior<TRequest, TResponse>
        where TRequest : CustomAbstractions.IRequest<TResponse>
    {
        public Task<TResponse> Handle(
            TRequest request,
            CustomAbstractions.RequestHandlerDelegate<TResponse> next,
            CancellationToken cancellationToken)
            => next(cancellationToken);
    }

    private sealed class NoopBehavior2<TRequest, TResponse> : CustomAbstractions.IPipelineBehavior<TRequest, TResponse>
        where TRequest : CustomAbstractions.IRequest<TResponse>
    {
        public Task<TResponse> Handle(
            TRequest request,
            CustomAbstractions.RequestHandlerDelegate<TResponse> next,
            CancellationToken cancellationToken)
            => next(cancellationToken);
    }

    private sealed class NoopBehavior3<TRequest, TResponse> : CustomAbstractions.IPipelineBehavior<TRequest, TResponse>
        where TRequest : CustomAbstractions.IRequest<TResponse>
    {
        public Task<TResponse> Handle(
            TRequest request,
            CustomAbstractions.RequestHandlerDelegate<TResponse> next,
            CancellationToken cancellationToken)
            => next(cancellationToken);
    }

    private sealed class NoopBehavior4<TRequest, TResponse> : CustomAbstractions.IPipelineBehavior<TRequest, TResponse>
        where TRequest : CustomAbstractions.IRequest<TResponse>
    {
        public Task<TResponse> Handle(
            TRequest request,
            CustomAbstractions.RequestHandlerDelegate<TResponse> next,
            CancellationToken cancellationToken)
            => next(cancellationToken);
    }

    private sealed class NoopBehavior5<TRequest, TResponse> : CustomAbstractions.IPipelineBehavior<TRequest, TResponse>
        where TRequest : CustomAbstractions.IRequest<TResponse>
    {
        public Task<TResponse> Handle(
            TRequest request,
            CustomAbstractions.RequestHandlerDelegate<TResponse> next,
            CancellationToken cancellationToken)
            => next(cancellationToken);
    }
}
