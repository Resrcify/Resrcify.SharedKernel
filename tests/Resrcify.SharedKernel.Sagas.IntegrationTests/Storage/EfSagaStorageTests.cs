using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Resrcify.SharedKernel.Sagas.Diagnostics;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Fixtures;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Models;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Storage;

/// <summary>
/// How the storage finds a saga for a message (the parcel saga): by any property the saga correlates by, whichever
/// message set it; by a value sent as another type or case of the same value; and a finished saga in a state renamed
/// since still loads, so its messages are ignored rather than failing.
/// </summary>
public sealed class EfSagaStorageTests(PostgresFixture postgres)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly Guid ParcelId = Guid.Parse("8a1c3e5f-7b9d-4f2a-8c6e-0d1f2a3b4c5d");

    private SagaTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await SagaTestHost.CreateAsync(postgres);
        await _host.StartAsync();
    }

    public async ValueTask DisposeAsync()
        => await _host.DisposeAsync();

    [Fact]
    public async Task AMessage_Should_FindItsSaga_ByACorrelationAnotherMessageSet()
    {
        await _host.SendAsync(new ParcelSent(ParcelId, "Main Street 1", "TRK-1"));
        await _host.WaitForAsync(context => context.Parcels.CountAsync(), count => count == 1);

        await _host.SendAsync(new ParcelTracked("TRK-1", "North"));

        await _host.WaitForAsync(
            context => context.OutboxMessages.CountAsync(message => message.Type.Contains(nameof(ParcelEvent)) && message.Content.Contains("tracked at North")),
            count => count == 1);
        (await _host.ReadAsync(context => context.Parcels.CountAsync())).ShouldBe(1);
    }

    [Fact]
    public async Task AMessage_Should_FindItsSaga_ByTheSameValueSentAsTextInAnotherCase()
    {
        await _host.SendAsync(new ParcelSent(ParcelId, "Main Street 1"));
        await _host.WaitForAsync(context => context.Parcels.CountAsync(), count => count == 1);

        await _host.SendAsync(new ParcelDeliveredByCode(ParcelId.ToString("D").ToUpperInvariant()));

        var delivered = await _host.WaitForAsync(context => context.Sagas.SingleAsync(saga => saga.SagaType == "parcel"), saga => saga.IsFinished);
        delivered.State.ShouldBe(nameof(ParcelState.Delivered));
    }

    [Fact]
    public async Task AMessage_Should_BeIgnored_ByAFinishedSagaInAStateRenamedSince()
    {
        await _host.SendAsync(new ParcelSent(ParcelId, "Main Street 1", "TRK-2"));
        await _host.SendAsync(new ParcelDelivered(ParcelId));
        await _host.WaitForAsync(
            context => context.Sagas.SingleOrDefaultAsync(saga => saga.SagaType == "parcel"),
            saga => saga?.IsFinished == true);
        await _host.ReadAsync(context => context.Sagas
            .Where(saga => saga.SagaType == "parcel")
            .ExecuteUpdateAsync(set => set.SetProperty(saga => saga.State, "Arrived")));
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var outcomes = HandledOutcomes(nameof(ParcelTracked), "finished", finished);

        await _host.SendAsync(new ParcelTracked("TRK-2", "South"));

        await Should.NotThrowAsync(finished.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    }

    // Completes `seen` when the saga runtime records `message` with `outcome` (its metric).
    private static MeterListener HandledOutcomes(string message, string outcome, TaskCompletionSource seen)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == SagaDiagnostics.MeterName && instrument.Name == "saga.messages.handled")
                    meterListener.EnableMeasurementEvents(instrument);
            },
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var tag in tags)
                values[tag.Key] = tag.Value;
            if (Equals(values.GetValueOrDefault("message"), message) && Equals(values.GetValueOrDefault("outcome"), outcome))
                seen.TrySetResult();
        });
        listener.Start();
        return listener;
    }
}
