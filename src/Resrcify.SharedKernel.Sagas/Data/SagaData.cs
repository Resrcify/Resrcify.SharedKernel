using System;
using Resrcify.SharedKernel.Abstractions.Sagas;

namespace Resrcify.SharedKernel.Sagas.Data;

/// <summary>
/// A saga's data for a service without DDD: the process's state as plain properties, set by the saga's handlers, its
/// integration events published with <c>SagaContext.Publish</c>. A table of the service's (mapped with
/// <see cref="SagaDataConfiguration{TData, TState}"/>, changed by its migrations). Its state is the saga's
/// (<see cref="State"/>); the saga's bookkeeping (revision, timeouts, requests) is kept by the saga runtime. A DDD
/// service drives a domain aggregate instead (<c>AggregateSagaData&lt;TState&gt;</c>).
/// </summary>
/// <typeparam name="TState">The state machine's states.</typeparam>
public abstract class SagaData<TState>
    : ISagaData<TState>
    where TState : struct, Enum
{
    /// <summary>The current state; set by the saga runtime.</summary>
    public TState State { get; set; }
}
