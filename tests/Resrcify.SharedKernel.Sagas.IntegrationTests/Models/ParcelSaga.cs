using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Resrcify.SharedKernel.DomainDrivenDesign.Primitives;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Models;

internal enum ParcelState
{
    None,
    InTransit,
    Delivered,
}

internal sealed record ParcelSent(Guid ParcelId, string Address, string TrackingNumber = "");

internal sealed record ParcelDelivered(Guid ParcelId);

/// <summary>A carrier's scan, which knows the parcel by its tracking number only (set when it was sent).</summary>
internal sealed record ParcelTracked(string TrackingNumber, string Where);

/// <summary>A delivery reported by the parcel's id as text, in any case.</summary>
internal sealed record ParcelDeliveredByCode(string ParcelCode);

/// <summary>What happened to a parcel, as the aggregate raises it.</summary>
internal sealed record ParcelEvent(Guid Id, Guid ParcelId, string What) : DomainEvent(Id);

/// <summary>
/// A domain aggregate a saga drives (a DDD service's): its own id (the parcel's), a private constructor and a factory,
/// encapsulated state changed by its methods, which raise what happened; a stop and a resume raise it too.
/// </summary>
internal sealed class Parcel : AggregateSagaData<ParcelState>
{
    private Parcel(Guid id, string address, string trackingNumber)
        : base(id)
    {
        Address = address;
        TrackingNumber = trackingNumber;
    }

    public string Address { get; private set; }

    public string TrackingNumber { get; private set; }

    public static Parcel Send(Guid parcelId, string address, string trackingNumber)
    {
        var parcel = new Parcel(parcelId, address, trackingNumber);
        parcel.RaiseDomainEvent(new ParcelEvent(Guid.NewGuid(), parcelId, $"sent to {address}"));
        return parcel;
    }

    public void Delivered()
        => RaiseDomainEvent(new ParcelEvent(Guid.NewGuid(), Id, "delivered"));

    public void Tracked(string where)
        => RaiseDomainEvent(new ParcelEvent(Guid.NewGuid(), Id, $"tracked at {where}"));

    protected override void OnStopped(string reason, DateTime utcNow)
        => RaiseDomainEvent(new ParcelEvent(Guid.NewGuid(), Id, $"stopped while {State}: {reason}"));

    protected override void OnResumed(string reason, DateTime utcNow)
        => RaiseDomainEvent(new ParcelEvent(Guid.NewGuid(), Id, $"resumed in {State}: {reason}"));
}

/// <summary>A parcel: sent (its factory), then delivered (finished).</summary>
internal sealed class ParcelSaga : StateMachineSaga<Parcel, ParcelState>
{
    protected override void Define(SagaDefinition<Parcel, ParcelState> saga)
    {
        saga.CreateWith<ParcelSent>(message => Parcel.Send(message.ParcelId, message.Address, message.TrackingNumber));
        saga.Correlate<ParcelSent>(message => message.ParcelId, parcel => parcel.Id);
        saga.Correlate<ParcelDelivered>(message => message.ParcelId, parcel => parcel.Id);
        saga.Correlate<ParcelTracked>(message => message.TrackingNumber, parcel => parcel.TrackingNumber);
        saga.Correlate<ParcelDeliveredByCode>(message => message.ParcelCode, parcel => parcel.Id);

        saga.Initially(
            saga.When<ParcelSent>()
                .TransitionTo(ParcelState.InTransit));

        saga.During(ParcelState.InTransit,
            saga.When<ParcelTracked>()
                .Then((context, message) => context.Data.Tracked(message.Where)),
            saga.When<ParcelDelivered>()
                .Then((context, _) => context.Data.Delivered())
                .TransitionTo(ParcelState.Delivered)
                .Finish(),
            saga.When<ParcelDeliveredByCode>()
                .Then((context, _) => context.Data.Delivered())
                .TransitionTo(ParcelState.Delivered)
                .Finish());

        saga.During(ParcelState.Delivered,
            saga.When<ParcelTracked>().Ignore());
    }
}

/// <summary>The parcel as the service maps it: its table, its own id a unique column beside the saga's key.</summary>
internal sealed class ParcelConfiguration : SagaDataConfiguration<Parcel, ParcelState>
{
    protected override void ConfigureData(EntityTypeBuilder<Parcel> data)
    {
        data.ToTable("Parcels");
        data.Property(parcel => parcel.Id).ValueGeneratedNever();
        data.HasIndex(parcel => parcel.Id).IsUnique();
    }
}
