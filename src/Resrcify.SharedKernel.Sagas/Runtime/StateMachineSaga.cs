using System;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Definitions;

namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>
/// A saga written as a state machine (<see cref="Define"/>). Resolved from the message's DI scope for every message, so
/// it may take any scoped service (repositories, the DbContext): its actions' changes are saved with the saga's data.
/// </summary>
/// <remarks>
/// <see cref="Define"/> only declares: it also runs once on an instance built without its dependencies (at
/// registration, to learn the message types), so it mustn't use them; the actions it declares run later, on the
/// message's own instance.
/// </remarks>
public abstract class StateMachineSaga<TData, TState>
    where TData : class, ISagaData<TState>
    where TState : struct, Enum
{
    private SagaDefinition<TData, TState>? _definition;

    /// <summary>The state machine: its starts, its states' rules and its correlations.</summary>
    protected abstract void Define(SagaDefinition<TData, TState> saga);

    /// <summary>The state machine <see cref="Define"/> declares (built once per instance).</summary>
    public SagaDefinition<TData, TState> Describe()
    {
        if (_definition is null)
        {
            var definition = new SagaDefinition<TData, TState>();
            Define(definition);
            _definition = definition;
        }
        return _definition;
    }
}
