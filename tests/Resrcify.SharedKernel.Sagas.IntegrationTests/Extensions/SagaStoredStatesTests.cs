using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Fixtures;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Models;
using Resrcify.SharedKernel.Sagas.Storage;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Extensions;

/// <summary>
/// A deploy whose state machine no longer has a state a running saga is stored in: the host doesn't start (every message
/// of that saga would fail to read it), saying which sagas and which state.
/// </summary>
public sealed class SagaStoredStatesTests(PostgresFixture postgres)
    : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Start_Fails_WhileARunningSagaIsInAStateTheMachineNoLongerHas()
    {
        await using var host = await SagaTestHost.CreateAsync(postgres);
        await StoreAsync(host, state: "Shipped", isFinished: false);

        var failure = await Should.ThrowAsync<InvalidOperationException>(host.StartAsync);

        failure.Message.ShouldContain("1 order saga(s) in 'Shipped', which OrderState no longer has");
        failure.Message.ShouldContain("UPDATE \"SagaInstances\" SET \"State\"");
    }

    [Fact]
    public async Task Start_Goes_WhenTheSagaInSuchAStateHasFinished()
    {
        await using var host = await SagaTestHost.CreateAsync(postgres);
        await StoreAsync(host, state: "Shipped", isFinished: true);

        await Should.NotThrowAsync(host.StartAsync);
    }

    internal static async Task<Guid> StoreAsync(SagaTestHost host, string state, bool isFinished)
    {
        var id = Guid.NewGuid();
        var at = host.Time.GetUtcNow().UtcDateTime;
        await using var scope = host.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        context.Sagas.Add(new SagaInstance
        {
            Id = id,
            SagaType = "order",
            State = state,
            IsFinished = isFinished,
            Revision = 1,
            CreatedOnUtc = at,
            UpdatedOnUtc = at,
            StateEnteredOnUtc = at,
        });
        var order = new OrderData { OrderId = Guid.NewGuid() };
        context.Orders.Add(order);
        context.Entry(order).Property(SagaDataConfiguration.SagaIdProperty).CurrentValue = id;
        await context.SaveChangesAsync();
        return id;
    }
}
