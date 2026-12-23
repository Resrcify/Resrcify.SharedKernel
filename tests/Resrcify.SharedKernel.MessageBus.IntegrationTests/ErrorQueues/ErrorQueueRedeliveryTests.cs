using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Rebus.Config;
using Rebus.Retry.Simple;
using Resrcify.SharedKernel.MessageBus.Abstractions;
using Resrcify.SharedKernel.MessageBus.Configuration;
using Resrcify.SharedKernel.MessageBus.ErrorQueues;
using Resrcify.SharedKernel.MessageBus.IntegrationTests.Broker;
using Resrcify.SharedKernel.MessageBus.IntegrationTests.Fixtures;
using Resrcify.SharedKernel.MessageBus.IntegrationTests.Hosts;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.MessageBus.IntegrationTests.ErrorQueues;

/// <summary>
/// The error queue's redelivery over real RabbitMQ, on a fake clock: an event that failed while its cause lasted is moved
/// back after its wait and handled; one that keeps failing is moved back as often as the schedule says, then stays.
/// </summary>
[Collection(BusCollection.Name)]
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit requires public test classes for discovery.")]
public sealed class ErrorQueueRedeliveryTests(BusFixture bus)
{
    private static readonly DateTimeOffset Start = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private readonly string _wireName = $"test.player-renamed.{Guid.NewGuid():N}.v1";

    private readonly FakeTimeProvider _time = new(Start);

    private readonly FakeLogCollector _logs = new();

    [Fact]
    public async Task AnEventThatFailedWhileItsCauseLasted_ShouldBeMovedBackAfterTheFirstWait_AndHandled()
    {
        var queue = Queue("shard");
        await using var shard = await StartRedeliveringSubscriberAsync(
            bus.RabbitMqConnection,
            queue,
            redelivery => redelivery.LookInterval = TimeSpan.FromSeconds(10));
        await FailAsync(bus.RabbitMqConnection, queue, "p1");

        var failed = (await shard.ErrorQueue.ListAsync(
            cancellationToken: TestContext.Current.CancellationToken)).Value.Messages.ShouldHaveSingleItem();
        failed.Headers["resrcify-dead-lettered-on"].ShouldBe(Start.ToString("O", CultureInfo.InvariantCulture));
        failed.Headers.ShouldNotContainKey("resrcify-redelivery-count");

        await AdvanceAndWaitForLookAsync(TimeSpan.FromSeconds(50), "0 moved back, 1 waiting");
        (await BrokerQueues.MessageCountAsync(bus.RabbitMqConnection, $"{queue}.error")).ShouldBe(1);
        shard.Log.Attempts.ShouldBe(1);

        shard.Log.Recovered = true;
        _time.Advance(TimeSpan.FromSeconds(10));
        await WaitUntilAsync(() => Task.FromResult(shard.Log.Handled.Any(renamed => renamed.PlayerId == "p1")));

        shard.Log.Attempts.ShouldBe(2);
        (await BrokerQueues.MessageCountAsync(bus.RabbitMqConnection, $"{queue}.error")).ShouldBe(0);
        Logged(LogLevel.Information).ShouldContain(
            $"Error queue {queue}.error: moved message {failed.MessageId} ({_wireName}) back to {queue}, redelivery 1 of 4");
    }

