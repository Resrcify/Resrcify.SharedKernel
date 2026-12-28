using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Fixtures;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Models;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Primitives;

/// <summary>
/// A domain aggregate as a saga's data (<see cref="Resrcify.SharedKernel.DomainDrivenDesign.Primitives.AggregateSagaData{TState}"/>, the parcel saga) on the real pipeline: what it raises
/// is stored by the outbox in the saga's own save, as any aggregate's domain events; a stop and a resume let it raise
/// what they mean, saved with them; its encapsulated state (private setters) is stored and read back.
/// </summary>
public sealed partial class AggregateSagaDataTests(PostgresFixture postgres)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly Guid ParcelId = Guid.Parse("0c3a5f7e-2b4d-4e6f-9a1b-3c5d7e9f1a2b");

    private SagaTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await SagaTestHost.CreateAsync(postgres);
        await _host.StartAsync();
    }

    public async ValueTask DisposeAsync()
        => await _host.DisposeAsync();

    [Fact]
    public async Task WhatTheDataRaises_Should_BeStoredByTheOutbox_InTheSagasSave()
    {
        await _host.SendAsync(new ParcelSent(ParcelId, "Main Street 1"));
        await _host.WaitForAsync(context => context.Parcels.CountAsync(), count => count == 1);
        _host.Time.Advance(TimeSpan.FromSeconds(1));

        await _host.SendAsync(new ParcelDelivered(ParcelId));
        var events = await _host.WaitForAsync(ParcelEventsAsync, stored => stored.Count == 2);

        events.ShouldBe(["sent to Main Street 1", "delivered"]);
        var parcel = await _host.ReadAsync(context => context.Parcels.AsNoTracking().SingleAsync());
        parcel.ShouldSatisfyAllConditions(
            () => parcel.Id.ShouldBe(ParcelId),
            () => parcel.Address.ShouldBe("Main Street 1"));
        (await _host.ReadAsync(context => context.Sagas.SingleAsync(saga => saga.SagaType == "parcel"))).IsFinished.ShouldBeTrue();
    }

    [Fact]
    public async Task AStopAndAResume_Should_LetTheDataRaiseWhatTheyMean_SavedWithThem()
    {
        await _host.SendAsync(new ParcelSent(ParcelId, "Main Street 1"));
        await _host.WaitForAsync(ParcelEventsAsync, stored => stored.Count == 1);
        var saga = await _host.ReadAsync(context => context.Sagas.SingleAsync(row => row.SagaType == "parcel"));
        _host.Time.Advance(TimeSpan.FromSeconds(1));

        (await AdministrationAsync(administration => administration.StopAsync(saga.Id, "lost in the depot"))).IsSuccess.ShouldBeTrue();
        var afterStop = await ParcelEventsAsync();
        _host.Time.Advance(TimeSpan.FromSeconds(1));
        (await AdministrationAsync(administration => administration.ResumeAsync(saga.Id, "found it"))).IsSuccess.ShouldBeTrue();

        afterStop.ShouldBe(["sent to Main Street 1", "stopped while InTransit: lost in the depot"]);
        (await ParcelEventsAsync()).ShouldBe(
        [
            "sent to Main Street 1",
            "stopped while InTransit: lost in the depot",
            "resumed in InTransit: found it",
        ]);
    }

    // What the parcel events the outbox stored say, in the order they were raised (the clock moves between them).
    private Task<List<string>> ParcelEventsAsync()
        => _host.ReadAsync(ParcelEventsAsync);

    private static async Task<List<string>> ParcelEventsAsync(TestDbContext context)
    {
        var rows = await context.OutboxMessages.AsNoTracking()
            .Where(message => message.Type.Contains(nameof(ParcelEvent)))
            .OrderBy(message => message.OccurredOnUtc)
            .ThenBy(message => message.Id)
            .Select(message => message.Content)
            .ToListAsync();
        return [.. rows.Select(content => WhatPattern().Match(content).Groups[1].Value)];
    }

    [GeneratedRegex(@"""What""\s*:\s*""([^""]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex WhatPattern();

    private async Task<T> AdministrationAsync<T>(Func<ISagaAdministration, Task<T>> act)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<ISagaAdministration>());
    }
}
