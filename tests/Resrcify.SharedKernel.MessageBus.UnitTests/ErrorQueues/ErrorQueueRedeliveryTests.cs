using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RabbitMQ.Client;
using Rebus.Config;
using Rebus.Messages;
using Rebus.Retry.Simple;
using Rebus.Transport.InMem;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.MessageBus.Abstractions;
using Resrcify.SharedKernel.MessageBus.Configuration;
using Resrcify.SharedKernel.MessageBus.ErrorQueues;
using Resrcify.SharedKernel.MessageBus.UnitTests.Events;
using Resrcify.SharedKernel.MessageBus.UnitTests.Hosting;
using Resrcify.SharedKernel.MessageBus.UnitTests.Metrics;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.MessageBus.UnitTests.ErrorQueues;

/// <summary>
/// The error queue's redelivery on the in-memory network, on a fake clock: an event that failed is moved back after its
/// wait, as many times as the schedule says, then given up; the schedule travels in its headers.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ErrorQueueRedeliveryTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AFailedEvent_ShouldBeMovedBackAfterTheFirstWait_AndHandled_OnceItsCauseIsGone()
    {
        using var metrics = new MetricsCapture();
        await using var service = await StartAsync(redelivery => redelivery.LookInterval = TimeSpan.FromSeconds(10));
        await service.FailAsync("e1", failures: 1);

        var failed = (await service.ErrorQueue.ListAsync(
            cancellationToken: TestContext.Current.CancellationToken)).Value.Messages.ShouldHaveSingleItem();
        failed.Headers["resrcify-dead-lettered-on"].ShouldBe(Start.ToString("O", CultureInfo.InvariantCulture));
        failed.Headers.ShouldNotContainKey("resrcify-redelivery-count");

        await service.AdvanceAndWaitForLookAsync(TimeSpan.FromSeconds(50), "0 moved back, 1 waiting");
        service.Network.GetCount(service.ErrorQueueName).ShouldBe(1);
        service.Log.Attempts.ShouldBe(1);

        service.Time.Advance(TimeSpan.FromSeconds(10));
        await InMemoryServices.WaitUntilAsync(() => service.Log.Handled.Contains("e1"));

        service.Log.Attempts.ShouldBe(2);
        service.Log.FirstRuns.ShouldBe(1);   // resumed at the handler that failed
        service.Network.GetCount(service.ErrorQueueName).ShouldBe(0);
        service.Logged(LogLevel.Information).ShouldContain(
            $"Error queue {service.ErrorQueueName}: moved message {failed.MessageId} (ScriptedEvent) back to {service.InputQueue}, redelivery 1 of 4");
        metrics.Count($"messagebus.messages.redelivered message=ScriptedEvent queue={service.InputQueue}").ShouldBe(1);
    }

    [Fact]
    public async Task AnEventThatKeepsFailing_ShouldBeMovedBackAsOftenAsTheScheduleSays_ThenStay()
    {
        using var metrics = new MetricsCapture();
        await using var service = await StartAsync(configure: null);
        await service.FailAsync("e1", failures: 5);
        var waits = new ErrorQueueRedeliveryOptions().Waits;

        for (var redelivered = 0; redelivered < waits.Count; redelivered++)
        {
            var attempts = redelivered + 2;
            service.Time.Advance(waits[redelivered]);
            await InMemoryServices.WaitUntilAsync(
                () => service.Log.Attempts == attempts && service.Network.GetCount(service.ErrorQueueName) == 1);
        }

        await service.AdvanceAndWaitForLookAsync(TimeSpan.FromHours(1), "1 given up or unmovable");
        await service.AdvanceAndWaitForLookAsync(TimeSpan.FromHours(1), "1 given up or unmovable");

        service.Log.Attempts.ShouldBe(5);
        service.Log.Handled.ShouldBeEmpty();
        var stays = (await service.ErrorQueue.ListAsync(
            cancellationToken: TestContext.Current.CancellationToken)).Value.Messages.ShouldHaveSingleItem();
        stays.Headers["resrcify-redelivery-count"].ShouldBe("4");
        stays.Headers.ShouldContainKey("resrcify-redelivered-on");
        stays.Headers.ShouldContainKey("resrcify-dead-lettered-on");
        service.Logged(LogLevel.Information).Count(line => line.Contains(" of 4", StringComparison.Ordinal)).ShouldBe(4);
        service.Logged(LogLevel.Warning).ShouldHaveSingleItem().ShouldBe(
            $"Error queue {service.ErrorQueueName}: message {stays.MessageId} (ScriptedEvent) from {service.InputQueue} given up after 4 redeliveries; it stays in the error queue");
        metrics.Count($"messagebus.messages.redelivered message=ScriptedEvent queue={service.InputQueue}").ShouldBe(4);
        metrics.Count($"messagebus.messages.given_up message=ScriptedEvent queue={service.InputQueue}").ShouldBe(1);
    }

    [Fact]
    public async Task AMessageWithoutTheStamp_ShouldWaitFromWhenTheRedeliveryFirstSawIt()
    {
        await using var service = await StartAsync(configure: null);
        await service.FailAsync("e1", failures: 1);
        service.ChangeHeaders(headers => headers.Remove("resrcify-dead-lettered-on"));

        // Stamped, it would go now: unstamped, its wait starts at this look.
        await service.AdvanceAndWaitForLookAsync(TimeSpan.FromMinutes(1), "0 moved back, 1 waiting");
        service.Log.Attempts.ShouldBe(1);

        service.Time.Advance(TimeSpan.FromMinutes(1));
        await InMemoryServices.WaitUntilAsync(() => service.Log.Handled.Contains("e1"));
    }

    [Fact]
    public async Task AMessageThatDoesNotSayWhereItFailed_ShouldStay_AndBeReportedOnce()
    {
        await using var service = await StartAsync(configure: null);
        await service.FailAsync("e1", failures: 1);
        service.ChangeHeaders(headers => headers.Remove(Rebus.Messages.Headers.SourceQueue));

        await service.AdvanceAndWaitForLookAsync(TimeSpan.FromMinutes(1), "1 given up or unmovable");
        await service.AdvanceAndWaitForLookAsync(TimeSpan.FromMinutes(1), "1 given up or unmovable");

        service.Log.Attempts.ShouldBe(1);
        service.Network.GetCount(service.ErrorQueueName).ShouldBe(1);
        service.Logged(LogLevel.Warning).ShouldHaveSingleItem().ShouldEndWith("doesn't say which queue it failed on, so it isn't redelivered");
    }

    [Fact]
    public async Task ALook_ShouldReadNoMoreThanMessagesPerLook_AndWarnWhenThoseCanNeverMove()
    {
        await using var service = await StartAsync(redelivery =>
        {
            redelivery.Waits = [TimeSpan.FromMinutes(1)];
            redelivery.MessagesPerLook = 1;
        });
        await service.FailAsync("e1", failures: 2);
        await service.AdvanceAndWaitForLookAsync(TimeSpan.FromMinutes(1), "1 moved back");
        await InMemoryServices.WaitUntilAsync(() => service.Log.Attempts == 2 && service.Network.GetCount(service.ErrorQueueName) == 1);
        await service.FailAsync("e2", failures: 1);

        await service.AdvanceAndWaitForLookAsync(TimeSpan.FromMinutes(1), "looked at 1 message(s): 0 moved back, 0 waiting, 1 given up");

        service.Logged(LogLevel.Warning).ShouldContain(
            $"Error queue {service.ErrorQueueName}: its 1 oldest messages are all given up or can't be moved, so the 1 behind them aren't redelivered until those are deleted or moved back");
        service.Log.Handled.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheRedelivery_ShouldDoNothing_WhenTheServiceHasNoInputQueue()
    {
        var logs = new FakeLogCollector();
        using var host = await InMemoryServices.StartAsync(
            new InMemNetwork(),
            bus => bus.WithErrorQueueRedelivery(),
            services => services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs))));
        var redelivery = host.Services.GetServices<IHostedService>().OfType<ErrorQueueRedelivery>().ShouldHaveSingleItem();

        await redelivery.ExecuteTask!;

        logs.GetSnapshot().ShouldContain(record => record.Message == "The error queue redelivery is off: this service has no input queue, so no error queue");
    }

    [Fact]
    public async Task TheHost_ShouldNotStart_WhenTheRedeliverysOptionsAreWrong()
    {
        var exception = await Should.ThrowAsync<OptionsValidationException>(() => InMemoryServices.StartAsync(
            new InMemNetwork(),
            bus => bus.WithInputQueue($"subscriber-{Guid.NewGuid():N}").WithErrorQueueRedelivery(redelivery => redelivery.MessagesPerLook = 0)));

        exception.Failures.ShouldHaveSingleItem().ShouldBe("The error queue redelivery's MessagesPerLook must be at least 1; it is 0.");
    }

    [Fact]
    public async Task ALookThatFails_ShouldBeLogged_AndTriedAgainAnIntervalLater_UntilTheHostStops()
    {
        var settings = new MessageBusSettings { InputQueue = $"subscriber-{Guid.NewGuid():N}" };
        settings.UseRabbitMq(_ => new RabbitMqConnection("127.0.0.1", 1, "guest", "guest"));
        var time = new FakeTimeProvider(Start);
        var logs = new FakeLogCollector();
        await using var provider = new ServiceCollection().BuildServiceProvider();
        using var redelivery = new ErrorQueueRedelivery(
            settings,
            provider,
            Microsoft.Extensions.Options.Options.Create(new ErrorQueueRedeliveryOptions()),
            time,
            new FakeLogger<ErrorQueueRedelivery>(logs));

        await redelivery.StartAsync(CancellationToken.None);
        await InMemoryServices.WaitUntilAsync(() => FailedLooks(logs) == 1, TimeSpan.FromSeconds(30));
        time.Advance(TimeSpan.FromMinutes(1));
        await InMemoryServices.WaitUntilAsync(() => FailedLooks(logs) == 2, TimeSpan.FromSeconds(30));
        await redelivery.StopAsync(CancellationToken.None);

        redelivery.ExecuteTask!.IsCompletedSuccessfully.ShouldBeTrue();
        logs.GetSnapshot().Last(record => record.Level == LogLevel.Warning).Message
            .ShouldBe($"Error queue {settings.ErrorQueue}: the redelivery couldn't look at it; trying again in 00:01:00");
    }

    private static int FailedLooks(FakeLogCollector logs)
        => logs.GetSnapshot().Count(record => record.Message.Contains("couldn't look", StringComparison.Ordinal));

    /// <summary>A subscriber whose events go to the error queue after one try, with the redelivery on, on a fake clock.</summary>
    private static async Task<RedeliveringService> StartAsync(Action<ErrorQueueRedeliveryOptions>? configure)
    {
        var network = new InMemNetwork();
        var log = new ScriptLog();
        var time = new FakeTimeProvider(Start);
        var logs = new FakeLogCollector();
        var queue = $"subscriber-{Guid.NewGuid():N}";
        var subscriber = await InMemoryServices.StartAsync(
            network,
            bus => bus
                .WithInputQueue(queue)
                .AddEventHandlers(typeof(ErrorQueueRedeliveryTests).Assembly)
                .UseConfigurationStrategy(new OneTry())
                .WithErrorQueueRedelivery(configure),
            services => services
                .AddSingleton(log)
                .AddSingleton<TimeProvider>(time)
                .AddLogging(logging => logging
                    .SetMinimumLevel(LogLevel.Debug)
                    .AddProvider(new FakeLoggerProvider(logs))));
        var publisher = await InMemoryServices.StartAsync(network, _ => { });
        var service = new RedeliveringService(network, log, time, logs, subscriber, publisher, queue);
        // The look at start, before anything failed: from now on the redelivery looks only when the clock moves.
        await InMemoryServices.WaitUntilAsync(() => service.Looked("looked at 0 message(s)"));
        return service;
    }

    private sealed class OneTry : IBusConfigurationStrategy
    {
        public void ConfigureTransport(RabbitMqOptionsBuilder transport)
        {
        }

        public void ConfigureOptions(OptionsConfigurer options)
            => options.RetryStrategy(maxDeliveryAttempts: 1);

        public void ConfigureConnectionFactory(ConnectionFactory factory)
        {
        }
    }

    private sealed record RedeliveringService(
        InMemNetwork Network,
        ScriptLog Log,
        FakeTimeProvider Time,
        FakeLogCollector Logs,
        IHost Subscriber,
        IHost Publisher,
        string InputQueue)
        : IAsyncDisposable
    {
        public string ErrorQueueName => $"{InputQueue}.error";

        public IErrorQueue ErrorQueue => Subscriber.Services.GetRequiredService<IErrorQueue>();

        /// <summary>Publishes an event whose second handler fails <paramref name="failures"/> times, and waits for it in the error queue.</summary>
        public async Task FailAsync(string id, int failures)
        {
            for (var failure = 0; failure < failures; failure++)
                Log.Answers.Enqueue(Result.Failure(Error.Failure("Discord.Down", "Down.")));
            var before = Network.GetCount(ErrorQueueName);
            await Publisher.Services.GetRequiredService<IEventBus>().PublishAsync(new ScriptedEvent(id));
            await InMemoryServices.WaitUntilAsync(() => Network.GetCount(ErrorQueueName) == before + 1);
        }

        /// <summary>Moves the clock on, and waits for a look after it that logged <paramref name="looked"/>.</summary>
        public async Task AdvanceAndWaitForLookAsync(TimeSpan by, string looked)
        {
            var before = Logs.Count;
            Time.Advance(by);
            await InMemoryServices.WaitUntilAsync(() => Looked(looked, after: before));
        }

        /// <summary>Whether a look (logged after the first <paramref name="after"/> lines) logged <paramref name="looked"/>.</summary>
        public bool Looked(string looked, int after = 0)
            => Logs.GetSnapshot()
                .Skip(after)
                .Any(record => record.Level == LogLevel.Debug && record.Message.Contains(looked, StringComparison.Ordinal));

        /// <summary>What the redelivery logged at <paramref name="level"/>.</summary>
        public string[] Logged(LogLevel level)
            => [.. Logs.GetSnapshot()
                .Where(record => record.Level == level && record.Category == typeof(ErrorQueueRedelivery).FullName)
                .Select(record => record.Message)];

        /// <summary>Changes the headers of the one message in the error queue.</summary>
        public void ChangeHeaders(Action<Dictionary<string, string>> change)
        {
            var message = Network.GetNextOrNull(ErrorQueueName).ShouldNotBeNull();
            var headers = message.Headers.ToDictionary(header => header.Key, header => header.Value, StringComparer.Ordinal);
            change(headers);
            Network.Deliver(ErrorQueueName, new InMemTransportMessage(new TransportMessage(headers, message.Body)));
        }

        public async ValueTask DisposeAsync()
        {
            await Subscriber.StopAsync();
            await Publisher.StopAsync();
            Subscriber.Dispose();
            Publisher.Dispose();
        }
    }
}
