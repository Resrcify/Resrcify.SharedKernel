using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Definitions;

/// <summary>What a saga does with one message type in the states a rule is declared for.</summary>
public interface ISagaRule
{
    /// <summary>The message type the rule is for.</summary>
    Type MessageType { get; }

    /// <summary>Whether the message is ignored (nothing runs, nothing is saved).</summary>
    bool IsIgnore { get; }
}

/// <summary>
/// What a saga does with a <typeparamref name="TMessage"/>: its actions (<see cref="Then(Action{SagaContext{TData, TState}, TMessage})"/>,
/// run in order) and where it goes afterwards (<see cref="TransitionTo"/> always, <see cref="MayTransitionTo"/> when an
/// action says so, <see cref="Finish"/>), or <see cref="Ignore"/>.
/// </summary>
public sealed class SagaRule<TData, TState, TMessage>
    : IStateRule<TState>
    where TData : class, ISagaData<TState>
    where TState : struct, Enum
    where TMessage : class
{
    private readonly List<Func<SagaContext<TData, TState>, TMessage, CancellationToken, Task>> _actions = [];
    private readonly HashSet<TState> _mayTransitionTo = [];

    internal SagaRule()
    {
    }

    public Type MessageType => typeof(TMessage);

    public bool IsIgnore { get; private set; }

    /// <summary>The state the rule always moves to, after its actions.</summary>
    internal TState? Target { get; private set; }

    /// <summary>The states an action may move to (<see cref="SagaContext{TData, TState}.TransitionTo"/>).</summary>
    internal IReadOnlySet<TState> MayTarget => _mayTransitionTo;

    /// <summary>Whether the rule always finishes the saga, after its actions.</summary>
    public bool Finishes { get; private set; }

    /// <summary>Whether an action may finish the saga (<see cref="SagaContext{TData, TState}.Finish"/>).</summary>
    public bool MayFinishSaga { get; private set; }

    internal IReadOnlyList<Func<SagaContext<TData, TState>, TMessage, CancellationToken, Task>> Actions => _actions;

    /// <summary>Runs <paramref name="action"/> on the message (after the actions added before it).</summary>
    public SagaRule<TData, TState, TMessage> Then(Action<SagaContext<TData, TState>, TMessage> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return Then((context, message, _) =>
        {
            action(context, message);
            return Task.CompletedTask;
        });
    }

    /// <summary>Runs <paramref name="action"/> on the message (after the actions added before it).</summary>
    public SagaRule<TData, TState, TMessage> Then(Func<SagaContext<TData, TState>, TMessage, CancellationToken, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        EnsureNotIgnored();
        _actions.Add(action);
        return this;
    }

    /// <summary>Moves the saga to <paramref name="state"/> once the actions have run.</summary>
    public SagaRule<TData, TState, TMessage> TransitionTo(TState state)
    {
        EnsureNotIgnored();
        Target = state;
        return this;
    }

    /// <summary>
    /// Lets the actions move the saga to one of <paramref name="states"/> (<see cref="SagaContext{TData, TState}.TransitionTo"/>);
    /// any other state is refused. Declared, so the state machine's diagram and validation know every transition.
    /// </summary>
    public SagaRule<TData, TState, TMessage> MayTransitionTo(params TState[] states)
    {
        ArgumentNullException.ThrowIfNull(states);
        EnsureNotIgnored();
        _mayTransitionTo.UnionWith(states);
        return this;
    }

    /// <summary>Finishes the saga once the actions have run: every later message is ignored.</summary>
    public SagaRule<TData, TState, TMessage> Finish()
    {
        EnsureNotIgnored();
        Finishes = true;
        return this;
    }

    /// <summary>Lets the actions finish the saga (<see cref="SagaContext{TData, TState}.Finish"/>).</summary>
    public SagaRule<TData, TState, TMessage> MayFinish()
    {
        EnsureNotIgnored();
        MayFinishSaga = true;
        return this;
    }

    /// <summary>
    /// The message is expected and ignored here: nothing runs and nothing is saved (counted as <c>ignored</c>, where a
    /// message no rule names is <c>unexpected</c> and logged).
    /// </summary>
    public SagaRule<TData, TState, TMessage> Ignore()
    {
        if (_actions.Count > 0 || Target is not null || Finishes || MayFinishSaga || _mayTransitionTo.Count > 0)
            throw new InvalidOperationException($"A rule for {typeof(TMessage).Name} that does something can't also ignore it.");
        IsIgnore = true;
        return this;
    }

    /// <summary>Whether the rule may move the saga to <paramref name="state"/>.</summary>
    internal bool Permits(TState state)
        => EqualityComparer<TState?>.Default.Equals(Target, state) || _mayTransitionTo.Contains(state);

    /// <summary>Every state the rule may move the saga to.</summary>
    public IEnumerable<TState> Targets()
    {
        if (Target is { } target)
            yield return target;
        foreach (var state in _mayTransitionTo.Where(state => !EqualityComparer<TState?>.Default.Equals(Target, state)))
            yield return state;
    }

    private void EnsureNotIgnored()
    {
        if (IsIgnore)
            throw new InvalidOperationException($"The rule ignores {typeof(TMessage).Name}: it can't also handle it.");
    }
}
