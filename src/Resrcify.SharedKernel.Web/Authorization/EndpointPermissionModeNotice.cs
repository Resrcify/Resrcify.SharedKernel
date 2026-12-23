using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>Warns in the start-up log when the service only counts the calls it would refuse.</summary>
internal sealed partial class EndpointPermissionModeNotice(
    IOptions<EndpointPermissionOptions> options,
    ILogger<EndpointPermissionModeNotice> logger)
    : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.Value.Mode == EndpointPermissionMode.Count)
            LogOnlyCounts(EndpointAuthorizationDiagnostics.RequestsName);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Endpoint permissions only count: a call without the permission its endpoint needs is let through, logged and counted ({Metric}). Set the mode to Refuse, and restart, to refuse it")]
    private partial void LogOnlyCounts(string metric);
}
