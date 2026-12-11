using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Extensions;
using Shouldly;
using Xunit;
using TestAuthentication = Resrcify.SharedKernel.Web.UnitTests.Extensions.OutboxAdministrationEndpointExtensionsTests.TestAuthentication;

namespace Resrcify.SharedKernel.Web.UnitTests.Extensions;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class SagaAdministrationEndpointExtensionsTests : IAsyncLifetime
{
    private static readonly Guid SagaId = Guid.Parse("8d0a3c1b-62f4-4e7a-9b15-3f2e1d0c9b8a");

    private static readonly DateTime At = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private static readonly SagaSummary Running = new(SagaId, "event-sync", "Syncing", false, At, At, At, null, null, 3);

    private readonly ISagaAdministration _sagas = Substitute.For<ISagaAdministration>();

    private WebApplication _app = default!;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(_sagas);
        builder.Services.AddAuthentication(TestAuthentication.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestAuthentication>(TestAuthentication.SchemeName, _ => { });
        builder.Services.AddAuthorization();
        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapSagaAdministration();
        await _app.StartAsync();
    }

    public async ValueTask DisposeAsync()
        => await _app.DisposeAsync();

    [Fact]
    public async Task TheEndpoints_ShouldRequireAnAuthenticatedCaller()
    {
        using var response = await _app.GetTestClient().GetAsync(
            new Uri("/admin/sagas", UriKind.Relative),
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        await _sagas.DidNotReceiveWithAnyArgs().ListAsync(default!, CancellationToken.None);
    }

    [Fact]
    public void TheEndpoints_ShouldBeNamed()
    {
        var names = _app.Services
            .GetRequiredService<EndpointDataSource>()
            .Endpoints
            .Select(endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName)
            .ToList();

        names.ShouldBe(["Sagas.List", "Sagas.Get", "Sagas.Stop", "Sagas.Resume"], ignoreOrder: true);
    }

    [Fact]
    public async Task List_ShouldPassTheFilter_AndAnswerTheSagas()
    {
        _sagas.ListAsync(
                new SagaFilter("event-sync", "Syncing", TimeSpan.FromMinutes(30), IncludeFinished: true, Take: 20),
                Arg.Any<CancellationToken>())
            .Returns([Running]);

        var listed = await Admin().GetFromJsonAsync<SagaSummary[]>(
            new Uri("/admin/sagas?saga=event-sync&state=Syncing&idleMinutes=30&includeFinished=true&take=20", UriKind.Relative),
            cancellationToken: TestContext.Current.CancellationToken);

        listed.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(Running);
    }

    [Theory]
    [InlineData("take=0")]
    [InlineData("take=501")]
    [InlineData("idleMinutes=-1")]
    [InlineData("idleMinutes=525601")]
    public async Task List_ShouldAnswer400_ForATakeOrIdleOutOfRange(string query)
    {
        using var response = await Admin().GetAsync(
            new Uri($"/admin/sagas?{query}", UriKind.Relative),
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await _sagas.DidNotReceiveWithAnyArgs().ListAsync(default!, CancellationToken.None);
    }

    [Fact]
    public async Task Get_ShouldAnswerTheSagaWithItsDataAsAnObject_Or404()
    {
        using var data = JsonDocument.Parse("""{"eventId":"7b0f4e2a-91c3-4d5e-8a6b-2c1d3e4f5a6b"}""");
        _sagas.GetAsync(SagaId, Arg.Any<CancellationToken>())
            .Returns(Result.Success(new SagaDetails(Running, data.RootElement.Clone(), [], [], [])));
        _sagas.GetAsync(Arg.Is<Guid>(id => id != SagaId), Arg.Any<CancellationToken>())
            .Returns(Result.Failure<SagaDetails>(Error.NotFound("Saga.NotFound", "No saga has the id.")));

        var found = await Admin().GetFromJsonAsync<JsonElement>(
            new Uri($"/admin/sagas/{SagaId}", UriKind.Relative),
            cancellationToken: TestContext.Current.CancellationToken);
        using var unknown = await Admin().GetAsync(
            new Uri($"/admin/sagas/{Guid.NewGuid()}", UriKind.Relative),
            TestContext.Current.CancellationToken);

        found.GetProperty("data").GetProperty("eventId").GetString().ShouldBe("7b0f4e2a-91c3-4d5e-8a6b-2c1d3e4f5a6b");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task StopAndResume_ShouldPassTheReason_AndAnswerTheSaga_OrItsRefusal()
    {
        var stopped = Running with { IsFinished = true, StoppedOnUtc = At };
        _sagas.StopAsync(SagaId, "stuck", Arg.Any<CancellationToken>()).Returns(Result.Success(stopped));
        _sagas.ResumeAsync(SagaId, "fixed", Arg.Any<CancellationToken>())
            .Returns(Result.Failure<SagaSummary>(Error.Conflict("Saga.TimeoutsGone", "Too late.")));

        using var stop = await Admin().PostAsJsonAsync(
            new Uri($"/admin/sagas/{SagaId}/stop", UriKind.Relative),
            new SagaAction("stuck"),
            cancellationToken: TestContext.Current.CancellationToken);
        using var resume = await Admin().PostAsJsonAsync(
            new Uri($"/admin/sagas/{SagaId}/resume", UriKind.Relative),
            new SagaAction("fixed"),
            cancellationToken: TestContext.Current.CancellationToken);

        stop.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await stop.Content.ReadFromJsonAsync<SagaSummary>(cancellationToken: TestContext.Current.CancellationToken)).ShouldBe(stopped);
        resume.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    /// <summary>
    /// A service whose API has no authentication (cluster-internal) opens the group with <c>AllowAnonymous()</c>, and
    /// adds authorization (<c>AddAuthorization</c>, <c>UseAuthorization</c>) with no scheme: ASP.NET Core refuses an
    /// endpoint with authorization metadata when no authorization middleware ran, even an anonymous one.
    /// </summary>
    [Fact]
    public async Task AGroupAllowingAnonymous_ShouldAnswer_InAServiceWithAuthorizationButNoAuthentication()
    {
        var sagas = Substitute.For<ISagaAdministration>();
        sagas.ListAsync(Arg.Any<SagaFilter>(), Arg.Any<CancellationToken>()).Returns([Running]);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(sagas);
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.UseAuthorization();
        app.MapSagaAdministration().AllowAnonymous();
        await app.StartAsync(TestContext.Current.CancellationToken);

        using var response = await app.GetTestClient().GetAsync(
            new Uri("/admin/sagas", UriKind.Relative),
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private HttpClient Admin()
    {
        var client = _app.GetTestClient();
        client.DefaultRequestHeaders.Add(TestAuthentication.Header, "admin");
        return client;
    }
}
