using System.Threading;
using System.Threading.Tasks;

namespace Resrcify.SharedKernel.IntegrationTesting.Waiting;

/// <summary>
/// Holds calls at a point in a stand-in until the test lets them go, so the test can act while a call is in flight (a
/// second request while the first holds its lock, a shutdown in the middle of a save): <see cref="Hold"/> (every call
/// from now on) or <see cref="HoldNext"/> (only the next one), then <see cref="WaitUntilHeldAsync"/> for a call to
/// arrive, then <see cref="Release"/>. The stand-in calls <see cref="PassAsync"/> at the point; while nothing is held it
/// returns at once. Safe from any thread; a waiter's continuation never runs inside the gate's own calls.
/// </summary>
/// <example>
/// <code>
/// // The stand-in: a delegating handler in front of the upstream.
/// await gate.PassAsync(cancellationToken);
/// return await base.SendAsync(request, cancellationToken);
///
/// // The test.
/// gate.Hold();
/// var first = client.PostAsync(...);
/// await HangGuard.AwaitAsync(gate.WaitUntilHeldAsync(), "the first call to reach the upstream");
/// // ... act while it is held ...
/// gate.Release();
/// </code>
/// </example>
public sealed class Gate
{
    private readonly Lock _gate = new();
    private TaskCompletionSource? _released;
    private TaskCompletionSource _held = NewSignal();
    private bool _holding;
    private bool _onlyNext;
    private int _heldCount;

    /// <summary>How many calls are held now.</summary>
    public int HeldCount
    {
        get
        {
            lock (_gate)
                return _heldCount;
        }
    }

    /// <summary>Holds every call that arrives from now on, until <see cref="Release"/>.</summary>
    public void Hold()
        => Arm(onlyNext: false);

    /// <summary>Holds the next call that arrives, and only that one, until <see cref="Release"/>.</summary>
    public void HoldNext()
        => Arm(onlyNext: true);

    /// <summary>Completes once a call is held, since the last <see cref="Hold"/> or <see cref="HoldNext"/>.</summary>
    public Task WaitUntilHeldAsync()
    {
        lock (_gate)
            return _held.Task;
    }

    /// <summary>Lets the held calls go on, and every one after them at once.</summary>
    public void Release()
    {
        TaskCompletionSource? released;
        lock (_gate)
        {
            released = _released;
            _released = null;
            _holding = false;
            _onlyNext = false;
        }

        released?.TrySetResult();
    }

    /// <summary>
    /// The point a call is held at: returns at once while nothing is held, else when <see cref="Release"/> is called (or
    /// <paramref name="cancellationToken"/> is cancelled, which throws).
    /// </summary>
    public async Task PassAsync(CancellationToken cancellationToken = default)
    {
        Task released;
        TaskCompletionSource held;
        lock (_gate)
        {
            if (!_holding || _released is null)
                return;

            released = _released.Task;
            held = _held;
            _heldCount++;
            if (_onlyNext)
                _holding = false;
        }

        held.TrySetResult();
        try
        {
            await released.WaitAsync(cancellationToken);
        }
        finally
        {
            lock (_gate)
                _heldCount--;
        }
    }

    private void Arm(bool onlyNext)
    {
        lock (_gate)
        {
            _released ??= NewSignal();
            _held = NewSignal();
            _holding = true;
            _onlyNext = onlyNext;
        }
    }

    private static TaskCompletionSource NewSignal()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
