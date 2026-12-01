using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rebus.Exceptions;
using Rebus.Extensions;
using Rebus.Pipeline;
using Rebus.Sagas;
using Rebus.Transport;
using Resrcify.SharedKernel.Sagas.Diagnostics;
using Resrcify.SharedKernel.Sagas.Outbox;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.UnitOfWork.Outbox;
using Resrcify.SharedKernel.UnitOfWork.Primitives;

namespace Resrcify.SharedKernel.Sagas.Storage;

/// <summary>
/// Rebus' saga storage on <typeparamref name="TDbContext"/>: the message's own DbContext (from the DI scope Rebus resolved
/// the saga's handler in), so the saga's data, what its actions changed in the context, its transitions, requests, sends
/// and timeouts (outbox messages) are saved in one transaction.
/// </summary>
/// <remarks>
/// A saga handles one message at a time in this process (<see cref="SagaInstanceLocks"/>), so its messages don't meet
/// each other's saves. A conflict still possible (the row's <c>Revision</c> moved, or a new saga's correlation value is
/// taken: a message on another replica, a write outside the saga) is Rebus' <see cref="ConcurrencyException"/>: the
/// message fails and is tried again, and then finds the saga as it is now.
/// </remarks>
internal sealed class EfSagaStorage<TDbContext>(
    SagaTypeRegistry registry,
    SagaInstanceLocks locks,
    SagaDatabaseLocks? databaseLocks = null)
    : ISagaStorage
    where TDbContext : DbContext
{
    public async Task<ISagaData> Find(Type sagaDataType, string propertyName, object propertyValue)
    {
        ArgumentNullException.ThrowIfNull(sagaDataType);
        ArgumentNullException.ThrowIfNull(propertyName);
        if (propertyValue is null)
            return null!;

        var saga = registry.OfData(sagaDataType);
        var scope = MessageScope.Current();
        var context = scope.GetRequiredService<TDbContext>();
        var transaction = MessageScope.Transaction();
        var cancellationToken = MessageScope.CancellationToken();

        // The saga is read only once this message holds it (SagaInstanceLocks): what it reads, no other message of the
        // saga in this process changes before this one's save.
        Guid id;
        if (propertyName == nameof(ISagaEnvelope.Id))
        {
            if (ParseId(propertyValue) is not { } byId)
                return null!;
            id = byId;
        }
        else
        {
            // Held even when no saga has the value: a second message starting the same saga waits, then finds it.
            var property = DataProperty(propertyName);
            var value = SagaCorrelationText.Of(SagaCorrelationText.As(propertyValue, saga.DataType.GetProperty(property)?.PropertyType));
            await AcquireAsync(
                transaction,
                SagaInstanceLocks.ForCorrelation(saga.Name, property, value),
                context,
                cancellationToken);
            if (await FindIdAsync(context, saga, property, value, cancellationToken) is not { } found)
                return null!;
            id = found;
        }

        var idLock = SagaInstanceLocks.ForId(saga.Name, id);
        await AcquireAsync(transaction, idLock, context, cancellationToken);
        var row = await context.Set<SagaInstance>()
            .FirstOrDefaultAsync(instance => instance.Id == id && instance.SagaType == saga.Name, cancellationToken);
        if (row is null)
        {
            if (databaseLocks is not null)
                SagaDatabaseLocks.ReleaseEarly(transaction, idLock);
            locks.ReleaseEarly(transaction, idLock);
            return null!;
        }

        // A finished saga ignores its messages before reading its state: one in a state renamed since loads anyway.
        return await SagaRows.LoadAsync(context, saga, row, stateMustRead: !row.IsFinished, cancellationToken);
    }

    public async Task Insert(ISagaData sagaData, IEnumerable<ISagaCorrelationProperty> correlationProperties)
    {
        ArgumentNullException.ThrowIfNull(sagaData);
        ArgumentNullException.ThrowIfNull(correlationProperties);
        if (sagaData.Revision != 0)
            throw new InvalidOperationException($"A new saga starts at revision 0, not {sagaData.Revision}.");

        var saga = registry.OfData(sagaData.GetType());
        var envelope = Envelope(sagaData);
        var scope = MessageScope.Current();
        var context = scope.GetRequiredService<TDbContext>();
        var now = scope.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;

        var row = new SagaInstance
        {
            Id = envelope.Id,
            SagaType = saga.Name,
            CreatedOnUtc = now,
        };
        Write(row, envelope, now);
        context.Add(row);
        SagaRows.Track(context, saga, envelope, insert: true);
        await SagaRows.WriteTimeoutsAsync(context, envelope, MessageScope.CancellationToken());
        foreach (var (property, value) in CorrelationValues(envelope, saga.CorrelatedProperties.Concat(DataProperties(correlationProperties))))
            context.Add(new SagaCorrelation { SagaType = saga.Name, Property = property, Value = value, SagaId = envelope.Id });

        await SaveAsync(context, scope, saga, envelope, insert: true);
    }

    public async Task Update(ISagaData sagaData, IEnumerable<ISagaCorrelationProperty> correlationProperties)
    {
        ArgumentNullException.ThrowIfNull(sagaData);
        ArgumentNullException.ThrowIfNull(correlationProperties);
        var saga = registry.OfData(sagaData.GetType());
        var envelope = Envelope(sagaData);
        var scope = MessageScope.Current();
        var context = scope.GetRequiredService<TDbContext>();
        var now = scope.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var cancellationToken = MessageScope.CancellationToken();

        var row = await context.Set<SagaInstance>().FindAsync([envelope.Id], cancellationToken)
            ?? throw new ConcurrencyException($"Saga {saga.Name} {envelope.Id} no longer exists.");
        // The revision the data was read at: the update matches only that row (EF's concurrency token).
        context.Entry(row).Property(instance => instance.Revision).OriginalValue = envelope.Revision;
        row.Revision = envelope.Revision + 1;
        Write(row, envelope, now);
        SagaRows.Track(context, saga, envelope, insert: false);
        await SagaRows.WriteTimeoutsAsync(context, envelope, cancellationToken);
        await UpdateCorrelationsAsync(context, saga, envelope, correlationProperties, cancellationToken);

        await SaveAsync(context, scope, saga, envelope, insert: false);
        sagaData.Revision = row.Revision;
    }

    public async Task Delete(ISagaData sagaData)
    {
        ArgumentNullException.ThrowIfNull(sagaData);
        var saga = registry.OfData(sagaData.GetType());
        var scope = MessageScope.Current();
        var context = scope.GetRequiredService<TDbContext>();
        var row = await context.Set<SagaInstance>().FindAsync([sagaData.Id], MessageScope.CancellationToken())
            ?? throw new ConcurrencyException($"Saga {saga.Name} {sagaData.Id} no longer exists.");
        context.Entry(row).Property(instance => instance.Revision).OriginalValue = sagaData.Revision;
        context.Remove(row);
        await SaveAsync(context, scope, saga, Envelope(sagaData), insert: false);
    }

    // The lock in this process, then (LockAcrossInstances) in the database.
    private async Task AcquireAsync(
        ITransactionContext transaction,
        string key,
        TDbContext context,
        CancellationToken cancellationToken)
    {
        await locks.AcquireAsync(transaction, key, cancellationToken);
        if (databaseLocks is not null)
            await databaseLocks.AcquireAsync(transaction, key, context, cancellationToken);
    }

    private static Guid? ParseId(object propertyValue)
        => propertyValue switch
        {
            Guid guid => guid,
            string text when Guid.TryParse(text, out var parsed) => parsed,
            _ => null,
        };

    private static async Task<Guid?> FindIdAsync(
        TDbContext context,
        SagaTypeInfo saga,
        string propertyName,
        string value,
        CancellationToken cancellationToken)
    {
        return await context.Set<SagaCorrelation>()
            .Where(correlation =>
                correlation.SagaType == saga.Name &&
                correlation.Property == propertyName &&
                correlation.Value == value)
            .Select(correlation => (Guid?)correlation.SagaId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static ISagaEnvelope Envelope(ISagaData sagaData)
        => sagaData as ISagaEnvelope
            ?? throw new InvalidOperationException($"{sagaData.GetType().Name} isn't a saga's envelope: only state machine sagas are stored here.");

    private static void Write(SagaInstance row, ISagaEnvelope envelope, DateTime now)
    {
        row.State = envelope.StateName;
        row.StateEnteredOnUtc = envelope.StateEnteredOnUtc;
        if (envelope.IsFinished && !row.IsFinished)
            row.FinishedOnUtc = now;
        row.IsFinished = envelope.IsFinished;
        row.UpdatedOnUtc = now;
    }

    // Rebus names a correlation by its path on the envelope: the data's properties are Data.<name>, stored as <name>.
    private const string DataPrefix = nameof(ISagaEnvelope.Data) + ".";

    private static string DataProperty(string path)
        => path.StartsWith(DataPrefix, StringComparison.Ordinal) ? path[DataPrefix.Length..] : path;

    private static IEnumerable<string> DataProperties(IEnumerable<ISagaCorrelationProperty> correlationProperties)
        => correlationProperties
            .Select(property => property.PropertyName)
            .Where(path => path.StartsWith(DataPrefix, StringComparison.Ordinal))
            .Select(DataProperty);

    // The correlations of the message's properties and of every property stored before (a message correlated by
    // another property, or by the saga's id alone, as a timeout is, keeps them), each at the data's value now. A changed
    // value moves: its old row goes, the new one comes (a correlation's value is its key).
    private static async Task UpdateCorrelationsAsync(
        TDbContext context,
        SagaTypeInfo saga,
        ISagaEnvelope envelope,
        IEnumerable<ISagaCorrelationProperty> correlationProperties,
        CancellationToken cancellationToken)
    {
        var stored = await context.Set<SagaCorrelation>()
            .Where(correlation => correlation.SagaId == envelope.Id)
            .ToListAsync(cancellationToken);
        var wanted = CorrelationValues(
            envelope,
            saga.CorrelatedProperties
                .Concat(DataProperties(correlationProperties))
                .Concat(stored.Select(correlation => correlation.Property)));
        foreach (var correlation in stored)
            if (!wanted.TryGetValue(correlation.Property, out var value) || value != correlation.Value)
                context.Remove(correlation);
        foreach (var (property, value) in wanted)
            if (!stored.Any(correlation => correlation.Property == property && correlation.Value == value))
                context.Add(new SagaCorrelation { SagaType = saga.Name, Property = property, Value = value, SagaId = envelope.Id });
    }

    // The data's correlation values, by property (the saga's own id, by which a timeout finds it, isn't one to store). A
    // property without a value yet (null, an empty string, its type's default, e.g. Guid.Empty) has none: sagas that
    // haven't set it don't share it.
    private static Dictionary<string, string> CorrelationValues(
        ISagaEnvelope envelope,
        IEnumerable<string> propertyNames)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var data = envelope.Data;
        foreach (var name in propertyNames.Distinct(StringComparer.Ordinal))
        {
            var value = data?.GetType().GetProperty(name)?.GetValue(data);
            if (SagaCorrelationText.HasValue(value))
                values[name] = SagaCorrelationText.Of(value!);
        }
        return values;
    }

    private static async Task SaveAsync(
        TDbContext context,
        IServiceProvider scope,
        SagaTypeInfo saga,
        ISagaEnvelope envelope,
        bool insert)
    {
        var runtime = scope.GetRequiredService<SagaRuntime>();
        var changes = runtime.TakeChanges(envelope.Id);
        var now = runtime.Time.GetUtcNow().UtcDateTime;
        var cancellationToken = MessageScope.CancellationToken();

        await AddRequestsAsync(context, envelope.Id, changes, cancellationToken);
        AddTransitions(context, saga, envelope.Id, changes);
        AddOutboxMessages(context, scope, saga, envelope.Id, changes, now);

        using var unitOfWork = new UnitOfWork<TDbContext>(context);
        try
        {
            await unitOfWork.ExecuteInTransactionAsync(
                async token =>
                {
                    await context.SaveChangesAsync(token);
                    await CancelTimeoutsAsync(context, changes.Cancelled, now, token);
                },
                cancellationToken: cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyException(exception, $"Saga {saga.Name} {envelope.Id} was changed meanwhile (revision {envelope.Revision}).");
        }
        catch (DbUpdateException exception) when (insert)
        {
            throw new ConcurrencyException(exception, $"Saga {saga.Name} {envelope.Id} couldn't start: its first save failed (another saga may hold one of its correlation values; {exception.InnerException?.Message ?? exception.Message}).");
        }

        foreach (var kind in changes.Requests.GroupBy(request => request.Kind))
            SagaDiagnostics.RecordRequestsSent(saga.Name, kind.Key, kind.Count());
    }

    // A request asked again starts its wait again; a new one is added. One query per kind for the keys already waited for.
    private static async Task AddRequestsAsync(
        TDbContext context,
        Guid sagaId,
        SagaChanges changes,
        CancellationToken cancellationToken)
    {
        foreach (var kind in changes.Requests.GroupBy(request => request.Kind))
        {
            var keys = kind.Select(request => request.ItemKey).ToList();
            var stored = await context.Set<SagaRequest>()
                .Where(request => request.SagaId == sagaId && request.Kind == kind.Key && keys.Contains(request.ItemKey))
                .ToDictionaryAsync(request => request.ItemKey, StringComparer.Ordinal, cancellationToken);
            foreach (var pending in kind)
            {
                if (stored.TryGetValue(pending.ItemKey, out var request))
                {
                    var entry = context.Entry(request);
                    if (entry.State == EntityState.Deleted)
                        entry.State = EntityState.Modified;
                    request.Ticket = pending.Ticket;
                    request.SentOnUtc = pending.SentOnUtc;
                    request.DeadlineOnUtc = pending.DeadlineOnUtc;
                    continue;
                }
                context.Add(new SagaRequest
                {
                    SagaId = sagaId,
                    Kind = pending.Kind,
                    ItemKey = pending.ItemKey,
                    Ticket = pending.Ticket,
                    SentOnUtc = pending.SentOnUtc,
                    DeadlineOnUtc = pending.DeadlineOnUtc,
                });
            }
        }
    }

    private static void AddTransitions(TDbContext context, SagaTypeInfo saga, Guid sagaId, SagaChanges changes)
    {
        foreach (var transition in changes.Transitions)
            context.Add(new SagaTransition
            {
                SagaId = sagaId,
                SagaType = saga.Name,
                FromState = transition.From,
                ToState = transition.To,
                Message = transition.Message,
                Finished = transition.Finished,
                OccurredOnUtc = transition.OccurredOnUtc,
            });
    }

    // The sends of this message: one outbox message. Each timeout: one of its own, due when the timeout is.
    private static void AddOutboxMessages(
        TDbContext context,
        IServiceProvider scope,
        SagaTypeInfo saga,
        Guid sagaId,
        SagaChanges changes,
        DateTime now)
    {
        var (serializer, json) = SagaOutboxRows.Writers(scope);
        if (changes.Sends.Count > 0)
            context.Add(SagaOutboxRows.Row(serializer, json, Guid.NewGuid(), saga.Name, sagaId, changes.Sends, now));
        foreach (var timeout in changes.Scheduled)
            context.Add(SagaOutboxRows.Row(serializer, json, timeout.Ticket, saga.Name, sagaId, [timeout.Delivery], now, timeout.DueOnUtc));
    }

    // A cancelled or replaced timeout's outbox message is marked processed, unless it went out already (then its stale
    // ticket is ignored when it arrives).
    private static async Task CancelTimeoutsAsync(
        TDbContext context,
        List<Guid> cancelled,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (cancelled.Count == 0)
            return;
        await context.Set<OutboxMessage>()
            .Where(message => cancelled.Contains(message.Id) && message.ProcessedOnUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(message => message.ProcessedOnUtc, now), cancellationToken);
    }
}

/// <summary>The DI scope and cancellation of the message Rebus is handling.</summary>
internal static class MessageScope
{
    /// <summary>
    /// The scope Rebus.ServiceProvider resolved the message's handlers in: it keeps it in the incoming step context
    /// (an <see cref="AsyncServiceScope"/>, or an <see cref="IServiceScope"/> a host put there).
    /// </summary>
    public static IServiceProvider Current()
    {
        var step = MessageContext.Current?.IncomingStepContext
            ?? throw new InvalidOperationException("The saga storage is used only while Rebus handles a message.");
        if (step.Load<AsyncServiceScope?>() is { } asyncScope)
            return asyncScope.ServiceProvider;
        if (step.Load<IServiceScope>() is { } scope)
            return scope.ServiceProvider;
        throw new InvalidOperationException(
            "Rebus resolved the message's handlers without a DI scope: the sagas need Rebus.ServiceProvider's handler activator.");
    }

    public static CancellationToken CancellationToken()
        => MessageContext.Current?.GetCancellationToken() ?? System.Threading.CancellationToken.None;

    /// <summary>The transaction context of the message Rebus is handling: what it holds is released when it ends.</summary>
    public static ITransactionContext Transaction()
        => MessageContext.Current?.TransactionContext
            ?? throw new InvalidOperationException("The saga storage is used only while Rebus handles a message.");
}

/// <summary>A correlation value as stored: invariant text, a <see cref="Guid"/> in its "D" format.</summary>
internal static class SagaCorrelationText
{
    /// <summary>Whether <paramref name="value"/> is one to correlate by: not null, an empty string or its type's default.</summary>
    public static bool HasValue(object? value)
        => value switch
        {
            null => false,
            string text => text.Length > 0,
            _ when value.GetType().IsValueType => !value.Equals(Activator.CreateInstance(value.GetType())),
            _ => true,
        };

    /// <summary>
    /// <paramref name="value"/> (a message's) as <paramref name="type"/> (the data property's), so it is written as the
    /// stored value is: a Guid sent as text, a number sent as another numeric type. Left as it is when it doesn't convert.
    /// </summary>
    public static object As(object value, Type? type)
    {
        var target = type is null ? null : Nullable.GetUnderlyingType(type) ?? type;
        if (target is null || target.IsInstanceOfType(value))
            return value;
        if (target == typeof(Guid))
            return value is string text && Guid.TryParse(text, out var guid) ? guid : value;
        try
        {
            return value is IConvertible ? Convert.ChangeType(value, target, CultureInfo.InvariantCulture) : value;
        }
        catch (Exception exception) when (exception is InvalidCastException or FormatException or OverflowException)
        {
            return value;
        }
    }

    public static string Of(object value)
        => value switch
        {
            Guid guid => guid.ToString("D"),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
}
