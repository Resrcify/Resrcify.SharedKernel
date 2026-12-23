using System;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Fixtures;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Extensions;

public sealed class SagaStartupTests(PostgresFixture postgres)
    : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Start_Fails_WhenTheBusHasNoInputQueue()
    {
        await using var host = await SagaTestHost.CreateAsync(postgres, withInputQueue: false);

        var failure = await Should.ThrowAsync<InvalidOperationException>(host.StartAsync);

        failure.Message.ShouldContain("WithInputQueue");
    }
}
