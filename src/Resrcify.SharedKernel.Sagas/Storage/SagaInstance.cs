using System;

namespace Resrcify.SharedKernel.Sagas.Storage;

/// <summary>
/// One saga (<c>SagaInstances</c>): its name, state, revision and times. Its data is a row of the service's own table
/// (<c>SagaDataConfiguration&lt;TData&gt;</c>), its timeouts are <see cref="SagaTimeout"/> rows.
/// </summary>
public sealed class SagaInstance
{
    public Guid Id { get; set; }

    /// <summary>The saga's name (<c>AddSaga</c>'s, by default its class name).</summary>
    public string SagaType { get; set; } = string.Empty;

    /// <summary>The state machine's state, by name.</summary>
    public string State { get; set; } = string.Empty;

    public bool IsFinished { get; set; }

    /// <summary>The optimistic concurrency revision: one more with every save.</summary>
    public int Revision { get; set; }

    public DateTime CreatedOnUtc { get; set; }

    /// <summary>When the saga last handled a message (one it ignores isn't saved).</summary>
    public DateTime UpdatedOnUtc { get; set; }

    public DateTime StateEnteredOnUtc { get; set; }

    public DateTime? FinishedOnUtc { get; set; }

    /// <summary>When an operator stopped it (ISagaAdministration.StopAsync); null unless it is stopped, so it can be resumed.</summary>
    public DateTime? StoppedOnUtc { get; set; }
}

/// <summary>
/// A value that finds a saga (<c>SagaCorrelations</c>): its saga's name, the data's property and its value as text.
/// Unique, so two sagas can't share one.
/// </summary>
public sealed class SagaCorrelation
{
    public string SagaType { get; set; } = string.Empty;

    public string Property { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    public Guid SagaId { get; set; }
}

/// <summary>A state change (<c>SagaTransitions</c>).</summary>
public sealed class SagaTransition
{
    public long Id { get; set; }

    public Guid SagaId { get; set; }

    public string SagaType { get; set; } = string.Empty;

    /// <summary>The state before; <see langword="null"/> when the saga started.</summary>
    public string? FromState { get; set; }

    public string ToState { get; set; } = string.Empty;

    /// <summary>The message that made the change.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Whether the saga finished with it.</summary>
    public bool Finished { get; set; }

    public DateTime OccurredOnUtc { get; set; }
}

/// <summary>A request a saga waits for (<c>SagaRequests</c>): removed when answered, or when its deadline is handed back.</summary>
public sealed class SagaRequest
{
    public Guid SagaId { get; set; }

    public string Kind { get; set; } = string.Empty;

    public string ItemKey { get; set; } = string.Empty;

    /// <summary>This ask's own ticket: a reply settles the request only when it answers this ask (an item asked again gets a new one).</summary>
    public Guid Ticket { get; set; }

    public DateTime SentOnUtc { get; set; }

    public DateTime DeadlineOnUtc { get; set; }
}

/// <summary>
/// A timeout a saga has scheduled and not had yet (<c>SagaTimeouts</c>): its name, its ticket (the id of the outbox
/// message that delivers it) and when it is due. Deleted with its saga.
/// </summary>
public sealed class SagaTimeout
{
    public Guid SagaId { get; set; }

    public string Name { get; set; } = string.Empty;

    public Guid Ticket { get; set; }

    public DateTime DueOnUtc { get; set; }

    /// <summary>How many times the monitor sent this ticket again after it was lost (capped: <c>MaxTimeoutRedeliveries</c>).</summary>
    public int Redeliveries { get; set; }
}
