using System;
using System.Collections.Generic;

namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>
/// A registered saga: its name (stored with its rows, in logs and metrics), its types and its own StuckAfter (the
/// options' when <see langword="null"/>).
/// </summary>
internal sealed record SagaTypeInfo(
    string Name,
    Type SagaType,
    Type DataType,
    Type StateType,
    TimeSpan? StuckAfter,
    IReadOnlyCollection<string> CorrelatedProperties)
{
    /// <summary>What Rebus stores of the saga: its envelope around the data (<c>SagaEnvelope&lt;TData, TState&gt;</c>).</summary>
    public Type EnvelopeType { get; } = typeof(SagaEnvelope<,>).MakeGenericType(DataType, StateType);
}

/// <summary>Every saga the service registered, by name and by data type.</summary>
internal sealed class SagaTypeRegistry
{
    private readonly Dictionary<Type, SagaTypeInfo> _byDataType = [];
    private readonly Dictionary<string, SagaTypeInfo> _byName = [with(StringComparer.Ordinal)];
    private readonly Dictionary<Type, string> _sagaOfMessage = [];

    public IReadOnlyCollection<SagaTypeInfo> All => _byName.Values;

    public void Add(SagaTypeInfo saga)
    {
        if (_byName.ContainsKey(saga.Name))
            throw new InvalidOperationException($"Two sagas are named {saga.Name}.");
        if (_byDataType.ContainsKey(saga.DataType))
            throw new InvalidOperationException($"Two sagas store {saga.DataType.Name}: each saga needs a data type of its own.");
        _byName[saga.Name] = saga;
        _byDataType[saga.DataType] = saga;
        _byDataType[saga.EnvelopeType] = saga;
    }

    /// <summary>
    /// Takes <paramref name="messageType"/> for <paramref name="saga"/>. A message type is one saga's: Rebus runs every
    /// handler of a message in one scope before any saga is saved, so two sagas would save each other's work.
    /// </summary>
    public void AddMessage(string saga, Type messageType)
    {
        if (_sagaOfMessage.TryGetValue(messageType, out var other) && !string.Equals(other, saga, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"{messageType.Name} is handled by the sagas {other} and {saga}: a message type belongs to one saga.");
        _sagaOfMessage[messageType] = saga;
    }

    public SagaTypeInfo OfData(Type dataType)
        => _byDataType.TryGetValue(dataType, out var saga)
            ? saga
            : throw new InvalidOperationException($"No saga stores {dataType.Name}: register it with AddSaga.");

    public SagaTypeInfo? Named(string name)
        => _byName.GetValueOrDefault(name);
}
