using System;
using System.Threading.Tasks;
using Resrcify.SharedKernel.DomainDrivenDesign.Primitives;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.Sagas.Testing;
using Resrcify.SharedKernel.Sagas.UnitTests.Fixtures;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Primitives;

/// <summary>
/// A domain aggregate as a saga's data (<see cref="AggregateSagaData{TState}"/>, the parcel saga) in the test harness:
/// the saga creates it with its factory, under its own id, apart from the saga's; its state is the saga's; what it
/// raises in a saved message is the harness' <c>DomainEvents</c>, in order.
/// </summary>
public sealed class AggregateSagaDataTests
{
    private static readonly Guid ParcelId = Guid.Parse("5d2e8c1a-7f3b-4a6d-9e0c-1b2a3c4d5e6f");

    private readonly SagaTestHarness<ParcelSaga, Parcel, ParcelState> _harness = new(new ParcelSaga());

    [Fact]
    public async Task TheSaga_Should_CreateTheAggregate_WithItsFactory_UnderItsOwnId()
    {
        await _harness.HandleAsync(new ParcelSent(ParcelId, "Main Street 1"), cancellationToken: TestContext.Current.CancellationToken);

        var parcel = _harness.Data!;
        parcel.ShouldSatisfyAllConditions(
            () => parcel.Id.ShouldBe(ParcelId),
            () => parcel.Address.ShouldBe("Main Street 1"),
            () => parcel.State.ShouldBe(ParcelState.InTransit));
        _harness.SagaId.ShouldNotBe(ParcelId);
        _harness.SagaId.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task WhatTheAggregateRaises_Should_BeTheHarnessDomainEvents_InOrder()
    {
        await _harness.HandleAsync(new ParcelSent(ParcelId, "Main Street 1"), cancellationToken: TestContext.Current.CancellationToken);
        await _harness.HandleAsync(new ParcelScanned(ParcelId, "North"), cancellationToken: TestContext.Current.CancellationToken);
        await _harness.HandleAsync(new ParcelDelivered(ParcelId), cancellationToken: TestContext.Current.CancellationToken);

        _harness.DomainEventsOf<ParcelEvent>().ShouldSatisfyAllConditions(
            events => events.Count.ShouldBe(2),
            events => events[0].What.ShouldBe("sent while None"),
            events => events[1].What.ShouldBe("delivered after 1 scans, while InTransit"));
        _harness.IsFinished.ShouldBeTrue();
        _harness.State.ShouldBe(ParcelState.Delivered);
    }

    [Fact]
    public async Task AMessageNotHandled_Should_RaiseNothing_AndClearDomainEvents_ForgetWhatWasRaised()
    {
        await _harness.HandleAsync(new ParcelSent(ParcelId, "Main Street 1"), cancellationToken: TestContext.Current.CancellationToken);
        _harness.ClearDomainEvents();

        await _harness.HandleAsync(new ParcelSent(ParcelId, "Elsewhere"), cancellationToken: TestContext.Current.CancellationToken);

        _harness.DomainEvents.ShouldBeEmpty();
        _harness.Data!.Address.ShouldBe("Main Street 1");
    }

    [Fact]
    public async Task AMessageThatThrows_Should_KeepNothingOfIt_AndTheHarness_RefuseMore()
    {
        await _harness.HandleAsync(new ParcelSent(ParcelId, "Main Street 1"), cancellationToken: TestContext.Current.CancellationToken);
        _harness.ClearDomainEvents();

        await Should.ThrowAsync<InvalidOperationException>(() => _harness.HandleAsync(new ParcelLost(ParcelId)));

        _harness.TimeoutTickets.ShouldBeEmpty();
        _harness.Timeouts.ShouldBeEmpty();
        _harness.Data!.GetDomainEvents().ShouldBeEmpty();
        _harness.DomainEvents.ShouldBeEmpty();
        var refused = await Should.ThrowAsync<InvalidOperationException>(() => _harness.HandleAsync(new ParcelScanned(ParcelId, "North")));
        refused.Message.ShouldContain("half changed");
    }

    [Fact]
    public void ACorrelation_Should_NameAPropertyOfTheDataItself()
    {
        var definition = new NoFactorySaga().Describe();

        Should.Throw<ArgumentException>(() => definition.Correlate<ParcelScanned>(
            message => message.Depot,
            parcel => parcel.Address.Length));
    }

    [Fact]
    public void ASagaWhoseDataHasNoPublicConstructor_Should_NeedAFactory()
    {
        new NoFactorySaga().Describe().Validate()
            .ShouldContain(problem => problem.Contains("nothing creates its Parcel", StringComparison.Ordinal));
    }

    private sealed class NoFactorySaga : StateMachineSaga<Parcel, ParcelState>
    {
        protected override void Define(SagaDefinition<Parcel, ParcelState> saga)
        {
            saga.Correlate<ParcelSent>(message => message.ParcelId, parcel => parcel.Id);
            saga.Initially(saga.When<ParcelSent>().TransitionTo(ParcelState.InTransit));
            saga.During(ParcelState.InTransit, saga.When<ParcelDelivered>().TransitionTo(ParcelState.Delivered).Finish());
        }
    }
}
