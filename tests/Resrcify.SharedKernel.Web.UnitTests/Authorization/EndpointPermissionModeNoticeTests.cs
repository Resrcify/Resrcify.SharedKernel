using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.Web.Authorization;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authorization;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class EndpointPermissionModeNoticeTests
{
    private readonly FakeLogger<EndpointPermissionModeNotice> _logger = new();

    [Fact]
    public async Task Counting_ShouldBeAWarningInTheStartUpLog()
    {
        await StartAsync(EndpointPermissionMode.Count);

        _logger.LatestRecord.Level.ShouldBe(LogLevel.Warning);
        _logger.LatestRecord.Message.ShouldStartWith("Endpoint permissions only count");
    }

    [Fact]
    public async Task Refusing_ShouldSayNothing()
    {
        await StartAsync(EndpointPermissionMode.Refuse);

        _logger.Collector.Count.ShouldBe(0);
    }

    private Task StartAsync(EndpointPermissionMode mode)
        => new EndpointPermissionModeNotice(
                Options.Create(new EndpointPermissionOptions { Mode = mode }),
                _logger)
            .StartAsync(TestContext.Current.CancellationToken);
}
