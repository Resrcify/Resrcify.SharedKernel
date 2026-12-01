using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Storage;

/// <summary>
/// A saga's rows to and from its envelope: the header (<see cref="SagaInstance"/>) and its timeouts
/// (<see cref="SagaTimeout"/>) are the envelope's, the data row (the service's table, keyed by the saga's id) its data.
/// </summary>
internal static class SagaRows
{
    /// <summary>
    /// The saga of <paramref name="row"/>: its data, tracked by <paramref name="context"/>, in an envelope with the
    /// header's state and the timeouts. A state the state machine no longer has throws when <paramref name="stateMustRead"/>
    /// (the data's state is then the enum's default; <see cref="StateRead"/> says whether it read). A missing data row
    /// throws unless <paramref name="dataMustExist"/> is false (the envelope's data is then null: the administration
    /// still shows and stops such a saga).
    /// </summary>
    public static async Task<ISagaEnvelope> LoadAsync(
        DbContext context,
        SagaTypeInfo saga,
        SagaInstance row,
        bool stateMustRead,
        CancellationToken cancellationToken,
        bool dataMustExist = true)
    {
        var data = await context.FindAsync(saga.DataType, [row.Id], cancellationToken);
        if (data is null && dataMustExist)
            throw new InvalidOperationException(
                $"Saga {saga.Name} {row.Id} has no {saga.DataType.Name} row: its data table lost it, or it was never mapped.");
        var envelope = (ISagaEnvelope)Activator.CreateInstance(saga.EnvelopeType)!;
        envelope.Id = row.Id;
        envelope.Revision = row.Revision;
        envelope.Data = data;
        if (data is null)
            return envelope;

        if (!envelope.TrySetState(row.State) && stateMustRead)
            throw new InvalidOperationException(
                $"Saga {saga.Name} {row.Id} is in '{row.State}', which {saga.StateType.Name} doesn't have: a migration moves the " +
                $"sagas of a renamed or removed state (UPDATE \"SagaInstances\" SET \"State\" = '…' WHERE \"SagaType\" = '{saga.Name}' " +
                $"AND \"State\" = '{row.State}').");
        envelope.StateEnteredOnUtc = row.StateEnteredOnUtc;
        envelope.IsFinished = row.IsFinished;

        var timeouts = await context.Set<SagaTimeout>().AsNoTracking()
            .Where(timeout => timeout.SagaId == row.Id)
            .ToListAsync(cancellationToken);
        foreach (var timeout in timeouts)
            envelope.Timeouts[timeout.Name] = new SagaTimeoutTicket(timeout.Ticket, timeout.DueOnUtc);
        return envelope;
    }

    /// <summary>Whether the envelope's state is the one <paramref name="row"/> stores (it read as a state the machine has).</summary>
    public static bool StateRead(ISagaEnvelope envelope, SagaInstance row)
        => envelope.Data is not null && envelope.StateName == row.State;

    /// <summary>
    /// The envelope's data, tracked for the save: a new saga's added under the saga's id; a stored one must be the
    /// instance <see cref="LoadAsync"/> tracked (one detached meanwhile is refused: its owned rows and domain events
    /// would be lost).
    /// </summary>
    public static void Track(DbContext context, SagaTypeInfo saga, ISagaEnvelope envelope, bool insert)
    {
        var data = envelope.Data
            ?? throw new InvalidOperationException($"Saga {saga.Name} {envelope.Id} has no data to store.");
        if (insert)
        {
            context.Add(data);
            context.Entry(data).Property(SagaDataConfiguration.SagaIdProperty).CurrentValue = envelope.Id;
            return;
        }

        if (context.Entry(data).State == EntityState.Detached)
            throw new InvalidOperationException(
                $"Saga {saga.Name} {envelope.Id}: its {saga.DataType.Name} was detached from the DbContext while the message " +
                "was handled (a ChangeTracker.Clear or Detach in an action); the saga's save would lose what it changed.");
    }

    public static async Task WriteTimeoutsAsync(DbContext context, ISagaEnvelope envelope, CancellationToken cancellationToken)
    {
        var held = envelope.Timeouts;
        var stored = await context.Set<SagaTimeout>()
            .Where(timeout => timeout.SagaId == envelope.Id)
            .ToListAsync(cancellationToken);
        foreach (var timeout in stored)
        {
            if (!held.TryGetValue(timeout.Name, out var ticket))
            {
                context.Remove(timeout);
                continue;
            }

            if (timeout.Ticket != ticket.Id)
                timeout.Redeliveries = 0;
            timeout.Ticket = ticket.Id;
            timeout.DueOnUtc = ticket.DueOnUtc;
        }

        foreach (var (name, ticket) in held)
            if (!stored.Any(timeout => timeout.Name == name))
                context.Add(new SagaTimeout { SagaId = envelope.Id, Name = name, Ticket = ticket.Id, DueOnUtc = ticket.DueOnUtc });
    }

    public static bool IsKnownState(Type stateType, string name)
        => Enum.GetNames(stateType).Contains(name, StringComparer.Ordinal);
}
