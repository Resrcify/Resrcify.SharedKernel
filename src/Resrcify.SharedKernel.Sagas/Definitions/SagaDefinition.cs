using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Rebus.Sagas;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Definitions;

/// <summary>
/// A saga's state machine: the messages that start it (<see cref="Initially"/>), what each state does with each message
/// (<see cref="During"/>, <see cref="DuringAny"/>), and how a message finds its saga (<see cref="Correlate{TMessage}"/>;
/// every message the saga sent itself finds it by <see cref="SagaHeaders.SagaId"/>).
/// </summary>
/// <remarks>
/// In a state, a message's rule is the one <see cref="During"/> gives it there, else the one <see cref="DuringAny"/> gives
/// it; a message neither names is unexpected (logged, counted, nothing saved). A finished saga ignores everything.
/// </remarks>
public sealed class SagaDefinition<TData, TState>
    where TData : class, ISagaData<TState>
    where TState : struct, Enum
{
    private readonly List<ISagaRule> _initially = [];
    private readonly Dictionary<TState, List<ISagaRule>> _during = [];
    private readonly List<ISagaRule> _duringAny = [];
    private readonly Dictionary<Type, List<Action<ICorrelationConfig<SagaEnvelope<TData, TState>>>>> _correlations = [];
    private readonly Dictionary<Type, List<Action<TData, object>>> _startValues = [];
    private readonly Dictionary<Type, Func<object, TData>> _factories = [];
    private readonly HashSet<string> _correlatedProperties = new(StringComparer.Ordinal);
    private readonly List<Type> _messageTypes = [];
    private readonly List<Type> _initiatingTypes = [];
    private readonly List<string> _problems = [];

    internal SagaDefinition()
    {
    }

    /// <summary>A new rule for <typeparamref name="TMessage"/>, to pass to <see cref="Initially"/> or <see cref="During"/>.</summary>
    public SagaRule<TData, TState, TMessage> When<TMessage>()
        where TMessage : class
        => new();

    /// <summary>The messages that start the saga, when no saga is found for them. Each must move it to a state.</summary>
    public void Initially(params ISagaRule[] rules)
    {
        Add(_initially, rules, "Initially");
        foreach (var rule in rules.Where(rule => !rule.IsIgnore && !_initiatingTypes.Contains(rule.MessageType)))
            _initiatingTypes.Add(rule.MessageType);
    }

    /// <summary>What the saga does with each message while in <paramref name="state"/>.</summary>
    public void During(TState state, params ISagaRule[] rules)
    {
        if (!_during.TryGetValue(state, out var stateRules))
            _during[state] = stateRules = [];
        Add(stateRules, rules, $"During({state})");
    }

    /// <summary>What the saga does with each message in every state whose <see cref="During"/> doesn't name it.</summary>
    public void DuringAny(params ISagaRule[] rules)
        => Add(_duringAny, rules, "DuringAny");

    /// <summary>
    /// A <typeparamref name="TMessage"/> finds its saga where <paramref name="toData"/> equals
    /// <paramref name="fromMessage"/>; a saga it starts gets that value. The value is stored as text
    /// (<c>SagaCorrelations</c>), unique per saga type and property.
    /// </summary>
    public void Correlate<TMessage>(
        Func<TMessage, object?> fromMessage,
        Expression<Func<TData, object?>> toData)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(fromMessage);
        ArgumentNullException.ThrowIfNull(toData);
        // Rebus sees the data inside the saga's envelope: saga => saga.Data.<property> (its non-nullable object).
        var saga = Expression.Parameter(typeof(SagaEnvelope<TData, TState>), "saga");
        var data = Expression.Property(saga, nameof(SagaEnvelope<TData, TState>.Data));
        var expression = Expression.Lambda<Func<SagaEnvelope<TData, TState>, object>>(
            new ParameterSwap(toData.Parameters[0], data).Visit(toData.Body),
            saga);
        CorrelationsOf(typeof(TMessage)).Add(config => config.Correlate<TMessage>(message => fromMessage(message)!, expression));

        // A saga it starts gets the value (unless its factory made the data): Rebus sets it only when a message has one
        // correlation, and every message also correlates by the saga id header.
        var property = PropertyOf(toData);
        _correlatedProperties.Add(property.Name);
        StartValuesOf(typeof(TMessage)).Add((data, message) => property.SetValue(
            data,
            ConvertTo(fromMessage((TMessage)message), property.PropertyType)));
    }

    /// <summary>
    /// A saga <typeparamref name="TMessage"/> starts gets its data from <paramref name="create"/> (a domain aggregate's
    /// factory: <c>message =&gt; Sync.Create(message.EventId, ...)</c>), which sets its correlation values itself. Data
    /// with a public parameterless constructor needs none: it is made with it and gets the message's correlation values.
    /// </summary>
    public void CreateWith<TMessage>(Func<TMessage, TData> create)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(create);
        if (_factories.ContainsKey(typeof(TMessage)))
            _problems.Add($"CreateWith names {typeof(TMessage).Name} twice.");
        _factories[typeof(TMessage)] = message => create((TMessage)message);
    }

    /// <summary>Every message type a rule names, in the order first named.</summary>
    public IReadOnlyList<Type> MessageTypes => _messageTypes;

    /// <summary>The message types that start the saga.</summary>
    public IReadOnlyList<Type> InitiatingTypes => _initiatingTypes;

    /// <summary>
    /// What is wrong with the state machine, none when nothing is: a start without a state to go to, a state that can't
    /// be reached, a state that can't be left (a non-final state no rule leaves), a message named twice in one section,
    /// a starting message nothing correlates.
    /// </summary>
    public IReadOnlyList<string> Validate()
        => SagaDefinitionValidation.Validate(this);

    /// <summary>The state machine as a Mermaid <c>stateDiagram-v2</c>, in the order the rules were declared.</summary>
    public string ToMermaid()
        => SagaDefinitionDiagram.ToMermaid(this);

    internal IReadOnlyList<ISagaRule> InitialRules => _initially;

    internal IReadOnlyDictionary<TState, List<ISagaRule>> StateRules => _during;

    internal IReadOnlyList<ISagaRule> AnyStateRules => _duringAny;

    internal IReadOnlyList<string> DeclarationProblems => _problems;

    internal bool HasCorrelation(Type messageType)
        => _correlations.ContainsKey(messageType);

    /// <summary>The rule for a new saga's <paramref name="messageType"/>, if it starts one.</summary>
    internal ISagaRule? InitialRuleFor(Type messageType)
        => _initially.FirstOrDefault(rule => rule.MessageType == messageType);

    /// <summary>The rule for <paramref name="messageType"/> in <paramref name="state"/>, if any.</summary>
    internal ISagaRule? RuleFor(TState state, Type messageType)
        => (_during.TryGetValue(state, out var stateRules)
            ? stateRules.FirstOrDefault(rule => rule.MessageType == messageType)
            : null)
            ?? _duringAny.FirstOrDefault(rule => rule.MessageType == messageType);

    /// <summary>Adds <typeparamref name="TMessage"/>'s correlations to Rebus' (the saga id header first).</summary>
    /// <summary>
    /// Every data property a message correlates by: the storage keeps a correlation row for each that has a value, so a
    /// message correlated by any of them finds the saga, whichever message set it.
    /// </summary>
    internal IReadOnlyCollection<string> CorrelatedProperties => _correlatedProperties;

    internal bool CanCreate(Type messageType)
        => _factories.ContainsKey(messageType) || typeof(TData).GetConstructor(Type.EmptyTypes) is not null;

    // The data of a saga the message starts: its factory's, or made with the data's constructor and given the message's
    // correlation values.
    internal TData Create(object message)
    {
        if (_factories.TryGetValue(message.GetType(), out var create))
            return create(message)
                ?? throw new InvalidOperationException($"CreateWith<{message.GetType().Name}> made no {typeof(TData).Name}.");

        var data = Activator.CreateInstance<TData>();
        if (_startValues.TryGetValue(message.GetType(), out var setters))
            foreach (var set in setters)
                set(data, message);
        return data;
    }

    internal void ApplyCorrelations<TMessage>(ICorrelationConfig<SagaEnvelope<TData, TState>> config)
        where TMessage : class
    {
        config.CorrelateHeader<TMessage>(SagaHeaders.SagaId, saga => saga.Id);
        if (_correlations.TryGetValue(typeof(TMessage), out var correlations))
            foreach (var correlate in correlations)
                correlate(config);
    }

    /// <summary>Gives a saga <paramref name="message"/> starts the correlation values it carries.</summary>
    private List<Action<TData, object>> StartValuesOf(Type messageType)
    {
        if (!_startValues.TryGetValue(messageType, out var setters))
            _startValues[messageType] = setters = [];
        return setters;
    }

    private static PropertyInfo PropertyOf(Expression<Func<TData, object?>> toData)
    {
        var body = toData.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : toData.Body;
        return body is MemberExpression { Member: PropertyInfo property, Expression: ParameterExpression } && property.CanWrite
            ? property
            : throw new ArgumentException($"A correlation names a settable property of {typeof(TData).Name} itself (not a nested one), e.g. data => data.OrderId.", nameof(toData));
    }

    private static object? ConvertTo(object? value, Type propertyType)
    {
        if (value is null || propertyType.IsInstanceOfType(value))
            return value;
        var target = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        return target == typeof(Guid) && value is string text
            ? Guid.Parse(text)
            : Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
    }

    private List<Action<ICorrelationConfig<SagaEnvelope<TData, TState>>>> CorrelationsOf(Type messageType)
    {
        if (!_correlations.TryGetValue(messageType, out var correlations))
            _correlations[messageType] = correlations = [];
        return correlations;
    }

    private void Add(List<ISagaRule> section, ISagaRule[] rules, string sectionName)
    {
        ArgumentNullException.ThrowIfNull(rules);
        foreach (var rule in rules)
        {
            ArgumentNullException.ThrowIfNull(rule);
            if (section.Any(existing => existing.MessageType == rule.MessageType))
                _problems.Add($"{sectionName} names {rule.MessageType.Name} twice.");
            section.Add(rule);
            if (!_messageTypes.Contains(rule.MessageType))
                _messageTypes.Add(rule.MessageType);
        }
    }

    // The data's parameter replaced by the envelope's data.
    private sealed class ParameterSwap(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
            => node == from ? to : base.VisitParameter(node);
    }
}
