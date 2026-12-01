using System;
using System.Collections.Generic;
using System.Linq;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Sagas.Data;

namespace Resrcify.SharedKernel.Sagas.Definitions;

/// <summary>What <see cref="SagaDefinition{TData, TState}.Validate"/> checks.</summary>
internal static class SagaDefinitionValidation
{
    public static IReadOnlyList<string> Validate<TData, TState>(SagaDefinition<TData, TState> definition)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
    {
        var problems = new List<string>(definition.DeclarationProblems);
        ValidateStarts(definition, problems);
        var (reached, open) = Reach(definition);
        ValidateReachability(definition, reached, problems);
        ValidateExits(definition, open, problems);
        return problems;
    }

    /// <summary>The rules that apply in <paramref name="state"/>: its own, then <c>DuringAny</c>'s for the other messages.</summary>
    public static IEnumerable<IStateRule<TState>> RulesIn<TData, TState>(
        SagaDefinition<TData, TState> definition,
        TState state)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
    {
        var own = definition.StateRules.TryGetValue(state, out var stateRules) ? stateRules : [];
        foreach (var rule in own.OfType<IStateRule<TState>>())
            yield return rule;
        foreach (var rule in definition.AnyStateRules
            .OfType<IStateRule<TState>>()
            .Where(rule => !own.Any(existing => existing.MessageType == rule.MessageType)))
            yield return rule;
    }

    /// <summary>
    /// The states the saga can reach from its starts (<c>Reached</c>), and those it can be in without having finished
    /// (<c>Open</c>): only an open state's rules apply, a state entered only by finishing is final.
    /// </summary>
    public static (HashSet<TState> Reached, HashSet<TState> Open) Reach<TData, TState>(SagaDefinition<TData, TState> definition)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
    {
        var reached = new HashSet<TState>();
        var open = new HashSet<TState>();
        var pending = new Queue<TState>();
        void Follow(IStateRule<TState> rule)
        {
            foreach (var target in rule.Targets())
            {
                reached.Add(target);
                if (!rule.Finishes && open.Add(target))
                    pending.Enqueue(target);
            }
        }

        foreach (var rule in definition.InitialRules.OfType<IStateRule<TState>>())
            Follow(rule);
        while (pending.TryDequeue(out var state))
            foreach (var rule in RulesIn(definition, state))
                Follow(rule);
        return (reached, open);
    }

    private static void ValidateStarts<TData, TState>(SagaDefinition<TData, TState> definition, List<string> problems)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
    {
        if (!definition.InitialRules.Any(rule => !rule.IsIgnore))
            problems.Add("No Initially rule: nothing starts the saga.");

        foreach (var rule in definition.InitialRules.OfType<IStateRule<TState>>().Where(rule => !rule.IsIgnore))
        {
            if (!rule.Targets().Any())
                problems.Add($"Initially, {rule.MessageType.Name} moves the saga to no state.");
            if (!definition.HasCorrelation(rule.MessageType))
                problems.Add($"{rule.MessageType.Name} starts the saga but nothing correlates it: every one would start a new saga.");
            if (!definition.CanCreate(rule.MessageType))
                problems.Add($"{rule.MessageType.Name} starts the saga but nothing creates its {typeof(TData).Name}: give it a factory (CreateWith<{rule.MessageType.Name}>) or a public parameterless constructor.");
        }
    }

    private static void ValidateReachability<TData, TState>(
        SagaDefinition<TData, TState> definition,
        HashSet<TState> reached,
        List<string> problems)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
    {
        foreach (var state in Enum.GetValues<TState>().Where(state => !reached.Contains(state)))
        {
            if (definition.StateRules.ContainsKey(state))
                problems.Add($"During({state}) can't be reached.");
            // The default value is a placeholder unless something names it.
            else if (!EqualityComparer<TState>.Default.Equals(state, default))
                problems.Add($"{state} can't be reached.");
        }
    }

    // A state the saga is in without having finished must have a way on: a rule to another state, or one that finishes.
    private static void ValidateExits<TData, TState>(
        SagaDefinition<TData, TState> definition,
        HashSet<TState> open,
        List<string> problems)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
    {
        foreach (var state in Enum.GetValues<TState>().Where(open.Contains))
        {
            var leaves = RulesIn(definition, state).Any(rule =>
                rule.Finishes ||
                rule.MayFinishSaga ||
                rule.Targets().Any(target => !EqualityComparer<TState>.Default.Equals(target, state)));
            if (!leaves)
                problems.Add($"{state} can't be left: no rule moves the saga on or finishes it.");
        }
    }
}
