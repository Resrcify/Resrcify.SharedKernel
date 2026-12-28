using System;
using Resrcify.SharedKernel.Sagas.Serialization;
using Resrcify.SharedKernel.Sagas.UnitTests.Fixtures;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Serialization;

public sealed class SagaDataJsonTests
{
    [Fact]
    public void Write_ShowsTheDatasProperties_AndItsStateByName()
    {
        var data = new OrderData { OrderId = Guid.NewGuid(), Paid = 12.5m, State = OrderState.Paid };

        var json = SagaDataJson.Write(data);

        json.ShouldContain("\"state\":\"Paid\"");
        json.ShouldContain("\"paid\":12.5");
        json.ShouldContain($"\"orderId\":\"{data.OrderId}\"");
    }
}
