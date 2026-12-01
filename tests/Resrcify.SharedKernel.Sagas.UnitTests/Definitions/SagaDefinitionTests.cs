using System;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.Sagas.UnitTests.Fixtures;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Definitions;

public sealed class SagaDefinitionTests
{
    [Fact]
    public void Validate_FindsNothing_WhenEveryStateIsReachedAndLeft()
        => new OrderSaga().Describe().Validate().ShouldBeEmpty();

    [Fact]
    public void Validate_FindsAStateNoRuleLeaves()
    {
        var problems = new InlineSaga(saga =>
        {
            saga.Correlate<OrderPlaced>(message => message.OrderId, data => data.OrderId);
            saga.Initially(saga.When<OrderPlaced>().TransitionTo(OrderState.Placed));
            saga.During(OrderState.Placed, saga.When<Remind>().Then((_, _) => { }));
        }).Describe().Validate();

        problems.ShouldContain("Placed can't be left: no rule moves the saga on or finishes it.");
    }

    [Fact]
    public void Validate_FindsUnreachableStates()
    {
        var problems = new InlineSaga(saga =>
        {
            saga.Correlate<OrderPlaced>(message => message.OrderId, data => data.OrderId);
            saga.Initially(saga.When<OrderPlaced>().TransitionTo(OrderState.Placed).Finish());
            saga.During(OrderState.Paid, saga.When<CancelOrder>().TransitionTo(OrderState.Cancelled).Finish());
        }).Describe().Validate();

        problems.ShouldContain("During(Paid) can't be reached.");
        problems.ShouldContain("Shipped can't be reached.");
        // The enum's default is a placeholder unless something names it.
        problems.ShouldNotContain("None can't be reached.");
    }

    [Fact]
    public void Validate_FindsAStartWithoutAStateOrACorrelation()
    {
        var problems = new InlineSaga(saga =>
            saga.Initially(saga.When<OrderPlaced>().Then((_, _) => { }))).Describe().Validate();

        problems.ShouldContain("Initially, OrderPlaced moves the saga to no state.");
        problems.ShouldContain("OrderPlaced starts the saga but nothing correlates it: every one would start a new saga.");
    }

    [Fact]
    public void Validate_FindsAMessageNamedTwiceInOneState()
    {
        var problems = new InlineSaga(saga =>
        {
            saga.Correlate<OrderPlaced>(message => message.OrderId, data => data.OrderId);
            saga.Initially(saga.When<OrderPlaced>().TransitionTo(OrderState.Placed));
            saga.During(OrderState.Placed,
                saga.When<CancelOrder>().TransitionTo(OrderState.Cancelled).Finish(),
                saga.When<CancelOrder>().Ignore());
        }).Describe().Validate();

        problems.ShouldContain("During(Placed) names CancelOrder twice.");
    }

    [Fact]
    public void Validate_FindsNothingStartsTheSaga()
        => new InlineSaga(_ => { }).Describe().Validate().ShouldContain("No Initially rule: nothing starts the saga.");

    [Fact]
    public void Ignore_Throws_WhenTheRuleDoesSomething()
    {
        var definition = new OrderSaga().Describe();

        Should.Throw<InvalidOperationException>(() => definition.When<Remind>().Then((_, _) => { }).Ignore());
        Should.Throw<InvalidOperationException>(() => definition.When<Remind>().Ignore().TransitionTo(OrderState.Paid));
    }

    [Fact]
    public void ToMermaid_DrawsEveryTransitionInDeclarationOrder()
        => new OrderSaga().Describe().ToMermaid().ShouldBe(
            "stateDiagram-v2\n" +
            "    [*] --> Placed : OrderPlaced\n" +
            "    Placed --> Paid : PaymentReceived\n" +
            "    Placed --> Cancelled : PaymentDue\n" +
            "    Placed --> Cancelled : CancelOrder\n" +
            "    Paid --> Shipped : OrderShipped\n" +
            "    Paid --> Cancelled : CancelOrder\n" +
            "    Cancelled --> [*]\n" +
            "    Shipped --> [*]\n");

    [Fact]
    public void MessageTypes_AreEveryTypeARuleNames_AndInitiatingTypesTheStarts()
    {
        var definition = new OrderSaga().Describe();

        definition.MessageTypes.ShouldBe(
        [
            typeof(OrderPlaced),
            typeof(Remind),
            typeof(PaymentReceived),
            typeof(PaymentDue),
            typeof(Pump),
            typeof(OrderShipped),
            typeof(CancelOrder),
        ]);
        definition.InitiatingTypes.ShouldBe([typeof(OrderPlaced)]);
    }

    private sealed class InlineSaga(Action<SagaDefinition<OrderData, OrderState>> define)
        : StateMachineSaga<OrderData, OrderState>
    {
        protected override void Define(SagaDefinition<OrderData, OrderState> saga)
            => define(saga);
    }
}
