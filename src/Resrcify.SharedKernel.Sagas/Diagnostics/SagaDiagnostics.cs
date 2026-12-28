using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Linq;
using Resrcify.SharedKernel.Abstractions.Metrics;

namespace Resrcify.SharedKernel.Sagas.Diagnostics;

/// <summary>
/// Tracing and metrics of the sagas, each tagged with the saga's name (<c>saga</c>).
/// <list type="bullet">
/// <item><c>saga.messages.handled</c>: messages handled, by <c>message</c> and <c>outcome</c> (<c>handled</c>;
/// <c>ignored</c>: a rule ignores it; <c>unexpected</c>: no rule names it in the saga's state; <c>stale_timeout</c>: a
/// timeout cancelled or replaced after it was sent; <c>finished</c>: the saga had finished).</item>
/// <item><c>saga.message.duration</c> (s): how long handling a message took, saving excluded.</item>
/// <item><c>saga.transitions</c>: state changes, by <c>from</c> (<c>start</c> for a new saga) and <c>to</c>.</item>
/// <item><c>saga.requests.sent</c> and <c>saga.requests.expired</c>: requests, by <c>kind</c>; <c>saga.requests.answered</c>:
/// replies, by <c>kind</c> and <c>late</c> (after the saga stopped waiting), without the saga's name.</item>
/// <item><c>saga.instances</c>: sagas not finished, by <c>state</c>, and <c>saga.stuck</c>: those that have handled
/// nothing for their <c>StuckAfter</c>; measured by the saga monitor (every minute by default).</item>
/// </list>
/// The service's telemetry (<c>AddServiceTelemetry</c>) subscribes to <see cref="MeterName"/> and
/// <see cref="ActivitySourceName"/> by their <c>Resrcify.SharedKernel.*</c> prefix.
/// </summary>
public static class SagaDiagnostics
{
    public const string MeterName = "Resrcify.SharedKernel.Sagas";

    public const string ActivitySourceName = "Resrcify.SharedKernel.Sagas";

    internal static ActivitySource ActivitySource { get; } = new(ActivitySourceName);

    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> Handled = Meter.CreateCounter<long>(
        "saga.messages.handled",
        description: "Messages a saga handled, by outcome: handled, ignored, unexpected, stale_timeout or finished.");

    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>(
        "saga.message.duration",
        unit: "s",
        description: "How long a saga took to handle a message, saving excluded.",
        tags: null,
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = DurationBuckets.Seconds });

    private static readonly Counter<long> Transitions = Meter.CreateCounter<long>(
        "saga.transitions",
        description: "Saga state changes, by from (start for a new saga) and to.");

    private static readonly Counter<long> RequestsSent = Meter.CreateCounter<long>(
        "saga.requests.sent",
        description: "Requests sagas sent, by kind.");

    private static readonly Counter<long> RequestsAnswered = Meter.CreateCounter<long>(
        "saga.requests.answered",
        description: "Replies to saga requests, by kind and late (after the request's deadline had passed).");

    private static readonly Counter<long> RequestsExpired = Meter.CreateCounter<long>(
        "saga.requests.expired",
        description: "Saga requests whose deadline passed unanswered, by kind.");

    // The last measurement of every monitor (one per DbContext): sagas not finished by (saga, state), stuck by saga.
    private static readonly Dictionary<string, Func<SagaCensus?>> Censuses = [with(StringComparer.Ordinal)];
    private static readonly System.Threading.Lock CensusGate = new();

    static SagaDiagnostics()
    {
        Meter.CreateObservableGauge(
            "saga.instances",
            () => Observe(census => census.Instances.Select(entry => new Measurement<long>(
                entry.Count,
                new KeyValuePair<string, object?>("saga", entry.Saga),
                new KeyValuePair<string, object?>("state", entry.State)))),
            description: "Sagas not finished, by state.");
        Meter.CreateObservableGauge(
            "saga.stuck",
            () => Observe(census => census.Stuck.Select(entry => new Measurement<long>(
                entry.Count,
                new KeyValuePair<string, object?>("saga", entry.Saga)))),
            description: "Sagas not finished that have handled nothing for their StuckAfter.");
    }

    internal static void RecordHandled(string saga, string message, string outcome, TimeSpan elapsed)
    {
        var tags = new TagList
        {
            { "saga", saga },
            { "message", message },
            { "outcome", outcome },
        };
        Handled.Add(1, tags);
        Duration.Record(elapsed.TotalSeconds, tags);
    }

    internal static void RecordTransition(string saga, string? from, string to)
        => Transitions.Add(1, new TagList
        {
            { "saga", saga },
            { "from", from ?? "start" },
            { "to", to },
        });

    internal static void RecordRequestsSent(string saga, string kind, int count)
        => RequestsSent.Add(count, new TagList { { "saga", saga }, { "kind", kind } });

    internal static void RecordRequestAnswered(string kind, bool late)
        => RequestsAnswered.Add(1, new TagList { { "kind", kind }, { "late", late } });

    internal static void RecordRequestsExpired(string saga, string kind, int count)
        => RequestsExpired.Add(count, new TagList { { "saga", saga }, { "kind", kind } });

    internal static void RegisterCensus(string context, Func<SagaCensus?> census)
    {
        lock (CensusGate)
            Censuses[context] = census;
    }

    internal static void UnregisterCensus(string context)
    {
        lock (CensusGate)
            Censuses.Remove(context);
    }

    private static List<Measurement<long>> Observe(Func<SagaCensus, IEnumerable<Measurement<long>>> measure)
    {
        List<Func<SagaCensus?>> censuses;
        lock (CensusGate)
            censuses = [.. Censuses.Values];
        return censuses
            .Select(census => census())
            .OfType<SagaCensus>()
            .SelectMany(measure)
            .ToList();
    }
}

/// <summary>One monitor's measurement: sagas not finished by (saga, state), and those stuck by saga.</summary>
internal sealed record SagaCensus(
    IReadOnlyList<SagaCensus.StateCount> Instances,
    IReadOnlyList<SagaCensus.StuckCount> Stuck,
    DateTime MeasuredOnUtc)
{
    public sealed record StateCount(string Saga, string State, long Count);

    public sealed record StuckCount(string Saga, long Count);
}
