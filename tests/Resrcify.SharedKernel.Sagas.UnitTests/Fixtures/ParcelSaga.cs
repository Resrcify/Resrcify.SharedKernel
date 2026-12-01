using System;
using System.Collections.Generic;
using Resrcify.SharedKernel.DomainDrivenDesign.Primitives;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Fixtures;

internal enum ParcelState
{
    None,
    InTransit,
    Delivered,
}

internal sealed record ParcelSent(Guid ParcelId, string Address);

internal sealed record ParcelScanned(Guid ParcelId, string Depot);

internal sealed record ParcelDelivered(Guid ParcelId);

/// <summary>A scan that fails half way: the parcel scanned, then the handler throws.</summary>
internal sealed record ParcelLost(Guid ParcelId);

internal sealed record ParcelEvent(Guid Id, Guid ParcelId, string What) : DomainEvent(Id);

/// <summary>
/// A domain aggregate a saga drives: its own identity (the parcel's id), a private constructor and a factory, its
/// state the saga's, its rules raising what happened.
/// </summary>
internal sealed class Parcel : AggregateSagaData<ParcelState>
{
    private readonly List<string> _scans = [];

    private Parcel(Guid id, string address)
        : base(id)
    {
        Address = address;
    }

    public string Address { get; private set; }

    public IReadOnlyCollection<string> Scans
        => _scans;

    public static Parcel Send(Guid parcelId, string address)
    {
        var parcel = new Parcel(parcelId, address);
        parcel.RaiseDomainEvent(new ParcelEvent(Guid.NewGuid(), parcelId, $"sent while {parcel.State}"));
        return parcel;
    }

    public void Scanned(string depot)
        => _scans.Add(depot);

    public void Delivered()
        => RaiseDomainEvent(new ParcelEvent(Guid.NewGuid(), Id, $"delivered after {_scans.Count} scans, while {State}"));
}

/// <summary>A parcel: sent (its factory), scanned at depots, delivered (finished).</summary>
internal sealed class ParcelSaga : StateMachineSaga<Parcel, ParcelState>
{
    protected override void Define(SagaDefinition<Parcel, ParcelState> saga)
    {
        saga.CreateWith<ParcelSent>(message => Parcel.Send(message.ParcelId, message.Address));
        saga.Correlate<ParcelSent>(message => message.ParcelId, parcel => parcel.Id);
        saga.Correlate<ParcelScanned>(message => message.ParcelId, parcel => parcel.Id);
        saga.Correlate<ParcelDelivered>(message => message.ParcelId, parcel => parcel.Id);
        saga.Correlate<ParcelLost>(message => message.ParcelId, parcel => parcel.Id);

        saga.Initially(
            saga.When<ParcelSent>()
                .TransitionTo(ParcelState.InTransit));

        saga.During(ParcelState.InTransit,
            saga.When<ParcelScanned>()
                .Then((context, message) => context.Data.Scanned(message.Depot)),
            saga.When<ParcelLost>()
                .Then((context, _) =>
                {
                    context.Data.Delivered();
                    context.Schedule(new ParcelScanned(context.Data.Id, "search"), TimeSpan.FromHours(1));
                    throw new InvalidOperationException("The depot lost it.");
                }),
            saga.When<ParcelDelivered>()
                .Then((context, _) => context.Data.Delivered())
                .TransitionTo(ParcelState.Delivered)
                .Finish());
    }
}
