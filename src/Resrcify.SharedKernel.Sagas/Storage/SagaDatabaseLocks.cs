using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Rebus.Transport;

namespace Resrcify.SharedKernel.Sagas.Storage;

/// <summary>
/// One message at a time per saga across every instance of the service (<c>LockAcrossInstances()</c>), on top of
/// <see cref="SagaInstanceLocks"/>: the same keys taken as PostgreSQL session advisory locks (<c>pg_advisory_lock</c>),
/// on a connection of the message's own (opened from its DbContext's connection string), held until the message's
/// handling ends. A second instance's message of the same saga waits in the database instead of meeting the first on the
/// saga's revision. A crashed instance's locks go with its connection.
/// </summary>
/// <remarks>
/// PostgreSQL only. Keys are taken in <see cref="SagaInstanceLocks"/>' order (a correlation value, then the saga's id),
/// after the in-process lock, so two messages never wait on each other. Each message holding a lock holds a connection
/// of its own while it is handled.
/// </remarks>
internal sealed class SagaDatabaseLocks
{
    private const string HeldKey = "resrcify-saga-database-locks";

    private int _connections;

    /// <summary>How many messages hold a lock connection now: none once every message's handling ended (tests).</summary>
    public int OpenConnections()
        => Volatile.Read(ref _connections);

    /// <summary>Takes <paramref name="key"/> in the database for the message handled in <paramref name="transaction"/>.</summary>
    public async Task AcquireAsync(
        ITransactionContext transaction,
        string key,
        DbContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(context);
        var held = HeldBy(transaction, context);
        if (!held.Keys.Add(key))
            return;

        try
        {
            await held.OpenAsync(cancellationToken);
            await held.LockAsync(key, cancellationToken);
        }
        catch
        {
            held.Keys.Remove(key);
            throw;
        }
    }

    /// <summary>Gives <paramref name="key"/> back before the message's handling ends (a saga the message didn't find).</summary>
    public static void ReleaseEarly(ITransactionContext transaction, string key)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (transaction.Items.TryGetValue(HeldKey, out var items) && items is Held held && held.Keys.Remove(key))
            held.Unlock(key);
    }

    /// <summary>The 64-bit advisory key of a lock's key: FNV-1a of its UTF-8 bytes (stable across processes).</summary>
    internal static long KeyOf(string key)
    {
        var hash = 14695981039346656037UL;
        foreach (var value in Encoding.UTF8.GetBytes(key))
            hash = (hash ^ value) * 1099511628211UL;
        return unchecked((long)hash);
    }

    private Held HeldBy(ITransactionContext transaction, DbContext context)
    {
        if (transaction.Items.TryGetValue(HeldKey, out var items) && items is Held existing)
            return existing;

        var held = new Held(this, context);
        transaction.Items[HeldKey] = held;
        transaction.OnDisposed(_ => held.Dispose());
        return held;
    }

    /// <summary>A message's connection and the keys it holds on it.</summary>
    private sealed class Held(SagaDatabaseLocks owner, DbContext context) : IDisposable
    {
        private DbConnection? _connection;

        public HashSet<string> Keys { get; } = [with(StringComparer.Ordinal)];

        public async Task OpenAsync(CancellationToken cancellationToken)
        {
            if (_connection is not null)
                return;
            var factory = DbProviderFactories.GetFactory(context.Database.GetDbConnection())
                ?? throw new InvalidOperationException("The DbContext's provider can't create a connection for the saga locks.");
            var connection = factory.CreateConnection()
                ?? throw new InvalidOperationException("The DbContext's provider can't create a connection for the saga locks.");
            connection.ConnectionString = context.Database.GetConnectionString();
            await connection.OpenAsync(cancellationToken);
            _connection = connection;
            Interlocked.Increment(ref owner._connections);
        }

        public async Task LockAsync(string key, CancellationToken cancellationToken)
        {
            await using var command = Command(key);
            command.CommandText = "SELECT pg_advisory_lock(@key)";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public void Unlock(string key)
        {
            using var command = Command(key);
            command.CommandText = "SELECT pg_advisory_unlock(@key)";
            command.ExecuteNonQuery();
        }

        public void Dispose()
        {
            if (_connection is null)
                return;
            try
            {
                foreach (var key in Keys)
                    Unlock(key);
            }
            finally
            {
                // Ending the session releases whatever an unlock missed.
                Keys.Clear();
                _connection.Dispose();
                _connection = null;
                Interlocked.Decrement(ref owner._connections);
            }
        }

        // A command with the key's parameter; its text is the caller's (a literal).
        private DbCommand Command(string key)
        {
            var command = _connection!.CreateCommand();
            var parameter = command.CreateParameter();
            parameter.ParameterName = "key";
            parameter.Value = KeyOf(key);
            command.Parameters.Add(parameter);
            return command;
        }
    }
}
