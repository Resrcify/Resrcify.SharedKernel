using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Sagas.Data;

namespace Resrcify.SharedKernel.Sagas.Definitions;

/// <summary>Draws a state machine as Mermaid (<see cref="SagaDefinition{TData, TState}.ToMermaid"/>).</summary>
internal static class SagaDefinitionDiagram
{
    public static string ToMermaid<TData, TState>(SagaDefinition<TData, TState> definition)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
    {
        var lines = new List<string> { "stateDiagram-v2" };
        var finals = new List<TState>();
        foreach (var rule in definition.InitialRules.OfType<IStateRule<TState>>())
            AddEdges(lines, finals, "[*]", rule);

        foreach (var state in StatesInOrder(definition))
            foreach (var rule in SagaDefinitionValidation.RulesIn(definition, state))
                AddEdges(lines, finals, state.ToString(), rule);

        foreach (var final in finals)
            AddLine(lines, $"    {final} --> [*]");

        var diagram = new StringBuilder();
        foreach (var line in lines)
            diagram.Append(line).Append('\n');
        return diagram.ToString();
    }

    // The states the saga can be in unfinished (only their rules apply), in the enum's order.
    private static IEnumerable<TState> StatesInOrder<TData, TState>(SagaDefinition<TData, TState> definition)
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
    {
        var (_, open) = SagaDefinitionValidation.Reach(definition);
        return Enum.GetValues<TState>().Where(open.Contains);
    }

    private static void AddEdges<TState>(
        List<string> lines,
        List<TState> finals,
        string from,
        IStateRule<TState> rule)
        where TState : struct, Enum
    {
        if (rule.IsIgnore)
            return;

        var label = rule.MessageType.Name;
        foreach (var target in rule.Targets())
        {
            if (target.ToString() != from)
                AddLine(lines, $"    {from} --> {target} : {label}");
            if (rule.Finishes && !finals.Contains(target))
                finals.Add(target);
        }

        var finishesWhereItIs = rule.Finishes && !rule.Targets().Any();
        if (rule.MayFinishSaga || finishesWhereItIs)
            AddLine(lines, $"    {from} --> [*] : {label}");
    }

    private static void AddLine(List<string> lines, string line)
    {
        if (!lines.Contains(line))
            lines.Add(line);
    }
}
