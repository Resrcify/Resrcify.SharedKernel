using System;
using System.Collections.Generic;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Sagas.Data;
using RebusSagaData = Rebus.Sagas.ISagaData;

namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>
/// What Rebus stores of a saga: its id and revision, when it entered its state, whether it finished, its timeouts
/// (the saga tables: <c>SagaInstances</c>, <c>SagaTimeouts</c>), around the service's data (<see cref="Data"/>, a
/// domain aggregate or plain saga data, its own table). The data never sees Rebus; its state is read and set here.
/// </summary>
internal interface ISagaEnvelope : RebusSagaData
{
    /// <summary>The service's data; <see langword="null"/> only before a starting message created it.</summary>
    object? Data { get; set; }

    string StateName { get; }

    DateTime StateEnteredOnUtc { get; set; }

    bool IsFinished { get; set; }

    Dictionary<string, SagaTimeoutTicket> Timeouts { get; }

    /// <summary>Sets the state by its name (a stored row's); false for a name the state machine doesn't have.</summary>
    bool TrySetState(string name);
}

/// <inheritdoc cref="ISagaEnvelope"/>
internal sealed class SagaEnvelope<TData, TState> : ISagaEnvelope
    where TData : class, ISagaData<TState>
    where TState : struct, Enum
{
    public Guid Id { get; set; }

    public int Revision { get; set; }

    public TData? Data { get; set; }

    public DateTime StateEnteredOnUtc { get; set; }

    public bool IsFinished { get; set; }

    public Dictionary<string, SagaTimeoutTicket> Timeouts { get; } = [with(StringComparer.Ordinal)];

    /// <summary>The data's state (the state machine's).</summary>
    public TState State
    {
        get => Data is { } data ? data.State : default;
        set => SagaStateSetter.Set(Data ?? throw new InvalidOperationException("The saga's data isn't created yet."), value);
    }

    public string StateName => State.ToString();

    object? ISagaEnvelope.Data
    {
        get => Data;
        set => Data = (TData?)value;
    }

    public bool TrySetState(string name)
    {
        // By its name only: a number, or a name the enum no longer has, is no state of it.
        if (!Enum.TryParse<TState>(name, ignoreCase: false, out var state) || !Enum.IsDefined(state) || state.ToString() != name)
            return false;
        State = state;
        return true;
    }
}
