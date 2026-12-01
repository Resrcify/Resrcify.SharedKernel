using System;
using System.Collections.Generic;

namespace Resrcify.SharedKernel.MessageBus.ErrorQueues;

/// <summary>
/// How the service's error queue redelivers the messages that failed (<c>WithErrorQueueRedelivery</c>): every
/// <see cref="LookInterval"/> it looks at the oldest <see cref="MessagesPerLook"/> messages of
/// <c>&lt;input queue&gt;.error</c>, and moves each back to the queue it failed on once its wait is over: the first of
/// <see cref="Waits"/> after it first went to the error queue, the second after it failed again, and so on. A message that
/// fails again after the last wait is given up: it stays in the error queue.
/// </summary>
/// <remarks>
/// The options pattern: <c>WithErrorQueueRedelivery</c>'s <c>configure</c> is their first <c>Configure</c>, and a
/// service may configure them further (<c>services.AddOptions&lt;ErrorQueueRedeliveryOptions&gt;().Configure(...)</c>).
/// They are validated when the host starts: at least one wait, none negative or longer than about 49.7 days, a positive
/// <see cref="LookInterval"/> of at most that, and <see cref="MessagesPerLook"/> at least 1.
/// </remarks>
public sealed class ErrorQueueRedeliveryOptions
{
    /// <summary>
    /// The wait before each redelivery, from when the message went to the error queue (the first time, or again after
    /// the previous redelivery failed). As many redeliveries as waits. Default: 1 min, 5 min, 15 min, 1 h.
    /// </summary>
    public IReadOnlyList<TimeSpan> Waits { get; set; } =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
        TimeSpan.FromHours(1),
    ];

    /// <summary>
    /// How often the error queue is looked at (default: every minute): a message is moved back at the first look after
    /// its wait is over, so up to this much later.
    /// </summary>
    public TimeSpan LookInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How many of the oldest messages each look reads (default 100). They are held while it looks, so the instances
    /// of the service looking at the same time each take others.
    /// </summary>
    public int MessagesPerLook { get; set; } = 100;
}
