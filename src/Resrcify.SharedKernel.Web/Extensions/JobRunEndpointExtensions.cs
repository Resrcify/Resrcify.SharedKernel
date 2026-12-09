using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Endpoints;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>
/// A POST endpoint that runs a background job's command now, the job named by the service's own enum in its own request
/// body, and answers once it has finished: for operations, and for end-to-end tests that can't wait for a schedule.
/// </summary>
public static class JobRunEndpointExtensions
{
    /// <summary>
    /// Maps <c>POST <paramref name="pattern"/></c> with a <typeparamref name="TRequest"/> body naming a
    /// <typeparamref name="TJob"/> (<c>{ "job": "UpdateGuilds" }</c>): it sends that job's command through the mediator
    /// and answers 204 when it succeeded, problem details when it failed (<see cref="RequestEndpointOptions.OnFailure"/>).
    /// A name that isn't one of the enum's fails the body's binding (400, as on any endpoint); a number the enum doesn't
    /// define answers 404 <see cref="ErrorCodes.Jobs.UnknownJob"/>.
    /// </summary>
    /// <remarks>
    /// The endpoint declares what any POST endpoint with that body and an <see cref="IResult"/> answer declares, nothing
    /// more: the service's own request and enum schemas, no description and no response of its own. Chain the name, tags,
    /// versioning, authorization and any <c>Accepts</c> / <c>Produces</c> on what it returns.
    /// </remarks>
    /// <typeparam name="TRequest">The service's request body, e.g. <c>RunJobRequest(JobType Job)</c>.</typeparam>
    /// <typeparam name="TJob">The service's enum of jobs, read as names (<c>JsonStringEnumConverter</c>).</typeparam>
    /// <param name="app">The route builder.</param>
    /// <param name="pattern">The route, e.g. <c>api/Jobs/run</c>.</param>
    /// <param name="jobOf">Reads the job from the request, e.g. <c>request =&gt; request.Job</c>.</param>
    /// <param name="configure">Adds each of the enum's jobs and its command.</param>
    /// <example>
    /// <code>
    /// app.MapJobRuns&lt;RunJobRequest, JobType&gt;("api/Jobs/run", request =&gt; request.Job, jobs =&gt; jobs
    ///         .Add&lt;UpdateGuildsCommand&gt;(JobType.UpdateGuilds)
    ///         .Add(JobType.Payouts, request =&gt; new ProcessPayoutCyclesCommand(request.At)))
    ///     .WithName("Jobs.RunJob")
    ///     .WithApiVersionSet(ApiVersioning.VersionSet)
    ///     .HasApiVersion(new ApiVersion(1, 0));
    /// </code>
    /// </example>
    /// <exception cref="ArgumentException">One of the enum's jobs has no command.</exception>
    public static RouteHandlerBuilder MapJobRuns<TRequest, TJob>(
        this IEndpointRouteBuilder app,
        [StringSyntax("Route")] string pattern,
        Func<TRequest, TJob> jobOf,
        Action<RunnableJobs<TRequest, TJob>> configure)
        where TRequest : class
        where TJob : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(jobOf);
        ArgumentNullException.ThrowIfNull(configure);
        var jobs = new RunnableJobs<TRequest, TJob>();
        configure(jobs);
        var missing = Enum.GetValues<TJob>()
            .Distinct()
            .Where(job => !jobs.Jobs.Contains(job))
            .ToList();
        if (missing.Count > 0)
            throw new ArgumentException(
                $"MapJobRuns needs a command for every {typeof(TJob).Name}; none for {string.Join(", ", missing)}.",
                nameof(configure));

        var options = app.ServiceProvider.GetService<IOptions<RequestEndpointOptions>>()?.Value ?? new RequestEndpointOptions();
        var onFailure = options.OnFailure;
        return app.MapPost(
            pattern,
            async Task<IResult> ([FromBody] TRequest request, HttpContext http) =>
            {
                var result = await RunAsync(jobs, request, jobOf, http);
                return result.IsSuccess
                    ? TypedResults.NoContent()
                    : onFailure(result);
            });
    }

    private static async Task<Result> RunAsync<TRequest, TJob>(
        RunnableJobs<TRequest, TJob> jobs,
        TRequest request,
        Func<TRequest, TJob> jobOf,
        HttpContext http)
        where TRequest : class
        where TJob : struct, Enum
    {
        var run = jobs.Run(jobOf(request), request, http.RequestServices, http.RequestAborted);
        if (run is null)
            return Result.Failure(Error.NotFound(
                ErrorCodes.Jobs.UnknownJob,
                "The requested job is not recognized."));

        return await run;
    }
}
