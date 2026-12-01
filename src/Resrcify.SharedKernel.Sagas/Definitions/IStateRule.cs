using System;
using System.Collections.Generic;

namespace Resrcify.SharedKernel.Sagas.Definitions;

/// <summary>Where a rule may take the saga: what the validation and the diagram read.</summary>
internal interface IStateRule<out TState>
    : ISagaRule
    where TState : struct, Enum
{
    IEnumerable<TState> Targets();

    bool Finishes { get; }

    bool MayFinishSaga { get; }
}
