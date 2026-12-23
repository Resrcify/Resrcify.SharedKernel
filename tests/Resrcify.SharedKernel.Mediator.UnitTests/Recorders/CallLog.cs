using System.Collections.Generic;

namespace Resrcify.SharedKernel.Mediator.UnitTests.Recorders;

/// <summary>What the module tests' handlers, behaviors and units of work did, in order.</summary>
internal sealed class CallLog
{
    private readonly List<string> _calls = [];

    public IReadOnlyList<string> Calls => _calls;

    public void Add(string call)
    {
        lock (_calls)
            _calls.Add(call);
    }
}
