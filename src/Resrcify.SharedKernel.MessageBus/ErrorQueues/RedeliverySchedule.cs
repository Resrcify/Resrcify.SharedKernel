using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Resrcify.SharedKernel.MessageBus.ErrorQueues;

/// <summary>
/// When a message in the error queue is moved back: after the wait for the redeliveries it has had so far, measured
/// from when it went to the error queue; past the last wait, never (given up).
/// </summary>
internal sealed class RedeliverySchedule
{
    private readonly TimeSpan[] _waits;

    public RedeliverySchedule(IReadOnlyList<TimeSpan> waits)
    {
        ArgumentNullException.ThrowIfNull(waits);
        _waits = [.. waits];
    }

    /// <summary>How many times a message is moved back before it is given up.</summary>
    public int Redeliveries => _waits.Length;

    /// <summary>
    /// The wait before the next redelivery of a message moved back <paramref name="redeliveries"/> times so far;
    /// <see langword="null"/> when it has had them all (given up).
    /// </summary>
    public TimeSpan? WaitAfter(int redeliveries)
    {
        var next = Math.Max(redeliveries, 0);
        return next < _waits.Length
            ? _waits[next]
            : null;
    }

    /// <summary>Whether a message moved back <paramref name="redeliveries"/> times has had every redelivery.</summary>
    public bool IsGivenUp(int redeliveries)
        => WaitAfter(redeliveries) is null;

    /// <summary>
    /// Whether a message moved back <paramref name="redeliveries"/> times, that went to the error queue at
    /// <paramref name="deadLetteredOn"/>, is moved back at <paramref name="now"/>: its wait is over, and it isn't given up.
    /// </summary>
    public bool IsDue(
        int redeliveries,
        DateTimeOffset deadLetteredOn,
        DateTimeOffset now)
        => WaitAfter(redeliveries) is { } wait
            && now - deadLetteredOn >= wait;

    public override string ToString()
        => string.Join(", ", _waits.Select(wait => wait.ToString("c", CultureInfo.InvariantCulture)));
}
