using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.Diagnostics;

namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>
/// Handles one message for one saga: finds its rule in the saga's state, runs its actions and applies its transition.
/// Shared by the Rebus handlers and the test harness; saving is the caller's.
/// </summary>
internal static partial class SagaDispatcher
{
    public static async Task<SagaOutcome> HandleAsync<TData, TState, TMessage>(
        StateMachineSaga<TData, TState> stateMachine,
        string sagaName,
        SagaEnvelope<TData, TState> saga,
        bool isNew,
        TMessage message,
        IReadOnlyDictionary<string, string> headers,
        SagaRuntime runtime,
        ILogger logger,
        CancellationToken cancellationToken)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
        where TMessage : class
    {
        var messageName = typeof(TMessage).Name;
        using var activity = SagaDiagnostics.ActivitySource.StartActivity($"saga {sagaName} {messageName}", ActivityKind.Internal);
        activity?.SetTag("saga.name", sagaName);
        activity?.SetTag("saga.id", saga.Id);
        activity?.SetTag("saga.message", messageName);
        var started = runtime.Time.GetTimestamp();

        var outcome = await RunAsync(stateMachine, sagaName, saga, isNew, message, headers, runtime, logger, cancellationToken);

        activity?.SetTag("saga.outcome", outcome.Name);
        activity?.SetTag("saga.state", saga.StateName);
        SagaDiagnostics.RecordHandled(sagaName, messageName, outcome.Name, runtime.Time.GetElapsedTime(started));
        return outcome;
    }

    private static async Task<SagaOutcome> RunAsync<TData, TState, TMessage>(
        StateMachineSaga<TData, TState> stateMachine,
        string sagaName,
        SagaEnvelope<TData, TState> saga,
        bool isNew,
        TMessage message,
        IReadOnlyDictionary<string, string> headers,
        SagaRuntime runtime,
        ILogger logger,
        CancellationToken cancellationToken)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
        where TMessage : class
    {
        if (!isNew && saga.IsFinished)
            return SagaOutcome.Finished;

        // A timeout is the saga's only while its ticket is the one scheduled: then it is used up, whatever its rule.
        var consumesTimeout = false;
        if (SagaHeaders.TimeoutOf(headers) is { } timeout)
        {
            if (!saga.Timeouts.TryGetValue(timeout.Name, out var ticket) || ticket.Id != timeout.Ticket)
                return SagaOutcome.StaleTimeout;
            saga.Timeouts.Remove(timeout.Name);
            consumesTimeout = true;
        }

        var definition = stateMachine.Describe();
        var rule = isNew
            ? definition.InitialRuleFor(typeof(TMessage))
            : definition.RuleFor(saga.State, typeof(TMessage));
        if (rule is null)
        {
            LogUnexpected(logger, sagaName, saga.Id, typeof(TMessage).Name, saga.StateName);
            return consumesTimeout ? SagaOutcome.Unexpected.ConsumingTimeout() : SagaOutcome.Unexpected;
        }
        if (rule.IsIgnore)
            return consumesTimeout ? SagaOutcome.Ignored.ConsumingTimeout() : SagaOutcome.Ignored;

        if (isNew)
            saga.Data = definition.Create(message);
        var typed = (SagaRule<TData, TState, TMessage>)rule;
        var context = new SagaContext<TData, TState>(sagaName, saga, isNew, headers, runtime, typed);
        foreach (var action in typed.Actions)
            await action(context, message, cancellationToken);

        Apply(sagaName, saga, isNew, typeof(TMessage).Name, typed, context, runtime);
        return SagaOutcome.Handled;
    }

    // The rule's transition (the action's, else its own) and its finish, recorded as a transition.
    private static void Apply<TData, TState, TMessage>(
        string sagaName,
        SagaEnvelope<TData, TState> saga,
        bool isNew,
        string messageName,
        SagaRule<TData, TState, TMessage> rule,
        SagaContext<TData, TState> context,
        SagaRuntime runtime)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
        where TMessage : class
    {
        var from = isNew ? null : saga.StateName;
        var target = context.RequestedState ?? rule.Target;
        var finishes = rule.Finishes || context.RequestedFinish;
        if (isNew && target is null)
            throw new InvalidOperationException(
                $"{messageName} started saga {sagaName} without moving it to a state: its Initially rule must transition.");

        var changes = runtime.ChangesFor(saga.Id);
        var moves = target is { } state && (isNew || !EqualityComparer<TState>.Default.Equals(state, saga.State));
        if (moves)
        {
            saga.State = target!.Value;
            saga.StateEnteredOnUtc = context.UtcNow;
            SagaDiagnostics.RecordTransition(sagaName, from, saga.StateName);
        }
        if (finishes)
            FinishSaga(saga, changes);
        if (moves || finishes)
            changes.Transitions.Add(new SagaTransitionRecord(
                from,
                saga.StateName,
                messageName,
                finishes,
                context.UtcNow));
    }

    // A finished saga waits for nothing: its timeouts are cancelled.
    private static void FinishSaga<TData, TState>(SagaEnvelope<TData, TState> saga, SagaChanges changes)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
    {
        saga.IsFinished = true;
        var tickets = saga.Timeouts.Values.Select(ticket => ticket.Id).ToHashSet();
        changes.Cancelled.AddRange(tickets);
        changes.Scheduled.RemoveAll(scheduled => tickets.Contains(scheduled.Ticket));
        saga.Timeouts.Clear();
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Saga {Saga} {SagaId} ignored {Message}: no rule names it in state {State}")]
    private static partial void LogUnexpected(ILogger logger, string saga, Guid sagaId, string message, string state);
}
