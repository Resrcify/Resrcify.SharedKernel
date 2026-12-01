using System;
using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Resrcify.SharedKernel.Abstractions.Sagas;
using HttpResults = Microsoft.AspNetCore.Http.Results;

namespace Resrcify.SharedKernel.Web.Extensions;

public static class SagaAdministrationEndpointExtensions
{
    /// <summary>The <c>take</c> of <c>GET /</c> when none is given.</summary>
    public const int DefaultTake = 100;

    /// <summary>The longest idle time <c>GET /</c> filters by: a year, in minutes.</summary>
    public const int MaxIdleMinutes = 525_600;

    /// <summary>
    /// Maps the service's sagas (<see cref="ISagaAdministration"/>, registered by the sagas package's <c>AddSagas</c>)
    /// under <paramref name="prefix"/>:
    /// <list type="bullet">
    /// <item><c>GET /?saga=&amp;state=&amp;idleMinutes=&amp;includeFinished=&amp;take=</c>: the sagas, the longest idle first
    /// (<c>idleMinutes</c> picks the stuck ones);</item>
    /// <item><c>GET /{id}</c>: a saga in full: its data, its timeouts, what it waits for and its last transitions (or 404);</item>
    /// <item><c>POST /{id}/stop</c>, <c>{ "reason": "…" }</c>: stops a saga that is stuck (200 with the saga as stopped;
    /// 400 without a reason, 404, or 409 when it has finished or changed meanwhile);</item>
    /// <item><c>POST /{id}/resume</c>, <c>{ "reason": "…" }</c>: resumes a stopped saga where it stopped (200; 400, 404,
    /// or 409 when it wasn't stopped, its state is no longer known, its timeouts can no longer be sent, or it changed
    /// meanwhile).</item>
    /// </list>
    /// The endpoints require an authenticated caller; the returned group takes the rest, such as an admin role:
    /// <c>app.MapSagaAdministration().RequireAuthorization(p =&gt; p.RequireRole("Admin"))</c>. A saga's data is the
    /// service's own: never open these to everyone.
    /// </summary>
    public static RouteGroupBuilder MapSagaAdministration(
        this IEndpointRouteBuilder app,
        string prefix = "/admin/sagas")
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app
            .MapGroup(prefix)
            .RequireAuthorization()
            .WithTags("Sagas");

        group.MapGet(
                "/",
                async (
                    string? saga,
                    string? state,
                    int? idleMinutes,
                    bool? includeFinished,
                    int? take,
                    ISagaAdministration sagas,
                    CancellationToken cancellationToken) =>
                {
                    var count = take ?? DefaultTake;
                    if (count is < 1 or > ISagaAdministration.MaxTake)
                        return HttpResults.Problem(
                            detail: $"take must be between 1 and {ISagaAdministration.MaxTake}.",
                            statusCode: StatusCodes.Status400BadRequest);
                    if (idleMinutes is < 0 or > MaxIdleMinutes)
                        return HttpResults.Problem(
                            detail: $"idleMinutes must be between 0 and {MaxIdleMinutes} (a year).",
                            statusCode: StatusCodes.Status400BadRequest);

                    var filter = new SagaFilter(
                        saga,
                        state,
                        idleMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
                        includeFinished ?? false,
                        count);
                    return HttpResults.Ok(await sagas.ListAsync(filter, cancellationToken));
                })
            .WithName("Sagas.List")
            .Produces<SagaSummary[]>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet(
                "/{id:guid}",
                async (Guid id, ISagaAdministration sagas, CancellationToken cancellationToken) =>
                {
                    var found = await sagas.GetAsync(id, cancellationToken);
                    return found.IsSuccess
                        ? HttpResults.Ok(found.Value)
                        : found.ToProblemDetails();
                })
            .WithName("Sagas.Get")
            .Produces<SagaDetails>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost(
                "/{id:guid}/stop",
                async (Guid id, SagaAction action, ISagaAdministration sagas, CancellationToken cancellationToken) =>
                {
                    var stopped = await sagas.StopAsync(id, action.Reason, cancellationToken);
                    return stopped.IsSuccess
                        ? HttpResults.Ok(stopped.Value)
                        : stopped.ToProblemDetails();
                })
            .WithName("Sagas.Stop")
            .Accepts<SagaAction>("application/json")
            .Produces<SagaSummary>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost(
                "/{id:guid}/resume",
                async (Guid id, SagaAction action, ISagaAdministration sagas, CancellationToken cancellationToken) =>
                {
                    var resumed = await sagas.ResumeAsync(id, action.Reason, cancellationToken);
                    return resumed.IsSuccess
                        ? HttpResults.Ok(resumed.Value)
                        : resumed.ToProblemDetails();
                })
            .WithName("Sagas.Resume")
            .Accepts<SagaAction>("application/json")
            .Produces<SagaSummary>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return group;
    }
}

/// <summary>The body of a saga's stop or resume: why (recorded in its transitions and passed to the service).</summary>
public sealed record SagaAction(string Reason);
