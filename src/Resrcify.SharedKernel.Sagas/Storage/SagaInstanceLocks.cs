using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebus.Transport;

namespace Resrcify.SharedKernel.Sagas.Storage;

/// <summary>
/// One message at a time per saga, in this process: the saga storage takes a saga's lock before it reads the saga, and
/// the message keeps it until its handling ends (its transaction context's <c>OnDisposed</c>). A second message of the
/// same saga waits instead of reading the saga beside the first and failing on its revision. A message found by a
/// correlation value (not the saga's id) holds that value's lock too, so a second message starting the same saga waits
/// and then finds the saga the first one started. Locks are always taken in that order (a correlation value, then the
/// saga's id), and a message that finds no saga by an id holds nothing for it, so two messages never wait on each other.
/// </summary>
/// <remarks>
/// In-process only: with several replicas consuming one queue, two messages of a saga on two replicas still meet the
/// revision check (Rebus' <c>ConcurrencyException</c>, the message tried again).
/// </remarks>
internal sealed class SagaInstanceLocks
{
    private const string HeldKey = "resrcify-saga-locks";

    private readonly Dictionary<string, Entry> _entries = [with(StringComparer.Ordinal)];

    /// <summary>The lock of a saga's id.</summary>
    public static string ForId(string sagaName, Guid id)
        => $"{sagaName}|id|{id:D}";

    /// <summary>The lock of a saga's correlation value.</summary>
    public static string ForCorrelation(string sagaName, string property, string value)
        => $"{sagaName}|{property}|{value}";

    /// <summary>
    /// Takes <paramref name="key"/> for the message handled in <paramref name="transaction"/>, released when its handling
    /// ends. Nothing to wait for when the message holds it already.
    /// </summary>
    public async Task AcquireAsync(ITransactionContext transaction, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var held = HeldBy(transaction);
        if (held.Contains(key))
            return;

        await WaitAsync(key, cancellationToken);
        held.Add(key);
    }

    /// <summary>Gives <paramref name="key"/> back before the message's handling ends (a saga the message didn't find).</summary>
    public void ReleaseEarly(ITransactionContext transaction, string key)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (HeldBy(transaction).Remove(key))
            Release(key);
    }

    /// <summary>How many messages wait for a lock now (tests).</summary>
    public int Waiting
    {
        get
        {
            lock (_entries)
                return _entries.Values.Sum(entry => entry.Users - 1);
        }
    }

    /// <summary>How many locks are held now: none once every message's handling ended (tests).</summary>
    public int Held
    {
        get
        {
            lock (_entries)
                return _entries.Count;
        }
    }

    private HashSet<string> HeldBy(ITransactionContext transaction)
    {
        if (transaction.Items.TryGetValue(HeldKey, out var items) && items is HashSet<string> existing)
            return existing;

        var held = new HashSet<string>(StringComparer.Ordinal);
        transaction.Items[HeldKey] = held;
        transaction.OnDisposed(_ => ReleaseAll(held));
        return held;
    }

    private void ReleaseAll(HashSet<string> held)
    {
        foreach (var key in held)
            Release(key);
        held.Clear();
    }

    private async Task WaitAsync(string key, CancellationToken cancellationToken)
    {
        Entry entry;
        lock (_entries)
        {
            if (!_entries.TryGetValue(key, out entry!))
            {
                entry = new Entry();
                _entries[key] = entry;
            }
            entry.Users++;
        }

        try
        {
            await entry.Gate.WaitAsync(cancellationToken);
        }
        catch
        {
            Leave(key, entry);
            throw;
        }
    }

    private void Release(string key)
    {
        Entry entry;
        lock (_entries)
            entry = _entries[key];
        entry.Gate.Release();
        Leave(key, entry);
    }

    private void Leave(string key, Entry entry)
    {
        lock (_entries)
        {
            entry.Users--;
            if (entry.Users == 0)
            {
                _entries.Remove(key);
                entry.Gate.Dispose();
            }
        }
    }

    /// <summary>A key's gate and how many messages hold it or wait for it.</summary>
    private sealed class Entry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public int Users { get; set; }
    }
}
