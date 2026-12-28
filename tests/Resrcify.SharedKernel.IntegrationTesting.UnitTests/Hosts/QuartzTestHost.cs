using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Quartz;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.IntegrationTesting.Jobs;
using Resrcify.SharedKernel.IntegrationTesting.Waiting;
using Resrcify.SharedKernel.Mediator.Extensions;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.UnitOfWork.BackgroundJobs;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.IntegrationTesting.UnitTests.Hosts;

/// <summary>A generic host with Quartz and the mediator, scheduling a command job and two jobs an hour from now.</summary>
internal static class QuartzTestHost
{
    public static async Task<IHost> StartAsync(
        CallCounter ticks,
        Action<IServiceCollection> configureTestServices,
        bool awaitApplicationStarted = true)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton(ticks);
        builder.Services.AddMediator(mediator => mediator.RegisterServicesFromAssemblies(typeof(QuartzTestHost).Assembly));
        builder.Services.AddQuartz(quartz => quartz
            .AddIntervalCommandJob<Tick>(TimeSpan.FromHours(1), startAfter: TimeSpan.FromHours(1))
            .AddIntervalJob<CountingJob>(TimeSpan.FromHours(1), startAfter: TimeSpan.FromHours(1))
            .AddIntervalJob<ThrowingJob>(TimeSpan.FromHours(1), startAfter: TimeSpan.FromHours(1)));
        builder.Services.AddQuartzHostedService(options => options.AwaitApplicationStarted = awaitApplicationStarted);
        configureTestServices(builder.Services);

        var host = builder.Build();
        try
        {
            await host.StartAsync();
            return host;
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }

    internal sealed record Tick : ICommand;

    internal sealed class TickHandler(CallCounter ticks) : ICommandHandler<Tick>
    {
        public Task<Result> Handle(Tick request, CancellationToken cancellationToken)
        {
            ticks.Increment();
            return Task.FromResult(Result.Success());
        }
    }

    internal sealed class CountingJob(CallCounter ticks) : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
        {
            ticks.Increment();
            return ValueTask.CompletedTask;
        }
    }

    internal sealed class ThrowingJob : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
            => throw new JobExecutionException("The job broke.");
    }
}
