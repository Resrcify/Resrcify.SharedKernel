using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Endpoints;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>
/// A POST endpoint that runs a background job's command now, by the job's name, and answers once it has finished: for
/// operations, and for end-to-end tests that can't wait for a schedule.
/// </summary>
public static class JobRunEndpointExtensions
{
    /// <summary>
    /// Maps <c>POST <paramref name="pattern"/></c> with a <see cref="JobRunRequest"/> body (<c>{ "job": "UpdateGuilds" }</c>):
    /// it sends the named job's command through the mediator and answers 204 when it succeeded, problem details when it
    /// failed (<see cref="RequestEndpointOptions.OnFailure"/>), 404 (<see cref="ErrorCodes.Jobs.UnknownJob"/>) for a
    /// name it doesn't know and 400 (<see cref="ErrorCodes.Jobs.MissingJob"/>) for none. The endpoint's description
    /// lists the names; chain versioning and authorization on what it returns.
    /// </summary>
    /// <param name="app">The route builder.</param>
    /// <param name="pattern">The route, e.g. <c>api/Jobs/run</c>.</param>
    /// <param name="configure">Adds the jobs, each a name and its command.</param>
    /// <example>
    /// <code>
    /// app.MapJobRuns("api/Jobs/run", jobs =&gt; jobs
    ///         .Add&lt;UpdateGuildsCommand&gt;("UpdateGuilds")
    ///         .Add&lt;ProcessGuildChangesCommand&gt;("ProcessGuildChanges"))
    ///     .WithApiVersionSet(ApiVersioning.VersionSet)
    ///     .HasApiVersion(new ApiVersion(1, 0))
    ///     .RequireAuthorization(policy =&gt; policy.RequireRole("Admin"));
    /// </code>
    /// </example>
    /// <exception cref="ArgumentException">No job was added, or a name twice.</exception>
    public static RouteHandlerBuilder MapJobRuns(
        this IEndpointRouteBuilder app,
        [StringSyntax("Route")] string pattern,
        Action<RunnableJobs> configure)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(configure);
        var jobs = new RunnableJobs();
        configure(jobs);
        if (jobs.Names.Count == 0)
            throw new ArgumentException("MapJobRuns needs at least one job.", nameof(configure));

        var options = app.ServiceProvider.GetService<IOptions<RequestEndpointOptions>>()?.Value ?? new RequestEndpointOptions();
        var onFailure = options.OnFailure;
        var builder = app
            .MapPost(
                pattern,
                async Task<IResult> (JobRunRequest request, HttpContext http) =>
                {
                    var result = await RunAsync(jobs, request, http);
                    return result.IsSuccess
                        ? TypedResults.NoContent()
                        : onFailure(result);
                })
            .WithDescription($"Runs a job's command now and answers once it has finished. Jobs: {string.Join(", ", jobs.Names)}.")
            .Accepts<JobRunRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent);
        foreach (var statusCode in options.ProblemStatusCodes)
            builder.ProducesProblem(statusCode);
        return builder;
    }

    private static async Task<Result> RunAsync(
        RunnableJobs jobs,
        JobRunRequest request,
        HttpContext http)
    {
        if (string.IsNullOrWhiteSpace(request.Job))
            return Result.Failure(Error.Validation(
                ErrorCodes.Jobs.MissingJob,
                $"The request names no job. Jobs: {string.Join(", ", jobs.Names)}."));

        var run = jobs.Run(request.Job, http.RequestServices, http.RequestAborted);
        if (run is null)
            return Result.Failure(Error.NotFound(
                ErrorCodes.Jobs.UnknownJob,
                $"No job has the name asked for. Jobs: {string.Join(", ", jobs.Names)}."));

        return await run;
    }
}
