using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.MessageBus.Configuration;
using Resrcify.SharedKernel.MessageBus.Diagnostics;

namespace Resrcify.SharedKernel.MessageBus.ErrorQueues;

/// <summary>
/// Redelivers the service's failed messages (<c>WithErrorQueueRedelivery</c>): every
/// <see cref="ErrorQueueRedeliveryOptions.LookInterval"/> it reads the oldest messages of <c>&lt;input queue&gt;.error</c>
/// and moves each back to the queue it failed on once the wait for its next redelivery is over, until it has had them all
/// (then it is given up and stays). A service without an input queue has no error queue: it does nothing.
/// </summary>
/// <remarks>
/// <para>
/// The schedule travels with the message, so it survives restarts and holds across instances: a message moved back gets
/// <c>resrcify-redelivery-count</c> (how many times it was) and <c>resrcify-redelivered-on</c>; the wait is measured from
/// <c>resrcify-dead-lettered-on</c>, stamped as it goes to the error queue (the first time, and again each time a
/// redelivery fails). A message without that stamp (put there by an older version) is timed from when this instance first
/// saw it, so a restart only starts that wait again.
/// </para>
/// <para>
/// A look reads through the error queue once, holding what it reads until it is done (RabbitMQ: unacknowledged
/// <c>basic.get</c>), so instances looking at the same time each take other messages; a message is published to its
/// queue (confirmed) before it leaves the error queue, so none is lost. A look that fails (the broker unreachable) is
/// logged and the next one is tried an interval later; it never stops the host.
/// </para>
/// </remarks>
internal sealed partial class ErrorQueueRedelivery(
    MessageBusSettings settings,
    IServiceProvider provider,
    IOptions<ErrorQueueRedeliveryOptions> options,
    TimeProvider time,
    ILogger<ErrorQueueRedelivery> logger)
    : BackgroundService
{
    // What this instance remembers of the messages its last look read: when it first saw each, and whether it reported
    // it (given up, unmovable). Only the last look's, so it holds at most MessagesPerLook entries.
    private Dictionary<MessageKey, Sighting> _sightings = [];

    private PeriodicTimer? _timer;

    private bool _reportedStuck;

    private enum Verdict
    {
        Waiting,
        Redeliver,
        GivenUp,
        NoSourceQueue,
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // Here rather than in ExecuteAsync, which runs in the background: once the host has started, the timer counts,
        // so a clock moved on right after (a test's FakeTimeProvider) is seen.
        if (settings.ErrorQueue is not null)
            _timer = new PeriodicTimer(options.Value.LookInterval, time);
        return base.StartAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _timer?.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (settings.ErrorQueue is not { } queue || _timer is not { } timer)
        {
            LogNoErrorQueue();
            return;
        }

        var redelivery = options.Value;
        var schedule = new RedeliverySchedule(redelivery.Waits);
        var waits = schedule.ToString();
        LogStarted(queue, schedule.Redeliveries, waits, redelivery.LookInterval);
        try
        {
            do
            {
                await LookAsync(queue, schedule, redelivery, stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopped with the host.
        }
    }

    private async Task LookAsync(
        string queue,
        RedeliverySchedule schedule,
        ErrorQueueRedeliveryOptions redelivery,
        CancellationToken stoppingToken)
    {
        var look = new Look(time.GetUtcNow(), schedule, _sightings);
        try
        {
            var store = ErrorQueueStores.For(settings, provider);
            var results = await store.ScanAsync(queue, redelivery.MessagesPerLook, look.Decide, stoppingToken);
            var outcome = Report(queue, schedule, look, results);
            await ReportWhetherStuckAsync(store, queue, look.Decisions.Count, redelivery.MessagesPerLook, outcome, stoppingToken);
            _sightings = look.Sightings;
            LogLooked(queue, look.Decisions.Count, outcome.Moved, outcome.Waiting, outcome.Stuck);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Whatever failed (the broker unreachable, a connection lost mid-look), the next look tries again; a look
            // cut short by the host stopping isn't a failure.
            if (!stoppingToken.IsCancellationRequested)
                LogLookFailed(exception, queue, redelivery.LookInterval);
        }
    }

    /// <summary>Logs and counts what the look did with each message it read.</summary>
    private LookOutcome Report(
        string queue,
        RedeliverySchedule schedule,
        Look look,
        IReadOnlyList<ScanResult> results)
    {
        var resultOf = new Dictionary<StoredMessage, ScanResult>(ReferenceEqualityComparer.Instance);
        foreach (var result in results)
            resultOf[result.Message] = result;

        var outcome = new LookOutcome();
        foreach (var decision in look.Decisions)
        {
            switch (decision.Verdict)
            {
                case Verdict.Waiting:
                    outcome.Waiting++;
                    break;
                case Verdict.Redeliver when resultOf.TryGetValue(decision.Message, out var result) && result.Succeeded:
                    ReportRedelivered(queue, schedule, decision);
                    outcome.Moved++;
                    break;
                case Verdict.Redeliver:
                    ReportNotMoved(queue, decision, resultOf.GetValueOrDefault(decision.Message)?.Failure);
                    outcome.Stuck++;
                    break;
                case Verdict.GivenUp:
                    ReportGivenUp(queue, decision);
                    outcome.Stuck++;
                    break;
                default:
                    ReportNoSourceQueue(queue, decision);
                    outcome.Stuck++;
                    break;
            }
        }
        return outcome;
    }

    private void ReportRedelivered(
        string queue,
        RedeliverySchedule schedule,
        Decision decision)
    {
        var source = StoredMessageHeaders.SourceQueueOf(decision.Message)!;
        var messageType = TypeOf(decision.Message);
        LogRedelivered(queue, decision.Key.MessageId, messageType, source, decision.Key.Redeliveries + 1, schedule.Redeliveries);
        MessageBusDiagnostics.RecordRedelivered(source, messageType);
    }

    private void ReportNotMoved(
        string queue,
        Decision decision,
        string? failure)
    {
        if (decision.Sighting.Reported)
            return;
        decision.Sighting.Reported = true;
        LogNotMoved(queue, decision.Key.MessageId, TypeOf(decision.Message), failure ?? "the store didn't move it");
    }

    private void ReportGivenUp(
        string queue,
        Decision decision)
    {
        if (decision.Sighting.Reported)
            return;
        decision.Sighting.Reported = true;
        var source = StoredMessageHeaders.SourceQueueOf(decision.Message)!;
        var messageType = TypeOf(decision.Message);
        LogGivenUp(queue, decision.Key.MessageId, messageType, source, decision.Key.Redeliveries);
        MessageBusDiagnostics.RecordGivenUp(source, messageType);
    }

    private void ReportNoSourceQueue(
        string queue,
        Decision decision)
    {
        if (decision.Sighting.Reported)
            return;
        decision.Sighting.Reported = true;
        LogNoSourceQueue(queue, decision.Key.MessageId, TypeOf(decision.Message));
    }

    /// <summary>
    /// Warns (once, until it changes) when a full look found nothing it could ever move: the oldest messages are all
    /// given up or unmovable, so those behind them are never read until someone deletes them or moves them back.
    /// </summary>
    private async Task ReportWhetherStuckAsync(
        IErrorQueueStore store,
        string queue,
        int read,
        int messagesPerLook,
        LookOutcome outcome,
        CancellationToken stoppingToken)
    {
        var windowStuck = read >= messagesPerLook && outcome.Moved == 0 && outcome.Waiting == 0;
        if (!windowStuck)
        {
            _reportedStuck = false;
            return;
        }

        if (_reportedStuck)
            return;
        var count = await store.CountAsync(queue, stoppingToken);
        if (count <= read)
            return;
        _reportedStuck = true;
        LogStuck(queue, read, count - read);
    }

    private static string TypeOf(StoredMessage message)
        => StoredMessageHeaders.TypeOf(message) ?? "unknown";

    [LoggerMessage(Level = LogLevel.Information, Message = "The error queue redelivery is off: this service has no input queue, so no error queue")]
    private partial void LogNoErrorQueue();

    [LoggerMessage(Level = LogLevel.Information, Message = "Error queue {Queue}: redelivering each failed message up to {Redeliveries} times, after {Waits}, looking every {LookInterval}")]
    private partial void LogStarted(string queue, int redeliveries, string waits, TimeSpan lookInterval);

    [LoggerMessage(Level = LogLevel.Information, Message = "Error queue {Queue}: moved message {MessageId} ({MessageType}) back to {SourceQueue}, redelivery {Redelivery} of {Redeliveries}")]
    private partial void LogRedelivered(string queue, string messageId, string messageType, string sourceQueue, int redelivery, int redeliveries);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error queue {Queue}: message {MessageId} ({MessageType}) from {SourceQueue} given up after {Redeliveries} redeliveries; it stays in the error queue")]
    private partial void LogGivenUp(string queue, string messageId, string messageType, string sourceQueue, int redeliveries);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error queue {Queue}: message {MessageId} ({MessageType}) doesn't say which queue it failed on, so it isn't redelivered")]
    private partial void LogNoSourceQueue(string queue, string messageId, string messageType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error queue {Queue}: message {MessageId} ({MessageType}) wasn't moved back ({Reason}); trying again at the next look")]
    private partial void LogNotMoved(string queue, string messageId, string messageType, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error queue {Queue}: its {Read} oldest messages are all given up or can't be moved, so the {Behind} behind them aren't redelivered until those are deleted or moved back")]
    private partial void LogStuck(string queue, int read, int behind);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Error queue {Queue}: looked at {Read} message(s): {Moved} moved back, {Waiting} waiting, {Stuck} given up or unmovable")]
    private partial void LogLooked(string queue, int read, int moved, int waiting, int stuck);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error queue {Queue}: the redelivery couldn't look at it; trying again in {LookInterval}")]
    private partial void LogLookFailed(Exception exception, string queue, TimeSpan lookInterval);

    /// <summary>A message as the redelivery tells it apart: its ID, and how many times it was moved back.</summary>
    private readonly record struct MessageKey(
        string MessageId,
        int Redeliveries);

    /// <summary>When this instance first saw a message, and whether it reported it.</summary>
    private sealed class Sighting(DateTimeOffset firstSeen)
    {
        public DateTimeOffset FirstSeen { get; } = firstSeen;

        public bool Reported { get; set; }
    }

    private sealed record Decision(
        StoredMessage Message,
        MessageKey Key,
        Sighting Sighting,
        Verdict Verdict);

    private sealed class LookOutcome
    {
        public int Moved { get; set; }

        public int Waiting { get; set; }

        public int Stuck { get; set; }
    }

    /// <summary>One look: what to do with each message read, decided at the look's time.</summary>
    private sealed class Look(
        DateTimeOffset now,
        RedeliverySchedule schedule,
        IReadOnlyDictionary<MessageKey, Sighting> previous)
    {
        public List<Decision> Decisions { get; } = [];

        /// <summary>The messages this look read, carrying over what the previous look knew of them.</summary>
        public Dictionary<MessageKey, Sighting> Sightings { get; } = [];

        public ScanStep Decide(StoredMessage message)
        {
            var redeliveries = StoredMessageHeaders.RedeliveriesOf(message);
            var key = new MessageKey(StoredMessageHeaders.IdOf(message) ?? string.Empty, redeliveries);
            var sighting = Sight(key);

            if (StoredMessageHeaders.SourceQueueOf(message) is not { } source)
                return Keep(message, key, sighting, Verdict.NoSourceQueue);
            if (schedule.IsGivenUp(redeliveries))
                return Keep(message, key, sighting, Verdict.GivenUp);

            var deadLetteredOn = StoredMessageHeaders.DeadLetteredOnOf(message) ?? sighting.FirstSeen;
            if (!schedule.IsDue(redeliveries, deadLetteredOn, now))
                return Keep(message, key, sighting, Verdict.Waiting);

            Decisions.Add(new Decision(message, key, sighting, Verdict.Redeliver));
            return ScanStep.MoveTo(source, RedeliveryHeaders(redeliveries + 1));
        }

        private Sighting Sight(MessageKey key)
        {
            if (!Sightings.TryGetValue(key, out var sighting))
            {
                sighting = previous.GetValueOrDefault(key) ?? new Sighting(now);
                Sightings[key] = sighting;
            }
            return sighting;
        }

        private ScanStep Keep(
            StoredMessage message,
            MessageKey key,
            Sighting sighting,
            Verdict verdict)
        {
            Decisions.Add(new Decision(message, key, sighting, verdict));
            return ScanStep.Keep;
        }

        private Dictionary<string, string> RedeliveryHeaders(int redelivery)
            => new(StringComparer.Ordinal)
            {
                [StoredMessageHeaders.RedeliveryCount] = redelivery.ToString(CultureInfo.InvariantCulture),
                [StoredMessageHeaders.RedeliveredOn] = StoredMessageHeaders.FormatTime(now),
            };
    }
}
