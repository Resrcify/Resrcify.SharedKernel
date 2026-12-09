namespace Resrcify.SharedKernel.Web.Endpoints;

/// <summary>The job-run endpoint's body: the job by name, e.g. <c>{ "job": "UpdateGuilds" }</c>.</summary>
/// <param name="Job">The job's name (<see cref="RunnableJobs.Names"/>), in any case.</param>
public sealed record JobRunRequest(
    string? Job);
