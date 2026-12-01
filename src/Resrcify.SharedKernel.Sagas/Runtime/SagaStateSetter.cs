using System;
using System.Collections.Concurrent;
using System.Reflection;
using Resrcify.SharedKernel.Abstractions.Sagas;

namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>
/// Sets a saga data's state through its <c>State</c> property's own setter, private or not: the data keeps it out of
/// its API (a domain aggregate's state moves only through the saga), the runtime alone sets it.
/// </summary>
internal static class SagaStateSetter
{
    private static readonly ConcurrentDictionary<Type, MethodInfo> Setters = new();

    public static void Set<TState>(ISagaData<TState> data, TState state)
        where TState : struct, Enum
        => Setters.GetOrAdd(data.GetType(), FindSetter, typeof(TState)).Invoke(data, [state]);

    private static MethodInfo FindSetter(Type dataType, Type stateType)
    {
        for (var type = dataType; type is not null; type = type.BaseType)
            if (type.GetProperty(nameof(ISagaData<DayOfWeek>.State)) is { } property
                && property.PropertyType == stateType
                && property.GetSetMethod(nonPublic: true) is { } setter)
                return setter;
        throw new InvalidOperationException(
            $"{dataType.Name}.State has no setter: the saga runtime sets the state (a private setter is enough).");
    }
}
