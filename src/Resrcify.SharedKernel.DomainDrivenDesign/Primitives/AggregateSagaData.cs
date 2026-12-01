using System;
using Resrcify.SharedKernel.Abstractions.Sagas;

namespace Resrcify.SharedKernel.DomainDrivenDesign.Primitives;

/// <summary>
/// A domain aggregate a state machine saga drives (Resrcify.SharedKernel.Sagas): defined in the domain, with its own
/// identity, its rules and its domain events (stored by the outbox in the saga's save, as any aggregate's). Its
/// <see cref="State"/> is the saga's: read it in the aggregate's rules and events; the saga runtime sets it
/// (<c>TransitionTo</c>). Nothing of the saga's bookkeeping (revision, timeouts, requests) is the aggregate's: the saga
/// runtime keeps it. <see cref="OnStopped"/> and <see cref="OnResumed"/> let it raise what an operator's stop and resume
/// mean. A saga creates it with its factory (<c>saga.CreateWith&lt;TMessage&gt;(message =&gt; Sync.Create(...))</c>).
/// </summary>
/// <typeparam name="TState">The saga's states (a domain enum).</typeparam>
public abstract class AggregateSagaData<TState>(Guid id)
    : AggregateRoot<Guid>(id), ISagaData<TState>, ISagaLifecycle
    where TState : struct, Enum
{
    /// <summary>The saga's state: what the process is doing. Set by the saga runtime only.</summary>
    public TState State { get; private set; }

    /// <summary>An operator stopped the saga, for <paramref name="reason"/>: nothing by default.</summary>
    protected virtual void OnStopped(string reason, DateTime utcNow)
    {
    }

    /// <summary>An operator resumed the stopped saga, for <paramref name="reason"/>: nothing by default.</summary>
    protected virtual void OnResumed(string reason, DateTime utcNow)
    {
    }

    void ISagaLifecycle.OnStopped(string reason, DateTime utcNow)
        => OnStopped(reason, utcNow);

    void ISagaLifecycle.OnResumed(string reason, DateTime utcNow)
        => OnResumed(reason, utcNow);
}
