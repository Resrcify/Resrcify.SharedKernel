using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading.Tasks;
using Resrcify.SharedKernel.IntegrationTesting.Fixtures;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.IntegrationTesting.IntegrationTests.Fixtures;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit requires public test classes for discovery.")]
public sealed class RabbitMqContainerFixtureTests(
    RabbitMqContainerFixture rabbitMq)
    : IClassFixture<RabbitMqContainerFixture>
{
    [Fact]
    public void MessageBusSettings_ShouldBeTheBrokerTheTestProcessReaches()
    {
        var settings = rabbitMq.MessageBusSettings();

        settings["MessageBus:Host"].ShouldBe(rabbitMq.Host);
        settings["MessageBus:Port"].ShouldBe(rabbitMq.AmqpPort);
        settings["MessageBus:Username"].ShouldBe(rabbitMq.BrokerUsername);
        settings["MessageBus:Password"].ShouldBe(rabbitMq.BrokerPassword);
        settings.ContainsKey("MessageBus:VirtualHost").ShouldBeFalse();
    }

    [Fact]
    public async Task MessageBusSettings_ShouldNameAVirtualHostOfItsOwn()
    {
        var quorum = await rabbitMq.AddQuorumVirtualHostAsync(cancellationToken: TestContext.Current.CancellationToken);

        var settings = rabbitMq.MessageBusSettings(quorum);

        settings["MessageBus:VirtualHost"].ShouldBe(quorum.VirtualHost);
        settings["MessageBus:Port"].ShouldBe(quorum.Port.ToString(CultureInfo.InvariantCulture));
    }
}
