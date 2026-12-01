using System;

namespace Resrcify.SharedKernel.Abstractions.Sagas;

/// <summary>
/// A saga's data: the object a state machine saga drives, whatever else it is (a domain aggregate,
/// <c>AggregateSagaData&lt;TState&gt;</c>, or a service's plain data, <c>SagaData&lt;TState&gt;</c>). Its state is the
/// state machine's: the saga runtime sets it (through the property's own setter, private or not; it is stored in the
/// saga tables, not the data's own), so a service reads it and moves it only through the saga (<c>TransitionTo</c>).
/// </summary>
/// <typeparam name="TState">The state machine's states.</typeparam>
public interface ISagaData<out TState>
    where TState : struct, Enum
{
    /// <summary>The state machine's state; set by the saga runtime.</summary>
    TState State { get; }
}

/// <summary>
/// Saga data told of an operator's stop and resume (<see cref="ISagaAdministration"/>): called inside the stop's or
/// resume's own save, the data loaded as stored (its state what it was doing), so what it changes or raises is saved
/// with it. <c>AggregateSagaData&lt;TState&gt;</c> implements it (its protected <c>OnStopped</c> / <c>OnResumed</c>).
/// </summary>
public interface ISagaLifecycle
{
    void OnStopped(string reason, DateTime utcNow);

    void OnResumed(string reason, DateTime utcNow);
}
