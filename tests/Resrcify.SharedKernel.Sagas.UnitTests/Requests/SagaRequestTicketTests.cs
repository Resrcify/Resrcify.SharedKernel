using System;
using Resrcify.SharedKernel.Sagas.Requests;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Requests;

public sealed class SagaRequestTicketTests
{
    [Theory]
    [InlineData("sku-7")]
    [InlineData("")]
    [InlineData("event/KYBER/12")]
    [InlineData("a#b")]
    public void Parse_GivesTheItemKeyAndTheTicketBack_FromWhatFormatWrote(string itemKey)
    {
        var ticket = Guid.NewGuid();

        var (key, parsed) = SagaRequestTicket.Parse(SagaRequestTicket.Format(itemKey, ticket));

        key.ShouldBe(itemKey);
        parsed.ShouldBe(ticket);
    }

    [Theory]
    [InlineData("sku-7")]
    [InlineData("a#b")]
    [InlineData("x#0123456789abcdef0123456789abcdeg")]
    public void Parse_GivesTheWholeKeyAndNoTicket_WhenItCarriesNone(string headerItemKey)
    {
        var (key, ticket) = SagaRequestTicket.Parse(headerItemKey);

        key.ShouldBe(headerItemKey);
        ticket.ShouldBeNull();
    }
}
