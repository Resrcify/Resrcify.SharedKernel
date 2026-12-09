using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.IntegrationTesting.Waiting;

namespace Resrcify.SharedKernel.IntegrationTesting.Requests;

/// <summary>
/// Every request a test host's mediator handled, with its answer (or what it threw), in the order they finished: the
/// signal that a message the host consumed, or a job's command, has had its whole effect. A test that must show
/// something changed nothing waits for the request that would have changed it (<see cref="WaitForAsync{TRequest}"/>),
/// then reads the state: no settle delay that a slow run outlasts. Fed by <c>RecordHandledRequests</c>.
/// </summary>
/// <remarks>
/// Recorded outermost by default, outside every other pipeline behavior, so a command is here only once its unit of
/// work has committed. Recorded innermost (<see cref="HandledRequestsPosition.Innermost"/>), right around the handler,
/// <see cref="StepsOf{TRequest}"/> shows how requests of a type entered and left their handler (one at a time under a
/// non-concurrent lock, or overlapping).
/// </remarks>
public sealed class HandledRequests
{
    private readonly AwaitableLog<HandledRequest> _finished = new();
    private readonly AwaitableLog<(long Sequence, object Request)> _entered = new();
    private readonly Lock _numbering = new();
    private readonly List<(Type Request, HandlingStep Step)> _steps = [];
    private long _sequence;

    /// <summary>Every request that finished, with its answer, in the order they finished.</summary>
    public IReadOnlyList<HandledRequest> All
        => _finished.Entries;

    /// <summary>
    /// What happened to requests of type <typeparamref name="TRequest"/> so far, in order: <see cref="HandlingStep.Entered"/>
    /// as one reached the recording behavior, <see cref="HandlingStep.Left"/> as one came back out of it.
    /// </summary>
    public IReadOnlyList<HandlingStep> StepsOf<TRequest>()
    {
        lock (_numbering)
            return [.. _steps.Where(step => step.Request == typeof(TRequest)).Select(step => step.Step)];
    }

    /// <summary>
    /// The first <paramref name="count"/> <typeparamref name="TRequest"/>s <paramref name="match"/> accepts (every one
    /// when not given) that finished, with their answers: at once if they did already, or as soon as the last of them
    /// does. Only a hang ends the wait (<see cref="HangGuard"/>).
    /// </summary>
    /// <param name="match">Which requests count; every <typeparamref name="TRequest"/> when null.</param>
    /// <param name="count">How many to wait for.</param>
    public async Task<IReadOnlyList<HandledRequest>> WaitForAsync<TRequest>(
        Func<TRequest, bool>? match = null,
        int count = 1)
        where TRequest : class
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        var matches = match ?? (_ => true);
        var found = new List<HandledRequest>(count);
        var after = 0L;
        while (found.Count < count)
        {
            var previous = after;
            var next = await HangGuard.AwaitAsync(
                _finished.WaitForAsync(handled =>
                    handled.Sequence > previous && handled.Request is TRequest request && matches(request)),
                $"{count} matching {typeof(TRequest).Name} handled ({found.Count} so far)",
                () => Task.FromResult(Describe()));
            found.Add(next);
            after = next.Sequence;
        }

        return found;
    }

    /// <summary>
    /// The first <typeparamref name="TRequest"/> <paramref name="match"/> accepts that reached the recording behavior:
    /// at once if one did already, or as soon as one does. With the recorder innermost, the request is then in its
    /// handler (or about to be).
    /// </summary>
    public async Task<TRequest> WaitUntilEnteredAsync<TRequest>(Func<TRequest, bool>? match = null)
        where TRequest : class
    {
        var matches = match ?? (_ => true);
        var entered = await HangGuard.AwaitAsync(
            _entered.WaitForAsync(entry => entry.Request is TRequest request && matches(request)),
            $"a matching {typeof(TRequest).Name} to be handled",
            () => Task.FromResult(Describe()));
        return (TRequest)entered.Request;
    }

    internal void Entered(object request)
    {
        lock (_numbering)
        {
            _steps.Add((request.GetType(), HandlingStep.Entered));
            _entered.Add((++_sequence, request));
        }
    }

    // Numbered and added in one step, so the log's order is the numbers' order.
    internal void Left(
        object request,
        object? response,
        Exception? exception)
    {
        lock (_numbering)
        {
            _steps.Add((request.GetType(), HandlingStep.Left));
            _finished.Add(new HandledRequest(++_sequence, request, response, exception));
        }
    }

    private string Describe()
    {
        var handled = _finished.Entries;
        return handled.Count == 0
            ? "Nothing was handled."
            : "Handled: " + string.Join(", ", handled
                .GroupBy(entry => entry.Request.GetType().Name, StringComparer.Ordinal)
                .Select(group => $"{group.Key} x{group.Count()}")) + ".";
    }
}