    [Fact]
    public async Task AnEventThatKeepsFailing_ShouldBeMovedBackAsOftenAsTheScheduleSays_ThenStay_OnQuorumQueues()
    {
        var quorum = await bus.QuorumVirtualHostAsync();
        var queue = Queue("shard");
        await using var shard = await StartRedeliveringSubscriberAsync(quorum, queue, configure: null);
        await FailAsync(quorum, queue, "p1");
        var waits = new ErrorQueueRedeliveryOptions().Waits;

        for (var redelivered = 0; redelivered < waits.Count; redelivered++)
        {
            var attempts = redelivered + 2;
            _time.Advance(waits[redelivered]);
            await WaitUntilAsync(async () => shard.Log.Attempts == attempts
                && await BrokerQueues.MessageCountAsync(quorum, $"{queue}.error") == 1);
        }

        await AdvanceAndWaitForLookAsync(TimeSpan.FromHours(1), "1 given up or unmovable");
        await AdvanceAndWaitForLookAsync(TimeSpan.FromHours(1), "1 given up or unmovable");

        shard.Log.Attempts.ShouldBe(5);
        shard.Log.Handled.ShouldBeEmpty();
        var stays = (await shard.ErrorQueue.ListAsync(
            cancellationToken: TestContext.Current.CancellationToken)).Value.Messages.ShouldHaveSingleItem();
        stays.Headers["resrcify-redelivery-count"].ShouldBe("4");
        stays.Headers.ShouldContainKey("resrcify-redelivered-on");
        stays.Error!.ShouldContain("Discord.Unavailable");
        Logged(LogLevel.Information).Count(line => line.Contains(" of 4", StringComparison.Ordinal)).ShouldBe(4);
        Logged(LogLevel.Warning).ShouldHaveSingleItem().ShouldBe(
            $"Error queue {queue}.error: message {stays.MessageId} ({_wireName}) from {queue} given up after 4 redeliveries; it stays in the error queue");
        (await bus.QueueTypeAsync(quorum.VirtualHost, $"{queue}.error")).ShouldBe("quorum");
    }

    /// <summary>A subscriber whose events go to the error queue after one try, with the redelivery on, on the fake clock.</summary>
    private async Task<EventService> StartRedeliveringSubscriberAsync(
        RabbitMqConnection connection,
        string queue,
        Action<ErrorQueueRedeliveryOptions>? configure)
    {
        var subscriber = await EventService.StartSubscriberAsync(
            connection,
            _wireName,
            queue,
            subscriber => subscriber
                .UseConfigurationStrategy(new OneTry())
                .WithErrorQueueRedelivery(configure),
            services: services => services
                .AddSingleton<TimeProvider>(_time)
                .AddLogging(logging => logging
                    .SetMinimumLevel(LogLevel.Debug)
                    .AddProvider(new FakeLoggerProvider(_logs))));
        // The look at start, before anything failed: from now on the redelivery looks only when the clock moves.
        await WaitUntilAsync(() => Task.FromResult(Looked("looked at 0 message(s)", after: 0)));
        return subscriber;
    }

    /// <summary>Publishes an event that fails, and waits for it in the error queue.</summary>
    private async Task FailAsync(RabbitMqConnection connection, string queue, string player)
    {
        await using var publisher = await EventService.StartPublisherAsync(connection, _wireName);
        await publisher.PublishAsync(new PlayerRenamedPublished(player, "Han", Fail: true));
        await WaitUntilAsync(async () => await BrokerQueues.MessageCountAsync(connection, $"{queue}.error") == 1);
    }

    /// <summary>Moves the clock on, and waits for a look after it that logged <paramref name="looked"/>.</summary>
    private async Task AdvanceAndWaitForLookAsync(TimeSpan by, string looked)
    {
        var before = _logs.Count;
        _time.Advance(by);
        await WaitUntilAsync(() => Task.FromResult(Looked(looked, before)));
    }

    private bool Looked(string looked, int after)
        => _logs.GetSnapshot()
            .Skip(after)
            .Any(record => record.Level == LogLevel.Debug && record.Message.Contains(looked, StringComparison.Ordinal));

    private string[] Logged(LogLevel level)
        => [.. _logs.GetSnapshot()
            .Where(record => record.Level == level && record.Category == typeof(ErrorQueueRedelivery).FullName)
            .Select(record => record.Message)];

    private static string Queue(string service)
        => $"{service}-{Guid.NewGuid():N}";

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var giveUpAt = DateTime.UtcNow.AddSeconds(30);
        while (!await condition())
        {
            if (DateTime.UtcNow > giveUpAt)
                throw new TimeoutException("Condition was not met within 30 s.");
            await Task.Delay(100);
        }
    }

    /// <summary>One try, then the error queue.</summary>
    private sealed class OneTry : IBusConfigurationStrategy
    {
        public void ConfigureTransport(RabbitMqOptionsBuilder transport)
        {
        }

        public void ConfigureOptions(OptionsConfigurer options)
            => options.RetryStrategy(maxDeliveryAttempts: 1);
    }
}
