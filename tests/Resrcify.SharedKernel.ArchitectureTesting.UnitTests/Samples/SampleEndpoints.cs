using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Abstractions;
using Resrcify.SharedKernel.Web.Extensions;

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples;

/// <summary>Endpoints for the presentation rules: each goes through the mediator its own way, but one.</summary>
internal static class SampleEndpoints
{
    internal enum SampleJob
    {
        Tick,
    }

    internal sealed record RunSampleJob(SampleJob Job);

    internal sealed record Tick : ICommand;

    internal sealed class SendingEndpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
            => app.MapPost("/send", SendAsync);

        private static Task<Result> SendAsync(ISender sender)
            => sender.Send(new Tick());
    }

    internal sealed class RequestEndpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
            => app.MapPostRequest("/tick", () => new Tick());
    }

    internal sealed class JobRunEndpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
            => app.MapJobRuns<RunSampleJob, SampleJob>("/jobs/run", request => request.Job, jobs => jobs
                .Add<Tick>(SampleJob.Tick));
    }

    internal sealed class PlainEndpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
            => app.MapGet("/plain", () => "plain");
    }
}
