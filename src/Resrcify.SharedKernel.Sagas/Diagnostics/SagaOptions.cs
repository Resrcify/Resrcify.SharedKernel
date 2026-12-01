using System;

namespace Resrcify.SharedKernel.Sagas.Diagnostics;

/// <summary>The sagas' monitor and retention (<c>AddSagas(sagas => sagas.Configure(...))</c>).</summary>
public sealed class SagaOptions
{
    /// <summary>
    /// How long a saga that isn't finished may handle nothing before it counts as stuck (<c>saga.stuck</c>, the health
    /// check): 1 hour unless a saga's <c>AddSaga</c> gives its own. Longer than the saga's longest quiet wait.
    /// </summary>
    public TimeSpan StuckAfter { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How long a finished saga is kept (its row, transitions, correlations and requests): 30 days.</summary>
    public TimeSpan RetainFinishedFor { get; set; } = TimeSpan.FromDays(30);

    /// <summary>How often the monitor counts the sagas (per state, stuck): every minute.</summary>
    public TimeSpan MonitorInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How often finished sagas past <see cref="RetainFinishedFor"/> are deleted: every hour.</summary>
    public TimeSpan RetentionInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// How long past its due time a timeout that went out may stay untaken before the monitor sends it again: 2 minutes.
    /// A timeout's delivery that failed every try (the database down while it was handled: it went to the error queue)
    /// would otherwise be lost, and a saga driven by its own timeouts (a pump) would stop. Sent again through the outbox,
    /// with the same ticket, every <see cref="MonitorInterval"/> until the saga takes it, at most
    /// <see cref="MaxTimeoutRedeliveries"/> times; a copy arriving after the saga took it is ignored (its ticket is used up).
    /// </summary>
    public TimeSpan RedeliverTimeoutsAfter { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How many times a lost timeout is sent again (5): one its saga never takes (its handling fails every time) is then
    /// left alone, with an Error, and the saga to the stuck count, rather than sent again every round for good. A new
    /// ticket (the saga scheduled it again) starts the count afresh.
    /// </summary>
    public int MaxTimeoutRedeliveries { get; set; } = 5;

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(RedeliverTimeoutsAfter, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxTimeoutRedeliveries, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(StuckAfter, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(RetainFinishedFor, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MonitorInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(RetentionInterval, TimeSpan.Zero);
    }
}
